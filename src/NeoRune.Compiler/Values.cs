using NeoRune.Assets;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.Kismet.Bytecode.Expressions;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Compiler;

/// <summary>Result of lowering an expression.</summary>
abstract record Value(UType Type);

/// <summary>A computed value (constant, math call result...). Can only be read.</summary>
sealed record RValue(KismetExpression Expr, UType Type) : Value(Type);

/// <summary>Something with an address: can be read, assigned and passed to out/ref parameters.</summary>
abstract record Var(UType Type) : Value(Type)
{
    /// <summary>The expression that evaluates to the variable (sets the VM's most recent property address).</summary>
    public abstract KismetExpression Expr(ScriptBuilder s);
    /// <summary>The property being assigned, for EX_Let.</summary>
    public abstract KismetPropertyPointer Pointer(ScriptBuilder s);
}

/// <summary>
/// A parameter or local of the function being compiled. In a coroutine, locals are variables of the class (Member is the
/// class), since they must keep their values between the coroutine's steps.
/// </summary>
sealed record LocalVar(string Name, UType Type, FPackageIndex Function, bool OutParam = false, FPackageIndex? Member = null) : Var(Type)
{
    public override KismetExpression Expr(ScriptBuilder s) => Member != null ? s.Member(Name, Member) : s.Local(Name, OutParam);
    public override KismetPropertyPointer Pointer(ScriptBuilder s) => Member != null ? s.Pointer(Name, s.Ref(Member)) : s.Pointer(Name, Function);
}

/// <summary>A member of self, declared by Owner (the generated class export, or an imported class).</summary>
sealed record SelfMember(string Name, UType Type, FPackageIndex Owner) : Var(Type)
{
    public override KismetExpression Expr(ScriptBuilder s) => s.Member(Name, Owner);
    public override KismetPropertyPointer Pointer(ScriptBuilder s) => s.Pointer(Name, s.Ref(Owner));
}

/// <summary>A member of another object: Object.Name.</summary>
sealed record ObjectMember(KismetExpression Object, string Name, UType Type, FPackageIndex Owner) : Var(Type)
{
    public override KismetExpression Expr(ScriptBuilder s) => s.Context(Object, s.Member(Name, Owner), Pointer(s));
    public override KismetPropertyPointer Pointer(ScriptBuilder s) => s.Pointer(Name, s.Ref(Owner));
}

/// <summary>A field of a struct variable: Struct.Name.</summary>
sealed record StructMember(Var Struct, string Name, UType Type, FPackageIndex StructIndex) : Var(Type)
{
    public override KismetExpression Expr(ScriptBuilder s) =>
        new EX_StructMemberContext { StructMemberExpression = Pointer(s), StructExpression = Struct.Expr(s) };
    public override KismetPropertyPointer Pointer(ScriptBuilder s) => s.Pointer(Name, s.Ref(StructIndex));
}

/// <summary>A compile error tied to a source location.</summary>
public sealed class CompileError : Exception
{
    public Microsoft.CodeAnalysis.Location? Location { get; }
    /// <summary>Errors were already reported individually; this only aborts the function.</summary>
    public bool AlreadyReported { get; }
    public CompileError(string message, Microsoft.CodeAnalysis.Location? location) : base(message) => Location = location;
    CompileError() : base("errors reported") => AlreadyReported = true;
    public static CompileError Reported() => new();
}
