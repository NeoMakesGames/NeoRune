using NeoRune.Cli;
using Xunit;

namespace NeoRune.Tests;

// Deferred: compiling these SDK tests is intentionally left to the post-2.0 verification round.
public class CombatProtocolTests
{
    [Fact]
    public void WireNumbersNamesAndMapOwnershipAreValidated()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var path = Path.Combine(Path.GetTempPath(), "neorune-combat-" + Guid.NewGuid().ToString("N") + ".cs");
        File.WriteAllText(path, """
            using NeoRune;
            [ModTests]
            public class WireChecks
            {
                public void DelimitersRoundTrip()
                {
                    foreach (var name in new[] { "Alice", "a|b,c%7c", "こんにちは 😀" })
                        ModAssert.Equal(name, CombatWire.Decode(CombatWire.Encode(name)));
                }
                public void InvalidNumbersAreRejected()
                {
                    foreach (var bad in new[] { "", "-", ".", "NaN", "Infinity", "1e100", "1.2.3", "1|2", "--1" })
                        ModAssert.False(CombatWire.Number(bad));
                    ModAssert.True(CombatWire.Number("-123.456"));
                    ModAssert.True(CombatWire.Integer("123"));
                    ModAssert.False(CombatWire.Integer("-1"));
                    ModAssert.False(CombatWire.Integer("1000000000"));
                    ModAssert.False(CombatWire.Position("10000001", "0", "0"));
                }
                public void NativeIdsKeepTheFullSignedWireRange()
                {
                    foreach (var id in new[] { "0", "1", "-1", "9223372036854775807", "-9223372036854775808" })
                        ModAssert.True(NativeCombatWire.Id(id));
                    foreach (var bad in new[] { "", "-0", "01", "+1", "1.0", "NaN", "1|2", "9223372036854775808", "-9223372036854775809", "18446744073709551615" })
                        ModAssert.False(NativeCombatWire.Id(bad));
                    ModAssert.True(NativeCombatWire.Tag("Mobs.Zombie_1"));
                    foreach (var bad in new[] { "", "None", "Mobs..Zombie", "../Zombie", "Mobs|Zombie" }) ModAssert.False(NativeCombatWire.Tag(bad));
                }
                public void NativeDespawnCannotBecomeACombatKill()
                {
                    var end = typeof(NativeEnemy).GetMethod("EntityEnded", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var unloaded = new NativeEnemy { SeenAlive = true, Depleted = true };
                    end.Invoke(unloaded, new object[] { null, UE.Engine.EEndPlayReason.RemovedFromWorld });
                    ModAssert.False(unloaded.Dead);
                    var unseen = new NativeEnemy { SeenAlive = false, Depleted = true };
                    end.Invoke(unseen, new object[] { null, UE.Engine.EEndPlayReason.Destroyed });
                    ModAssert.False(unseen.Dead);
                    var notDepleted = new NativeEnemy { SeenAlive = true, Depleted = false };
                    end.Invoke(notDepleted, new object[] { null, UE.Engine.EEndPlayReason.Destroyed });
                    ModAssert.False(notDepleted.Dead);
                    int events = 0;
                    var killed = new NativeEnemy { SeenAlive = true, Depleted = true };
                    killed.Died += () => events++;
                    end.Invoke(killed, new object[] { null, UE.Engine.EEndPlayReason.Destroyed });
                    end.Invoke(killed, new object[] { null, UE.Engine.EEndPlayReason.Destroyed });
                    ModAssert.True(killed.Dead); ModAssert.Equal(1, events);
                }
                public void InputsRejectReplayAndImpossibleMovement()
                {
                    ModAssert.True(CombatWire.Input("run", "term", "run|term|12|1|0|1|0", 11));
                    ModAssert.False(CombatWire.Input("run", "term", "run|term|12|1|0|1|0", 12));
                    ModAssert.False(CombatWire.Input("run", "term", "old|term|13|1|0|1|0", 12));
                    ModAssert.False(CombatWire.Input("run", "term", "run|old-term|13|1|0|1|0", 12));
                    ModAssert.False(CombatWire.Input("run", "term", "run|term|13|100|0|1|0", 12));
                    ModAssert.False(CombatWire.Input("run", "term", "run|term|13|0|0|yes|0", 12));
                }
                public void RewardTokensDoNotIssueAnotherGrant()
                {
                    var ledger = new InventoryRewardLedger();
                    ledger.TestJournal(new InventoryRewardJournal { Attempted = new System.Collections.Generic.List<string> { "attempt" }, Observed = new System.Collections.Generic.List<string> { "observed" } });
                    var first = ledger.Request("new", "Items.Example");
                    ModAssert.True(first == ledger.Request("new", "Items.Example"));
                    ModAssert.True(ledger.Request("new", "Items.Other") == null);
                    ModAssert.True(ledger.Request("attempt", "Items.Example").Status == InventoryRewardStatus.Unconfirmed);
                    ModAssert.True(ledger.Request("observed", "Items.Example").Status == InventoryRewardStatus.InventoryObserved);
                }
                public void PathsStayInModContent()
                {
                    ModAssert.True(Maps.ContentName("zones/arena_1"));
                    foreach (var path in new[] { "../arena", "/Game/X", "http://bad", "x//y", "x/", "x\\y" })
                        ModAssert.False(Maps.ContentName(path));
                }
            }
            """);
        try
        {
            var results = TestCommand.RunTests(Directory.GetFiles(Path.Combine(root, "sdk/NeoRune.Sdk/src"), "*.cs").Append(path).ToList(), Path.Combine(root, "artifacts/sdk/ref"), out var errors);
            Assert.Empty(errors); Assert.Equal(7, results.Count);
            Assert.All(results, result => Assert.True(result.Passed, result.Name + ": " + result.Message));
        }
        finally { File.Delete(path); }
    }
}
