namespace NeoRune.Cli;

/// <summary>Regenerates the neutral seed package NeoRune.Assets builds every package from (summary, versions).</summary>
static class SeedCommand
{
    public static int Run(Args a)
    {
        var dir = a.Require("out");
        var b = new NeoRune.Assets.BlueprintBuilder("/Game/NeoRune/Seed", "Seed", "/Script/Engine.SaveGame");
        var path = b.Write(dir);
        Console.WriteLine($"Wrote {path}; copy Seed.uasset/.uexp to src/NeoRune.Assets/Seed/seed.uasset/.uexp");
        return 0;
    }
}
