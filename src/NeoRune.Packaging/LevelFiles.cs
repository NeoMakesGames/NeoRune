using System.Numerics;
using System.Text.Json;
using NeoRune.Assets;

namespace NeoRune.Packaging;

/// <summary>Original cooked streaming levels. Actor code supplies its own components; this does not bake navigation.</summary>
public static class LevelFiles
{
    public static IReadOnlyList<LevelActorDefinition> Load(string modName, string path)
    {
        if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new InvalidDataException("a level definition must be at most 2 MiB");
        using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
        { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 32 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var value) || value != 1 ||
            !root.TryGetProperty("actors", out var actors) || actors.ValueKind != JsonValueKind.Array || actors.GetArrayLength() > 4096)
            throw new InvalidDataException("a level needs version: 1 and an actors array with at most 4096 entries");
        var result = new List<LevelActorDefinition>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var actor in actors.EnumerateArray())
        {
            if (actor.ValueKind != JsonValueKind.Object) throw new InvalidDataException("each level actor must be an object");
            string Text(string key) => actor.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString()! : throw new InvalidDataException("missing actor " + key);
            var name = Text("name"); var type = Text("class");
            if (!Segment(name) || name.Equals("WorldSettings", StringComparison.OrdinalIgnoreCase) || name.Equals("Model", StringComparison.OrdinalIgnoreCase) || !names.Add(name))
                throw new InvalidDataException("actor names must be unique identifiers other than None, Model or WorldSettings");
            if (!type.StartsWith('/'))
            {
                if (!type.Split('/').All(Segment)) throw new InvalidDataException("class must name a mod actor");
                type = $"/Game/Mods/{modName}/{type}.{type.Split('/')[^1]}_C";
            }
            if (!(type.StartsWith($"/Game/Mods/{modName}/", StringComparison.Ordinal) && type.EndsWith("_C", StringComparison.Ordinal)) &&
                type is not ("/Script/Engine.Actor" or "/Script/Engine.TargetPoint" or "/Script/Engine.PlayerStart"))
                throw new InvalidDataException("level actors must use this mod's actor classes or Engine Actor, TargetPoint or PlayerStart");
            if (type.Contains("..") || type.Contains('\\') || type.Count(c => c == '.') != 1)
                throw new InvalidDataException("invalid actor class path");
            var typeParts = type.Split('.');
            if (!typeParts[0].Split('/').Skip(1).All(Segment) || !Segment(typeParts[1])) throw new InvalidDataException("invalid actor class identifiers");
            if (!actor.TryGetProperty("at", out var at) || at.ValueKind != JsonValueKind.Array || at.GetArrayLength() != 3)
                throw new InvalidDataException("actor at must contain three finite centimetre coordinates");
            var xyz = new float[3]; int i = 0;
            foreach (var coordinate in at.EnumerateArray())
            {
                if (coordinate.ValueKind != JsonValueKind.Number || !coordinate.TryGetSingle(out var n) || !float.IsFinite(n) || Math.Abs(n) > 10000000)
                    throw new InvalidDataException("actor coordinates must be finite and within 100 km of the level origin");
                xyz[i++] = n;
            }
            result.Add(new(name, type, new Vector3(xyz[0], xyz[1], xyz[2])));
        }
        return result;
    }
    internal static bool Segment(string name) => name.Length is > 0 and <= 100 && !name.Equals("None", StringComparison.OrdinalIgnoreCase) &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
