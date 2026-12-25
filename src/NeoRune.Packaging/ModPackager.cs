using System.Diagnostics;
using NeoRune.Discovery;
using System.Text.Json;

namespace NeoRune.Packaging;

/// <summary>
/// Turns a folder of generated .uasset/.uexp files into the three files Blueprint Loader expects
/// (&lt;Mod&gt;_P.utoc/.ucas holding the packages, &lt;Mod&gt;_P.pak holding the ModActor and ModInfo headers),
/// using retoc and repak, and installs them into the game's ~mods folder.
/// </summary>
public sealed partial class ModPackager
{
    public string ToolsDirectory { get; }

    public ModPackager(string toolsDirectory)
    {
        ToolsDirectory = toolsDirectory;
        foreach (var tool in new[] { "retoc.exe", "repak.exe" })
            if (!File.Exists(Path.Combine(toolsDirectory, tool)))
                throw new FileNotFoundException($"{tool} was not found in {toolsDirectory}");
    }

    /// <summary>Packs the mod; returns the output stem (folder + "&lt;Mod&gt;_P").</summary>
    /// <summary>Warnings found while packing (e.g. a model feature that isn't supported), as build messages.</summary>
    public List<string> Warnings { get; } = new();

    public string Pack(string modName, string assetsDirectory, string outputDirectory, string tempDirectory, string? imagesDirectory = null, string? soundsDirectory = null, string? modelsDirectory = null, string? layoutsDirectory = null, string? mapsDirectory = null, string? enemiesDirectory = null, string? levelsDirectory = null)
    {
        var mountRelative = Path.Combine("Dungeons", "Content", "Mods", modName);
        var staging = Path.Combine(tempDirectory, "Staging");
        var header = Path.Combine(tempDirectory, "Header");
        foreach (var d in new[] { staging, header }) if (Directory.Exists(d)) Directory.Delete(d, true);

        var stagingMod = Path.Combine(staging, mountRelative);
        Directory.CreateDirectory(stagingMod);
        foreach (var f in Directory.EnumerateFiles(assetsDirectory).Where(f => f.EndsWith(".uasset") || f.EndsWith(".umap") || f.EndsWith(".uexp")))
            File.Copy(f, Path.Combine(stagingMod, Path.GetFileName(f)));
        if (!File.Exists(Path.Combine(stagingMod, "ModActor.uasset")))
            throw new InvalidOperationException("the mod has no ModActor asset");
        // Assets at paths of the mod's choosing ([Asset("/Game/...")]): the compiler puts them under Game/<path>.
        var gameTree = Path.Combine(assetsDirectory, "Game");
        if (Directory.Exists(gameTree))
            foreach (var f in Directory.EnumerateFiles(gameTree, "*", SearchOption.AllDirectories).Where(f => f.EndsWith(".uasset") || f.EndsWith(".umap") || f.EndsWith(".uexp")))
            {
                var target = Path.Combine(staging, "Dungeons", "Content", Path.GetRelativePath(gameTree, f));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(f, target, true);
            }

        if (levelsDirectory != null && Directory.Exists(levelsDirectory))
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(levelsDirectory, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                try
                {
                    var name = Path.ChangeExtension(Path.GetRelativePath(levelsDirectory, file), null)!.Replace('\\', '/');
                    if (!name.Split('/').All(LevelFiles.Segment) || !names.Add(name)) throw new InvalidDataException("level paths must be unique identifiers");
                    var package = $"/Game/Mods/{modName}/Levels/{name}";
                    var directory = Path.Combine(stagingMod, "Levels", Path.GetDirectoryName(name) ?? "");
                    var levelStem = Path.Combine(directory, Path.GetFileName(name));
                    if (File.Exists(levelStem + ".umap") || File.Exists(levelStem + ".uasset")) throw new InvalidDataException("level collides with another asset");
                    var actors = LevelFiles.Load(modName, file);
                    foreach (var actor in actors.Where(x => x.ClassPath.StartsWith("/Game/", StringComparison.Ordinal)))
                    {
                        var classPackage = actor.ClassPath[..actor.ClassPath.IndexOf('.')];
                        var classAsset = Path.Combine(staging, "Dungeons", "Content", classPackage[6..].Replace('/', Path.DirectorySeparatorChar)) + ".uasset";
                        if (!File.Exists(classAsset)) throw new InvalidDataException("missing compiled actor class " + actor.ClassPath);
                    }
                    NeoRune.Assets.CookedLevelAsset.Write(directory, package, actors);
                }
                catch (Exception e) when (e is JsonException or InvalidDataException or ArgumentException or IOException or InvalidOperationException)
                { throw new PackageException($"{file}: error NR3050: cannot cook level ({e.Message})"); }
            }
        }
        // Blueprint Loader finds mods by these headers in the .pak: ModActor to spawn, ModInfo for the Mods tab (2.0+).
        var headerMod = Path.Combine(header, mountRelative);
        Directory.CreateDirectory(headerMod);
        foreach (var name in new[] { "ModActor.uasset", "ModInfo.uasset" })
            if (File.Exists(Path.Combine(stagingMod, name))) File.Copy(Path.Combine(stagingMod, name), Path.Combine(headerMod, name));
        // Dynamic level discovery checks the virtual filesystem before opening the Zen package.
        foreach (var map in Directory.EnumerateFiles(stagingMod, "*.umap", SearchOption.AllDirectories))
        {
            var target = Path.Combine(headerMod, Path.GetRelativePath(stagingMod, map));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(map, target);
        }
        // Pictures are plain files in the .pak: the game reads them with ImportFileAsTexture2D (NeoRune.Images).
        if (imagesDirectory != null && Directory.Exists(imagesDirectory))
            foreach (var file in Directory.EnumerateFiles(imagesDirectory, "*", SearchOption.AllDirectories)
                         .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg"))
            {
                var target = Path.Combine(headerMod, "Images", Path.GetRelativePath(imagesDirectory, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

        // Sounds (ModSounds.PlayFile): each .wav becomes a Wwise event asset at /Game/Mods/<Mod>/Sounds/<name>, built
        // like the game's own (an event bank and the media inside the asset), since that's all this game's Wwise loads.
        var soundNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (file, relative) in SoundFiles.Find(soundsDirectory))
        {
            if (SoundFiles.Check(file, out _) is { } problem) throw new PackageException($"{file}: error NR3010: the sound {relative} {problem}");
            var stemName = relative[..^Path.GetExtension(relative).Length];
            if (soundNames.TryGetValue(stemName, out var other))
                throw new PackageException($"{file}: error NR3011: {relative} and {other} would both be the sound \"{stemName}\": rename one");
            soundNames[stemName] = relative;
            WriteSoundAsset(modName, file, relative, stagingMod);
        }

        // Models (Models.Spawn): each model (.bbmodel, .gltf/.glb, .obj) becomes a model asset at /Game/Mods/<Mod>/Models/<name>, and its textures
        // plain pictures in the .pak (Mods/<Mod>/Models/<name>/<n>.png), read at run time like Images.
        var modelNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (modelsDirectory != null && Directory.Exists(modelsDirectory))
            foreach (var file in Directory.EnumerateFiles(modelsDirectory, "*", SearchOption.AllDirectories)
                         .Where(f => ModelFiles.Extensions.Contains(Path.GetExtension(f).ToLowerInvariant())).Order(StringComparer.Ordinal))
            {
                var relative = Path.GetRelativePath(modelsDirectory, file).Replace('\\', '/');
                var name = relative[..^Path.GetExtension(relative).Length];
                if (modelNames.TryGetValue(name, out var other))
                    throw new PackageException($"{file}: error NR3024: {relative} and {other} would both be the model \"{name}\": rename one");
                modelNames[name] = relative;
                ConvertedModel model;
                try { model = ModelFiles.Load(file); }
                catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException or FormatException or KeyNotFoundException
                                              or InvalidOperationException or IOException or ArgumentException or IndexOutOfRangeException)
                {
                    throw new PackageException($"{file}: error NR3020: the model {relative} can't be read ({e.Message})");
                }
                foreach (var w in model.Warnings.Distinct()) Warnings.Add($"{file}: warning NR3021: {w}");
                var data = new NeoRune.Assets.ModelAssetData(
                    model.Bones.Select(b => b.Name).ToList(), model.Bones.Select(b => b.Parent).ToList(),
                    model.Bones.Select(b => b.Location).ToList(), model.Bones.Select(b => b.Rotation).ToList(),
                    model.Parts.Select(p => new NeoRune.Assets.ModelAssetMesh(p.Bone, p.Texture, p.Vertices, p.Normals, p.Uvs, p.Triangles)).ToList(),
                    // Sound keyframes play the mod's sound of that name (kind 0), or else the game's (kind 2).
                    model.Animations.Select(a => new NeoRune.Assets.ModelAssetAnimation(a.Name, a.Length, a.Loop, a.Frames)
                    {
                        Events = a.Events.Select(e => e.Kind == 0 && !soundNames.ContainsKey(e.Value) ? (e.Time, 2, e.Value) : e).ToList(),
                    }).ToList(),
                    model.Textures.Count,
                    model.Boxes.Select(b => new NeoRune.Assets.ModelAssetBox(b.Bone, b.Center, b.Extent, b.Rotation)).ToList(),
                    model.Bones.Select(b => b.Scale).ToList())
                {
                    Locators = model.Locators.Select(l => new NeoRune.Assets.ModelAssetLocator(l.Name, l.Bone, l.Location, l.Rotation)).ToList(),
                    TextureFrames = model.Textures.Select((_, t) => model.Flipbooks.TryGetValue(t, out var f) ? f.Frames.Count : 1).ToList(),
                    TextureFrameSeconds = model.Textures.Select((_, t) => model.Flipbooks.TryGetValue(t, out var f) ? f.Seconds : 0f).ToList(),
                    TextureLooks = model.Textures.Select((_, t) => model.Looks.TryGetValue(t, out var look) ? (int)look : 0).ToList(),
                };
                var package = $"/Game/Mods/{modName}/Models/{name}";
                NeoRune.Assets.ModelAsset.Write(Path.Combine(stagingMod, "Models", Path.GetDirectoryName(name) ?? ""), $"/Game/Mods/{modName}", package, data);
                for (int t = 0; t < model.Textures.Count; t++)
                {
                    var target = Path.Combine(headerMod, "Models", name, $"{t}.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, model.Textures[t]);
                    // An animated texture's other frames: <n>_<frame>.png.
                    if (model.Flipbooks.TryGetValue(t, out var flipbook))
                        for (int f = 1; f < flipbook.Frames.Count; f++) File.WriteAllBytes(Path.Combine(headerMod, "Models", name, $"{t}_{f}.png"), flipbook.Frames[f]);
                }
            }

        PackWorldContent(modName, stagingMod, modelNames, mapsDirectory, enemiesDirectory, modelsDirectory);

        // Layouts (Layouts.Place): every Layouts/*.json in one asset at /Game/Mods/<Mod>/Layouts/Layouts.
        if (layoutsDirectory != null && Directory.Exists(layoutsDirectory))
        {
            var placements = new List<NeoRune.Assets.ModelAssetPlacement>();
            foreach (var file in Directory.EnumerateFiles(layoutsDirectory, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var relative = Path.GetRelativePath(layoutsDirectory, file).Replace('\\', '/');
                List<LayoutProp> props;
                try { props = LayoutFile.Load(file); }
                catch (Exception e) when (e is System.Text.Json.JsonException or InvalidDataException or FormatException or InvalidOperationException)
                {
                    throw new PackageException($"{file}: error NR3023: the layout {relative} can't be read ({e.Message})");
                }
                foreach (var prop in props)
                {
                    if (!modelNames.ContainsKey(prop.Model))
                        throw new PackageException($"{file}: error NR3022: the layout {relative} places \"{prop.Model}\", but there's no model of that name in the Models folder");
                    placements.Add(new NeoRune.Assets.ModelAssetPlacement(prop.Level, prop.Model, prop.Location, prop.PitchYawRoll, prop.Scale, prop.Solid));
                }
            }
            NeoRune.Assets.ModelAsset.WriteLayouts(Path.Combine(stagingMod, "Layouts"), $"/Game/Mods/{modName}", $"/Game/Mods/{modName}/Layouts/Layouts", placements);
        }

        Directory.CreateDirectory(outputDirectory);
        var stem = Path.Combine(outputDirectory, modName + "_P");
        foreach (var ext in new[] { ".pak", ".utoc", ".ucas" }) if (File.Exists(stem + ext)) File.Delete(stem + ext);

        Run("retoc.exe", "to-zen", "--version", "UE5_6", staging, stem + ".utoc");
        File.Delete(stem + ".pak");
        Run("repak.exe", "pack", "-q", "--version", "V11", header, stem + ".pak");
        return stem;
    }

    /// <summary>Copies the packed files into Paks/~mods/&lt;Mod&gt;. The game must be closed (it locks the files).</summary>
    /// <summary>The mod's manifest next to its packages: &lt;Mod&gt;_P.neorune.json (what it uses of the game, for "neorune update").</summary>
    public const string ManifestExtension = ".neorune.json";

    /// <summary>The mod's sounds: /Game/Mods/&lt;Mod&gt;/Sounds/&lt;name&gt; (ModSounds.PlayFile loads them from there).</summary>
    public const string SoundsFolder = "Sounds";

    public static string Install(string stem, string modName, string gameDirectory)
    {
        if (GameInstall.IsRunning()) throw new InvalidOperationException("Close Minecraft Dungeons II first: it locks the files in ~mods.");
        var mods = Path.Combine(GameInstall.ModsDirectory(gameDirectory), modName);
        Directory.CreateDirectory(mods);
        var extensions = new List<string> { ".pak", ".utoc", ".ucas" };
        if (File.Exists(stem + ManifestExtension)) extensions.Add(ManifestExtension);
        // All or nothing: a .pak/.utoc/.ucas set from two different builds crashes the game at startup. Every file is
        // copied next to its target first, and only replaces the installed one once all copies have succeeded.
        var copies = new List<(string Temp, string Target)>();
        try
        {
            foreach (var ext in extensions)
            {
                var target = Path.Combine(mods, Path.GetFileName(stem) + ext);
                var temp = target + ".neorune-tmp";
                copies.Add((temp, target));
                File.Copy(stem + ext, temp, true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var (temp, _) in copies) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw new IOException($"Could not install {modName} into {mods}: {e.Message} The installed copy was left unchanged. " +
                "Close the game (and anything else using the folder) and build again.", e);
        }
        foreach (var (temp, target) in copies) File.Move(temp, target, overwrite: true);
        // NeoRune 1.1 previews installed loose sound files here; sounds are inside the packages now.
        var oldSounds = Path.Combine(mods, SoundsFolder);
        if (Directory.Exists(oldSounds)) Directory.Delete(oldSounds, true);
        return mods;
    }

    /// <summary>
    /// One sound as a Wwise event asset: an event bank (event -> play action -> PCM sound on the game's sound effects bus) and
    /// the .wem, inside /Game/Mods/&lt;Mod&gt;/Sounds/&lt;name&gt;. Ids are Wwise hashes of the mod and file name, so they don't
    /// change between builds or clash with the game's.
    /// </summary>
    static void WriteSoundAsset(string modName, string file, string relative, string stagingMod)
    {
        var name = relative[..^Path.GetExtension(relative).Length];
        var key = $"neorune/{modName}/{name}";
        var id = WwiseBank.Id;
        byte[] wem;
        double seconds;
        try { wem = WwiseBank.Wem(file, out seconds); }
        catch (Exception e) when (e is not PackageException) { throw new PackageException($"{file}: error NR3010: the sound {relative} could not be decoded ({e.Message}): save it as .wav, .mp3, .ogg or .flac"); }
        var sound = new WwiseSound(name, id(key), id(key + "/action"), id(key + "/sound"), id(key + "/media"), wem);
        var bank = WwiseBank.Build(WwiseBank.GameVersion, sound.EventId, WwiseBank.GameSfxBus, new[] { sound }, WwiseBank.GameProjectId, WwiseBank.EventBank, embedMedia: false);
        var package = $"/Game/Mods/{modName}/{SoundsFolder}/{name}";
        var directory = Path.Combine(stagingMod, SoundsFolder, Path.GetDirectoryName(name) ?? "");
        NeoRune.Assets.WwiseEventAsset.Write(directory, package, sound.EventId, sound.EventId, bank, sound.MediaId, Path.GetFileName(relative), wem, (float)seconds);
    }

    /// <summary>The game folder: <paramref name="configured"/> (NeoRuneGameDir / --game) when set, else the first install found.</summary>
    public static string ResolveGame(string? configured)
    {
        if (configured is { Length: > 0 })
        {
            if (!GameInstall.IsGame(configured))
                throw new InvalidOperationException($"NeoRuneGameDir \"{configured}\" is not a Minecraft Dungeons II folder: it must contain Dungeons\\Content\\Paks.");
            return configured;
        }
        return GameInstall.Find() ?? throw new InvalidOperationException(
            @"Minecraft Dungeons II was not found in the Steam or Xbox app libraries. Set NeoRuneGameDir in the .csproj to the folder that contains ""Dungeons"" " +
            @"(for example D:\XboxGames\Minecraft Dungeons II\Content), or run ""neorune doctor"" to see where NeoRune looked.");
    }

    void Run(string tool, params string[] args)
    {
        var psi = new ProcessStartInfo(Path.Combine(ToolsDirectory, tool)) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"{tool} failed ({p.ExitCode}): {stderr}{stdout.Result}");
    }
}

