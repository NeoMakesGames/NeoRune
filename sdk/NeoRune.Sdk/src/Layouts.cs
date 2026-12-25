using System.Collections.Generic;
using UE.CoreUObject;
using UE.Engine;

namespace NeoRune
{
    /// <summary>
    /// Models placed in the game's levels by JSON files in a <c>Layouts</c> folder next to the .csproj:
    /// <code>
    /// { "level": "Overworld", "props": [ { "model": "crate", "at": [1200, -340, 80], "yaw": 45, "scale": 1.5 } ] }
    /// </code>
    /// Call <see cref="Place"/> when a level starts (ReceiveBeginPlay). To find places, stand there and call
    /// <see cref="Here"/>: it puts the model at your feet and logs the line to paste into the file.
    /// </summary>
    public static class Layouts
    {
        /// <summary>Places the layouts' models that belong in this level. Returns how many it placed.</summary>
        public static int Place(UObject context)
        {
            var path = $"/Game/Mods/{Unreal.ModName}/Layouts/Layouts.Layouts";
            var data = UKismetSystemLibrary.LoadAsset_Blocking(UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef(UKismetSystemLibrary.MakeSoftObjectPath(path))) as LayoutData;
            if (data == null) { Log.Write("Layouts: the mod has no layouts (put .json files in the Layouts folder next to the .csproj)"); return 0; }
            int count = data.Models.Count;
            if (data.Levels.Count != count || data.Locations.Count != count || data.Rotations.Count != count || data.Scales.Count != count || data.Solid.Count != count)
            {
                Log.Write("Layouts: inconsistent layout data; no models placed");
                return 0;
            }
            var level = World.LevelName(context).ToLower();
            int placed = 0;
            for (int i = 0; i < data.Models.Count; i++)
            {
                var wanted = data.Levels[i].ToLower();
                if (wanted != "*" && wanted != level) continue;
                var r = data.Rotations[i];
                var at = UKismetMathLibrary.MakeTransform(data.Locations[i], new FRotator { Pitch = r.X, Yaw = r.Y, Roll = r.Z }, data.Scales[i]);
                if (Models.Place(context, data.Models[i], at, data.Solid[i] == 1) >= 0) placed++;
            }
            Log.Write($"Layouts: placed {placed} models in {World.LevelName(context)}");
            return placed;
        }

        /// <summary>
        /// Puts a model where the player stands, facing the way they face, and logs the layout line for it (level,
        /// position at their feet, yaw) to paste into a Layouts file.
        /// </summary>
        public static void Here(UObject context, string model)
        {
            var pawn = World.Player(context);
            if (pawn == null) return;
            var at = pawn.K2_GetActorLocation();
            if (pawn is ACharacter character && character.CapsuleComponent != null) at.Z -= character.CapsuleComponent.GetScaledCapsuleHalfHeight();
            double yaw = pawn.K2_GetActorRotation().Yaw;
            Models.Place(context, model, at, new FRotator { Yaw = yaw }, 1, false);   // not solid: you stand in it
            var line = "{ \"model\": \"" + model + "\", \"at\": [" + (int)at.X + ", " + (int)at.Y + ", " + (int)at.Z + "], \"yaw\": " + (int)yaw + " },";
            Log.Write($"Layouts: in level \"{World.LevelName(context)}\": {line}");
            GameUI.Toast(context, $"{model} placed here; its layout line is in the log", 4f);
        }
    }

    /// <summary>Every model the mod's layouts place (made by the build from the Layouts folder).</summary>
    public class LayoutData : UObject
    {
        public List<string> Levels;
        public List<string> Models;
        public List<FVector> Locations;
        /// <summary>Pitch, yaw and roll in degrees.</summary>
        public List<FVector> Rotations;
        public List<FVector> Scales;
        /// <summary>1 = solid, 0 = not.</summary>
        public List<int> Solid;
    }
}
