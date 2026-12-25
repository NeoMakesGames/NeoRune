using UAssetAPI.ExportTypes;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>
/// Writes a cooked UserDefinedEnum package (what a Blueprint "Enumeration" asset cooks to), laid out like the game's own
/// (E_JumpTrapVisuals): no tagged properties, the object's no-GUID flag, the names with their values ("E_Foo::Name",
/// then "E_Foo::&lt;prefix&gt;_MAX"), and the namespaced C++ form.
/// </summary>
public static class UserEnumBuilder
{
    const string UserDefinedEnumClass = "/Script/Engine.UserDefinedEnum";

    public static string Write(string directory, string packageName, IReadOnlyList<(string Name, long Value)> members)
    {
        var enumName = packageName[(packageName.LastIndexOf('/') + 1)..];
        var p = new PackageBuilder(packageName);
        var names = members.Select(m => new Tuple<FName, long>(p.Name($"{enumName}::{m.Name}"), m.Value)).ToList();
        // Unreal's generated _MAX entry: the enum's name up to its first underscore, then _MAX; one past the largest value.
        int underscore = enumName.IndexOf('_');
        var prefix = underscore > 0 ? enumName[..underscore] : enumName;
        names.Add(new Tuple<FName, long>(p.Name($"{enumName}::{prefix}_MAX"), members.Count == 0 ? 0 : members.Max(m => m.Value) + 1));
        var export = new EnumExport
        {
            ObjectName = p.Name(enumName),
            ClassIndex = p.ImportClass(UserDefinedEnumClass),
            SuperIndex = FPackageIndex.FromRawIndex(0),
            TemplateIndex = p.ImportDefaultObject(UserDefinedEnumClass),
            OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone | EObjectFlags.RF_Transactional,
            bIsAsset = true,
            Data = new(),
            Enum = new UEnum { Names = names, CppForm = ECppForm.Namespaced },
            // The no-GUID flag is written by the export itself: nothing after the enum.
            Extras = System.Array.Empty<byte>(),
        };
        p.AddExport(export);
        export.SerializationBeforeSerializationDependencies = new();
        export.CreateBeforeSerializationDependencies = new();
        export.SerializationBeforeCreateDependencies = new() { export.ClassIndex, export.TemplateIndex };
        export.CreateBeforeCreateDependencies = new();
        return p.Write(directory, enumName);
    }
}
