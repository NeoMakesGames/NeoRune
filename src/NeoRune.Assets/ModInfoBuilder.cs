using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Assets;

/// <summary>Blueprint Loader's E_ModSettingType, in its order.</summary>
public enum ModSettingType : byte { Heading, Text, Spacer, Toggle, Slider, Select, UrlButton, EventButton, Keybind, TextInput, Colour, Widget }

/// <summary>One entry of a mod's settings page (Blueprint Loader's S_ModSetting). Unset values keep the struct's defaults.</summary>
public sealed class ModSettingData
{
    public ModSettingType Type { get; init; }
    public string? Id { get; init; }
    public string? Label { get; init; }
    public string? Description { get; init; }
    public bool DefaultOn { get; init; }
    public double DefaultValue { get; init; }
    public double Min { get; init; }
    public double Max { get; init; } = 1;
    public double Step { get; init; }
    public double ValueWidth { get; init; }
    public bool Percentage { get; init; }
    public IReadOnlyList<string> Options { get; init; } = System.Array.Empty<string>();
    public int DefaultOption { get; init; }
    public string? Url { get; init; }
    public string? ButtonText { get; init; }
    public double Height { get; init; } = 16;
    /// <summary>Key names as Unreal spells them, e.g. "F8", "LeftMouseButton".</summary>
    public string? DefaultKey { get; init; }
    public string? SecondaryKey { get; init; }
    public string? DefaultText { get; init; }
    public string? Placeholder { get; init; }
    /// <summary>Linear colour (Unreal's FLinearColor); null is the struct's white.</summary>
    public (float R, float G, float B, float A)? DefaultColour { get; init; }
    public bool HexInput { get; init; }
    /// <summary>Path of a widget class, e.g. "/Game/Mods/MyMod/StatsWidget.StatsWidget_C".</summary>
    public string? WidgetClass { get; init; }
}

/// <summary>What the Mods tab of Blueprint Loader 2.0 shows for a mod.</summary>
public sealed class ModInfoData
{
    public required string ModName { get; init; }
    public string? Version { get; init; }
    public string? Author { get; init; }
    public string? AuthorUrl { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<ModSettingData> Settings { get; init; } = System.Array.Empty<ModSettingData>();
}

/// <summary>
/// Writes /Game/Mods/&lt;Mod&gt;/ModInfo: a data asset of Blueprint Loader's BP_ModInfo class with tagged properties, the
/// way the Blueprint Mod Template packs it. The struct's members have the editor's generated names, and its type name
/// carries the struct's GUID, both taken from Blueprint Loader 2.0's S_ModSetting.
/// </summary>
public static class ModInfoBuilder
{
    const string Loader = "/Game/Mods/BlueprintLoader";
    const string ModInfoClass = Loader + "/BP_ModInfo.BP_ModInfo_C";
    const string SettingStruct = "S_ModSetting";
    const string SettingStructGuid = "26f25dae-4128-2713-7e60-4b87835d93b1";
    const string SettingTypeEnum = "E_ModSettingType";

    // S_ModSetting member names (UserDefinedStruct members are saved as Name_Index_Guid).
    const string Type = "Type_2_B00CB93D43E746B0BE3E249C5B65F9D2";
    const string Id = "Id_4_59D80CF146C77FF75AC65F96B5941833";
    const string Label = "Label_6_C0961F4247FF28D6064EFA8A70420A61";
    const string Description = "Description_8_F1348120455495654CFDFA97A03FD6DE";
    const string DefaultOn = "DefaultOn_10_124D316B43295296E470F18C764EC644";
    const string DefaultValue = "DefaultValue_12_B6229FAC4BC312D30C05C0B6BE0B4254";
    const string Min = "Min_14_2290187042A74A0D0833099EAD348328";
    const string Max = "Max_16_9FAA820945BBE75261B51E9040738BDC";
    const string Step = "Step_18_1ED4C3A742C04EE5298AF5884899ED10";
    const string ValueWidth = "ValueWidth_20_F730978746B88C346ED8658E3FCDFBE6";
    const string Options = "Options_22_1377EBB34B4849D01796E68B189A0AB2";
    const string DefaultOption = "DefaultOption_24_4B08081147723E8A9D6A8795157E51A6";
    const string Url = "Url_26_F68A84A743BBB53209453BA9D2C4AFBF";
    const string ButtonText = "ButtonText_28_3F625A794A47F1486490DDB5B94D9C5E";
    const string Height = "Height_30_52E08D6A41E57747FA39F0AB511AFE6E";
    const string DefaultKey = "DefaultKey_32_9411F67C406AC500CC7C6F89B45A04E4";
    const string DefaultText = "DefaultText_34_54C30B5446479E771CE3FE8A5ECDF36D";
    const string DefaultColour = "DefaultColour_36_B8031080484A7124D758C29E0F455300";
    const string WidgetClass = "WidgetClass_38_447425D74FC8BFF1B088CCBC7B7D1024";
    const string Percentage = "Percentage_40_8024A1B04F10DD1177E88BB146EE578B";
    const string HexInput = "HexInput_42_DB63640B4B8BB8A52B0CD1864485944A";
    const string Placeholder = "Placeholder_44_615145644B6DC2DB2508D3ADF1A38DB2";
    const string SecondaryKey = "SecondaryKey_46_B8190CA744AEB23447C30AB5ED9A0C45";

    /// <summary>Writes ModInfo.uasset/.uexp into the folder.</summary>
    public static string Write(string modRoot, ModInfoData info, string directory)
    {
        var p = new PackageBuilder($"{modRoot}/ModInfo");
        var data = new List<PropertyData>();
        void str(string name, string? value) { if (!string.IsNullOrEmpty(value)) data.Add(Str(p, name, value)); }
        str("ModName", info.ModName);
        str("Version", info.Version);
        str("Author", info.Author);
        str("AuthorUrl", info.AuthorUrl);
        str("Description", info.Description);
        if (info.Settings.Count > 0)
            data.Add(new ArrayPropertyData(p.Name("Settings"))
            {
                ArrayType = p.Name("StructProperty"),
                PropertyTypeName = p.TypeName(("ArrayProperty", 1), ("StructProperty", 2), (SettingStruct, 1), ($"{Loader}/{SettingStruct}", 0), (SettingStructGuid, 0)),
                Value = info.Settings.Select(s => (PropertyData)Setting(p, s)).ToArray(),
            });

        var modInfo = new NormalExport
        {
            ObjectName = p.Name("ModInfo"),
            ClassIndex = p.ImportClass(ModInfoClass),
            SuperIndex = FPackageIndex.FromRawIndex(0),
            TemplateIndex = p.ImportDefaultObject(ModInfoClass),
            OuterIndex = FPackageIndex.FromRawIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone | EObjectFlags.RF_Transactional,
            bIsAsset = true,
            Data = data,
            // Nothing after the tagged properties: the game reads no object GUID flag here (4 bytes too many crashed it
            // with "Serial size mismatch").
            Extras = System.Array.Empty<byte>(),
        };
        p.AddExport(modInfo);
        modInfo.SerializationBeforeSerializationDependencies = new();
        modInfo.CreateBeforeSerializationDependencies = data.OfType<ArrayPropertyData>().SelectMany(a => a.Value).OfType<StructPropertyData>()
            .SelectMany(s => s.Value).OfType<ObjectPropertyData>().Select(o => o.Value).ToList();
        modInfo.SerializationBeforeCreateDependencies = new() { modInfo.ClassIndex, modInfo.TemplateIndex };
        modInfo.CreateBeforeCreateDependencies = new();
        return p.Write(directory, "ModInfo");
    }

    static StructPropertyData Setting(PackageBuilder p, ModSettingData s)
    {
        var v = new List<PropertyData>
        {
            new BytePropertyData(p.Name(Type))
            {
                ByteType = BytePropertyType.FName,
                EnumType = p.Name(SettingTypeEnum),
                EnumValue = p.Name($"{SettingTypeEnum}::NewEnumerator{(int)s.Type}"),
                PropertyTypeName = p.TypeName(("ByteProperty", 1), (SettingTypeEnum, 1), ($"{Loader}/{SettingTypeEnum}", 0)),
            },
        };
        void str(string name, string? value) { if (!string.IsNullOrEmpty(value)) v.Add(Str(p, name, value)); }
        void flag(string name, bool value) { if (value) v.Add(new BoolPropertyData(p.Name(name)) { Value = true, PropertyTypeName = p.TypeName(("BoolProperty", 0)) }); }
        void number(string name, double value, double structDefault)
        {
            if (value != structDefault) v.Add(new DoublePropertyData(p.Name(name)) { Value = value, PropertyTypeName = p.TypeName(("DoubleProperty", 0)) });
        }
        void key(string name, string? keyName)
        {
            if (string.IsNullOrEmpty(keyName)) return;
            v.Add(new StructPropertyData(p.Name(name))
            {
                StructType = p.Name("Key"),
                SerializeNone = true,
                PropertyTypeName = p.TypeName(("StructProperty", 1), ("Key", 1), ("/Script/InputCore", 0)),
                Value = new() { new NamePropertyData(p.Name("KeyName")) { Value = p.Name(keyName), PropertyTypeName = p.TypeName(("NameProperty", 0)) } },
            });
        }

        str(Id, s.Id);
        str(Label, s.Label);
        str(Description, s.Description);
        flag(DefaultOn, s.DefaultOn);
        number(DefaultValue, s.DefaultValue, 0);
        number(Min, s.Min, 0);
        number(Max, s.Max, 1);
        number(Step, s.Step, 0);
        number(ValueWidth, s.ValueWidth, 0);
        if (s.Options.Count > 0)
            v.Add(new ArrayPropertyData(p.Name(Options))
            {
                ArrayType = p.Name("StrProperty"),
                PropertyTypeName = p.TypeName(("ArrayProperty", 1), ("StrProperty", 0)),
                Value = s.Options.Select(o => (PropertyData)new StrPropertyData(p.Name(Options)) { Value = new FString(o) }).ToArray(),
            });
        if (s.DefaultOption != 0) v.Add(new IntPropertyData(p.Name(DefaultOption)) { Value = s.DefaultOption, PropertyTypeName = p.TypeName(("IntProperty", 0)) });
        str(Url, s.Url);
        str(ButtonText, s.ButtonText);
        number(Height, s.Height, 16);
        key(DefaultKey, s.DefaultKey);
        str(DefaultText, s.DefaultText);
        if (s.DefaultColour is { } c)
            v.Add(new StructPropertyData(p.Name(DefaultColour))
            {
                StructType = p.Name("LinearColor"),
                SerializeNone = true,
                PropertyTagFlags = EPropertyTagFlags.HasBinaryOrNativeSerialize,
                PropertyTypeName = p.TypeName(("StructProperty", 1), ("LinearColor", 1), (PackageBuilder.CoreUObject, 0)),
                Value = new() { new LinearColorPropertyData(p.Name(DefaultColour)) { Value = new FLinearColor(c.R, c.G, c.B, c.A) } },
            });
        if (s.WidgetClass != null)
            v.Add(new ObjectPropertyData(p.Name(WidgetClass)) { Value = p.ImportClass(s.WidgetClass), PropertyTypeName = p.TypeName(("ObjectProperty", 0)) });
        flag(Percentage, s.Percentage);
        flag(HexInput, s.HexInput);
        str(Placeholder, s.Placeholder);
        key(SecondaryKey, s.SecondaryKey);

        return new StructPropertyData(p.Name("Settings")) { StructType = p.Name(SettingStruct), SerializeNone = true, Value = v };
    }

    static StrPropertyData Str(PackageBuilder p, string name, string value) =>
        new(p.Name(name)) { Value = new FString(value), PropertyTypeName = p.TypeName(("StrProperty", 0)) };
}
