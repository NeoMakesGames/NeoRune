using System.Text.Json;
using System.Text.Json.Serialization;

namespace NeoRune.Discovery;

/// <summary>Reflected API of one game build, as produced by discovery and consumed by the bindings generator.</summary>
public sealed class ApiDump
{
    public int FormatVersion { get; set; } = 1;
    public GameBuild Game { get; set; } = new();
    public List<ApiType> Types { get; set; } = new();

    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public void Save(string path) { using var f = File.Create(path); JsonSerializer.Serialize(f, this, Options); }
    public static ApiDump Load(string path) { using var f = File.OpenRead(path); return JsonSerializer.Deserialize<ApiDump>(f, Options)!; }
}

public sealed class GameBuild
{
    /// <summary>Steam build id when known, else empty.</summary>
    public string BuildId { get; set; } = "";
    /// <summary>PE timestamp + image size of the game executable: identifies the build offline.</summary>
    public string ExeStamp { get; set; } = "";
    /// <summary>Package version from MicrosoftGame.config ("1.1.1.0"): the same in Steam and Xbox installs of a build.</summary>
    public string GameVersion { get; set; } = "";
    public string DumpedAt { get; set; } = "";
}

public sealed class ApiType
{
    /// <summary>"/Script/Engine.Actor"</summary>
    public string Path { get; set; } = "";
    /// <summary>class | struct | enum</summary>
    public string Kind { get; set; } = "";
    /// <summary>Unreal class of the type object: Class, ASClass, BlueprintGeneratedClass, ScriptStruct, Enum, ...</summary>
    public string MetaClass { get; set; } = "";
    public string? Super { get; set; }
    public int Size { get; set; }
    public List<ApiProperty>? Properties { get; set; }
    public List<ApiFunction>? Functions { get; set; }
    public List<ApiEnumValue>? Values { get; set; }
}

public sealed class ApiProperty
{
    public string Name { get; set; } = "";
    public TypeRef Type { get; set; } = new();
    public int Offset { get; set; }
    /// <summary>EPropertyFlags (CPF_*).</summary>
    public ulong Flags { get; set; }
}

public sealed class ApiFunction
{
    public string Name { get; set; } = "";
    /// <summary>EFunctionFlags (FUNC_*).</summary>
    public uint Flags { get; set; }
    public List<ApiProperty> Params { get; set; } = new();
}

public sealed class ApiEnumValue
{
    public string Name { get; set; } = "";
    public long Value { get; set; }
}

/// <summary>
/// A property type. Kind is one of: bool, int8, byte, int16, int, int64, uint16, uint32, uint64,
/// float, double, string, name, text, object, class, softobject, softclass, weakobject, lazyobject,
/// interface, struct, enum, array, set, map, delegate, multicastdelegate, fieldpath, optional, unknown.
/// </summary>
public sealed class TypeRef
{
    public string Kind { get; set; } = "unknown";
    /// <summary>Referenced class/struct/enum/signature path.</summary>
    public string? Path { get; set; }
    /// <summary>For class/softclass: the meta class path.</summary>
    public string? Meta { get; set; }
    public TypeRef? Inner { get; set; }
    public TypeRef? Value { get; set; }
    /// <summary>Raw FProperty class name when Kind is unknown.</summary>
    public string? Raw { get; set; }

    public override string ToString() => Kind switch
    {
        "array" => $"Array<{Inner}>",
        "set" => $"Set<{Inner}>",
        "map" => $"Map<{Inner},{Value}>",
        _ when Path != null => $"{Kind}<{Path}{(Meta != null ? "," + Meta : "")}>",
        _ => Kind,
    };
}

public static class Flags
{
    // EPropertyFlags
    public const ulong CPF_ConstParm = 0x2, CPF_BlueprintVisible = 0x4, CPF_Parm = 0x80, CPF_OutParm = 0x100,
        CPF_ReturnParm = 0x400, CPF_BlueprintReadOnly = 0x10, CPF_ReferenceParm = 0x8000000, CPF_Deprecated = 0x20000000;
    // EFunctionFlags
    public const uint FUNC_Final = 0x1, FUNC_BlueprintAuthorityOnly = 0x4, FUNC_BlueprintCosmetic = 0x8, FUNC_Net = 0x40,
        FUNC_Event = 0x800, FUNC_Native = 0x400, FUNC_Static = 0x2000, FUNC_NetMulticast = 0x4000, FUNC_UbergraphFunction = 0x8000,
        FUNC_MulticastDelegate = 0x10000, FUNC_Public = 0x20000, FUNC_Private = 0x40000, FUNC_Protected = 0x80000,
        FUNC_Delegate = 0x100000, FUNC_NetServer = 0x200000, FUNC_HasOutParms = 0x400000, FUNC_BlueprintCallable = 0x4000000,
        FUNC_BlueprintEvent = 0x8000000, FUNC_BlueprintPure = 0x10000000, FUNC_Const = 0x40000000, FUNC_NetClient = 0x1000000,
        FUNC_NetRequest = 0x100, FUNC_NetResponse = 0x1000, FUNC_NetReliable = 0x80;
    public const uint FUNC_NetFuncFlags = FUNC_Net | FUNC_NetReliable | FUNC_NetServer | FUNC_NetClient | FUNC_NetMulticast;
}
