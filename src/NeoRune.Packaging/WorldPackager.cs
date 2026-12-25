using NeoRune.Assets;

namespace NeoRune.Packaging;

public sealed partial class ModPackager
{
    static void PackWorldContent(string mod, string staging, Dictionary<string, string> models, string? mapsDirectory, string? enemiesDirectory, string? modelsDirectory)
    {
        var enemies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, path) in ContentFiles(enemiesDirectory))
        {
            try
            {
                if (!enemies.Add(id)) throw new InvalidDataException("duplicate enemy name: " + id);
                var e = WorldContent.Enemy(path);
                if (!models.ContainsKey(e.Model)) throw new InvalidDataException("enemy model not found: " + e.Model);
                ModelAsset.WriteEnemy(Path.Combine(staging, "Enemies", Path.GetDirectoryName(id) ?? ""), "/Game/Mods/" + mod,
                    $"/Game/Mods/{mod}/Enemies/{id}", e.Model,
                    new[] { e.Health, e.Speed, e.Damage, e.Range, e.Aggro, e.Cooldown }, new[] { e.Idle, e.Walk, e.Attack, e.Death }, e.Rewards);
            }
            catch (Exception e) when (ContentError(e)) { throw new PackageException($"{path}: error NR3041: invalid enemy definition ({e.Message})"); }
        }
        var maps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, path) in ContentFiles(mapsDirectory))
        {
            try
            {
                if (!maps.Add(id)) throw new InvalidDataException("duplicate map name: " + id);
                var m = WorldContent.Map(path);
                if (m.PlayerModel.Length > 0 && !models.ContainsKey(m.PlayerModel)) throw new InvalidDataException("player model not found: " + m.PlayerModel);
                foreach (var p in m.Props) if (!models.ContainsKey(p.Model)) throw new InvalidDataException("map model not found: " + p.Model);
                foreach (var spawn in m.Enemies) if (!enemies.Contains(spawn.Enemy)) throw new InvalidDataException("enemy definition not found: " + spawn.Enemy);
                ModelAsset.WriteMap(Path.Combine(staging, "Maps", Path.GetDirectoryName(id) ?? ""), "/Game/Mods/" + mod, $"/Game/Mods/{mod}/Maps/{id}",
                    m.Props.Select(p => new ModelAssetPlacement(p.Level, p.Model, p.Location, p.PitchYawRoll, p.Scale, p.Solid)).ToList(),
                    m.Level, m.Title, m.Entry, m.Enemies.Select(e => e.Id).ToList(), m.Enemies.Select(e => e.Enemy).ToList(), m.Enemies.Select(e => e.At).ToList(), m.Nodes, m.Edges, ContentDigest(path, modelsDirectory, enemiesDirectory), m.PlayerModel, m.PlayerStats);
            }
            catch (Exception e) when (ContentError(e)) { throw new PackageException($"{path}: error NR3040: invalid map definition ({e.Message})"); }
        }
    }
    static string ContentDigest(string map, params string?[] roots)
    {
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        hash.AppendData(File.ReadAllBytes(map));
        foreach (var root in roots)
            if (root != null && Directory.Exists(root))
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    var name = System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(root, file).Replace('\\', '/'));
                    var bytes = File.ReadAllBytes(file);
                    hash.AppendData(BitConverter.GetBytes(name.Length)); hash.AppendData(name);
                    hash.AppendData(BitConverter.GetBytes(bytes.Length)); hash.AppendData(bytes);
                }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
    static bool ContentError(Exception e) => e is System.Text.Json.JsonException or InvalidDataException or FormatException or InvalidOperationException or OverflowException;
    static IEnumerable<(string Id, string Path)> ContentFiles(string? directory)
    {
        if (directory == null || !Directory.Exists(directory)) yield break;
        foreach (var path in Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string id;
            try { id = WorldContent.RelativeName(directory, path); }
            catch (InvalidDataException e) { throw new PackageException($"{path}: error NR3042: {e.Message}"); }
            yield return (id, path);
        }
    }
}
