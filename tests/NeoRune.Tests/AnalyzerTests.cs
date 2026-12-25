using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NeoRune.Analyzers;
using Xunit;

namespace NeoRune.Tests;

/// <summary>Runs the editor-time rules (NR1xxx) on small mods, against the staged SDK references (run eng/build.ps1 first).</summary>
public class AnalyzerTests
{
    static readonly string RefDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "sdk", "ref"));

    static List<string> Analyze(string members)
    {
        var source = "using System.Collections.Generic;\nusing NeoRune;\nusing UE.Engine;\nusing UE.UMG;\n" + members;
        var netRef = Directory.GetDirectories(@"C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref").OrderBy(d => d).Last();
        var refs = Directory.GetFiles(Path.Combine(netRef, "ref", "net10.0"), "*.dll")
            .Concat(new[] { Path.Combine(RefDir, "NeoRune.Abstractions.dll"), Path.Combine(RefDir, "NeoRune.Game.dll") })
            .Select(r => MetadataReference.CreateFromFile(r));
        var compilation = CSharpCompilation.Create("Test", new[] { CSharpSyntaxTree.ParseText(source) }, refs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var diagnostics = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new ModAnalyzer())).GetAnalyzerDiagnosticsAsync().Result;
        return diagnostics.Select(d => $"{d.Id}: {d.GetMessage()}").ToList();
    }

    [Fact]
    public void ExperimentalSdkApisWarnOnlyInModCode()
    {
        const string sdk = "namespace NeoRune { [NeoRuneExperimental(\"Not tested yet.\")] public static class Lab { public static void Go() { } public static void Again() => Go(); } }\n";
        var d = Analyze(sdk + "public class ModActor : AActor { void F() { Lab.Go(); } }");
        Assert.Single(d, x => x.StartsWith("NR0100") && x.Contains("'Lab'") && x.Contains("Not tested yet."));
        Assert.DoesNotContain(Analyze(sdk + "public class ModActor : AActor { }"), x => x.StartsWith("NR0100"));
    }

    [Fact]
    public void AngelScriptCallsOnlyFlaggedWithResults()
    {
        Assert.DoesNotContain(Analyze("public class ModActor : AActor { void F(UE.Angelscript.UAS_PartyCodeText c) { c.OnPartyCodeCopy(null); } }"), x => x.StartsWith("NR1006"));
        Assert.Contains(Analyze("public class ModActor : AActor { bool F(UE.Angelscript.UAS_QuestJournalContainer j) => j.GetIsJournalShowing(); }"), x => x.StartsWith("NR1006"));
    }

    [Fact]
    public void TypeOfIsFineInAttributesOnly()
    {
        // Attribute arguments are compile-time data: the settings page's widget class is given with typeof.
        Assert.Empty(Analyze("public class StatsWidget : UUserWidget { }\n[ModSetting.Widget(\"stats\", typeof(StatsWidget))]\npublic class ModActor : AActor { }"));
        Assert.Contains(Analyze("public class ModActor : AActor { void F() { var t = typeof(AActor); } }"), x => x.StartsWith("NR1009"));
    }

    [Fact]
    public void LambdasThatOnlyUseFieldsAreFine()
    {
        Assert.Empty(Analyze("public class ModActor : AActor { int clicks; void Hook(UButton b) { b.OnClicked += () => clicks++; int Twice(int x) => x * 2; clicks = Twice(1); } }"));
    }

    [Fact]
    public void CapturedLocalsAreReported()
    {
        var d = Analyze("public class ModActor : AActor { void Hook(UButton b, int start) { int n = start; b.OnClicked += () => n++; } }");
        Assert.Contains(d, x => x.StartsWith("NR1002") && x.Contains("'n'"));
    }

    [Fact]
    public void ForEachOverDictionaryAndModEnumsAreUnrealTypes()
    {
        Assert.Empty(Analyze("public enum Mode { A, B }\npublic class ModActor : AActor { Mode mode; void F(Dictionary<string, int> m) { foreach (var pair in m) mode = Mode.B; } }"));
    }

    [Theory]
    [InlineData("var c = items; c.Add(1);", true)]                        // copy of a field, changed, dropped
    [InlineData("var c = items; c[0] = 2;", true)]
    [InlineData("var c = items; c.Add(1); items = c;", false)]            // assigned back
    [InlineData("var c = items; c.Add(1); Use(c);", false)]               // passed on
    [InlineData("var c = Get(); c.Add(1); foreach (var x in c) Use(c);", false)] // a working copy that is read
    [InlineData("items.Add(1);", false)]                                  // the field itself
    [InlineData("var c = new List<int>(); c.Add(1);", false)]            // a new list, not a copy
    [InlineData("Get().Add(1);", true)]                                   // a call's result
    [InlineData("var v = K2_GetActorLocation(); v.X = 1;", true)]         // struct copy
    [InlineData("var v = K2_GetActorLocation(); v.X = 1; K2_SetActorLocation(v, false, out _, false);", false)]
    public void LostChangesToCopiesAreWarned(string body, bool warned)
    {
        var d = Analyze("public class ModActor : AActor { List<int> items = new(); List<int> Get() => items; void Use(List<int> l) { }\n" +
            "void F() { " + body + " } }");
        Assert.Equal(warned, d.Any(x => x.StartsWith("NR1011")));
    }

    [Fact]
    public void ModStructsAreUnrealTypes()
    {
        Assert.Empty(Analyze("public struct Pet { public int Age; }\npublic class ModActor : AActor { Pet pet; List<Pet> pets; }"));
    }

    [Fact]
    public void SupportedLinqIsFineAndItsLambdasMayUseLocals()
    {
        Assert.Empty(Analyze("using System.Linq; public class ModActor : AActor { int F(List<int> xs, int min) { int[] arr = xs.Where(x => x > min).ToArray(); return arr.Length; } }"));
        Assert.Contains(Analyze("using System.Linq; public class ModActor : AActor { int F(List<int> xs) => xs.Aggregate((a, b) => a + b); }"), x => x.StartsWith("NR1004") && x.Contains("Aggregate"));
    }

    [Fact]
    public void CoroutinesAreFine()
    {
        Assert.Empty(Analyze("public class ModActor : AActor { System.Collections.IEnumerator Go(int n) { yield return Coroutine.Wait(n); yield break; } void F() { Coroutine.Start(Go(1)); } }"));
    }

    [Fact]
    public void TestClassesAreNotModCode()
    {
        // [ModTests] classes run as .NET in "neorune test": exceptions, typeof and static state are fine there.
        Assert.Empty(Analyze("[ModTests] public class T { static int runs; public void A() { try { runs++; var t = typeof(int); } catch { throw; } } }"));
    }
}
