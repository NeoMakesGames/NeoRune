using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace NeoRune.Analyzers;

/// <summary>
/// Reports C# that the NeoRune compiler cannot turn into Blueprint bytecode, while typing.
/// The compiler itself remains the final authority; these rules catch the common cases early.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ModAnalyzer : DiagnosticAnalyzer
{
    const string Category = "NeoRune";
    static DiagnosticDescriptor Rule(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor Exceptions = Rule("NR1001", "Exceptions are not supported", "Blueprint bytecode has no exceptions: remove '{0}' and check values instead");
    public static readonly DiagnosticDescriptor Lambdas = Rule("NR1002", "Lambdas can't capture locals", "'{0}' belongs to the enclosing method: lambdas and local functions can't capture its locals or parameters (Blueprint functions have no closures); store it in a field");
    public static readonly DiagnosticDescriptor Async = Rule("NR1003", "async/await is not supported", "async/await is not supported: use NeoRune.Timer to run code later");
    public static readonly DiagnosticDescriptor Linq = Rule("NR1004", "LINQ method or syntax is not supported", "{0}");
    public static readonly DiagnosticDescriptor ScriptOnly = Rule("NR1006", "AngelScript function with a result", "'{0}' is implemented in AngelScript and returns a value (or has out parameters): mods can only call AngelScript functions that return nothing");
    public static readonly DiagnosticDescriptor Generics = Rule("NR1007", "Generic methods are not supported", "Generic method '{0}' is not supported in mod code");
    public static readonly DiagnosticDescriptor Statement = Rule("NR1008", "Statement is not supported", "'{0}' is not supported in Blueprint bytecode");
    public static readonly DiagnosticDescriptor TypeOf = Rule("NR1009", "typeof is not supported", "Use Unreal.ClassOf<T>() to get an Unreal class");
    public static readonly DiagnosticDescriptor NoUnrealType = Rule("NR1010", "Type has no Unreal equivalent", "Type '{0}' has no Unreal equivalent and cannot be used in a mod");
    public static readonly DiagnosticDescriptor LostCopy = new("NR1011", "Change to a copy is lost",
        "{0} is a copy (lists, dictionaries, sets and structs are values), so this change doesn't reach {1} and is never used",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor Experimental = new("NR0100", "Experimental NeoRune API",
        "'{0}' is experimental in this NeoRune version: {1} It may change in a minor release. Add <NoWarn>$(NoWarn);NR0100</NoWarn> to the project to accept that.",
        Category, DiagnosticSeverity.Warning, isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        ImmutableArray.Create(Exceptions, Lambdas, Async, Linq, ScriptOnly, Generics, Statement, TypeOf, NoUnrealType, LostCopy, Experimental);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();

        Syntax(context, c =>
        {
            // Bindings ([UFunction] methods, "=> throw null!") are never compiled from their bodies.
            if (c.ContainingSymbol != null && NotCompiled(c.ContainingSymbol)) return;
            c.ReportDiagnostic(Diagnostic.Create(Exceptions, c.Node.GetFirstToken().GetLocation(), c.Node.GetFirstToken().Text));
        }, SyntaxKind.TryStatement, SyntaxKind.ThrowStatement, SyntaxKind.ThrowExpression);
        Operation(context, c => AnalyzeCaptures(c, ((IAnonymousFunctionOperation)c.Operation).Symbol), OperationKind.AnonymousFunction);
        Operation(context, c => AnalyzeCaptures(c, ((ILocalFunctionOperation)c.Operation).Symbol), OperationKind.LocalFunction);
        Syntax(context, c => c.ReportDiagnostic(Diagnostic.Create(Async, c.Node.GetLocation())), SyntaxKind.AwaitExpression);
        Syntax(context, c => c.ReportDiagnostic(Diagnostic.Create(Linq, c.Node.GetLocation(), "Query syntax (from ... select) is not supported: use the methods, e.g. list.Where(x => ...).Select(x => ...)")), SyntaxKind.QueryExpression);
        Syntax(context, c =>
        {
            // Attribute arguments are read at compile time, never run: [ModSetting.Widget("id", typeof(MyWidget))] is fine.
            if (c.Node.FirstAncestorOrSelf<AttributeArgumentSyntax>() != null) return;
            c.ReportDiagnostic(Diagnostic.Create(TypeOf, c.Node.GetLocation()));
        }, SyntaxKind.TypeOfExpression);
        Syntax(context, c => c.ReportDiagnostic(Diagnostic.Create(Statement, c.Node.GetFirstToken().GetLocation(), c.Node.GetFirstToken().Text)),
            SyntaxKind.GotoStatement, SyntaxKind.LockStatement, SyntaxKind.UsingStatement, SyntaxKind.UnsafeStatement, SyntaxKind.FixedStatement);

        // The SDK is compiled from source together with the mod, so C#'s own [Experimental] (which skips uses inside the
        // same compilation) can't flag it: NR0100 does, for uses outside the SDK's NeoRune namespace.
        context.RegisterSyntaxNodeAction(AnalyzeExperimental, SyntaxKind.IdentifierName, SyntaxKind.GenericName);

        Symbol(context, AnalyzeField, SymbolKind.Field);
        Symbol(context, AnalyzeMethod, SymbolKind.Method);
        Operation(context, AnalyzeInvocation, OperationKind.Invocation);
        Operation(context, AnalyzeLocal, OperationKind.VariableDeclarator);
        Operation(context, AnalyzeCopies, OperationKind.MethodBody, OperationKind.LocalFunction);
    }

    /// <summary>Code in a [ModTests] class runs as .NET in "neorune test", never in the game: the rules don't apply.</summary>
    static bool InTests(ISymbol? s)
    {
        for (var t = s as INamedTypeSymbol ?? s?.ContainingType; t != null; t = t.ContainingType)
            if (t.GetAttributes().Any(a => a.AttributeClass?.Name == "ModTestsAttribute")) return true;
        return false;
    }

    static void Syntax(AnalysisContext context, Action<SyntaxNodeAnalysisContext> action, params SyntaxKind[] kinds) =>
        context.RegisterSyntaxNodeAction(c => { if (!InTests(c.ContainingSymbol)) action(c); }, kinds);

    static void Operation(AnalysisContext context, Action<OperationAnalysisContext> action, params OperationKind[] kinds) =>
        context.RegisterOperationAction(c => { if (!InTests(c.ContainingSymbol)) action(c); }, kinds);

    static void Symbol(AnalysisContext context, Action<SymbolAnalysisContext> action, params SymbolKind[] kinds) =>
        context.RegisterSymbolAction(c => { if (!InTests(c.Symbol)) action(c); }, kinds);

    static bool InModCode(ISymbol s) => s.Locations.Any(l => l.IsInSource);

    static void AnalyzeField(SymbolAnalysisContext c)
    {
        var f = (IFieldSymbol)c.Symbol;
        if (f.IsImplicitlyDeclared || f.ContainingType.TypeKind == TypeKind.Enum) return;
        // Static fields work since 1.0 (they live on ModActor's class default object): only their type is checked.
        if (!f.IsConst && !IsUnrealType(f.Type))
            c.ReportDiagnostic(Diagnostic.Create(NoUnrealType, f.Locations[0], f.Type.ToDisplayString()));
    }

    /// <summary>Bindings ([UFunction], "=> throw null!") and compiler built-ins ([Intrinsic]): never compiled from their bodies.</summary>
    static void AnalyzeExperimental(SyntaxNodeAnalysisContext c)
    {
        if (c.ContainingSymbol == null || InTests(c.ContainingSymbol)) return;
        for (var ns = c.ContainingSymbol.ContainingNamespace; ns != null && !ns.IsGlobalNamespace; ns = ns.ContainingNamespace)
            if (ns.Name == "NeoRune" && ns.ContainingNamespace.IsGlobalNamespace) return; // the SDK itself
        var symbol = c.SemanticModel.GetSymbolInfo(c.Node, c.CancellationToken).Symbol;
        if (symbol == null) return;
        // A type is reported where it's named (NativeLevels.Start reports NativeLevels once); a member only when the
        // member itself is marked.
        ISymbol? marked = null;
        AttributeData? attribute = null;
        if (symbol is INamedTypeSymbol type)
        {
            for (var t = type.OriginalDefinition; t != null && attribute == null; t = t.ContainingType)
                if (ExperimentalAttribute(t) is { } a) { marked = t; attribute = a; }
        }
        else if (ExperimentalAttribute(symbol.OriginalDefinition) is { } a) { marked = symbol; attribute = a; }
        if (attribute == null || marked == null) return;
        var reason = attribute.ConstructorArguments.Length > 0 ? attribute.ConstructorArguments[0].Value as string : null;
        c.ReportDiagnostic(Diagnostic.Create(Experimental, c.Node.GetLocation(), marked.Name, reason ?? "it hasn't passed in-game testing yet."));
    }

    static AttributeData? ExperimentalAttribute(ISymbol s) =>
        s.GetAttributes().FirstOrDefault(a => a.AttributeClass?.Name == "NeoRuneExperimentalAttribute");

    static bool NotCompiled(ISymbol s) =>
        s.GetAttributes().Any(a => a.AttributeClass?.Name is "UFunctionAttribute" or "IntrinsicAttribute");

    static void AnalyzeMethod(SymbolAnalysisContext c)
    {
        var m = (IMethodSymbol)c.Symbol;
        if (m.MethodKind != MethodKind.Ordinary || m.IsImplicitlyDeclared || NotCompiled(m)) return;
        if (m.IsAsync) c.ReportDiagnostic(Diagnostic.Create(Async, m.Locations[0]));
        if (m.IsGenericMethod) c.ReportDiagnostic(Diagnostic.Create(Generics, m.Locations[0], m.Name));
        foreach (var p in m.Parameters)
            if (!IsUnrealType(p.Type)) c.ReportDiagnostic(Diagnostic.Create(NoUnrealType, p.Locations[0], p.Type.ToDisplayString()));
        // IEnumerator methods are coroutines (Coroutine.Start).
        if (!m.ReturnsVoid && !IsUnrealType(m.ReturnType) && m.ReturnType.ToDisplayString() != "System.Collections.IEnumerator")
            c.ReportDiagnostic(Diagnostic.Create(NoUnrealType, m.Locations[0], m.ReturnType.ToDisplayString()));
    }

    static void AnalyzeInvocation(OperationAnalysisContext c)
    {
        var m = ((IInvocationOperation)c.Operation).TargetMethod;
        // AngelScript functions are called through a delegate, which brings nothing back: only ones without results work.
        if (m.OriginalDefinition.GetAttributes().Any(a => a.AttributeClass?.Name == "ScriptOnlyAttribute")
            && (!m.ReturnsVoid || m.Parameters.Any(p => p.RefKind is RefKind.Out or RefKind.Ref)))
            c.ReportDiagnostic(Diagnostic.Create(ScriptOnly, c.Operation.Syntax.GetLocation(), m.Name));
        if (m.ContainingType?.ToDisplayString() == "System.Linq.Enumerable" && !SupportedLinq.Contains(m.Name))
            c.ReportDiagnostic(Diagnostic.Create(Linq, c.Operation.Syntax.GetLocation(), $"LINQ {m.Name} is not supported: use a foreach loop (supported: {string.Join(", ", SupportedLinq)})"));
    }

    /// <summary>The LINQ methods the compiler turns into loops (FunctionCompiler.LinqCall).</summary>
    static readonly ImmutableArray<string> SupportedLinq = ImmutableArray.Create("Where", "Select", "Any", "All", "Count", "First", "FirstOrDefault",
        "Last", "LastOrDefault", "ElementAt", "ElementAtOrDefault", "Contains", "Sum", "Average", "Min", "Max", "OrderBy", "OrderByDescending",
        "Distinct", "Skip", "Take", "Reverse", "ToList", "ToArray", "AsEnumerable", "Range");

    /// <summary>A lambda passed to a LINQ method: inlined into the loop, so it may use the method's locals.</summary>
    static bool IsLinqLambda(IOperation op)
    {
        for (var p = op.Parent; p != null; p = p.Parent)
            switch (p)
            {
                case IDelegateCreationOperation or IConversionOperation or IArgumentOperation: continue;
                case IInvocationOperation inv: return inv.TargetMethod.ContainingType?.ToDisplayString() == "System.Linq.Enumerable";
                default: return false;
            }
        return false;
    }

    /// <summary>Lambdas and local functions compile to functions of the class: they can't use the enclosing method's locals.</summary>
    static void AnalyzeCaptures(OperationAnalysisContext c, IMethodSymbol fn)
    {
        if (IsLinqLambda(c.Operation)) return;
        foreach (var op in c.Operation.Descendants())
        {
            ISymbol? used = op switch { ILocalReferenceOperation l => l.Local, IParameterReferenceOperation p => p.Parameter, _ => null };
            if (used == null) continue;
            var owner = used.ContainingSymbol;
            while (owner != null && !SymbolEqualityComparer.Default.Equals(owner, fn)) owner = owner.ContainingSymbol;
            if (owner == null) c.ReportDiagnostic(Diagnostic.Create(Lambdas, op.Syntax.GetLocation(), used.Name));
        }
    }

    /// <summary>
    /// NR1011: a local copied from a field, property or call (collections and structs are values in Unreal) is changed and
    /// then never read (not assigned back, passed on, returned or looked at), so the change is lost. Also a change made
    /// directly to a call's result.
    /// </summary>
    static void AnalyzeCopies(OperationAnalysisContext c)
    {
        var copies = new Dictionary<ILocalSymbol, IOperation>(SymbolEqualityComparer.Default);
        var changed = new Dictionary<ILocalSymbol, IOperation>(SymbolEqualityComparer.Default);
        var changeReceivers = new HashSet<IOperation>();

        foreach (var op in c.Operation.Descendants())
        {
            if (op is IVariableDeclaratorOperation { Initializer.Value: { } init } d && IsValueType(d.Symbol.Type) && Unwrap(init) is IFieldReferenceOperation or IPropertyReferenceOperation or IInvocationOperation)
                copies[d.Symbol] = Unwrap(init);
            if (ChangedTarget(op) is not { } target) continue;
            if (target is ILocalReferenceOperation local)
            {
                changeReceivers.Add(local);
                if (!changed.ContainsKey(local.Local)) changed[local.Local] = op;
            }
            else if (target is IInvocationOperation call && IsValueType(call.Type!))
                c.ReportDiagnostic(Diagnostic.Create(LostCopy, op.Syntax.GetLocation(), $"The result of {call.TargetMethod.Name}()", "the object it came from"));
        }
        var read = new HashSet<ILocalSymbol>(c.Operation.Descendants().OfType<ILocalReferenceOperation>()
            .Where(r => !changeReceivers.Contains(r)).Select(r => r.Local), SymbolEqualityComparer.Default);

        foreach (var pair in changed)
            if (copies.TryGetValue(pair.Key, out var source) && !read.Contains(pair.Key))
                c.ReportDiagnostic(Diagnostic.Create(LostCopy, pair.Value.Syntax.GetLocation(), $"'{pair.Key.Name}'", Describe(source)));
    }

    /// <summary>"save.Cos", or "the object it came from" for a call's result.</summary>
    static string Describe(IOperation source) => source is IInvocationOperation ? "the object it came from" : source.Syntax.ToString();

    static IOperation Unwrap(IOperation op) { while (op is IConversionOperation conv) op = conv.Operand; return op; }

    /// <summary>Lists, dictionaries, sets and structs: copied on assignment in Unreal.</summary>
    static bool IsValueType(ITypeSymbol t) =>
        t is INamedTypeSymbol { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None } n && !n.ContainingNamespace.ToDisplayString().StartsWith("System") && n.ContainingNamespace.ToDisplayString() != "NeoRune"
        || t is INamedTypeSymbol { MetadataName: "List`1" or "Dictionary`2" or "HashSet`1" } g && g.ContainingNamespace.ToDisplayString() == "System.Collections.Generic";

    /// <summary>What a change operation modifies: x.Add(...), x[i] = ..., x.Field = ...</summary>
    static IOperation? ChangedTarget(IOperation op) => op switch
    {
        IInvocationOperation { TargetMethod.Name: "Add" or "Remove" or "RemoveAt" or "Insert" or "Clear", Instance: { } instance } when IsValueType(instance.Type!) => Unwrap(instance),
        IAssignmentOperation { Target: IPropertyReferenceOperation { Property.IsIndexer: true, Instance: { } list } } when IsValueType(list.Type!) => Unwrap(list),
        IAssignmentOperation { Target: IFieldReferenceOperation { Instance: { } owner } } when IsValueType(owner.Type!) => Unwrap(owner),
        _ => null,
    };

    static void AnalyzeLocal(OperationAnalysisContext c)
    {
        var d = (IVariableDeclaratorOperation)c.Operation;
        // "foreach (var pair in map)": the compiler splits the KeyValuePair into a key and a value local.
        if (d.Parent is IForEachLoopOperation && d.Symbol.Type is INamedTypeSymbol { MetadataName: "KeyValuePair`2" } kv
            && kv.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic" && kv.TypeArguments.All(IsUnrealType))
            return;
        if (!IsUnrealType(d.Symbol.Type))
            c.ReportDiagnostic(Diagnostic.Create(NoUnrealType, d.Syntax.GetLocation(), d.Symbol.Type.ToDisplayString()));
    }

    /// <summary>Mirrors the compiler's type mapping (NeoRune.Compiler.Symbols.Map).</summary>
    static bool IsUnrealType(ITypeSymbol t)
    {
        if (t is IErrorTypeSymbol) return true; // already a C# error
        switch (t.SpecialType)
        {
            case SpecialType.System_Boolean: case SpecialType.System_SByte: case SpecialType.System_Byte:
            case SpecialType.System_Int16: case SpecialType.System_UInt16: case SpecialType.System_Int32:
            case SpecialType.System_UInt32: case SpecialType.System_Int64: case SpecialType.System_UInt64:
            case SpecialType.System_Single: case SpecialType.System_Double: case SpecialType.System_String:
                return true;
        }
        if (t is IArrayTypeSymbol arr) return arr.Rank == 1 && IsUnrealType(arr.ElementType);
        if (t is not INamedTypeSymbol n) return false;
        // Sequences (IEnumerable<T>, LINQ results) are stored as arrays.
        if (n.ContainingNamespace?.ToDisplayString() is "System.Collections.Generic" && n.MetadataName is "IEnumerable`1" or "IReadOnlyList`1" or "IReadOnlyCollection`1"
            || n.ContainingNamespace?.ToDisplayString() == "System.Linq" && n.MetadataName == "IOrderedEnumerable`1")
            return IsUnrealType(n.TypeArguments[0]);
        // Enums declared in the mod are stored as their underlying integer type; structs declared in the mod are
        // generated as Unreal structs (the compiler checks their fields).
        if (n.TypeKind == TypeKind.Enum && n.EnumUnderlyingType != null) return true;
        if (n.TypeKind == TypeKind.Struct && n.Locations.Any(l => l.IsInSource)) return true;
        // Interfaces declared in the mod are generated as Blueprint interfaces.
        if (n.TypeKind == TypeKind.Interface && n.Locations.Any(l => l.IsInSource)) return true;
        var ns = n.ContainingNamespace?.ToDisplayString();
        if (ns == "NeoRune" && n.MetadataName is "FName" or "FText" or "TSubclassOf`1" or "TSoftObjectPtr`1" or "TSoftClassPtr`1" or "TWeakObjectPtr`1")
            return true;
        if (ns == "System.Collections.Generic" && n.MetadataName is "List`1" or "HashSet`1" or "Dictionary`2")
            return n.TypeArguments.All(IsUnrealType);
        for (var x = n; x != null; x = x.BaseType)
            if (x.GetAttributes().Any(a => a.AttributeClass?.Name is "UClassAttribute" or "UStructAttribute" or "UEnumAttribute" or "UDelegateAttribute"))
                return true;
        return false;
    }
}
