using NeoRune.Assets;
using NeoRune.Compiler;
using Xunit;

namespace NeoRune.Tests;

/// <summary>NeoRune.Translations: the Translations folder compiled into the mod.</summary>
public class TranslationTests
{
    static readonly string Root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
    static readonly string RefDir = Path.Combine(Root, "artifacts", "sdk", "ref");

    static (ModCompiler Compiler, string OutDir) Build(string members, Dictionary<string, string>? files)
    {
        var dir = Path.Combine(Path.GetTempPath(), "neorune-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string? translations = null;
        if (files != null)
        {
            translations = Path.Combine(dir, "Translations");
            Directory.CreateDirectory(translations);
            foreach (var (name, text) in files) File.WriteAllText(Path.Combine(translations, name), text);
        }
        var source = Path.Combine(dir, "ModActor.cs");
        File.WriteAllText(source, "using NeoRune;\nusing UE.Engine;\npublic class ModActor : AActor\n{\n" + members + "\n}\n");
        var netRef = Directory.GetDirectories(@"C:\Program Files\dotnet\packs\Microsoft.NETCore.App.Ref").OrderBy(d => d).Last();
        var refs = Directory.GetFiles(Path.Combine(netRef, "ref", "net10.0"), "*.dll")
            .Concat(new[] { Path.Combine(RefDir, "NeoRune.Abstractions.dll"), Path.Combine(RefDir, "NeoRune.Game.dll") });
        var compiler = new ModCompiler("TestMod", Directory.GetFiles(Path.Combine(Root, "sdk", "NeoRune.Sdk", "src"), "*.cs").Append(source), refs, null, translations);
        var outDir = Path.Combine(dir, "out");
        Assert.True(compiler.Compile(outDir), string.Join("\n", compiler.Diagnostics));
        return (compiler, outDir);
    }

    [Fact]
    public void FilesAreReadIntoTheMod()
    {
        var (_, outDir) = Build("string F() => Translations.Get(\"saved\") + Translations.Get(\"kills\", \"3\");", new()
        {
            ["en.txt"] = "# English\nsaved = Saved!\nkills = {0} defeated\n",
            ["de.txt"] = "saved = Gespeichert!\n",
            ["pt-BR.txt"] = "saved = Salvo!\nmulti = one" + @"\n" + "two\n",
        });
        var listing = Disassembler.Disassemble(Path.Combine(outDir, "ModActor.uasset"));
        Assert.Contains("GetCurrentCulture(", listing);
        Assert.Contains("\"Gespeichert!\"", listing);
        Assert.Contains("\"Salvo!\"", listing);
        Assert.Contains("\"pt-br\"", listing);
        var read = ModCompiler.ReadTranslations(Path.Combine(Path.GetDirectoryName(outDir)!, "Translations"));
        Assert.Equal("one\ntwo", read["pt-BR"].Single(e => e.Key == "multi").Value);
        Assert.Equal(2, read["en"].Count);
    }

    [Fact]
    public void WithoutTranslationsTheKeyComesBack()
    {
        var (_, outDir) = Build("string F() => Translations.Get(\"saved\");", null);
        var listing = Disassembler.Disassemble(Path.Combine(outDir, "ModActor.uasset"));
        Assert.DoesNotContain("GetCurrentCulture(", listing.Split("function Translations_Get ")[1].Split("\nfunction ")[0]);
    }
}
