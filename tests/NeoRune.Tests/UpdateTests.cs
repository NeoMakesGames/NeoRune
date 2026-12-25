using NeoRune.Bindings;
using NeoRune.Cli;
using NeoRune.Compiler;
using Xunit;

namespace NeoRune.Tests;

/// <summary>neorune update: the manifest of what a mod uses, and matching it against a game update's API changes.</summary>
public class UpdateTests
{
    static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    static readonly string RefDir = Path.Combine(Root, "artifacts", "sdk", "ref");

    static ModManifest Manifest(string members)
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "ModActor.cs");
        File.WriteAllText(file, "using System;\nusing NeoRune;\nusing UE.CoreUObject;\nusing UE.Engine;\npublic class ModActor : AActor\n{\n" + members + "\n}\n");
        var netRef = Directory.GetDirectories(@"C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref").OrderBy(d => d).Last();
        var refs = Directory.GetFiles(Path.Combine(netRef, "ref", "net10.0"), "*.dll")
            .Concat(new[] { Path.Combine(RefDir, "NeoRune.Abstractions.dll"), Path.Combine(RefDir, "NeoRune.Game.dll") });
        var sdk = Directory.GetFiles(Path.Combine(Root, "sdk", "NeoRune.Sdk", "src"), "*.cs");
        var compiler = new ModCompiler("TestMod", sdk.Append(file), refs);
        Assert.True(compiler.Compile(Path.Combine(dir, "out")), string.Join("\n", compiler.Diagnostics));
        var path = Path.Combine(dir, "TestMod_P.neorune.json");
        compiler.WriteManifest(path);
        return ModManifest.Read(path)!;
    }

    [Fact]
    public void ManifestListsWhatTheModUses()
    {
        var m = Manifest("protected override void ReceiveBeginPlay() { K2_DestroyActor(); var v = K2_GetActorLocation(); Log.Write($\"{Math.Abs(v.X)}\"); }");
        Assert.Equal("TestMod", m.Mod);
        Assert.NotNull(m.Game);
        Assert.Contains("/Script/Engine.Actor", m.Uses);
        Assert.Contains("/Script/Engine.Actor:K2_DestroyActor", m.Uses);
        Assert.Contains("/Script/CoreUObject.Vector", m.Uses);
        // The library functions the compiler looked up by name are used; the rest of the library isn't.
        Assert.DoesNotContain("/Script/Engine.KismetMathLibrary:Sin", m.Uses);
        Assert.DoesNotContain(m.Uses, u => u.StartsWith("/Game/Mods/TestMod"));
    }

    [Fact]
    public void ChangesAffectModsUsingThemOrSomethingInThem()
    {
        var uses = new[] { "/Script/Engine.Actor", "/Script/Engine.Actor:K2_DestroyActor", "/Script/Engine.Actor.Tags" };
        Assert.True(new ApiChange("/Script/Engine.Actor:K2_DestroyActor", "removed").Affects(uses));
        Assert.True(new ApiChange("/Script/Engine.Actor.Tags", "changed").Affects(uses));
        Assert.True(new ApiChange("/Script/Engine.Actor", "removed class").Affects(new[] { "/Script/Engine.Actor:K2_DestroyActor" }));
        Assert.False(new ApiChange("/Script/Engine.Actor:SetActorTickEnabled", "removed").Affects(uses));
        Assert.False(new ApiChange("/Script/Engine.ActorComponent", "removed").Affects(uses));
    }

    [Fact]
    public void RealGameUpdateOnlyAffectsModsUsingTheRemovedStruct()
    {
        var changes = ApiDiff.Changes(BindingsProject.LoadDump(Path.Combine(Root, "data", "api", "25647713.json.gz")),
            BindingsProject.LoadDump(Path.Combine(Root, "data", "api", "25754144.json.gz")));
        var removed = Assert.Single(changes);
        Assert.Equal("/Script/Dungeons.NetworkMessage_GPU_Benchmark_Score", removed.Subject);
        Assert.False(removed.Affects(new[] { "/Script/Engine.Actor", "/Script/Engine.Actor:K2_DestroyActor" }));
        Assert.True(removed.Affects(new[] { "/Script/Dungeons.NetworkMessage_GPU_Benchmark_Score" }));
    }
}
