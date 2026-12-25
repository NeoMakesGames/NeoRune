using UAssetAPI;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.Kismet.Bytecode.Expressions;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>A jump target inside a function's bytecode.</summary>
public sealed class Label
{
    internal uint? Offset;
    public string Name { get; }
    internal Label(string name) => Name = name;
    public override string ToString() => Name;
}

/// <summary>
/// Accumulates the statements of one function and resolves jump targets.
/// Offsets are in-memory bytecode offsets, as the Kismet VM expects
/// (object references count 8 bytes even though they are stored as 4-byte package indices).
/// </summary>
public sealed class ScriptBuilder
{
    readonly FunctionBuilder fn;
    readonly List<object> items = new(); // KismetExpression or Label
    readonly Dictionary<KismetExpression, Label> jumps = new();
    readonly HashSet<int> references = new();
    int labelCount;

    internal ScriptBuilder(FunctionBuilder fn) => this.fn = fn;
    PackageBuilder P => fn.Owner.Package;
    UAsset Asset => P.Asset;

    /// <summary>Imports referenced by the bytecode (for preload dependencies).</summary>
    public IEnumerable<FPackageIndex> References => references.Select(FPackageIndex.FromRawIndex);

    public Label NewLabel(string hint = "L") => new($"{hint}{labelCount++}");
    public void Mark(Label label) => items.Add(label);
    public void Emit(KismetExpression statement) => items.Add(statement);

    public void Jump(Label target)
    {
        var j = new EX_Jump();
        jumps[j] = target; items.Add(j);
    }

    public void JumpIfNot(KismetExpression condition, Label target)
    {
        var j = new EX_JumpIfNot { BooleanExpression = condition };
        jumps[j] = target; items.Add(j);
    }

    /// <summary>Records an import or export used by the bytecode.</summary>
    public FPackageIndex Ref(FPackageIndex index) { if (index.Index != 0) references.Add(index.Index); return index; }

    /// <summary>Size of an expression in VM memory.</summary>
    public int Measure(KismetExpression e)
    {
        using var ms = new MemoryStream();
        using var w = new AssetBinaryWriter(ms, Asset);
        return ExpressionSerializer.WriteExpression(e, w);
    }

    internal KismetExpression[] Build()
    {
        var code = new List<KismetExpression>();
        uint offset = 0;
        foreach (var item in items)
        {
            if (item is Label l) { l.Offset = offset; continue; }
            var e = (KismetExpression)item;
            code.Add(e);
            offset += (uint)Measure(e);
        }
        // Always terminate: a bare return, then end of script.
        var ret = new EX_Return { ReturnExpression = ReturnExpression() };
        code.Add(ret);
        code.Add(new EX_EndOfScript());

        foreach (var (expr, label) in jumps)
        {
            if (label.Offset == null) throw new InvalidOperationException($"Label {label} was never marked in {fn.Name}");
            switch (expr)
            {
                case EX_Jump j: j.CodeOffset = label.Offset.Value; break;
                case EX_JumpIfNot j: j.CodeOffset = label.Offset.Value; break;
            }
        }
        return code.ToArray();
    }

    /// <summary>Offset where the trailing EX_Return lives, i.e. a label marked at the very end.</summary>
    KismetExpression ReturnExpression() =>
        fn.ReturnValueName is { } rv ? new EX_LocalOutVariable { Variable = Pointer(rv, fn.Index) } : new EX_Nothing();

    // ------------------------------------------------------------ expression helpers

    public KismetPropertyPointer Pointer(string propertyName, FPackageIndex owner) =>
        new(new FFieldPath(new[] { P.Name(propertyName) }, owner));

    public static readonly KismetPropertyPointer NullPointer = new(new FFieldPath(System.Array.Empty<FName>(), FPackageIndex.FromRawIndex(0)));

    /// <summary>A parameter or local of the current function.</summary>
    public EX_VariableBase Local(string name, bool outParam = false) =>
        outParam ? new EX_LocalOutVariable { Variable = Pointer(name, fn.Index) } : new EX_LocalVariable { Variable = Pointer(name, fn.Index) };

    /// <summary>A member variable of 'self' or (inside a context) of another object. owner = class that declares it.</summary>
    public EX_InstanceVariable Member(string name, FPackageIndex owner) => new() { Variable = Pointer(name, Ref(owner)) };

    /// <summary>
    /// Evaluates inner (a call or variable access) on the object produced by target.
    /// rvalue is the property receiving the result, used by the VM to clear it if target is null.
    /// </summary>
    public EX_Context Context(KismetExpression target, KismetExpression inner, KismetPropertyPointer? rvalue = null, bool failSilent = false)
    {
        var ctx = failSilent ? new EX_Context_FailSilent() : new EX_Context();
        ctx.ObjectExpression = target;
        ctx.ContextExpression = inner;
        ctx.RValuePointer = rvalue ?? NullPointer;
        ctx.Offset = (uint)Measure(inner);
        return ctx;
    }

    public EX_CallMath CallMath(FPackageIndex function, params KismetExpression[] args) =>
        new() { StackNode = Ref(function), Parameters = args };

    public EX_FinalFunction CallFinal(FPackageIndex function, params KismetExpression[] args) =>
        new() { StackNode = Ref(function), Parameters = args };

    public EX_VirtualFunction CallVirtual(string name, params KismetExpression[] args) =>
        new() { VirtualFunctionName = P.Name(name), Parameters = args };

    public EX_LocalFinalFunction CallLocalFinal(FPackageIndex function, params KismetExpression[] args) =>
        new() { StackNode = function, Parameters = args };

    public EX_LocalVirtualFunction CallLocalVirtual(string name, params KismetExpression[] args) =>
        new() { VirtualFunctionName = P.Name(name), Parameters = args };

    /// <summary>Assignment statement with the instruction UE uses for the destination type.</summary>
    public KismetExpression Let(UType type, KismetExpression destination, KismetExpression value, KismetPropertyPointer destinationProperty)
    {
        switch (type)
        {
            case UType.Prim { Kind: "BoolProperty" }:
                return new EX_LetBool { VariableExpression = destination, AssignmentExpression = value };
            case UType.Object or UType.Class:
                return new EX_LetObj { VariableExpression = destination, AssignmentExpression = value };
            case UType.WeakObject:
                return new EX_LetWeakObjPtr { VariableExpression = destination, AssignmentExpression = value };
            case UType.Delegate:
                return new EX_LetDelegate { VariableExpression = destination, AssignmentExpression = value };
            case UType.MulticastDelegate:
                return new EX_LetMulticastDelegate { VariableExpression = destination, AssignmentExpression = value };
            default:
                return new EX_Let { Value = destinationProperty, Variable = destination, Expression = value };
        }
    }

    public static KismetExpression Int(int v) => new EX_IntConst { Value = v };
    public static KismetExpression Int64(long v) => new EX_Int64Const { Value = v };
    public static KismetExpression Byte(byte v) => new EX_ByteConst { Value = v };
    public static KismetExpression Float(float v) => new EX_FloatConst { Value = v };
    public static KismetExpression Double(double v) => new EX_DoubleConst { Value = v };
    public static KismetExpression Bool(bool v) => v ? new EX_True() : new EX_False();
    public static KismetExpression Str(string v) =>
        v.All(c => c < 128) ? new EX_StringConst { Value = v } : new EX_UnicodeStringConst { Value = v };
    public KismetExpression NameConst(string v) => new EX_NameConst { Value = P.Name(v) };
    public KismetExpression Object(FPackageIndex obj) => new EX_ObjectConst { Value = Ref(obj) };
    public static KismetExpression Self() => new EX_Self();
    public static KismetExpression NoObject() => new EX_NoObject();
    public static KismetExpression Nothing() => new EX_Nothing();
}
