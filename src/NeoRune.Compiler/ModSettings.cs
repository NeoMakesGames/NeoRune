using System.Globalization;
using Microsoft.CodeAnalysis;
using NeoRune.Assets;

namespace NeoRune.Compiler;

/// <summary>Reads the [ModSetting.X] attributes on ModActor into the entries of the mod's settings page.</summary>
static class ModSettings
{
    public static List<ModSettingData> Read(ModCompiler mod, INamedTypeSymbol modActor)
    {
        var result = new List<ModSettingData>();
        var ids = new HashSet<string>();
        // Attributes come back in source order: the page shows them in that order.
        foreach (var a in modActor.GetAttributes())
        {
            if (a.AttributeClass is not { ContainingType: { Name: "ModSetting" } container } cls || container.ContainingNamespace.ToDisplayString() != "NeoRune") continue;
            var at = a.ApplicationSyntaxReference?.GetSyntax().GetLocation();
            string arg(int i) => a.ConstructorArguments[i].Value as string ?? "";
            T named<T>(string name, T fallback) => Named(a, name, fallback);
            string[] namedArray(string name) => a.NamedArguments.FirstOrDefault(n => n.Key == name).Value is { Kind: TypedConstantKind.Array, IsNull: false } c
                ? c.Values.Select(v => v.Value as string ?? "").ToArray() : System.Array.Empty<string>();
            string id(int i)
            {
                var value = arg(i);
                if (value.Length == 0) throw new CompileError("a setting id can't be empty", at);
                if (!ids.Add(value)) throw new CompileError($"two settings have the id \"{value}\": ids must be unique within the mod", at);
                return value;
            }
            var description = named<string?>("Description", null);

            result.Add(cls.Name switch
            {
                "HeadingAttribute" => new ModSettingData { Type = ModSettingType.Heading, Label = arg(0), Description = description },
                "TextAttribute" => new ModSettingData { Type = ModSettingType.Text, Label = arg(0), Description = description },
                "SpacerAttribute" => new ModSettingData { Type = ModSettingType.Spacer, Height = a.ConstructorArguments[0].Value is double h ? h : 16 },
                "ToggleAttribute" => new ModSettingData { Type = ModSettingType.Toggle, Id = id(0), Label = arg(1), Description = description, DefaultOn = named("Default", false) },
                "SliderAttribute" => Slider(a, id(0), arg(1), description, at),
                "SelectAttribute" => Select(id(0), arg(1), description, a.ConstructorArguments[2].Values.Select(v => v.Value as string ?? "").ToArray(), named("Default", 0), at),
                "UrlButtonAttribute" => new ModSettingData { Type = ModSettingType.UrlButton, Label = arg(0), Url = arg(1), ButtonText = named<string?>("ButtonText", null), Description = description },
                "EventButtonAttribute" => new ModSettingData { Type = ModSettingType.EventButton, Id = id(0), Label = arg(1), ButtonText = named<string?>("ButtonText", null), Description = description },
                "KeybindAttribute" => new ModSettingData { Type = ModSettingType.Keybind, Id = id(0), Label = arg(1), Description = description, DefaultKey = named<string?>("Default", null), SecondaryKey = named<string?>("Secondary", null) },
                "TextInputAttribute" => new ModSettingData { Type = ModSettingType.TextInput, Id = id(0), Label = arg(1), Description = description, DefaultText = named<string?>("Default", null), Placeholder = named<string?>("Placeholder", null) },
                "ColourAttribute" => new ModSettingData
                {
                    Type = ModSettingType.Colour, Id = id(0), Label = arg(1), Description = description, HexInput = named("HexInput", false),
                    DefaultColour = named<string?>("Default", null) is { } hex ? LinearColour(hex, at) : null,
                    Options = namedArray("Options").Select(o => { LinearColour(o, at); return o; }).ToArray(),
                },
                "WidgetAttribute" => new ModSettingData { Type = ModSettingType.Widget, Id = id(0), Description = description, WidgetClass = WidgetClass(mod, a.ConstructorArguments[1].Value as INamedTypeSymbol, at) },
                _ => throw new CompileError($"unknown setting [ModSetting.{cls.Name[..^"Attribute".Length]}]", at),
            });
        }
        return result;
    }

    static T Named<T>(AttributeData a, string name, T fallback) =>
        a.NamedArguments.FirstOrDefault(n => n.Key == name).Value is { IsNull: false, Value: T v } ? v : fallback;

    static ModSettingData Slider(AttributeData a, string id, string label, string? description, Location? at)
    {
        double min = Named(a, "Min", 0.0), max = Named(a, "Max", 1.0), value = Named(a, "Default", 0.0);
        if (max <= min) throw new CompileError($"slider \"{id}\": Max must be greater than Min", at);
        if (value < min || value > max) throw new CompileError($"slider \"{id}\": Default must be between Min and Max", at);
        return new ModSettingData
        {
            Type = ModSettingType.Slider, Id = id, Label = label, Description = description, DefaultValue = value, Min = min, Max = max,
            Step = Named(a, "Step", 0.0), ValueWidth = Named(a, "ValueWidth", 0.0), Percentage = Named(a, "Percentage", false),
        };
    }

    static ModSettingData Select(string id, string label, string? description, string[] options, int selected, Location? at)
    {
        if (options.Length == 0) throw new CompileError($"select \"{id}\" needs at least one option", at);
        if (selected < 0 || selected >= options.Length) throw new CompileError($"select \"{id}\": Default is an option index, from 0 to {options.Length - 1}", at);
        return new ModSettingData { Type = ModSettingType.Select, Id = id, Label = label, Description = description, Options = options, DefaultOption = selected };
    }

    static string WidgetClass(ModCompiler mod, INamedTypeSymbol? type, Location? at)
    {
        if (type == null || !Symbols.IsSource(type) || type.IsAbstract || !mod.IsSubclass(Symbols.ClassPathAttr(mod.Symbols.NativeBase(type)!) ?? "", "/Script/UMG.UserWidget"))
            throw new CompileError("[ModSetting.Widget] needs a widget class of your mod (a class deriving from UUserWidget)", at);
        return $"{mod.Symbols.ModRoot}/{type.Name}.{type.Name}_C";
    }

    /// <summary>"#RRGGBB" or "#RRGGBBAA" (sRGB, as the colour picker shows it) to the linear colour Unreal stores.</summary>
    public static (float, float, float, float) LinearColour(string hex, Location? at)
    {
        var digits = hex.TrimStart('#');
        if (digits.Length is not (6 or 8) || !uint.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgba))
            throw new CompileError($"\"{hex}\" is not a hex colour: use \"#RRGGBB\", e.g. \"#FF8800\"", at);
        if (digits.Length == 6) rgba = (rgba << 8) | 0xFF;
        // FLinearColor(FColor): sRGB to linear for the colour, alpha as is.
        static float linear(uint c) { var v = c / 255.0; return (float)(v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4)); }
        return (linear(rgba >> 24), linear((rgba >> 16) & 0xFF), linear((rgba >> 8) & 0xFF), (rgba & 0xFF) / 255f);
    }
}
