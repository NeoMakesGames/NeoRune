using System.IO.Compression;
using NeoRune.Discovery;

namespace NeoRune.Bindings;

/// <summary>Writes the generated sources into a netstandard2.0 project that builds NeoRune.Game.dll.</summary>
public static class BindingsProject
{
    public static ApiDump LoadDump(string path)
    {
        if (!path.EndsWith(".gz")) return ApiDump.Load(path);
        var tmp = Path.GetTempFileName();
        using (var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress)) using (var f = File.Create(tmp)) gz.CopyTo(f);
        try { return ApiDump.Load(tmp); } finally { File.Delete(tmp); }
    }

    /// <summary>Generates the project; returns warnings.</summary>
    public static List<string> Write(ApiDump dump, string projectDirectory, string abstractionsProject)
    {
        var gen = new BindingsGenerator(dump);
        var files = gen.Generate();
        var src = Path.Combine(projectDirectory, "Generated");
        if (Directory.Exists(src)) Directory.Delete(src, true);
        Directory.CreateDirectory(src);
        foreach (var (name, text) in files) File.WriteAllText(Path.Combine(src, name), text);
        File.WriteAllText(Path.Combine(projectDirectory, "NeoRune.Game.csproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>netstandard2.0</TargetFramework>
                <LangVersion>latest</LangVersion>
                <Nullable>enable</Nullable>
                <AssemblyName>NeoRune.Game</AssemblyName>
                <Version>0.1.0</Version>
                <InformationalVersion>0.1.0+build.{dump.Game.BuildId}</InformationalVersion>
                <Description>NeoRune bindings for Minecraft Dungeons II build {dump.Game.BuildId} ({dump.Game.ExeStamp})</Description>
                <ProduceReferenceAssembly>false</ProduceReferenceAssembly>
                <NoWarn>CS0108;CS0114;CS0067;CS8618;CS1591;CS0109;CS0465;CS0660;CS0661</NoWarn>
              </PropertyGroup>
              <ItemGroup>
                <ProjectReference Include="{abstractionsProject}" />
              </ItemGroup>
            </Project>
            """);
        // The build the bindings were made from; the SDK ships it as ref\NeoRune.Game.json so builds can warn when the game differs.
        File.WriteAllText(Path.Combine(projectDirectory, GameBuildFile), System.Text.Json.JsonSerializer.Serialize(dump.Game, ApiDump.Options));
        return gen.Warnings;
    }

    public const string GameBuildFile = "NeoRune.Game.json";

    /// <summary>Reads a NeoRune.Game.json written by <see cref="Write"/>; null when missing or unreadable.</summary>
    public static GameBuild? ReadGameBuild(string path)
    {
        try { return File.Exists(path) ? System.Text.Json.JsonSerializer.Deserialize<GameBuild>(File.ReadAllText(path), ApiDump.Options) : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}
