using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.UnrealTypes;

namespace NeoRune.Cli;

/// <summary>Commands used while developing NeoRune itself.</summary>
static class DevCommands
{
    /// <summary>
    /// wwise-asset-compare game.uasset out-dir: rebuilds a game Wwise event asset with NeoRune's writer from its own ids,
    /// names, bank and media, and lists where the export bytes differ (FName indices are expected to: the name maps differ).
    /// </summary>
    public static int WwiseAssetCompare(Args a)
    {
        var real = new UAsset(a.Positional[0], EngineVersion.VER_UE5_6);
        var data = ((RawExport)real.Exports[0]).Data;
        byte[] Payload(int i) => data[(int)real.DataResources[i].SerialOffset..(int)(real.DataResources[i].SerialOffset + real.DataResources[i].SerialSize)];
        var names = real.GetNameMapIndexList().Select(n => n.ToString()).ToList();
        uint eventId = BitConverter.ToUInt32(data, 31), mediaId = BitConverter.ToUInt32(data, 81);
        float seconds = BitConverter.ToSingle(data, data.Length - 16);
        var package = names.First(n => n.StartsWith("/Game/"));
        var path = NeoRune.Assets.WwiseEventAsset.Write(a.Positional[1], package, eventId, eventId, Payload(0), mediaId, names[2], Payload(1), seconds);
        var ours = ((RawExport)new UAsset(path, EngineVersion.VER_UE5_6).Exports[0]).Data;
        Console.WriteLine($"real {data.Length} bytes, ours {ours.Length} bytes");
        int shown = 0;
        for (int i = 0; i < Math.Min(data.Length, ours.Length) && shown < 40; i++)
            if (data[i] != ours[i]) { Console.WriteLine($"  [{i}] real {data[i]:X2} ours {ours[i]:X2}"); shown++; }
        return 0;
    }

    public static int Inspect(Args a)
    {
        var asset = new UAsset(a.Positional[0], EngineVersion.VER_UE5_6);
        Console.WriteLine($"flags {asset.PackageFlags}  unversioned={asset.HasUnversionedProperties} names={asset.GetNameMapIndexList().Count} imports={asset.Imports.Count} exports={asset.Exports.Count}");
        for (int i = 0; i < asset.Imports.Count; i++)
        {
            var im = asset.Imports[i];
            Console.WriteLine($"  import {-(i + 1)}: {im.ClassPackage}.{im.ClassName} {im.ObjectName} outer={im.OuterIndex.Index}");
        }
        for (int i = 0; i < asset.Exports.Count; i++)
        {
            var e = asset.Exports[i];
            Console.WriteLine($"  export {i + 1}: [{e.GetType().Name}] {e.ObjectName} class={e.ClassIndex.Index} super={e.SuperIndex.Index} template={e.TemplateIndex.Index} outer={e.OuterIndex.Index} flags={e.ObjectFlags}");
            if (e is NormalExport ne) foreach (var p in ne.Data) Console.WriteLine($"      {p.PropertyType} {p.Name} = {p}");
            Console.WriteLine($"      serial offset {e.SerialOffset} size {e.SerialSize} script {e.ScriptSerializationStartOffset}..{e.ScriptSerializationEndOffset} notForClient={e.bNotForClient} notForServer={e.bNotForServer} notAlwaysLoadedForEditor={e.bNotAlwaysLoadedForEditorGame} isAsset={e.bIsAsset} generatePublicHash={e.GeneratePublicHash}");
        }
        Console.WriteLine($"  names: {string.Join(", ", asset.GetNameMapIndexList().Select(n => n.ToString()))}");
        Console.WriteLine($"  data resources (v{asset.DataResourceVersion}): {asset.DataResources?.Count ?? 0}");
        if (asset.DataResources != null)
            foreach (var r in asset.DataResources)
                Console.WriteLine($"    flags={r.Flags} serialOffset={r.SerialOffset} duplicate={r.DuplicateSerialOffset} serialSize={r.SerialSize} rawSize={r.RawSize} outer={r.OuterIndex.Index} legacyFlags=0x{r.LegacyBulkDataFlags:X} cookedIndex={r.CookedIndex}");
        return 0;
    }

    public static int Json(Args a)
    {
        var asset = new UAsset(a.Positional[0], EngineVersion.VER_UE5_6);
        File.WriteAllText(a.Positional[1], asset.SerializeJson(Newtonsoft.Json.Formatting.Indented));
        return 0;
    }

    public static int Roundtrip(Args a)
    {
        var asset = new UAsset(a.Positional[0], EngineVersion.VER_UE5_6);
        var output = a.Positional[1];
        asset.Write(output);
        foreach (var ext in new[] { ".uasset", ".uexp" })
        {
            var x = File.ReadAllBytes(Path.ChangeExtension(a.Positional[0], ext));
            var y = File.ReadAllBytes(Path.ChangeExtension(output, ext));
            Console.WriteLine($"{ext}: {(x.AsSpan().SequenceEqual(y) ? "identical" : $"differs ({x.Length} vs {y.Length} bytes)")}");
        }
        return 0;
    }

    /// <summary>Rebuilds the Phase 0 gate mod (hand-assembled, no C# compiler involved).</summary>
    public static int Phase0(Args a)
    {
        var root = a.Require("out");
        var assets = Path.Combine(root, "Assets", Hello.Mod);
        if (Directory.Exists(assets)) Directory.Delete(assets, true);
        Hello.Build(assets);
        var tools = a.Get("tools") ?? Path.Combine(AppContext.BaseDirectory, "tools");
        var stem = new NeoRune.Packaging.ModPackager(tools).Pack(Hello.Mod, assets, Path.Combine(root, "Build", Hello.Mod), Path.Combine(root, "Temp", Hello.Mod));
        Console.WriteLine($"Packed {stem}");
        return 0;
    }
}
