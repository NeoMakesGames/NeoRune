using System.Text;
using NeoRune.Discovery;

namespace NeoRune.Bindings;

/// <summary>
/// Generates the C# reference bindings (NeoRune.Game) from a discovery dump. Every generated
/// member carries the Unreal path and exact type descriptor the compiler needs; bodies are stubs.
/// </summary>
public sealed class BindingsGenerator
{
    readonly ApiDump dump;
    readonly Dictionary<string, ApiType> byPath;
    readonly Dictionary<string, string> csNames = new(); // unreal path -> global::Namespace.Name
    readonly HashSet<string> actorClasses = new();
    public List<string> Warnings { get; } = new();

    const string ActorPath = "/Script/Engine.Actor";

    static readonly HashSet<string> Keywords = new()
    {
        "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue","decimal","default","delegate","do","double","else","enum","event","explicit","extern","false","finally","fixed","float","for","foreach","goto","if","implicit","in","int","interface","internal","is","lock","long","namespace","new","null","object","operator","out","override","params","private","protected","public","readonly","ref","return","sbyte","sealed","short","sizeof","stackalloc","static","string","struct","switch","this","throw","true","try","typeof","uint","ulong","unchecked","unsafe","ushort","using","virtual","void","volatile","while",
    };

    public BindingsGenerator(ApiDump dump)
    {
        this.dump = dump;
        byPath = dump.Types.GroupBy(t => t.Path).ToDictionary(g => g.Key, g => g.First());
        foreach (var t in dump.Types.Where(t => t.Kind == "class"))
            if (IsActor(t)) actorClasses.Add(t.Path);
        foreach (var t in dump.Types) csNames[t.Path] = $"global::{Namespace(t.Path)}.{TypeName(t)}";
        // Delegate signatures declared inside a class (e.g. EditableTextBox.OnEditableTextBoxCommittedEvent) become nested
        // delegate types. They are named up front so the class's own event properties can refer to them.
        foreach (var t in dump.Types.Where(t => t.Kind == "class"))
            foreach (var fn in (t.Functions ?? new()).Where(f => (f.Flags & Flags.FUNC_Delegate) != 0))
                csNames[$"{t.Path}:{fn.Name}"] = $"{csNames[t.Path]}.{NestedDelegateName(t, fn)}";
    }

    string NestedDelegateName(ApiType owner, ApiFunction fn)
    {
        var name = Sanitize(fn.Name.Replace("__DelegateSignature", ""));
        return name == TypeName(owner) ? name + "_Delegate" : name;
    }

    bool IsActor(ApiType t)
    {
        for (var x = t; x != null; x = x.Super != null && byPath.TryGetValue(x.Super, out var s) ? s : null)
            if (x.Path == ActorPath) return true;
        return false;
    }

    /// <summary>"/Script/Engine" → "UE.Engine", "/Game/UI/Menus" → "UE.Game.UI.Menus".</summary>
    public static string Namespace(string path)
    {
        var pkg = path.Split('.')[0];
        var parts = pkg.Split('/', StringSplitOptions.RemoveEmptyEntries).Where(p => p != "Script").Select(Sanitize);
        return "UE." + string.Join(".", parts);
    }

    static string Sanitize(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s) sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        if (sb.Length == 0 || char.IsDigit(sb[0])) sb.Insert(0, '_');
        return sb.ToString();
    }

    static string Ident(string s)
    {
        var id = Sanitize(s);
        return Keywords.Contains(id) ? "@" + id : id;
    }

    string TypeName(ApiType t)
    {
        var raw = t.Path.Split('.', ':')[^1];
        return t.Kind switch
        {
            "class" => (actorClasses.Contains(t.Path) ? "A" : "U") + Sanitize(raw),
            "struct" => "F" + Sanitize(raw),
            "delegate" => Sanitize(raw.Replace("__DelegateSignature", "")),
            _ => Sanitize(raw),
        };
    }

    /// <summary>C# type for a property type, or null when it cannot be represented.</summary>
    string? CsType(TypeRef t)
    {
        string? named(string? path) => path != null && csNames.TryGetValue(path, out var n) ? n : null;
        return t.Kind switch
        {
            "bool" => "bool", "int8" => "sbyte", "byte" => "byte", "int16" => "short", "int" => "int", "int64" => "long",
            "uint16" => "ushort", "uint32" => "uint", "uint64" => "ulong", "float" => "float", "double" => "double",
            "string" => "string", "name" => "global::NeoRune.FName", "text" => "global::NeoRune.FText",
            "object" or "interface" => named(t.Path) is { } n ? n + "?" : null,
            "class" => named(t.Meta) is { } m ? $"global::NeoRune.TSubclassOf<{m}>" : null,
            "softobject" => named(t.Path) is { } so ? $"global::NeoRune.TSoftObjectPtr<{so}>" : null,
            "softclass" => named(t.Meta) is { } sc ? $"global::NeoRune.TSoftClassPtr<{sc}>" : null,
            "weakobject" => named(t.Path) is { } w ? $"global::NeoRune.TWeakObjectPtr<{w}>" : null,
            "struct" => named(t.Path),
            "enum" => named(t.Path),
            "delegate" or "multicastdelegate" => named(t.Path),
            "array" => CsType(t.Inner!) is { } a ? $"global::System.Collections.Generic.List<{a.TrimEnd('?')}>" : null,
            "set" => CsType(t.Inner!) is { } se ? $"global::System.Collections.Generic.HashSet<{se.TrimEnd('?')}>" : null,
            "map" => CsType(t.Inner!) is { } k && CsType(t.Value!) is { } v ? $"global::System.Collections.Generic.Dictionary<{k.TrimEnd('?')}, {v.TrimEnd('?')}>" : null,
            _ => null,
        };
    }

    /// <summary>Type descriptor understood by NeoRune.Assets.UType.Parse, or null if unsupported.</summary>
    string? Descriptor(TypeRef t)
    {
        bool known(string? p) => p != null && p != "?";
        switch (t.Kind)
        {
            case "bool": case "int8": case "byte": case "int16": case "int": case "int64": case "uint16": case "uint32":
            case "uint64": case "float": case "double": case "string": case "name": case "text":
                return t.Kind;
            case "object": return known(t.Path) ? $"object({t.Path})" : null;
            case "interface": return known(t.Path) ? $"interface({t.Path})" : null;
            case "class": return known(t.Meta) ? $"class({t.Meta})" : null;
            case "softobject": return known(t.Path) ? $"softobject({t.Path})" : null;
            case "softclass": return known(t.Meta) ? $"softclass({t.Meta})" : null;
            case "weakobject": return known(t.Path) ? $"weakobject({t.Path})" : null;
            case "struct": return known(t.Path) ? $"struct({t.Path},{(byPath.TryGetValue(t.Path!, out var st) ? st.Size : 0)})" : null;
            case "enum": return !known(t.Path) ? null : t.Inner?.Kind is null or "byte" ? $"enum({t.Path})" : $"enum({t.Path},{t.Inner!.Kind})";
            case "delegate": return known(t.Path) ? $"delegate({t.Path})" : null;
            case "multicastdelegate": return known(t.Path) ? $"mdelegate({t.Path})" : null;
            case "array": return Descriptor(t.Inner!) is { } a ? $"array({a})" : null;
            case "set": return Descriptor(t.Inner!) is { } s ? $"set({s})" : null;
            case "map": return Descriptor(t.Inner!) is { } k && Descriptor(t.Value!) is { } v ? $"map({k},{v})" : null;
            default: return null;
        }
    }

    /// <summary>Generates one source file per Unreal package.</summary>
    public Dictionary<string, string> Generate()
    {
        var files = new Dictionary<string, string>();
        foreach (var group in dump.Types.GroupBy(t => Namespace(t.Path)).OrderBy(g => g.Key))
        {
            var sb = new StringBuilder();
            sb.AppendLine("// <auto-generated> NeoRune bindings for " + (dump.Game.BuildId is { Length: > 0 } b ? "build " + b : dump.Game.ExeStamp) + " </auto-generated>");
            sb.AppendLine("#nullable enable");
            sb.AppendLine("#pragma warning disable CS0108, CS0114, CS0067, CS8618, CS1591");
            sb.AppendLine($"namespace {group.Key}");
            sb.AppendLine("{");
            foreach (var t in group)
            {
                switch (t.Kind)
                {
                    case "class": EmitClass(sb, t); break;
                    case "struct": EmitStruct(sb, t); break;
                    case "enum": EmitEnum(sb, t); break;
                    case "delegate": EmitDelegate(sb, t.Functions![0], t.Path, TypeName(t), "    "); break;
                }
            }
            sb.AppendLine("}");
            files[group.Key + ".g.cs"] = sb.ToString();
        }
        return files;
    }

    void EmitEnum(StringBuilder sb, ApiType t)
    {
        var name = TypeName(t);
        var underlying = "long";
        sb.AppendLine($"    [global::NeoRune.UEnum(\"{t.Path}\")]");
        sb.AppendLine($"    public enum {name} : {underlying}");
        sb.AppendLine("    {");
        var seen = new HashSet<string>();
        foreach (var v in t.Values ?? new())
        {
            var member = v.Name.Contains("::") ? v.Name[(v.Name.LastIndexOf("::") + 2)..] : v.Name;
            var id = Ident(member);
            if (!seen.Add(id)) continue;
            sb.AppendLine($"        {id} = {v.Value},");
        }
        sb.AppendLine("    }");
    }

    void EmitStruct(StringBuilder sb, ApiType t)
    {
        var name = TypeName(t);
        sb.AppendLine($"    [global::NeoRune.UStruct(\"{t.Path}\", {t.Size})]");
        sb.AppendLine($"    public partial struct {name}");
        sb.AppendLine("    {");
        var used = new HashSet<string> { name };
        // C# structs can't inherit: the super structs' properties are flattened in, root first (the memory order),
        // each bound to the struct that declares it.
        foreach (var declaring in StructChain(t))
            foreach (var prop in declaring.Properties ?? new())
            {
                var cs = CsType(prop.Type); var desc = Descriptor(prop.Type);
                if (cs == null || desc == null) continue;
                var id = Unique(Ident(prop.Name), used);
                var owner = declaring == t ? "" : $", \"{declaring.Path}\"";
                sb.AppendLine($"        [global::NeoRune.UProperty(\"{prop.Name}\", \"{desc}\"{owner})] public {cs} {id};");
            }
        sb.AppendLine("    }");
    }

    /// <summary>The struct and its super structs, root first.</summary>
    List<ApiType> StructChain(ApiType t)
    {
        var chain = new List<ApiType>();
        for (var x = t; x != null && chain.Count < 32; x = x.Super != null && byPath.TryGetValue(x.Super, out var s) && s.Kind == "struct" ? s : null)
            chain.Insert(0, x);
        return chain;
    }

    static string Unique(string id, HashSet<string> used)
    {
        var candidate = id;
        for (int i = 2; !used.Add(candidate); i++) candidate = id + "_" + i;
        return candidate;
    }

    void EmitClass(StringBuilder sb, ApiType t)
    {
        var name = TypeName(t);
        var super = t.Super != null && csNames.TryGetValue(t.Super, out var s) ? s : null;
        bool scriptOnlyClass = t.MetaClass == "ASClass";
        sb.AppendLine($"    [global::NeoRune.UClass(\"{t.Path}\")]");
        sb.AppendLine($"    public partial class {name}{(super != null ? " : " + super : "")}");
        sb.AppendLine("    {");
        var used = new HashSet<string> { name };
        foreach (var fn in (t.Functions ?? new()).Where(f => (f.Flags & Flags.FUNC_Delegate) != 0))
        {
            var delegateName = NestedDelegateName(t, fn);
            used.Add(delegateName);
            EmitDelegate(sb, fn, $"{t.Path}:{fn.Name}", delegateName, "        ");
        }
        foreach (var prop in t.Properties ?? new())
        {
            var desc = Descriptor(prop.Type); var cs = CsType(prop.Type);
            if (desc == null || cs == null) continue;
            var id = Unique(Ident(prop.Name), used);
            if (prop.Type.Kind == "multicastdelegate")
                sb.AppendLine($"        [global::NeoRune.UProperty(\"{prop.Name}\", \"{desc}\")] public event {cs} {id} {{ add {{ }} remove {{ }} }}");
            else
                sb.AppendLine($"        [global::NeoRune.UProperty(\"{prop.Name}\", \"{desc}\")] public {cs} {id} {{ get => throw null!; set => throw null!; }}");
        }
        foreach (var fn in t.Functions ?? new())
            if ((fn.Flags & Flags.FUNC_Delegate) == 0) EmitFunction(sb, t, fn, used, scriptOnlyClass);
        sb.AppendLine("    }");
    }

    void EmitFunction(StringBuilder sb, ApiType owner, ApiFunction fn, HashSet<string> used, bool scriptOnlyClass)
    {
        string? ret = null;
        var ps = new List<string>();
        var sig = new List<string>();
        foreach (var p in fn.Params)
        {
            var desc = Descriptor(p.Type); var cs = CsType(p.Type);
            if (desc == null || cs == null) { Warnings.Add($"skipped {owner.Path}:{fn.Name} (param {p.Name}: {p.Type})"); return; }
            sig.Add($"{p.Name}:{desc}:{p.Flags:x}");
            if ((p.Flags & Flags.CPF_ReturnParm) != 0) { ret = cs; continue; }
            bool isOut = (p.Flags & Flags.CPF_OutParm) != 0 && (p.Flags & Flags.CPF_ConstParm) == 0;
            bool isRef = isOut && (p.Flags & Flags.CPF_ReferenceParm) != 0;
            ps.Add($"{(isRef ? "ref " : isOut ? "out " : "")}{cs} {Ident(p.Name)}");
        }
        var id = Unique(Ident(fn.Name), used);
        bool isStatic = (fn.Flags & Flags.FUNC_Static) != 0;
        bool overridable = (fn.Flags & Flags.FUNC_BlueprintEvent) != 0 && !isStatic;
        bool native = (fn.Flags & Flags.FUNC_Native) != 0;
        var access = (fn.Flags & Flags.FUNC_Protected) != 0 && overridable ? "protected" : "public";
        var modifiers = isStatic ? " static" : overridable ? " virtual" : "";
        var attrs = $"[global::NeoRune.UFunction(\"{fn.Name}\", 0x{fn.Flags:x}, \"{string.Join(";", sig)}\")]";
        if (!native && !overridable || scriptOnlyClass && !native && !overridable) attrs += " [global::NeoRune.ScriptOnly]";
        sb.AppendLine($"        {attrs} {access}{modifiers} {ret ?? "void"} {id}({string.Join(", ", ps)}) => throw null!;");
    }

    void EmitDelegate(StringBuilder sb, ApiFunction fn, string path, string name, string indent)
    {
        string? ret = null;
        var ps = new List<string>();
        foreach (var p in fn.Params)
        {
            var cs = CsType(p.Type);
            if (cs == null) { Warnings.Add($"skipped delegate {path}"); return; }
            if ((p.Flags & Flags.CPF_ReturnParm) != 0) { ret = cs; continue; }
            bool isOut = (p.Flags & Flags.CPF_OutParm) != 0 && (p.Flags & Flags.CPF_ConstParm) == 0;
            ps.Add($"{(isOut ? "ref " : "")}{cs} {Ident(p.Name)}");
        }
        sb.AppendLine($"{indent}[global::NeoRune.UDelegate(\"{path}\")] public delegate {ret ?? "void"} {name}({string.Join(", ", ps)});");
    }
}
