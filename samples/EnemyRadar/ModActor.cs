using System.Collections.Generic;
using NeoRune;
using UE.CoreUObject;
using UE.Dungeons;
using UE.Engine;
using UE.GameplayAbilities;
using UE.SpicewoodGAS;

namespace EnemyRadar;

/// <summary>
/// Every few seconds, logs how many enemies are near the player and which one is closest,
/// with its distance and health. Read the output with:  neorune log EnemyRadar
///
/// Shows: timers, finding actors, calling game functions, vectors, casting, game attributes (GAS), and logging.
/// </summary>
public class ModActor : AActor
{
    const float Interval = 3f;
    const double Range = 2500;          // Unreal units (cm)

    int scans;

    protected override void ReceiveBeginPlay()
    {
        Log.Clear();
        Log.Write($"EnemyRadar started in {World.LevelName(this)}");
        Timer.Start(this, nameof(Scan), Interval, loop: true);
    }

    void Scan()
    {
        var player = World.Player(this);
        if (player == null) return;     // menus have no player character
        scans++;

        var here = player.K2_GetActorLocation();
        int nearby = 0;
        ABaseCharacter? closest = null;
        double closestDistance = Range;

        // The game's own friend-or-foe check skips companions like your pet.
        if (player is not ABaseCharacter me) return;

        foreach (var actor in World.FindAll(this, Unreal.ClassOf<ABaseCharacter>()))
        {
            if (actor == player || actor is not ABaseCharacter character) continue;
            if (!me.IsHostileTowards(character)) continue;
            if (Health(character) <= 0) continue;   // already dead

            double distance = UKismetMathLibrary.Vector_Distance(here, character.K2_GetActorLocation());
            if (distance > Range) continue;
            nearby++;
            if (distance < closestDistance)
            {
                closestDistance = distance;
                closest = character;
            }
        }

        if (closest == null)
        {
            Log.Write($"[{scans}] no enemies within {Range / 100:0}m");
            return;
        }
        Log.Write($"[{scans}] {nearby} enemies nearby; closest: {UKismetSystemLibrary.GetObjectName(closest)} " +
                  $"at {closestDistance / 100:0.0}m with {Health(closest):0} health");
    }

    /// <summary>Current health from the creature's ATR_Health attribute set (0 if it has none).</summary>
    static double Health(ACharacter character)
    {
        var abilities = UAbilitySystemBlueprintLibrary.GetAbilitySystemComponent(character);
        if (abilities == null) return 0;
        foreach (var set in abilities.SpawnedAttributes)
            if (set is UATR_Health health) return health.Health.CurrentValue;
        return 0;
    }
}
