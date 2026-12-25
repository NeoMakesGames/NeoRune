namespace NeoRune.Assets;

/// <summary>
/// An Unreal property type, independent of any package. Object-like types carry the full
/// path of the class, struct or enum they refer to (e.g. "/Script/Engine.Actor").
/// </summary>
public abstract record UType
{
    public static readonly UType Bool = new Prim("BoolProperty", 1);
    public static readonly UType Byte = new Prim("ByteProperty", 1);
    public static readonly UType Int = new Prim("IntProperty", 4);
    public static readonly UType Int64 = new Prim("Int64Property", 8);
    public static readonly UType Float = new Prim("FloatProperty", 4);
    public static readonly UType Double = new Prim("DoubleProperty", 8);
    public static readonly UType String = new Prim("StrProperty", 16);
    public static readonly UType Name = new Prim("NameProperty", 8);
    public static readonly UType Text = new Prim("TextProperty", 24);
    public static readonly UType Int8 = new Prim("Int8Property", 1);
    public static readonly UType Int16 = new Prim("Int16Property", 2);
    public static readonly UType UInt16 = new Prim("UInt16Property", 2);
    public static readonly UType UInt32 = new Prim("UInt32Property", 4);
    public static readonly UType UInt64 = new Prim("UInt64Property", 8);

    static readonly Dictionary<string, UType> Prims = new()
    {
        ["bool"] = Bool, ["int8"] = Int8, ["byte"] = Byte, ["int16"] = Int16, ["int"] = Int, ["int64"] = Int64,
        ["uint16"] = UInt16, ["uint32"] = UInt32, ["uint64"] = UInt64, ["float"] = Float, ["double"] = Double,
        ["string"] = String, ["name"] = Name, ["text"] = Text,
    };

    /// <summary>
    /// Parses a type descriptor: a primitive (bool, int8, byte, int16, int, int64, uint16, uint32, uint64,
    /// float, double, string, name, text) or object(P), class(P), softobject(P), softclass(P), weakobject(P),
    /// interface(P), struct(P), enum(P) (byte-backed), enum(P,underlying), array(T), set(T), map(K,V),
    /// delegate(P), mdelegate(P), where P is a full object path.
    /// </summary>
    public static UType Parse(string descriptor)
    {
        int pos = 0;
        var t = ParseAt(descriptor, ref pos);
        if (pos != descriptor.Length) throw new FormatException($"trailing text in type '{descriptor}'");
        return t;
    }

    static UType ParseAt(string s, ref int pos)
    {
        int start = pos;
        while (pos < s.Length && char.IsLetterOrDigit(s[pos])) pos++;
        var head = s[start..pos];
        if (pos >= s.Length || s[pos] != '(')
            return Prims.TryGetValue(head, out var prim) ? prim : throw new FormatException($"unknown type '{head}'");
        pos++; // (
        var args = new List<string>();
        var types = new List<UType>();
        bool typed = head is "array" or "set" or "map";
        while (true)
        {
            if (typed) types.Add(ParseAt(s, ref pos));
            else
            {
                int a = pos;
                while (pos < s.Length && s[pos] != ',' && s[pos] != ')') pos++;
                args.Add(s[a..pos]);
            }
            if (pos >= s.Length) throw new FormatException($"unterminated type '{s}'");
            if (s[pos++] == ')') break;
        }
        return head switch
        {
            "object" => new Object(args[0]),
            "class" => new Class(args[0]),
            "softobject" => new SoftObject(args[0]),
            "softclass" => new SoftClass(args[0]),
            "weakobject" => new WeakObject(args[0]),
            "interface" => new Interface(args[0]),
            "struct" => new Struct(args[0], args.Count > 1 ? int.Parse(args[1]) : 0),
            "enum" => new Enum(args[0], args.Count > 1 ? Prims[args[1]] : null),
            "delegate" => new Delegate(args[0]),
            "mdelegate" => new MulticastDelegate(args[0]),
            "array" => new Array(types[0]),
            "set" => new Set(types[0]),
            "map" => new Map(types[0], types[1]),
            _ => throw new FormatException($"unknown type '{head}'"),
        };
    }

    /// <summary>Formats this type as a descriptor accepted by <see cref="Parse"/>.</summary>
    public string Descriptor => this switch
    {
        Prim p => Prims.First(kv => kv.Value == p).Key,
        Object o => $"object({o.ClassPath})",
        Class c => $"class({c.MetaClassPath})",
        SoftObject o => $"softobject({o.ClassPath})",
        SoftClass c => $"softclass({c.MetaClassPath})",
        WeakObject o => $"weakobject({o.ClassPath})",
        Interface i => $"interface({i.InterfaceClassPath})",
        Struct st => st.StructSize > 0 ? $"struct({st.StructPath},{st.StructSize})" : $"struct({st.StructPath})",
        Enum { Underlying: null } e => $"enum({e.EnumPath})",
        Enum e => $"enum({e.EnumPath},{e.Underlying!.Descriptor})",
        Delegate d => $"delegate({d.SignaturePath})",
        MulticastDelegate d => $"mdelegate({d.SignaturePath})",
        Array a => $"array({a.Inner.Descriptor})",
        Set se => $"set({se.Element.Descriptor})",
        Map m => $"map({m.Key.Descriptor},{m.Value.Descriptor})",
        _ => throw new NotSupportedException(),
    };

    public abstract string PropertyType { get; }
    public abstract int Size { get; }

    public sealed record Prim(string Kind, int ByteSize) : UType
    {
        public override string PropertyType => Kind;
        public override int Size => ByteSize;
        public override string ToString() => Kind.Replace("Property", "");
    }

    /// <summary>UObject* of the given class.</summary>
    public sealed record Object(string ClassPath) : UType
    {
        public override string PropertyType => "ObjectProperty";
        public override int Size => 8;
        public override string ToString() => $"Object<{ClassPath}>";
    }

    /// <summary>TSubclassOf / UClass* whose instances derive from MetaClassPath.</summary>
    public sealed record Class(string MetaClassPath) : UType
    {
        public override string PropertyType => "ClassProperty";
        public override int Size => 8;
        public override string ToString() => $"Class<{MetaClassPath}>";
    }

    public sealed record SoftObject(string ClassPath) : UType
    {
        public override string PropertyType => "SoftObjectProperty";
        public override int Size => 40;
    }

    public sealed record SoftClass(string MetaClassPath) : UType
    {
        public override string PropertyType => "SoftClassProperty";
        public override int Size => 40;
    }

    public sealed record WeakObject(string ClassPath) : UType
    {
        public override string PropertyType => "WeakObjectProperty";
        public override int Size => 8;
    }

    public sealed record Interface(string InterfaceClassPath) : UType
    {
        public override string PropertyType => "InterfaceProperty";
        public override int Size => 16;
    }

    public sealed record Struct(string StructPath, int StructSize = 0) : UType
    {
        public override string PropertyType => "StructProperty";
        public override int Size => StructSize;
        public override string ToString() => $"Struct<{StructPath}>";
    }

    /// <summary>A UEnum. Underlying null means an old-style TEnumAsByte (ByteProperty with enum).</summary>
    public sealed record Enum(string EnumPath, UType? Underlying = null) : UType
    {
        public override string PropertyType => Underlying == null ? "ByteProperty" : "EnumProperty";
        public override int Size => Underlying?.Size ?? 1;
    }

    public sealed record Array(UType Inner) : UType
    {
        public override string PropertyType => "ArrayProperty";
        public override int Size => 16;
        public override string ToString() => $"Array<{Inner}>";
    }

    public sealed record Set(UType Element) : UType
    {
        public override string PropertyType => "SetProperty";
        public override int Size => 80;
    }

    public sealed record Map(UType Key, UType Value) : UType
    {
        public override string PropertyType => "MapProperty";
        public override int Size => 80;
    }

    /// <summary>Single-cast delegate; SignaturePath is the full path of the *__DelegateSignature function.</summary>
    public sealed record Delegate(string SignaturePath) : UType
    {
        public override string PropertyType => "DelegateProperty";
        public override int Size => 16;
    }

    public sealed record MulticastDelegate(string SignaturePath) : UType
    {
        public override string PropertyType => "MulticastInlineDelegateProperty";
        public override int Size => 16;
    }
}
