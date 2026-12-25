using Microsoft.CodeAnalysis;
using NeoRune.Assets;

namespace NeoRune.Compiler;

/// <summary>A parameter of a bound UFunction, from its signature string.</summary>
public sealed record UParam(string Name, UType Type, ulong Flags)
{
    public const ulong CPF_ConstParm = 0x2, CPF_Parm = 0x80, CPF_OutParm = 0x100, CPF_ReturnParm = 0x400, CPF_ReferenceParm = 0x8000000;
    public bool IsReturn => (Flags & CPF_ReturnParm) != 0;
    /// <summary>Written by the callee (out or non-const ref): the argument must be a variable.</summary>
    public bool IsOut => !IsReturn && (Flags & CPF_OutParm) != 0 && (Flags & CPF_ConstParm) == 0;
    public bool IsRef => IsOut && (Flags & CPF_ReferenceParm) != 0;
}

/// <summary>A UFunction a C# method is bound to.</summary>
public sealed record UFunctionInfo(string OwnerPath, string Name, uint Flags, IReadOnlyList<UParam> Params, bool ScriptOnly)
{
    public const uint FUNC_Final = 0x1, FUNC_BlueprintAuthorityOnly = 0x4, FUNC_BlueprintCosmetic = 0x8, FUNC_Net = 0x40,
        FUNC_NetReliable = 0x80, FUNC_NetRequest = 0x100, FUNC_Native = 0x400, FUNC_Event = 0x800, FUNC_NetResponse = 0x1000,
        FUNC_Static = 0x2000, FUNC_NetMulticast = 0x4000, FUNC_Public = 0x20000, FUNC_Private = 0x40000, FUNC_Protected = 0x80000,
        FUNC_Delegate = 0x100000, FUNC_NetServer = 0x200000, FUNC_HasOutParms = 0x400000, FUNC_NetClient = 0x1000000,
        FUNC_BlueprintCallable = 0x4000000, FUNC_BlueprintEvent = 0x8000000, FUNC_BlueprintPure = 0x10000000, FUNC_Const = 0x40000000;
    const uint NetFuncFlags = FUNC_Net | FUNC_NetReliable | FUNC_NetServer | FUNC_NetClient | FUNC_NetMulticast;

    public string Path => $"{OwnerPath}:{Name}";
    public bool IsStatic => (Flags & FUNC_Static) != 0;
    public bool IsFinal => (Flags & FUNC_Final) != 0;
    public bool IsNative => (Flags & FUNC_Native) != 0;
    public UParam? Return => Params.FirstOrDefault(p => p.IsReturn);
    public IEnumerable<UParam> Inputs => Params.Where(p => !p.IsReturn);

    /// <summary>Wildcard (CustomThunk) array/map/set library functions need a context call.</summary>
    public bool HasWildcards => OwnerPath is "/Script/Engine.KismetArrayLibrary" or "/Script/Engine.BlueprintMapLibrary" or "/Script/Engine.BlueprintSetLibrary" or "/Script/Engine.DataTableFunctionLibrary";

    /// <summary>Same rule as FKismetCompilerVMBackend::EmitFunctionCall.</summary>
    public bool IsMathCall => IsFinal && IsStatic && IsNative
        && (Flags & (NetFuncFlags | FUNC_BlueprintAuthorityOnly | FUNC_BlueprintCosmetic | FUNC_NetRequest | FUNC_NetResponse)) == 0
        && !HasWildcards;

    public static IReadOnlyList<UParam> ParseSignature(string signature) =>
        signature.Length == 0 ? System.Array.Empty<UParam>() : signature.Split(';').Select(part =>
        {
            int a = part.IndexOf(':'), b = part.LastIndexOf(':');
            return new UParam(part[..a], UType.Parse(part[(a + 1)..b]), Convert.ToUInt64(part[(b + 1)..], 16));
        }).ToList();
}

/// <summary>Reads NeoRune binding attributes and maps C# types to Unreal types.</summary>
public sealed class Symbols
{
    readonly Compilation compilation;
    /// <summary>Package root of the mod being compiled, e.g. "/Game/Mods/MyMod".</summary>
    public string ModRoot { get; }
    public INamedTypeSymbol? List { get; }
    public INamedTypeSymbol? HashSet { get; }
    public INamedTypeSymbol? Dictionary { get; }

    /// <summary>Raised whenever a class declared in the mod's sources is referenced (the compiler builds SDK classes on demand).</summary>
    public event Action<INamedTypeSymbol>? SourceClassUsed;

    /// <summary>
    /// The game API the mod uses: classes, structs and enums by path ("/Script/Engine.Actor"), functions as
    /// "path:Name" and properties as "path.Name". Written to the mod's manifest, so "neorune update" can tell after a game
    /// update whether anything the mod uses changed.
    /// </summary>
    public SortedSet<string> UsedApi { get; } = new(StringComparer.Ordinal);

    void Use(string? path)
    {
        if (path != null && !path.StartsWith(ModRoot, StringComparison.Ordinal) && !OwnPackages.Any(p => path.StartsWith(p + ".", StringComparison.Ordinal))) UsedApi.Add(path);
    }

    /// <summary>Packages the mod writes at paths of its own choosing ([Asset]): its own, not game API.</summary>
    public HashSet<string> OwnPackages { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The package of a mod class, interface, struct or enum: its [Asset] path, or /Game/Mods/&lt;Mod&gt;/&lt;Name&gt;.
    /// The asset is named after the last part.
    /// </summary>
    public string PackageOf(ITypeSymbol t)
    {
        if (AssetPath(t) is not { } path) return $"{ModRoot}/{t.Name}";
        OwnPackages.Add(path);
        return path;
    }

    /// <summary>The asset name in a package path ("/Game/X/BPI_Foo" → "BPI_Foo").</summary>
    public static string Leaf(string package) => package[(package.LastIndexOf('/') + 1)..];

    /// <summary>The [Asset] path of a type, checked: "/Game/..." with a name at the end.</summary>
    public static string? AssetPath(ITypeSymbol t)
    {
        if (Attr(t, "AssetAttribute") is not { } a) return null;
        var path = ((string)a.ConstructorArguments[0].Value!).TrimEnd('/');
        int dot = path.IndexOf('.');
        if (dot > 0) path = path[..dot];   // "/Game/X/Foo.Foo_C" → the package
        if (!path.StartsWith("/Game/", StringComparison.Ordinal) || Leaf(path).Length == 0 || path.Contains("//") || path.Any(c => c is ' ' or '\\' or ':' or '"'))
            throw new CompileError($"[Asset(\"{a.ConstructorArguments[0].Value}\")] on {t.Name}: the path must look like \"/Game/Folder/Name\"", t.Locations.FirstOrDefault());
        return path;
    }

    /// <summary>The [Asset] Guid of a struct as Unreal stores it, if given.</summary>
    public static Guid? AssetGuid(ITypeSymbol t)
    {
        if (Attr(t, "AssetAttribute")?.NamedArguments.FirstOrDefault(n => n.Key == "Guid").Value.Value is not string text) return null;
        return Assets.UserStructBuilder.ParseUnrealGuid(text)
            ?? throw new CompileError($"[Asset(Guid = \"{text}\")] on {t.Name} is not a GUID (32 hex digits, or like \"8C0A1B2C-3D4E-5F60-7182-93A4B5C6D7E8\")", t.Locations.FirstOrDefault());
    }

    /// <summary>The name of a mod struct's field or a member in Unreal: its [UName], else the C# name.</summary>
    public static string FieldName(ISymbol s) =>
        Attr(s, "UNameAttribute")?.ConstructorArguments[0].Value as string ?? (s.Name.Equals("None", StringComparison.OrdinalIgnoreCase) ? s.Name + "_" : s.Name);

    public Symbols(Compilation compilation, string modRoot)
    {
        this.compilation = compilation;
        ModRoot = modRoot;
        List = compilation.GetTypeByMetadataName("System.Collections.Generic.List`1");
        HashSet = compilation.GetTypeByMetadataName("System.Collections.Generic.HashSet`1");
        Dictionary = compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
    }

    static AttributeData? Attr(ISymbol s, string name) =>
        s.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == name && a.AttributeClass.ContainingNamespace?.Name == "NeoRune");

    public static string? ClassPathAttr(ITypeSymbol t) => Attr(t, "UClassAttribute")?.ConstructorArguments[0].Value as string;
    public static string? IntrinsicId(ISymbol s) => Attr(s, "IntrinsicAttribute")?.ConstructorArguments[0].Value as string;
    public static bool IsScriptOnly(ISymbol s) => Attr(s, "ScriptOnlyAttribute") != null;

    /// <summary>The net function flags of an [Rpc] method (0 when it isn't one).</summary>
    public static uint RpcFlags(IMethodSymbol m)
    {
        if (Attr(m.OriginalDefinition, "RpcAttribute") is not { } a) return 0;
        uint flags = UFunctionInfo.FUNC_Net | ((int)a.ConstructorArguments[0].Value! switch
        {
            0 => UFunctionInfo.FUNC_NetServer,
            1 => UFunctionInfo.FUNC_NetClient,
            _ => UFunctionInfo.FUNC_NetMulticast,
        });
        bool reliable = a.NamedArguments.FirstOrDefault(n => n.Key == "Reliable").Value.Value as bool? ?? true;
        return reliable ? flags | UFunctionInfo.FUNC_NetReliable : flags;
    }

    /// <summary>True for classes written in the mod's own source (compiled to Blueprint classes).</summary>
    public static bool IsSource(ITypeSymbol t) => t.Locations.Any(l => l.IsInSource);

    /// <summary>Unreal path of a class type: bound game class, or a mod source class.</summary>
    /// <param name="use">False for lookups that don't make the mod depend on the class (indexing all types).</param>
    public string? ClassPath(ITypeSymbol t, bool use = true)
    {
        if (ClassPathAttr(t) is { } p) { if (use) Use(p); return p; }
        if (t is INamedTypeSymbol n && IsSource(n) && n.TypeKind == TypeKind.Class)
        {
            // Abstract source classes are flattened into their concrete subclasses.
            if (n.IsAbstract) return n.BaseType is { } b ? ClassPath(b, use) : null;
            if (use) SourceClassUsed?.Invoke(n);
            var package = PackageOf(n);
            return $"{package}.{Leaf(package)}_C";
        }
        // An interface declared in the mod: a Blueprint interface the mod generates.
        if (t is INamedTypeSymbol i && IsSource(i) && i.TypeKind == TypeKind.Interface)
        {
            var package = PackageOf(i);
            return $"{package}.{Leaf(package)}_C";
        }
        return null;
    }

    /// <summary>IEnumerable&lt;T&gt; and friends: a sequence, stored as a TArray.</summary>
    public static bool IsSequence(INamedTypeSymbol n) =>
        n.MetadataName is "IEnumerable`1" or "IReadOnlyList`1" or "IReadOnlyCollection`1" && n.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic"
        || n.MetadataName == "IOrderedEnumerable`1" && n.ContainingNamespace?.ToDisplayString() == "System.Linq";

    /// <summary>A struct declared in the mod: compiled to a UserDefinedStruct package of its own.</summary>
    public static bool IsModStruct(ITypeSymbol t) => t.TypeKind == TypeKind.Struct && IsSource(t);

    public string ModStructPath(ITypeSymbol t)
    {
        var package = PackageOf(t);
        return $"{package}.{Leaf(package)}";
    }

    /// <summary>A mod enum with [Asset]: a UserDefinedEnum the mod generates (other mod enums are plain numbers).</summary>
    public string? ModEnumPath(ITypeSymbol t)
    {
        if (t.TypeKind != TypeKind.Enum || !IsSource(t) || AssetPath(t) is null) return null;
        var package = PackageOf(t);
        return $"{package}.{Leaf(package)}";
    }

    /// <summary>The fields of a mod struct (fields and auto-properties, in declaration order).</summary>
    public static IEnumerable<ISymbol> ModStructFields(INamedTypeSymbol t) => t.GetMembers().Where(m => !m.IsStatic && m switch
    {
        IFieldSymbol f => !f.IsConst && f.AssociatedSymbol == null,
        IPropertySymbol p => t.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, p)),
        _ => false,
    });

    static ITypeSymbol MemberType(ISymbol s) => s is IFieldSymbol f ? f.Type : ((IPropertySymbol)s).Type;

    /// <summary>Approximate C++ layout size (Unreal recomputes the real one when it links the struct).</summary>
    int ModStructSize(INamedTypeSymbol t)
    {
        int size = 0, align = 1;
        foreach (var f in ModStructFields(t))
        {
            var ft = Map(MemberType(f));
            int s = ft?.Size ?? 8, a = Math.Clamp(s, 1, 8);
            size = (size + a - 1) / a * a + s;
            align = Math.Max(align, a);
        }
        return Math.Max(1, (size + align - 1) / align * align);
    }

    /// <summary>The nearest bound (non-source) ancestor of a source class.</summary>
    public INamedTypeSymbol? NativeBase(INamedTypeSymbol t)
    {
        for (var b = t.BaseType; b != null; b = b.BaseType)
            if (ClassPathAttr(b) != null) return b;
        return null;
    }

    /// <param name="use">False for lookups that don't make the mod depend on the function (searching a library by name).</param>
    public UFunctionInfo? Function(IMethodSymbol m, bool use = true)
    {
        var a = Attr(m.OriginalDefinition, "UFunctionAttribute");
        if (a == null) return null;
        var owner = ClassPathAttr(m.ContainingType) ?? throw new InvalidOperationException($"{m.ContainingType} has no UClass");
        if (use) { Use(owner); Use($"{owner}:{(string)a.ConstructorArguments[0].Value!}"); }
        return new UFunctionInfo(owner, (string)a.ConstructorArguments[0].Value!, (uint)a.ConstructorArguments[1].Value!,
            UFunctionInfo.ParseSignature((string)a.ConstructorArguments[2].Value!), IsScriptOnly(m.OriginalDefinition));
    }

    /// <summary>The bound UProperty of a field/property/event: (Unreal name, type, declaring class path).</summary>
    public (string Name, UType Type, string Owner)? Property(ISymbol s)
    {
        var a = Attr(s, "UPropertyAttribute");
        if (a == null)
        {
            if (s is IFieldSymbol { AssociatedSymbol: IPropertySymbol auto }) s = auto;
            return s.ContainingType is { } declaring && IsModStruct(declaring) && ModStructFields(s.ContainingType).Contains(s, SymbolEqualityComparer.Default) && Map(MemberType(s)) is { } ft
                ? (FieldName(s), ft, ModStructPath(s.ContainingType)) : null;
        }
        var owner = s.ContainingType;
        var ownerPath = a.ConstructorArguments.Length > 2 && a.ConstructorArguments[2].Value is string declared ? declared
            : owner.TypeKind == TypeKind.Struct ? StructPath(owner) : ClassPathAttr(owner);
        Use(ownerPath);
        Use($"{ownerPath}.{(string)a.ConstructorArguments[0].Value!}");
        return ((string)a.ConstructorArguments[0].Value!, UType.Parse((string)a.ConstructorArguments[1].Value!), ownerPath!);
    }

    public static string? StructPath(ITypeSymbol t) => Attr(t, "UStructAttribute")?.ConstructorArguments[0].Value as string;
    public static int StructSize(ITypeSymbol t) => Attr(t, "UStructAttribute")?.ConstructorArguments[1].Value is int i ? i : 0;
    public static string? EnumPath(ITypeSymbol t) => Attr(t, "UEnumAttribute")?.ConstructorArguments[0].Value as string;
    public static string? DelegatePath(ITypeSymbol t) => Attr(t, "UDelegateAttribute")?.ConstructorArguments[0].Value as string;

    /// <summary>Maps a C# type to its Unreal type, or null if it has no Unreal equivalent.</summary>
    /// <summary>
    /// Class paths of the Blueprint interfaces seen so far. A C# interface is an object variable (8 bytes), but Unreal's
    /// DynamicCast to an interface writes a 16-byte interface value, so casts to these are compiled differently.
    /// </summary>
    public readonly HashSet<string> InterfacePaths = new();

    public UType? Map(ITypeSymbol? t)
    {
        if (t == null) return null;
        switch (t.SpecialType)
        {
            case SpecialType.System_Boolean: return UType.Bool;
            case SpecialType.System_SByte: return UType.Int8;
            case SpecialType.System_Byte: return UType.Byte;
            case SpecialType.System_Int16: return UType.Int16;
            case SpecialType.System_UInt16: return UType.UInt16;
            case SpecialType.System_Int32: return UType.Int;
            case SpecialType.System_UInt32: return UType.UInt32;
            case SpecialType.System_Int64: return UType.Int64;
            case SpecialType.System_UInt64: return UType.UInt64;
            case SpecialType.System_Single: return UType.Float;
            case SpecialType.System_Double: return UType.Double;
            case SpecialType.System_String: return UType.String;
        }
        // Arrays and sequences (LINQ results, IEnumerable parameters) are TArrays: LINQ runs right away, not lazily.
        if (t is IArrayTypeSymbol { Rank: 1 } arr) return Map(arr.ElementType) is { } ae ? new UType.Array(ae) : null;
        if (t is not INamedTypeSymbol n) return null;
        if (IsSequence(n)) return Map(n.TypeArguments[0]) is { } se2 ? new UType.Array(se2) : null;
        if (n.ContainingNamespace?.ToDisplayString() == "NeoRune")
        {
            switch (n.MetadataName)
            {
                case "FName": return UType.Name;
                case "FText": return UType.Text;
                case "TSubclassOf`1": return ClassPath(n.TypeArguments[0]) is { } c ? new UType.Class(c) : null;
                case "TSoftObjectPtr`1": return ClassPath(n.TypeArguments[0]) is { } so ? new UType.SoftObject(so) : null;
                case "TSoftClassPtr`1": return ClassPath(n.TypeArguments[0]) is { } sc ? new UType.SoftClass(sc) : null;
                case "TWeakObjectPtr`1": return ClassPath(n.TypeArguments[0]) is { } w ? new UType.WeakObject(w) : null;
            }
        }
        var def = n.OriginalDefinition;
        if (SymbolEqualityComparer.Default.Equals(def, List)) return Map(n.TypeArguments[0]) is { } li ? new UType.Array(li) : null;
        if (SymbolEqualityComparer.Default.Equals(def, HashSet)) return Map(n.TypeArguments[0]) is { } se ? new UType.Set(se) : null;
        if (SymbolEqualityComparer.Default.Equals(def, Dictionary))
            return Map(n.TypeArguments[0]) is { } k && Map(n.TypeArguments[1]) is { } v ? new UType.Map(k, v) : null;
        if (n.TypeKind == TypeKind.Enum && EnumPath(n) is { } e) { Use(e); return new UType.Enum(e); }
        if (ModEnumPath(n) is { } own) return new UType.Enum(own);
        // An enum declared in the mod: stored as its underlying integer type (no UEnum is generated).
        if (n.TypeKind == TypeKind.Enum && n.EnumUnderlyingType is { } underlying) return Map(underlying);
        if (n.TypeKind == TypeKind.Struct && StructPath(n) is { } s) { Use(s); return new UType.Struct(s, StructSize(n)); }
        if (IsModStruct(n)) return new UType.Struct(ModStructPath(n), ModStructSize(n));
        if (n.TypeKind == TypeKind.Delegate && DelegatePath(n) is { } d) return new UType.Delegate(d);
        if (n.TypeKind is TypeKind.Class or TypeKind.Interface && ClassPath(n) is { } o)
        {
            if (n.TypeKind == TypeKind.Interface) InterfacePaths.Add(o);
            return new UType.Object(o);
        }
        return null;
    }
}
