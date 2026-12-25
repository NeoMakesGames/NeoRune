using System.Numerics;
using System.Text.Json;

namespace NeoRune.Packaging;

/// <summary>One model placed by a layout: in which level, where (Unreal cm), turned how (degrees), how big, solid or not.</summary>
public sealed record LayoutProp(string Level, string Model, Vector3 Location, Vector3 PitchYawRoll, Vector3 Scale, bool Solid);

/// <summary>
/// A layout file (Layouts/*.json): models to place in a level when <c>Layouts.Place</c> runs.
/// <code>
/// {
///   "level": "Overworld",
///   "props": [
///     { "model": "crate", "at": [1200, -340, 80], "yaw": 45, "scale": 1.5, "solid": true },
///     { "model": "lamp", "at": [1300, -340, 80], "level": "*" }
///   ]
/// }
/// </code>
/// "level" ("*" for every level) can be set for the file and for each prop; "scale" is a number or [x, y, z];
/// "pitch", "yaw" and "roll" default to 0, "solid" to true. A file may also be a list of such objects.
/// </summary>
public static class LayoutFile
{
    public static List<LayoutProp> Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var props = new List<LayoutProp>();
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array)
            foreach (var part in root.EnumerateArray()) Read(part, props);
        else Read(root, props);
        return props;
    }

    static void Read(JsonElement layout, List<LayoutProp> props)
    {
        if (layout.ValueKind != JsonValueKind.Object) throw new InvalidDataException("a layout is an object with \"level\" and \"props\"");
        var level = Text(layout, "level", "*");
        if (!layout.TryGetProperty("props", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("the layout has no \"props\" list");
        int index = 0;
        foreach (var p in list.EnumerateArray())
        {
            index++;
            if (p.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"prop {index} must be an object");
            var model = Text(p, "model", "");
            if (model.Length == 0) throw new InvalidDataException($"prop {index} has no \"model\"");
            if (!p.TryGetProperty("at", out var at) || at.ValueKind != JsonValueKind.Array || at.GetArrayLength() != 3)
                throw new InvalidDataException($"prop {index} ({model}) needs \"at\": [x, y, z]");
            var scale = Vector3.One;
            if (p.TryGetProperty("scale", out var s))
                scale = s.ValueKind == JsonValueKind.Number ? new Vector3(Finite(s, $"prop {index} ({model}) \"scale\"")) : Vec(s, $"prop {index} ({model}) \"scale\"");
            if (scale.X == 0 || scale.Y == 0 || scale.Z == 0) throw new InvalidDataException($"prop {index} ({model}) scale components must not be zero");
            if (p.TryGetProperty("solid", out var flag) && flag.ValueKind != JsonValueKind.True && flag.ValueKind != JsonValueKind.False)
                throw new InvalidDataException($"prop {index} ({model}) \"solid\" must be true or false");
            bool solid = !p.TryGetProperty("solid", out var so) || so.ValueKind != JsonValueKind.False;
            props.Add(new LayoutProp(Text(p, "level", level), model, Vec(at, $"prop {index} ({model}) \"at\""),
                new Vector3(Num(p, "pitch"), Num(p, "yaw"), Num(p, "roll")), scale, solid));
        }
    }

    static string Text(JsonElement e, string name, string fallback)
    {
        if (!e.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidDataException($"\"{name}\" must be a nonempty string");
        return value.GetString()!;
    }

    static float Num(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? Finite(v, name) : 0;

    static float Finite(JsonElement value, string what)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetSingle(out var number) || !float.IsFinite(number))
            throw new InvalidDataException($"{what} must be a finite number within float range");
        return number;
    }

    static Vector3 Vec(JsonElement e, string what)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() != 3 || e.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.Number))
            throw new InvalidDataException($"{what} must be [x, y, z]");
        return new Vector3(Finite(e[0], what), Finite(e[1], what), Finite(e[2], what));
    }
}
