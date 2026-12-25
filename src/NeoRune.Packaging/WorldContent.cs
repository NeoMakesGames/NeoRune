using System.Numerics;
using System.Text.Json;

namespace NeoRune.Packaging;

public sealed record EnemyDefinition(string Model, float Health, float Speed, float Damage, float Range, float Aggro, float Cooldown,
    string Idle, string Walk, string Attack, string Death, List<string> Rewards);
public sealed record EnemyPlacement(string Id, string Enemy, Vector3 At);
public sealed record MapDefinition(string Level, string Title, Vector3 Entry, List<LayoutProp> Props, List<EnemyPlacement> Enemies,
    List<Vector3> Nodes, List<int> Edges, string PlayerModel, List<float> PlayerStats);

/// <summary>Mod-owned model maps and combat definitions. All coordinates are local centimetres.</summary>
public static class WorldContent
{
    static readonly JsonDocumentOptions Options = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 32 };
    public static EnemyDefinition Enemy(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path), Options);
        var e = doc.RootElement; Object(e, "enemy"); Version(e);
        var rewards = new List<string>();
        if (e.TryGetProperty("rewards", out var loot))
        {
            Array(loot, "rewards"); if (loot.GetArrayLength() > 8) throw new InvalidDataException("at most eight rewards per enemy");
            foreach (var item in loot.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) throw new InvalidDataException("reward must be an existing item gameplay tag");
                var tag = item.GetString()!;
                if (tag.Length == 0 || tag.Equals("None", StringComparison.OrdinalIgnoreCase) || tag.Length > 160 || tag.Split('.').Any(x => x.Length == 0 || !x.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')))
                    throw new InvalidDataException("invalid reward gameplay tag");
                rewards.Add(tag);
            }
        }
        return new(Name(e, "model"), Number(e, "health", 100, 1, 1000000), Number(e, "speed", 180, 0, 3000),
            Number(e, "damage", 10, 0, 100000), Number(e, "range", 120, 1, 10000), Number(e, "aggro", 1500, 1, 100000),
            Number(e, "cooldown", 1.2f, .1f, 60), Text(e, "idle", "idle"), Text(e, "walk", "walk"), Text(e, "attack", "attack"), Text(e, "death", "death"), rewards);
    }
    public static MapDefinition Map(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path), Options);
        var e = doc.RootElement; Object(e, "map"); Version(e);
        var props = LayoutFile.Load(path);
        if (props.Count > 4096) throw new InvalidDataException("a map supports at most 4096 props");
        var spawns = new List<EnemyPlacement>(); var ids = new HashSet<string>(StringComparer.Ordinal);
        if (e.TryGetProperty("enemies", out var enemies))
        {
            Array(enemies, "enemies");
            if (enemies.GetArrayLength() > 32) throw new InvalidDataException("a map supports at most 32 enemy spawns");
            foreach (var spawn in enemies.EnumerateArray())
            {
                Object(spawn, "enemy spawn"); var id = Name(spawn, "id");
                if (!ids.Add(id)) throw new InvalidDataException("duplicate enemy spawn id: " + id);
                spawns.Add(new(id, Name(spawn, "enemy"), RequiredVector(spawn, "at")));
            }
        }
        var nodes = new List<Vector3>(); var edges = new List<int>();
        if (e.TryGetProperty("navigation", out var nav))
        {
            Object(nav, "navigation");
            if (!nav.TryGetProperty("nodes", out var n)) throw new InvalidDataException("navigation needs nodes");
            Array(n, "navigation nodes");
            if (n.GetArrayLength() > 256) throw new InvalidDataException("at most 256 navigation nodes");
            foreach (var node in n.EnumerateArray()) nodes.Add(Vector(node));
            if (!nav.TryGetProperty("edges", out var links)) throw new InvalidDataException("navigation needs edges");
            Array(links, "navigation edges");
            var unique = new HashSet<(int, int)>();
            foreach (var link in links.EnumerateArray())
            {
                Array(link, "edge");
                if (link.GetArrayLength() != 2 || link[0].ValueKind != JsonValueKind.Number || link[1].ValueKind != JsonValueKind.Number || !link[0].TryGetInt32(out int a) || !link[1].TryGetInt32(out int b) || a < 0 || b < 0 || a >= nodes.Count || b >= nodes.Count || a == b)
                    throw new InvalidDataException("each edge needs two distinct valid node indices");
                if (unique.Add((Math.Min(a, b), Math.Max(a, b)))) { edges.Add(a); edges.Add(b); }
            }
        }
        if (!e.TryGetProperty("player", out var player)) throw new InvalidDataException("map needs a player definition");
        Object(player, "player");
        var mode = Text(player, "mode", "avatar");
        if (mode == "native")
        {
            foreach (var field in player.EnumerateObject())
                if (field.Name != "mode") throw new InvalidDataException("native player mode keeps the normal hero; player model/stat overrides are not allowed");
            if (spawns.Count > 0) throw new InvalidDataException("native player mode does not support mod-owned enemy spawns; native combat integration is not yet established");
            return new(Text(e, "level", "Overworld"), Text(e, "title", Path.GetFileNameWithoutExtension(path)), RequiredVector(e, "entry"), props, spawns, nodes, edges, "", new List<float>());
        }
        if (mode != "avatar") throw new InvalidDataException("player mode must be native or avatar");
        var playerStats = new List<float> { Number(player, "health", 100, 1, 1000000), Number(player, "damage", 25, 0, 100000), Number(player, "speed", 350, 1, 3000), Number(player, "range", 180, 1, 10000), Number(player, "cooldown", .45f, .1f, 60) };
        return new(Text(e, "level", "Overworld"), Text(e, "title", Path.GetFileNameWithoutExtension(path)), RequiredVector(e, "entry"), props, spawns, nodes, edges, Name(player, "model"), playerStats);
    }
    public static string RelativeName(string root, string path)
    {
        var name = Path.ChangeExtension(Path.GetRelativePath(root, path), null)!.Replace('\\', '/');
        if (name.Length > 100 || name.Split('/').Any(s => s.Length == 0 || !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
            throw new InvalidDataException("content names use letters, digits, underscores, hyphens and subfolders");
        return name;
    }
    static void Version(JsonElement e) { if (e.TryGetProperty("version", out var v) && (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int n) || n != 1)) throw new InvalidDataException("unsupported content version; expected 1"); }
    static void Object(JsonElement e, string name) { if (e.ValueKind != JsonValueKind.Object) throw new InvalidDataException(name + " must be an object"); }
    static void Array(JsonElement e, string name) { if (e.ValueKind != JsonValueKind.Array) throw new InvalidDataException(name + " must be an array"); }
    static string Text(JsonElement e, string name, string? fallback = null)
    {
        if (!e.TryGetProperty(name, out var v) && fallback != null) return fallback;
        if (v.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(v.GetString())) throw new InvalidDataException(name + " must be a nonempty string");
        var text = v.GetString()!;
        if (text.Length > 160 || text.Any(char.IsControl)) throw new InvalidDataException(name + " is too long or contains control characters");
        return text;
    }
    static string Name(JsonElement e, string name)
    {
        var text = Text(e, name);
        if (text.Length > 100 || text.Split('/').Any(s => s.Length == 0 || !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))) throw new InvalidDataException("invalid " + name);
        return text;
    }
    static float Number(JsonElement e, string name, float fallback, float min, float max)
    {
        if (!e.TryGetProperty(name, out var v)) return fallback;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetSingle(out var n) || !float.IsFinite(n) || n < min || n > max) throw new InvalidDataException($"{name} must be a finite number from {min} to {max}");
        return n;
    }
    static Vector3 RequiredVector(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? Vector(v) : throw new InvalidDataException("missing " + name);
    static Vector3 Vector(JsonElement v)
    {
        Array(v, "position"); if (v.GetArrayLength() != 3) throw new InvalidDataException("position needs three numbers");
        var xyz = new float[3];
        for (int i = 0; i < 3; i++) if (v[i].ValueKind != JsonValueKind.Number || !v[i].TryGetSingle(out xyz[i]) || !float.IsFinite(xyz[i]) || Math.Abs(xyz[i]) > 10000000) throw new InvalidDataException("position is invalid or outside supported bounds");
        return new(xyz[0], xyz[1], xyz[2]);
    }
}
