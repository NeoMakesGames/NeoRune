using UAssetAPI.ExportTypes;
using UAssetAPI.FieldTypes;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>
/// Generates a cooked UserDefinedStruct package (what a Blueprint "Structure" asset cooks to) for a struct declared
/// in a mod: one UserDefinedStruct export holding the fields, followed by its (all-default) default instance.
/// </summary>
public sealed class UserStructBuilder
{
    public PackageBuilder Package { get; }
    public string StructName { get; }
    public string StructPath => $"{Package.PackageName}.{StructName}";
    readonly UserDefinedStructExport export;
    readonly List<FProperty> fields = new();

    /// <summary>In CoreUObject since UE 5.5 (it was /Script/Engine.UserDefinedStruct before).</summary>
    const string UserDefinedStructClass = PackageBuilder.CoreUObject + ".UserDefinedStruct";

    public UserStructBuilder(string packageName, string structName, Guid? guid = null)
    {
        Package = new PackageBuilder(packageName);
        StructName = structName;
        var p = Package;
        export = new UserDefinedStructExport
        {
            ObjectName = p.Name(structName),
            ClassIndex = p.ImportClass(UserDefinedStructClass),
            SuperIndex = FPackageIndex.FromRawIndex(0),
            TemplateIndex = p.ImportDefaultObject(UserDefinedStructClass),
            OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone | EObjectFlags.RF_Transactional,
            bIsAsset = true,
            // Like the cooker: only the Guid is saved. Status stays at its default (UDSS_UpToDate), so the loader reads
            // the default instance written after the struct.
            Data = new()
            {
                new StructPropertyData(p.Name("Guid"))
                {
                    StructType = p.Name("Guid"),
                    Value = new() { new GuidPropertyData(p.Name("Guid")) { Value = guid ?? StableGuid(packageName) } },
                    PropertyTypeName = p.TypeName(("StructProperty", 1), ("Guid", 1), ("/Script/CoreUObject", 0)),
                },
            },
            SuperStruct = FPackageIndex.FromRawIndex(0),
            Children = System.Array.Empty<FPackageIndex>(),
            Field = new UField(),
            ScriptBytecode = System.Array.Empty<UAssetAPI.Kismet.Bytecode.KismetExpression>(),
            StructFlags = 0, // UScriptStruct flags: none (not native)
            Extras = System.Array.Empty<byte>(),
        };
        p.AddExport(export);
    }

    public void AddField(string name, UType type) =>
        fields.Add(Package.Property(name, type, EPropertyFlags.CPF_Edit | EPropertyFlags.CPF_BlueprintVisible));

    /// <summary>The same Guid for the same struct path on every build.</summary>
    /// <summary>
    /// A GUID as Unreal writes it (four 32-bit numbers A B C D): 32 hex digits "AAAAAAAABBBBBBBBCCCCCCCCDDDDDDDD" (what
    /// FGuid::ToString gives), or with hyphens "AAAAAAAA-BBBB-BBBB-CCCC-CCCCDDDDDDDD", braces optional. Null if neither.
    /// </summary>
    public static Guid? ParseUnrealGuid(string text)
    {
        var t = text.Trim().Trim('{', '}');
        var digits = t.Replace("-", "");
        if (digits.Length != 32 || !digits.All(Uri.IsHexDigit)) return null;
        if (t.Contains('-') && !(t.Length == 36 && t[8] == '-' && t[13] == '-' && t[18] == '-' && t[23] == '-')) return null;
        var bytes = new byte[16];
        for (int i = 0; i < 4; i++)
            BitConverter.GetBytes(uint.Parse(digits.Substring(i * 8, 8), System.Globalization.NumberStyles.HexNumber)).CopyTo(bytes, i * 4);
        return new Guid(bytes);
    }

    static Guid StableGuid(string path) => new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(path)));

    public string Write(string directory)
    {
        export.LoadedProperties = fields.ToArray();
        export.SerializationBeforeSerializationDependencies = new();
        export.CreateBeforeSerializationDependencies = new();
        foreach (var f in fields) BlueprintBuilder.AddTypeDeps(f, export.CreateBeforeSerializationDependencies);
        export.SerializationBeforeCreateDependencies = new() { export.ClassIndex, export.TemplateIndex };
        export.CreateBeforeCreateDependencies = new();
        return Package.Write(directory, StructName);
    }
}
