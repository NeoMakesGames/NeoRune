using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    /// <summary>Common lookups in the current level.</summary>
    public static class World
    {
        /// <summary>The first local player's pawn (null in menus without a character). In local co-op this is player 1 only: use <see cref="Players"/> for everyone on this screen.</summary>
        public static APawn? Player(UObject context) => UGameplayStatics.GetPlayerPawn(context, 0);

        /// <summary>The pawns of all players on this screen: one normally, more in local co-op, none in menus without a character. Players of other games in online co-op aren't included. Players can join and leave, so call it again rather than keeping the list.</summary>
        public static List<APawn> Players(UObject context)
        {
            var pawns = new List<APawn>();
            var game = UGameplayStatics.GetGameInstance(context);
            if (game == null) return pawns;
            foreach (var player in game.LocalPlayers)
            {
                var pawn = player?.PlayerController?.K2_GetPawn();
                if (pawn != null) pawns.Add(pawn);
            }
            return pawns;
        }

        /// <summary>The first local player's controller (player 1 in local co-op).</summary>
        public static APlayerController? PlayerController(UObject context) => UGameplayStatics.GetPlayerController(context, 0);

        /// <summary>Name of the current level, e.g. "Menu_Spicewood".</summary>
        public static string LevelName(UObject context) => UGameplayStatics.GetCurrentLevelName(context, true);

        /// <summary>Seconds since the level started, unaffected by pause.</summary>
        public static double RealTime(UObject context) => UGameplayStatics.GetRealTimeSeconds(context);

        /// <summary>All actors of a class in the level.</summary>
        public static List<AActor> FindAll(UObject context, TSubclassOf<AActor> actorClass)
        {
            UGameplayStatics.GetAllActorsOfClass(context, actorClass, out var actors);
            return actors;
        }

        /// <summary>Spawns an actor of the given class at a location.</summary>
        public static AActor? Spawn(UObject context, TSubclassOf<AActor> actorClass, FVector location)
        {
            var transform = UKismetMathLibrary.MakeTransform(location, new FRotator(), new FVector { X = 1, Y = 1, Z = 1 });
            var actor = UGameplayStatics.BeginDeferredActorSpawnFromClass(context, actorClass, transform, ESpawnActorCollisionHandlingMethod.AlwaysSpawn, null, ESpawnActorScaleMethod.MultiplyWithRoot);
            if (actor == null) return null;
            return UGameplayStatics.FinishSpawningActor(actor, transform, ESpawnActorScaleMethod.MultiplyWithRoot);
        }
    }
}
