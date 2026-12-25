using System.Collections.Generic;
using UE.AkAudio;
using UE.AssetRegistry;
using UE.CoreUObject;
using UE.Engine;
using UE.GameplayTags;
using UE.MSAudioRuntime;

namespace NeoRune
{
    /// <summary>
    /// Sounds for mods. This game plays all of its sound through Wwise (it has no Unreal audio), so these do too.
    /// <code>
    /// ModSounds.PlayGame(this, "sfx_prop_gimmick_ButtonClick_Play");          // any of the game's ~4900 sounds, by name
    /// ModSounds.PlayGameAt(this, "sfx_prop_gimmicks_bridge_wood_drop_activate", location);
    /// var loop = ModSounds.PlayGameOn(this, "sfx_prop_brazier_gimmick_flameflutter_loop_Play", brazier);
    /// loop?.FadeOut(1.5f);
    /// ModSounds.LogGameSounds(this, "chatlog");                                // find names: logs the ones containing "chatlog"
    /// </code>
    /// Sounds follow the game's volume settings like its own.
    /// </summary>
    public static class ModSounds
    {
        /// <summary>One of the game's sound events by name (e.g. "sfx_prop_gimmick_ButtonClick_Play"), or null.</summary>
        public static UAkAudioEvent? GameEvent(UObject context, string name)
        {
            var index = GameSoundIndex.For(context);
            if (index == null) return null;
            if (!index.Events.TryGetValue(name.ToLower(), out var data)) { Log.Write($"ModSounds: the game has no sound named {name}"); return null; }
            return UAssetRegistryHelpers.GetAsset(data) as UAkAudioEvent;
        }

        /// <summary>Logs the names of the game's sounds that contain <paramref name="part"/> (all of them for "").</summary>
        public static void LogGameSounds(UObject context, string part)
        {
            var index = GameSoundIndex.For(context);
            if (index == null) return;
            var names = new List<string>();
            foreach (var pair in index.Events)
                if (part.Length == 0 || pair.Key.Contains(part.ToLower())) names.Add(pair.Value.AssetName.ToString());

            Log.Write($"ModSounds: {names.Count} game sounds{(part.Length > 0 ? $" containing \"{part}\"" : "")}:");
            foreach (var n in names) Log.Write($"  {n}");
        }

        /// <summary>Plays a game sound on the player (or in the menu, where there's no player). Null if the game has no sound by that name.</summary>
        public static ModSound? PlayGame(UObject context, string name) => Play(context, GameEvent(context, name));

        /// <summary>Plays a game sound at a place.</summary>
        public static ModSound? PlayGameAt(UObject context, string name, FVector location) => PlayAt(context, GameEvent(context, name), location);

        /// <summary>Plays a game sound on an actor: it follows the actor and stops when the actor goes.</summary>
        public static ModSound? PlayGameOn(UObject context, string name, AActor actor) => PlayOn(context, GameEvent(context, name), actor);

        /// <summary>
        /// One of the mod's own sounds from its Sounds folder ("click.wav", "music/theme.mp3"; the extension can be left
        /// out). The build turned it into a Wwise sound at /Game/Mods/&lt;Mod&gt;/Sounds/. Null if there's no such sound.
        /// </summary>
        public static UAkAudioEvent? FileEvent(UObject context, string file)
        {
            // The asset is named after the file without its extension (.wav, .mp3, .ogg...).
            int leafStart = file.LastIndexOf("/") + 1;
            int dot = file.LastIndexOf(".");
            var name = dot > leafStart ? file.Substring(0, dot) : file;
            var leaf = name.Substring(leafStart);
            var path = $"/Game/Mods/{Unreal.ModName}/Sounds/{name}.{leaf}";
            var e = UKismetSystemLibrary.LoadAsset_Blocking(UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef(UKismetSystemLibrary.MakeSoftObjectPath(path))) as UAkAudioEvent;
            if (e == null) Log.Write($"ModSounds: the mod has no sound {file} (put .wav, .mp3 or .ogg files in the Sounds folder next to the .csproj)");
            return e;
        }

        /// <summary>Plays one of the mod's sounds on the player (or in the menu).</summary>
        public static ModSound? PlayFile(UObject context, string file) => Play(context, FileEvent(context, file));

        /// <summary>Plays one of the mod's sounds at a place.</summary>
        public static ModSound? PlayFileAt(UObject context, string file, FVector location) => PlayAt(context, FileEvent(context, file), location);

        /// <summary>Plays one of the mod's sounds on an actor (it follows the actor).</summary>
        public static ModSound? PlayFileOn(UObject context, string file, AActor actor) => PlayOn(context, FileEvent(context, file), actor);

        /// <summary>Plays a sound event on the player (or at the origin in the menu).</summary>
        public static ModSound? Play(UObject context, UAkAudioEvent? e)
        {
            var pawn = World.Player(context);
            return pawn != null ? PlayOn(context, e, pawn) : PlayAt(context, e, new FVector());
        }

        public static ModSound? PlayAt(UObject context, UAkAudioEvent? e, FVector location)
        {
            if (e == null) return null;
            var sound = World.Spawn(context, Unreal.ClassOf<ModSound>(), location) as ModSound;
            if (sound == null) return null;
            // Wwise plays on an actor's root component: this actor has none until it gets one, at the place.
            sound.AddComponentByClass(Unreal.ClassOf<USceneComponent>(), false, new FTransform { Rotation = new FQuat { W = 1 }, Scale3D = new FVector { X = 1, Y = 1, Z = 1 } }, false);
            sound.K2_SetActorLocation(location, false, out _, true);
            return sound.Post(e, sound) ? sound : null;
        }

        public static ModSound? PlayOn(UObject context, UAkAudioEvent? e, AActor actor)
        {
            if (e == null) return null;
            var sound = World.Spawn(context, Unreal.ClassOf<ModSound>(), actor.K2_GetActorLocation()) as ModSound;
            if (sound == null) return null;
            return sound.Post(e, actor) ? sound : null;
        }
    }

    /// <summary>The game's sound events by lowercase name, read from the asset registry once per level (shared by all callers).</summary>
    public class GameSoundIndex : AActor
    {
        public Dictionary<string, FAssetData> Events = new Dictionary<string, FAssetData>();

        public static GameSoundIndex? For(UObject context)
        {
            UGameplayStatics.GetAllActorsOfClass(context, Unreal.ClassOf<GameSoundIndex>(), out var found);
            if (found.Count > 0 && found[0] is GameSoundIndex existing) return existing;
            var index = World.Spawn(context, Unreal.ClassOf<GameSoundIndex>(), new FVector()) as GameSoundIndex;
            if (index == null) return null;
            var registry = UAssetRegistryHelpers.GetAssetRegistry();
            if (registry == null) return index;
            registry.GetAssetsByClass(new FTopLevelAssetPath { PackageName = "/Script/AkAudio", AssetName = "AkAudioEvent" }, out var events, true);
            foreach (var e in events) index.Events[e.AssetName.ToString().ToLower()] = e;
            return index;
        }
    }

    /// <summary>A playing sound from <see cref="ModSounds"/>. It removes itself when the sound ends.</summary>
    public class ModSound : AActor
    {
        public UAkAudioEvent? Event;
        /// <summary>The actor the sound plays on (this one for sounds at a place).</summary>
        public AActor? Target;
        /// <summary>Wwise's id of this playback (0 if it didn't start).</summary>
        public int PlayingId;
        /// <summary>Raised when the sound ends (also when stopped).</summary>
        public event TimerEvent Finished;

        /// <summary>Retries left while the event's bank loads (Wwise refuses events whose bank isn't loaded yet).</summary>
        int retries;
        bool cancelled;

        /// <summary>Plays the event on <paramref name="target"/>. A sound whose bank isn't loaded starts once it is (up to 3 s later).</summary>
        public bool Post(UAkAudioEvent e, AActor target)
        {
            Event = e;
            Target = target;
            if (TryPost()) return true;
            // Not loaded yet (a sound the level doesn't use): load it and try again for a few seconds.
            e.LoadData();
            retries = 12;
            Timer.Start(this, nameof(Retry), 0.25f, false);
            return true;
        }

        bool TryPost()
        {
            if (Event == null || Target == null) return false;
            // The game's own audio layer first (what its gameplay code uses), then plain Wwise. Mask: end of event (bit 0).
            PlayingId = UMSAudioStatics.PostEvent(AkEvent: Event, Actor: Target, AudioCategory: new FGameplayTag(), PostEventCallback: OnGame, CallbackMask: 1, bStopWhenAttachedToDestroyed: true);
            if (PlayingId == 0) PlayingId = Event.PostOnActor(Target, OnWwise, 1, true);
            // A sound at a place: the game's own "at location" post (no end callback, so it can't raise Finished).
            if (PlayingId == 0 && Target == this) PlayingId = UMSAudioStatics.PostEventAtLocation(this, Event, new FGameplayTag(), K2_GetActorLocation(), new FRotator());
            return PlayingId != 0;
        }

        void OnGame(int playingId, EMSAudioCallbackType type) => Ended();

        void Retry()
        {
            if (cancelled || TryPost()) return;
            if (--retries > 0) { Timer.Start(this, nameof(Retry), 0.25f, false); return; }
            Log.Write($"ModSounds: {UKismetSystemLibrary.GetObjectName(Event)} didn't start (Wwise refused it)");
            K2_DestroyActor();
        }

        /// <summary>Whether it's playing (false while its bank is still loading, and after it ends).</summary>
        public bool IsPlaying => PlayingId != 0;

        /// <summary>Stops it now.</summary>
        public void Stop() => FadeOut(0f);

        /// <summary>Fades it out over <paramref name="seconds"/> and stops it.</summary>
        public void FadeOut(float seconds)
        {
            if (PlayingId == 0) { cancelled = true; K2_DestroyActor(); return; }
            UMSAudioStatics.ExecuteActionOnPlayingID(AkActionOnEventType.Stop, PlayingId, (int)(seconds * 1000), EAkCurveInterpolation.Linear);
        }

        void OnWwise(EAkCallbackType type, UAkCallbackInfo? info)
        {
            if (type == EAkCallbackType.EndOfEvent) Ended();
        }

        void Ended()
        {
            if (PlayingId == 0) return;
            PlayingId = 0;
            Finished();
            K2_DestroyActor();
        }
    }
}
