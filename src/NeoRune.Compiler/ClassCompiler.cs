using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using NeoRune.Assets;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Compiler;

/// <summary>How a C# method appears as an Unreal function.</summary>
sealed class MethodPlan
{
    public required IMethodSymbol Method { get; init; }
    public required string Name { get; init; }
    public FunctionBuilder Builder { get; set; } = null!;
    public FPackageIndex? Index => Builder?.Index;
    /// <summary>Declared by another generated class (called through an import).</summary>
    public bool External { get; init; }
    /// <summary>Called by name (EX_VirtualFunction): declared in an abstract mod class, so it exists in each subclass.</summary>
    public bool ByName { get; init; }
    public List<(ISymbol Symbol, string Name, UType Type, bool IsOut)> Params { get; } = new();
    public string? ReturnName { get; set; }
    public UType? ReturnType { get; set; }
    public bool Compiled { get; set; }
    /// <summary>An IEnumerator method run step by step with Coroutine.Start: no parameters of its own, its state and
    /// parameters are variables of the class.</summary>
    public bool Coroutine { get; set; }
    public string StateName => $"{Name}__state";
    public List<(IParameterSymbol Param, string Name, UType Type)> CoroutineParams { get; } = new();
    /// <summary>A function of a Blueprint function library: static, with a last "__WorldContext" input like Blueprint's.</summary>
    public bool Library { get; set; }
    /// <summary>The class it belongs to (for library functions called from other classes).</summary>
    public string? OwnerClassPath { get; set; }
}

/// <summary>Compiles one concrete mod class (plus its abstract source bases) into a Blueprint class.</summary>
sealed class ClassCompiler
{
    public ModCompiler Mod { get; }
    public Symbols Symbols => Mod.Symbols;
    public INamedTypeSymbol Type { get; }
    public BlueprintBuilder Blueprint { get; }
    public string ClassPath { get; }
    readonly List<INamedTypeSymbol> chain = new();
    readonly Dictionary<ISymbol, SelfMember> fields = new(SymbolEqualityComparer.Default);
    readonly Dictionary<IMethodSymbol, MethodPlan> plans = new(SymbolEqualityComparer.Default);
    readonly Queue<MethodPlan> pending = new();
    readonly HashSet<string> functionNames = new();

    const uint OwnFunctionFlags = UFunctionInfo.FUNC_Final | UFunctionInfo.FUNC_Public | UFunctionInfo.FUNC_BlueprintCallable;
    /// <summary>What the Blueprint compiler gives a function implementing a Blueprint interface.</summary>
    const uint InterfaceFunctionFlags = UFunctionInfo.FUNC_Public | UFunctionInfo.FUNC_BlueprintCallable | UFunctionInfo.FUNC_BlueprintEvent;
    const uint EventFlagMask = UFunctionInfo.FUNC_Event | UFunctionInfo.FUNC_BlueprintEvent | UFunctionInfo.FUNC_Public | UFunctionInfo.FUNC_Protected
        | UFunctionInfo.FUNC_Private | UFunctionInfo.FUNC_Const | UFunctionInfo.FUNC_BlueprintCallable | UFunctionInfo.FUNC_BlueprintPure;

    public ClassCompiler(ModCompiler mod, INamedTypeSymbol type)
    {
        Mod = mod; Type = type;
        for (var t = type; t != null && Symbols.IsSource(t); t = t.BaseType) chain.Add(t);
        var native = Symbols.NativeBase(type) ?? throw new CompileError($"{type.Name} must derive from a game class (e.g. AActor)", type.Locations.FirstOrDefault());
        var parentPath = Symbols.ClassPathAttr(native)!;
        var package = mod.Symbols.PackageOf(type);
        Blueprint = new BlueprintBuilder(package, Symbols.Leaf(package), parentPath);
        ClassPath = Blueprint.ClassPath;
    }

    public bool IsActor => IsSubclass(Blueprint.ParentClassPath, "/Script/Engine.Actor");
    /// <summary>A Blueprint function library: its public static methods are static Blueprint functions others can call.</summary>
    public bool IsLibrary => IsSubclass(Blueprint.ParentClassPath, "/Script/Engine.BlueprintFunctionLibrary");

    /// <summary>A public static method of this library class: compiled once, as a static function of the library.</summary>
    public bool IsLibraryFunction(IMethodSymbol m) =>
        IsLibrary && m.IsStatic && m.MethodKind == MethodKind.Ordinary && m.DeclaredAccessibility == Accessibility.Public
        && SymbolEqualityComparer.Default.Equals(m.ContainingType, Type);

    const string WorldContextName = "__WorldContext";
    public bool IsSubclass(string cls, string ancestor) => Mod.IsSubclass(cls, ancestor);

    public UFunctionInfo? Library(string className, string name) => Mod.Library(className, name);

    public FPackageIndex ImportOwnerOf(ISymbol member) => Blueprint.Package.ImportClass(Symbols.ClassPath(member.ContainingType)!);

    /// <summary>The Blueprint variable for a field or auto-property of a generated class.</summary>
    public SelfMember? Field(ISymbol symbol)
    {
        if (fields.TryGetValue(symbol, out var f)) return f;
        if (symbol is IFieldSymbol { AssociatedSymbol: IPropertySymbol ap } && fields.TryGetValue(ap, out f)) return f;
        // Field of another generated class (accessed through an instance of it). This class's own variables are all in
        // `fields`: anything else of this class isn't a variable.
        if (!Symbols.IsSource(symbol.ContainingType) || symbol.IsStatic || chain.Contains(symbol.ContainingType, SymbolEqualityComparer.Default)) return null;
        // Only auto-properties are variables; properties with bodies are get_X/set_X functions.
        if (symbol is IPropertySymbol prop && !IsAutoProperty(prop)) return null;
        var ut = VariableType(symbol);
        return ut == null ? null : new SelfMember(VariableName(symbol), ut, ImportOwnerOf(symbol));
    }

    /// <summary>The Unreal type of a field, auto-property or field-like event (a multicast delegate of a game event type).</summary>
    UType? VariableType(ISymbol member) => member switch
    {
        IFieldSymbol f => Symbols.Map(f.Type),
        IPropertySymbol p => Symbols.Map(p.Type),
        IEventSymbol e => Symbols.DelegatePath(e.Type) is { } signature ? new UType.MulticastDelegate(signature) : null,
        _ => null,
    };

    /// <summary>"public event X Fired;" (the compiler writes its add/remove), as opposed to an event with explicit accessors.</summary>
    static bool IsFieldLikeEvent(IEventSymbol e) => e.AddMethod is { IsImplicitlyDeclared: true };

    /// <summary>
    /// The Unreal function name of a method. Overloads are numbered in declaration order (Show, Show_2...), the same in the
    /// class that declares them and where they're called by name, so a call can't reach the wrong overload.
    /// </summary>
    static string FunctionName(IMethodSymbol m)
    {
        var name = VariableName(m);
        var overloads = m.ContainingType.GetMembers(m.Name).OfType<IMethodSymbol>().Where(x => x.MethodKind == MethodKind.Ordinary).ToList();
        int index = overloads.FindIndex(x => SymbolEqualityComparer.Default.Equals(x, m.OriginalDefinition));
        return index > 0 ? $"{name}_{index + 1}" : name;
    }

    static string VariableName(ISymbol s) =>
        s.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "UNameAttribute")?.ConstructorArguments[0].Value as string ?? SafeName(s.Name);

    /// <summary>
    /// A C# name usable as an Unreal property name. Unreal names ignore case, so "none" (or "NONE") would be None, the
    /// empty name: such a variable gets "_" added.
    /// </summary>
    public static string SafeName(string name) => name.Equals("None", StringComparison.OrdinalIgnoreCase) ? name + "_" : name;

    List<IOperation> initializers = new();
    MethodPlan? beginPlay;

    /// <summary>Declares variables and functions (no bodies yet).</summary>
    public void Declare()
    {
        // 1. Variables
        var variableNames = new Dictionary<string, ISymbol>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in chain)
            foreach (var member in t.GetMembers())
            {
                if (member.IsStatic || member.IsImplicitlyDeclared) continue;
                bool isVariable = member switch
                {
                    IFieldSymbol { IsConst: false, AssociatedSymbol: null } => true,
                    IPropertySymbol p => IsAutoProperty(p),
                    IEventSymbol e => IsFieldLikeEvent(e),
                    _ => false,
                };
                // Properties with accessor bodies have no variable: their get_X/set_X functions are compiled when used.
                if (!isVariable) continue;
                var ut = VariableType(member) ?? throw new CompileError(member is IEventSymbol
                    ? $"event '{member.Name}' needs a game event type (e.g. OnButtonClickedEvent); your own delegate types aren't supported"
                    : $"type of '{member.Name}' has no Unreal equivalent", member.Locations.FirstOrDefault());
                var name = VariableName(member);
                if (variableNames.TryGetValue(name, out var previous))
                    throw new CompileError($"'{member.Name}' and '{previous.Name}' become the same Blueprint variable '{name}': Unreal names ignore case; rename one or give it a distinct [UName]", member.Locations.FirstOrDefault());
                variableNames.Add(name, member);
                Blueprint.AddVariable(name, ut);
                fields[member] = new SelfMember(name, ut, Blueprint.ClassIndex);
            }

        // The mod's static fields live on ModActor (used through its class default object).
        if (Type.Name == "ModActor" && Mod.Statics.Count > 0)
        {
            foreach (var (name, type) in Mod.Statics.Values) Blueprint.AddVariable(name, type);
            Blueprint.AddVariable(ModCompiler.StaticsReady, UType.Bool);
        }

        // 2. Functions for every instance method (events and interface functions first so their names win).
        var methods = chain.SelectMany(t => t.GetMembers().OfType<IMethodSymbol>())
            .Where(m => m.MethodKind is MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation && !m.IsStatic && !m.IsAbstract)
            .OrderBy(m => m.IsOverride || InterfaceMember(m) != null ? 0 : 1).ToList();
        foreach (var m in methods)
        {
            // An override hidden by a more derived override is not compiled.
            if (methods.Any(o => o.IsOverride && SymbolEqualityComparer.Default.Equals(o.OverriddenMethod, m))) continue;
            Plan(m);
        }
        // A function library's public static methods exist whether or not this mod calls them: other mods do.
        if (IsLibrary)
            foreach (var m in Type.GetMembers().OfType<IMethodSymbol>().Where(IsLibraryFunction))
            {
                if (m.IsGenericMethod || IsCoroutine(m)) throw new CompileError($"library function {m.Name} can't be generic or a coroutine", m.Locations.FirstOrDefault());
                Plan(m);
            }
        DeclareInterfaces();

        // Like UE's Blueprint compiler: an actor that implements ReceiveTick must be allowed to tick.
        if (IsActor && plans.Values.Any(p => p.Name == "ReceiveTick"))
            Blueprint.SetDefaultStructBool("PrimaryActorTick", "/Script/Engine.ActorTickFunction", "bCanEverTick", true);

        // 3. Field initializers run at BeginPlay (actors only).
        initializers = chain.SelectMany(FieldInitializers).Where(i => !IsDefaultInitializer(i)).ToList();
        if (Type.Name == "ModActor" && IsActor) staticInitializers = Mod.StaticInitializers().Where(i => !IsDefaultInitializer(i)).ToList();
        beginPlay = plans.Values.FirstOrDefault(p => p.Name == "ReceiveBeginPlay");
        if (initializers.Count > 0 && !IsActor)
            throw new CompileError($"field initializers in {Type.Name} are only supported on actor classes", initializers[0].Syntax.GetLocation());
        // Every mod's ModActor shows the "NeoRune mods loaded" mark on the main menu (shown once across mods). The mark
        // is built into the compiler, so it's always there.
        if (Type.Name == "ModActor" && IsActor)
        {
            startup.Add(Mod.Compilation.GetTypeByMetadataName("NeoRune.NeoRuneMark")?.GetMembers("Show").OfType<IMethodSymbol>().FirstOrDefault()
                ?? throw new CompileError("the compiler's built-in NeoRuneMark is missing: reinstall NeoRune.Sdk", Type.Locations.FirstOrDefault()));
            // Profiling builds: the profiler saves the counters every few seconds.
            if (Mod.Profile)
                startup.Add(Mod.Compilation.GetTypeByMetadataName("NeoRune.Profiler")?.GetMembers("Start").OfType<IMethodSymbol>().FirstOrDefault()
                    ?? throw new CompileError("NeoRune.Profiler is missing from the SDK", Type.Locations.FirstOrDefault()));
        }
        if ((initializers.Count > 0 || startup.Count > 0 || staticInitializers.Count > 0) && beginPlay == null)
        {
            var fn = Blueprint.AddFunction("ReceiveBeginPlay", (EFunctionFlags)(UFunctionInfo.FUNC_Event | UFunctionInfo.FUNC_Protected | UFunctionInfo.FUNC_BlueprintEvent), "/Script/Engine.Actor:ReceiveBeginPlay");
            functionNames.Add("ReceiveBeginPlay");
            var inits = initializers;
            Mod.Run(Type, () => new FunctionCompiler(this, new MethodPlan { Method = null!, Name = "ReceiveBeginPlay", Builder = fn }).CompileBody(null, inits, startup, staticInitializers));
        }
    }

    /// <summary>
    /// C# interfaces bound to a Blueprint interface with [UClass] (e.g. IModSettings): the class declares the interface,
    /// and every function of it exists under its own name, since Blueprint callers find them by name. The ones the class
    /// doesn't implement (C# default methods) are empty.
    /// </summary>
    void DeclareInterfaces()
    {
        foreach (var iface in Type.AllInterfaces)
        {
            if (BlueprintInterfacePath(iface) is not { } path) continue;
            Blueprint.AddInterface(path);
            foreach (var member in iface.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary))
            {
                if (Type.FindImplementationForInterfaceMember(member) is IMethodSymbol impl && plans.ContainsKey(impl)) continue;
                var stub = new MethodPlan { Method = member, Name = member.Name, Builder = Blueprint.AddFunction(member.Name, (EFunctionFlags)InterfaceFunctionFlags) };
                functionNames.Add(member.Name);
                foreach (var param in member.Parameters)
                    stub.Builder.AddParameter(SafeName(param.Name), Symbols.Map(param.Type) ?? throw new CompileError($"parameter type '{param.Type}' has no Unreal equivalent", param.Locations.FirstOrDefault()));
                if (!member.ReturnsVoid)
                {
                    stub.ReturnType = Symbols.Map(member.ReturnType) ?? throw new CompileError($"return type '{member.ReturnType}' has no Unreal equivalent", member.Locations.FirstOrDefault());
                    stub.ReturnName = "ReturnValue";
                    stub.Builder.AddParameter("ReturnValue", stub.ReturnType, isReturn: true);
                }
                Mod.Run(Type, () => new FunctionCompiler(this, stub).CompileBody(null));
            }
        }
    }

    /// <summary>The class of a Blueprint interface: bound to one of the game's ([UClass]), or declared in the mod.</summary>
    string? BlueprintInterfacePath(INamedTypeSymbol i) =>
        Symbols.ClassPathAttr(i) ?? (Symbols.IsSource(i) && i.TypeKind == TypeKind.Interface ? Symbols.ClassPath(i) : null);

    /// <summary>The function of a Blueprint-bound interface that a method implements, if any.</summary>
    IMethodSymbol? InterfaceMember(IMethodSymbol m) =>
        Type.AllInterfaces.Where(i => BlueprintInterfacePath(i) != null)
            .SelectMany(i => i.GetMembers().OfType<IMethodSymbol>())
            .FirstOrDefault(member => SymbolEqualityComparer.Default.Equals(Type.FindImplementationForInterfaceMember(member), m));

    /// <summary>ModActor only: the mod's static initializers, run at the first BeginPlay of the session.</summary>
    List<IOperation> staticInitializers = new();

    /// <summary>A static SDK method called with this actor at the very start of ReceiveBeginPlay (the watermark).</summary>
    readonly List<IMethodSymbol> startup = new();

    /// <summary>Compiles queued function bodies; returns false when there was nothing to do.</summary>
    public bool Drain()
    {
        if (pending.Count == 0) return false;
        while (pending.Count > 0)
        {
            var plan = pending.Dequeue();
            bool isBeginPlay = ReferenceEquals(plan, beginPlay);
            Mod.Run(Type, () => new FunctionCompiler(this, plan).CompileBody(Body(plan.Method), isBeginPlay ? initializers : null, isBeginPlay ? startup : null, isBeginPlay ? staticInitializers : null));
        }
        return true;
    }

    IEnumerable<IOperation> FieldInitializers(INamedTypeSymbol t)
    {
        foreach (var syntaxRef in t.DeclaringSyntaxReferences)
        {
            var model = Mod.Compilation.GetSemanticModel(syntaxRef.SyntaxTree);
            foreach (var node in syntaxRef.GetSyntax().DescendantNodes())
            {
                if (node is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent.Parent: FieldDeclarationSyntax fd } } ev && !fd.Modifiers.Any(m => m.Text is "const" or "static"))
                    if (model.GetOperation(ev) is { } op) yield return op;
                if (node is EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax pd } pv && !pd.Modifiers.Any(m => m.Text == "static"))
                    if (model.GetOperation(pv) is { } op2) yield return op2;
            }
        }
    }

    /// <summary>Initializers that restate the Unreal default (null, 0, false, empty collection) need no code.</summary>
    static bool IsDefaultInitializer(IOperation init)
    {
        var value = init switch { IFieldInitializerOperation f => f.Value, IPropertyInitializerOperation p => p.Value, _ => null };
        while (value is IConversionOperation c) value = c.Operand;
        if (value == null) return false;
        if (value is IDefaultValueOperation) return true;
        if (value.ConstantValue is { HasValue: true } cv) return cv.Value is null or false || cv.Value is IConvertible n && n is not string && System.Convert.ToDouble(n) == 0;
        if (value is IObjectCreationOperation oc && oc.Arguments.Length == 0 && (oc.Initializer == null || oc.Initializer.Initializers.Length == 0))
            return oc.Type is INamedTypeSymbol { IsGenericType: true } g && g.ContainingNamespace.ToDisplayString() == "System.Collections.Generic";
        if (value is ICollectionExpressionOperation ce && ce.Elements.Length == 0) return true;
        return false;
    }

    static bool IsAutoProperty(IPropertySymbol p) =>
        p.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p));

    IOperation Body(IMethodSymbol m)
    {
        var syntax = m.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()
            ?? throw new CompileError($"no source for {m.ToDisplayString()}", m.Locations.FirstOrDefault());
        var model = Mod.Compilation.GetSemanticModel(syntax.SyntaxTree);
        var operation = model.GetOperation(syntax);
        switch (operation)
        {
            // "int X => expr;": the getter's syntax is the arrow clause, whose operation is the (return) block itself.
            case IBlockOperation arrowBody when syntax is ArrowExpressionClauseSyntax: return arrowBody;
            case IAnonymousFunctionOperation lambda: return lambda.Body;
            case ILocalFunctionOperation local: return (IOperation?)local.Body ?? local.IgnoredBody!;
        }
        var op = operation as IMethodBodyBaseOperation
            ?? throw new CompileError($"cannot compile {m.Name}", m.Locations.FirstOrDefault());
        if (operation is IConstructorBodyOperation { Initializer: { } init })
            throw new CompileError($"{m.ContainingType.Name}: constructor initializers (: this(...)) are not supported", init.Syntax.GetLocation());
        return (IOperation?)op.BlockBody ?? op.ExpressionBody ?? throw new CompileError($"{m.Name} has no body (auto-accessors mixed with bodies, like 'get; set {{ }}', are not supported)", m.Locations.FirstOrDefault());
    }

    /// <summary>Returns the plan for a call or delegate target, compiling it into this class when needed.</summary>
    public MethodPlan Callable(IMethodSymbol m, IOperation at)
    {
        m = m.OriginalDefinition;
        // Static methods are compiled into the class that calls them, except a function library's public ones: those
        // are the library's (called on it).
        bool otherLibrary = m.IsStatic && m.DeclaredAccessibility == Accessibility.Public && Symbols.IsSource(m.ContainingType)
            && !SymbolEqualityComparer.Default.Equals(m.ContainingType, Type) && Symbols.NativeBase(m.ContainingType) is { } nb
            && IsSubclass(Symbols.ClassPathAttr(nb)!, "/Script/Engine.BlueprintFunctionLibrary");
        bool own = m.IsStatic && !otherLibrary || IsStructMethod(m) || chain.Any(t => SymbolEqualityComparer.Default.Equals(t, m.ContainingType));
        // The class is flattened with its abstract bases: a virtual or abstract method runs its most derived override.
        if (own && !m.IsStatic && (m.IsAbstract || m.IsVirtual || m.IsOverride)) m = MostDerived(m);
        if (plans.TryGetValue(m, out var p)) return p;
        if (!own && Symbols.IsSource(m.ContainingType) && m.ContainingType.IsAbstract)
        {
            // Declared in an abstract class, which is flattened into each concrete subclass: call it by name on the object.
            var plan = new MethodPlan { Method = m, Name = FunctionName(m), External = true, ByName = true };
            foreach (var param in m.Parameters)
            {
                var type = Symbols.Map(param.Type) ?? throw new CompileError($"parameter type '{param.Type}' has no Unreal equivalent", param.Locations.FirstOrDefault());
                plan.Params.Add((param, SafeName(param.Name), type, ByReference(param, type) && Symbols.RpcFlags(m) == 0));
            }
            if (!m.ReturnsVoid) { plan.ReturnName = "ReturnValue"; plan.ReturnType = Symbols.Map(m.ReturnType); }
            return plan;
        }
        if (!own && Symbols.IsSource(m.ContainingType))
        {
            // Method of another generated class: describe it without compiling here.
            var other = Mod.ClassFor(m.ContainingType);
            return other.Callable(m, at) is var op ? new MethodPlan { Method = m, Name = op.Name, External = true }.CopySignature(op) : null!;
        }
        // Calling an override of a game event on self: dispatch by name to the most derived override.
        if (!own) throw new CompileError($"'{m.ToDisplayString()}' cannot be called from a mod", at.Syntax.GetLocation());
        return Plan(m);
    }

    /// <summary>A method of the mod returning IEnumerator: a coroutine (yield return Coroutine.Wait(...)).</summary>
    public static bool IsCoroutine(IMethodSymbol m) =>
        m.MethodKind == MethodKind.Ordinary && m.ReturnType.ToDisplayString() == "System.Collections.IEnumerator" && Symbols.IsSource(m.ContainingType);

    /// <summary>A method, accessor or constructor of a struct declared in the mod: gets the struct as a by-reference first parameter.</summary>
    public static bool IsStructMethod(IMethodSymbol m) => !m.IsStatic && Symbols.IsModStruct(m.ContainingType);

    /// <summary>
    /// Parameters passed by reference: out/ref, and collections. A C# list is a reference, a Blueprint array a value: passed
    /// by value, changes the callee makes (adding to a list it was given) would be lost.
    /// </summary>
    static bool ByReference(IParameterSymbol param, UType type) =>
        param.RefKind is RefKind.Out or RefKind.Ref || type is UType.Array or UType.Map or UType.Set;

    /// <summary>The override of <paramref name="m"/> in the most derived class of the chain (m itself when none overrides it).</summary>
    IMethodSymbol MostDerived(IMethodSymbol m)
    {
        foreach (var t in chain)
            foreach (var candidate in t.GetMembers(m.Name).OfType<IMethodSymbol>())
                for (var o = candidate; o != null; o = o.OverriddenMethod?.OriginalDefinition)
                    if (SymbolEqualityComparer.Default.Equals(o, m)) return candidate;
        return m;
    }

    /// <summary>
    /// What base.M() calls: M's own body. The class and its mod bases are one Blueprint, where a method a subclass
    /// overrides has no function of its own (the override took its name), so the base's version is compiled as
    /// M__Base, called like any own function. Null when M isn't a method of the mod's classes in this chain.
    /// </summary>
    public MethodPlan? BasePlan(IMethodSymbol m)
    {
        m = m.OriginalDefinition;
        if (m.IsStatic || m.IsAbstract || !chain.Any(t => SymbolEqualityComparer.Default.Equals(t, m.ContainingType))) return null;
        if (SymbolEqualityComparer.Default.Equals(MostDerived(m), m) && plans.TryGetValue(m, out var same)) return same;
        return Plan(m, asBase: true);
    }

    MethodPlan Plan(IMethodSymbol m, bool asBase = false)
    {
        if (plans.TryGetValue(m, out var existing)) return existing;
        if (m.IsGenericMethod) throw new CompileError($"generic methods are not supported ({m.Name})", m.Locations.FirstOrDefault());
        var bound = m.IsOverride && !asBase ? FindBound(m) : null;
        string name;
        uint flags;
        if (bound != null)
        {
            name = bound.Name;
            flags = bound.Flags & EventFlagMask;
        }
        else if (!asBase && InterfaceMember(m) is { } member)
        {
            name = member.Name;
            if (functionNames.Contains(name)) throw new CompileError($"{Type.Name} has two functions named {name}: rename the one that doesn't implement {member.ContainingType.Name}", m.Locations.FirstOrDefault());
            flags = InterfaceFunctionFlags;
        }
        else
        {
            var baseName = m.MethodKind == MethodKind.AnonymousFunction ? $"Lambda_{m.ContainingSymbol.Name}"
                : IsLibraryFunction(m) ? FunctionName(m)
                : m.IsStatic ? $"{m.ContainingType.Name}_{m.Name}"
                : IsStructMethod(m) ? $"{m.ContainingType.Name}_{(m.MethodKind == MethodKind.Constructor ? "New" : FunctionName(m))}"
                : asBase ? $"{FunctionName(m)}__Base"
                : FunctionName(m);
            name = baseName;
            for (int i = 2; functionNames.Contains(name); i++) name = $"{baseName}_{i}";
            flags = IsLibraryFunction(m) ? OwnFunctionFlags | UFunctionInfo.FUNC_Static : OwnFunctionFlags;
            // [Rpc]: like a replicated custom event (not final; the net flags make ProcessEvent send it).
            if (Symbols.RpcFlags(m) is var rpc and not 0)
            {
                if (m.IsStatic || IsStructMethod(m) || IsCoroutine(m) || m.MethodKind != MethodKind.Ordinary)
                    throw new CompileError($"[Rpc] {m.Name} must be an ordinary method of a class (not static, a coroutine or in a struct)", m.Locations.FirstOrDefault());
                if (!m.ReturnsVoid) throw new CompileError($"[Rpc] {m.Name} must return void: a call sent over the network can't return a value", m.Locations.FirstOrDefault());
                if (m.Parameters.FirstOrDefault(p => p.RefKind != RefKind.None) is { } refParam)
                    throw new CompileError($"[Rpc] {m.Name}: parameter '{refParam.Name}' can't be ref or out", refParam.Locations.FirstOrDefault());
                flags = UFunctionInfo.FUNC_Public | UFunctionInfo.FUNC_BlueprintCallable | rpc;
            }
        }
        functionNames.Add(name);
        var plan = new MethodPlan { Method = m, Name = name };
        var fb = Blueprint.AddFunction(name, (EFunctionFlags)flags, bound?.Path);
        plan.Builder = fb;

        if (bound != null)
        {
            var inputs = bound.Inputs.ToList();
            for (int i = 0; i < inputs.Count; i++)
            {
                var up = inputs[i];
                fb.AddParameter(up.Name, up.Type, isOut: up.IsOut);
                plan.Params.Add((m.Parameters[i], up.Name, up.Type, up.IsOut));
            }
            if (bound.Return is { } r) { fb.AddParameter(r.Name, r.Type, isReturn: true); plan.ReturnName = r.Name; plan.ReturnType = r.Type; }
        }
        else if (IsCoroutine(m))
        {
            if (m.IsStatic || IsStructMethod(m)) throw new CompileError($"coroutine {m.Name} must be a method of a class (not static, not in a struct)", m.Locations.FirstOrDefault());
            plan.Coroutine = true;
            Blueprint.AddVariable(plan.StateName, UType.Int);
            foreach (var param in m.Parameters)
            {
                var ut = Symbols.Map(param.Type) ?? throw new CompileError($"parameter type '{param.Type}' has no Unreal equivalent", param.Locations.FirstOrDefault());
                if (param.RefKind != RefKind.None) throw new CompileError("coroutine parameters can't be ref or out", param.Locations.FirstOrDefault());
                var varName = $"{name}__{param.Name}";
                Blueprint.AddVariable(varName, ut);
                plan.CoroutineParams.Add((param, varName, ut));
            }
        }
        else
        {
            // The struct a struct method works on, passed by reference so its changes stick (keyed by the struct type).
            if (IsStructMethod(m))
            {
                var st = Symbols.Map(m.ContainingType)!;
                fb.AddParameter("__self", st, isOut: true);
                plan.Params.Add((m.ContainingType, "__self", st, true));
            }
            foreach (var param in m.Parameters)
            {
                var ut = Symbols.Map(param.Type) ?? throw new CompileError($"parameter type '{param.Type}' has no Unreal equivalent", param.Locations.FirstOrDefault());
                // RPC parameters are sent, so always by value.
                bool isOut = ByReference(param, ut) && Symbols.RpcFlags(m) == 0;
                fb.AddParameter(SafeName(param.Name), ut, isOut: isOut);
                plan.Params.Add((param, SafeName(param.Name), ut, isOut));
            }
            if (IsLibraryFunction(m))
            {
                // Like Blueprint's function libraries: callers pass their world (any object in it) last.
                fb.AddParameter(WorldContextName, new UType.Object("/Script/CoreUObject.Object"));
                plan.Library = true;
                plan.OwnerClassPath = ClassPath;
            }
            if (!m.ReturnsVoid)
            {
                var rt = Symbols.Map(m.ReturnType) ?? throw new CompileError($"return type '{m.ReturnType}' has no Unreal equivalent", m.Locations.FirstOrDefault());
                fb.AddParameter("ReturnValue", rt, isReturn: true);
                plan.ReturnName = "ReturnValue"; plan.ReturnType = rt;
            }
        }
        plans[m] = plan;
        pending.Enqueue(plan);
        return plan;
    }

    UFunctionInfo? FindBound(IMethodSymbol m)
    {
        for (var x = m.OverriddenMethod; x != null; x = x.OverriddenMethod)
            if (Symbols.Function(x) is { } f) return f;
        return null;
    }
}

static class MethodPlanExtensions
{
    public static MethodPlan CopySignature(this MethodPlan to, MethodPlan from)
    {
        to.Params.AddRange(from.Params);
        to.ReturnName = from.ReturnName;
        to.ReturnType = from.ReturnType;
        to.Library = from.Library;
        to.OwnerClassPath = from.OwnerClassPath;
        return to;
    }
}
