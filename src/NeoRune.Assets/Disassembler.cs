using System.Text;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.FieldTypes;
using UAssetAPI.Kismet.Bytecode;
using UAssetAPI.Kismet.Bytecode.Expressions;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>Readable listing of the script functions in a package.</summary>
public static class Disassembler
{
    public static string Disassemble(string uassetPath)
    {
        var asset = new UAsset(uassetPath, EngineVersion.VER_UE5_6);
        var sb = new StringBuilder();
        foreach (var e in asset.Exports)
        {
            if (e is ClassExport ce)
            {
                sb.AppendLine($"class {e.ObjectName} : {Name(asset, ce.SuperStruct)}");
                foreach (var p in ce.LoadedProperties) sb.AppendLine($"  var {p.Name}: {PropType(asset, p)}");
            }
            if (e is not FunctionExport fe) continue;
            sb.AppendLine();
            sb.AppendLine($"function {fe.ObjectName} [{fe.FunctionFlags}]{(fe.SuperIndex.Index != 0 ? " overrides " + Name(asset, fe.SuperIndex) : "")}");
            foreach (var p in fe.LoadedProperties)
                sb.AppendLine($"  {(p.PropertyFlags.HasFlag(EPropertyFlags.CPF_Parm) ? "param" : "local")} {p.Name}: {PropType(asset, p)}{(p.PropertyFlags.HasFlag(EPropertyFlags.CPF_ReturnParm) ? " (return)" : p.PropertyFlags.HasFlag(EPropertyFlags.CPF_OutParm) ? " (out)" : "")}");
            uint offset = 0;
            foreach (var st in fe.ScriptBytecode)
            {
                sb.AppendLine($"  {offset,5}: {Format(asset, st)}");
                offset += (uint)Size(asset, st);
            }
        }
        return sb.ToString();
    }

    static int Size(UAsset asset, KismetExpression e)
    {
        using var ms = new MemoryStream();
        using var w = new AssetBinaryWriter(ms, asset);
        return ExpressionSerializer.WriteExpression(e, w);
    }

    static string Name(UAsset a, FPackageIndex? i)
    {
        if (i == null || i.Index == 0) return "null";
        return i.IsImport() ? i.ToImport(a).ObjectName.ToString() : i.ToExport(a).ObjectName.ToString();
    }

    static string PropType(UAsset a, FProperty p) => p switch
    {
        FArrayProperty ap => $"Array<{PropType(a, ap.Inner)}>",
        FClassProperty cp => $"Class<{Name(a, cp.MetaClass)}>",
        FObjectProperty op => $"{p.SerializedType}<{Name(a, op.PropertyClass)}>",
        FStructProperty sp => $"Struct<{Name(a, sp.Struct)}>",
        FMapProperty mp => $"Map<{PropType(a, mp.KeyProp)},{PropType(a, mp.ValueProp)}>",
        _ => p.SerializedType.ToString().Replace("Property", ""),
    };

    static string Ptr(KismetPropertyPointer? p) => p?.New?.Path is { Length: > 0 } path ? string.Join(".", path.Select(n => n.ToString())) : "-";

    static string Args(UAsset a, KismetExpression[] ps) => string.Join(", ", ps.Select(p => Format(a, p)));

    public static string Format(UAsset a, KismetExpression e) => e switch
    {
        EX_LocalVariable v => "$" + Ptr(v.Variable),
        EX_LocalOutVariable v => "out $" + Ptr(v.Variable),
        EX_InstanceVariable v => "self." + Ptr(v.Variable),
        EX_IntConst c => c.Value.ToString(),
        EX_ByteConst c => c.Value + "b",
        EX_FloatConst c => c.Value + "f",
        EX_DoubleConst c => c.Value.ToString("R"),
        EX_Int64Const c => c.Value + "L",
        EX_StringConst c => $"\"{c.Value}\"",
        EX_UnicodeStringConst c => $"\"{c.Value}\"",
        EX_NameConst c => $"name\"{c.Value}\"",
        EX_True => "true",
        EX_False => "false",
        EX_Self => "self",
        EX_NoObject => "null",
        EX_Nothing => "nothing",
        EX_ObjectConst o => "@" + Name(a, o.Value),
        EX_CallMath f => $"{Name(a, f.StackNode)}({Args(a, f.Parameters)})",
        EX_CallMulticastDelegate d => $"call multicast {Format(a, d.Delegate)}({Args(a, d.Parameters)})",
        EX_LocalFinalFunction f => $"this.{Name(a, f.StackNode)}({Args(a, f.Parameters)})",
        EX_FinalFunction f => $"{Name(a, f.StackNode)}({Args(a, f.Parameters)})",
        EX_LocalVirtualFunction f => $"this.virtual {f.VirtualFunctionName}({Args(a, f.Parameters)})",
        EX_VirtualFunction f => $"virtual {f.VirtualFunctionName}({Args(a, f.Parameters)})",
        EX_Context c => $"{Format(a, c.ObjectExpression)} -> {Format(a, c.ContextExpression)}",
        EX_Let l => $"{Format(a, l.Variable)} = {Format(a, l.Expression)}",
        EX_LetBase l => $"{Format(a, l.VariableExpression)} = {Format(a, l.AssignmentExpression)}",
        EX_JumpIfNot j => $"if !({Format(a, j.BooleanExpression)}) goto {j.CodeOffset}",
        EX_Jump j => $"goto {j.CodeOffset}",
        EX_DynamicCast c => $"cast<{Name(a, c.ClassPtr)}>({Format(a, c.Target)})",
        EX_SetArray s => $"{Format(a, s.AssigningProperty)} = [{Args(a, s.Elements)}]",
        EX_Return r => "return " + Format(a, r.ReturnExpression),
        EX_EndOfScript => "end",
        EX_StructMemberContext s => $"{Format(a, s.StructExpression)}.{Ptr(s.StructMemberExpression)}",
        EX_InstanceDelegate d => $"delegate {d.FunctionName}",
        EX_AddMulticastDelegate d => $"{Format(a, d.Delegate)} += {Format(a, d.DelegateToAdd)}",
        EX_RemoveMulticastDelegate d => $"{Format(a, d.Delegate)} -= {Format(a, d.DelegateToAdd)}",
        _ => e.GetType().Name,
    };
}
