using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

/// <summary>NeoRuneRequires: mods that need other mods, checked by neorune update and doctor.</summary>
public class RequirementTests
{
    static ModManifest Mod(string name, string? version, params string[] requires) => new(name, "1.0.0", null, new(), null, version, requires.ToList());

    [Fact]
    public void MissingAndTooOldModsAreReported()
    {
        var installed = new[] { Mod("ItemStats", "1.5", "BetterArmor>=2.0", "SubAreaMap"), Mod("BetterArmor", "1.2") };
        var problems = ModManifest.CheckRequirements(installed, new[] { "ItemStats", "BetterArmor" });
        Assert.Contains(problems, p => p.Contains("SubAreaMap") && p.Contains("isn't installed"));
        Assert.Contains(problems, p => p.Contains("BetterArmor 2.0 or newer") && p.Contains("1.2"));
    }

    [Fact]
    public void SatisfiedRequirementsAndOldModsPass()
    {
        // A mod built before 1.0 (no manifest, unknown version) counts as installed.
        var installed = new[] { Mod("ItemStats", "1.5", "BetterArmor>=2.0", "PauseInMenus"), Mod("BetterArmor", "2.0.1") };
        Assert.Empty(ModManifest.CheckRequirements(installed, new[] { "ItemStats", "BetterArmor", "PauseInMenus" }));
    }
}
