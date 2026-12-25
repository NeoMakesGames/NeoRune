using NeoRune;
using UE.CoreUObject;
using UE.Engine;

namespace SoundDemo;

/// <summary>
/// Sounds through the game's Wwise (they follow its volume sliders):
///   F6  the mod's own sound: Sounds/chime.wav (any .wav, .mp3, .ogg, .flac or .m4a in the Sounds folder works the same)
///   F7  one of the game's sounds, 5 m in front of you
///   F8  a looping game sound that follows you; F8 again fades it out
/// </summary>
public class ModActor : AActor
{
    KeyListener? chimeKey, aheadKey, loopKey;
    ModSound? loop;

    protected override void ReceiveBeginPlay()
    {
        chimeKey = Input.OnKey(this, "F6"); if (chimeKey != null) chimeKey.Pressed += Chime;
        aheadKey = Input.OnKey(this, "F7"); if (aheadKey != null) aheadKey.Pressed += Ahead;
        loopKey = Input.OnKey(this, "F8"); if (loopKey != null) loopKey.Pressed += ToggleLoop;
    }

    void Chime() => ModSounds.PlayFile(this, "chime.wav");

    void Ahead()
    {
        var pawn = World.Player(this);
        if (pawn == null) return;
        var forward = pawn.GetActorForwardVector();
        var at = pawn.K2_GetActorLocation();
        at.X += forward.X * 500; at.Y += forward.Y * 500;
        ModSounds.PlayGameAt(this, "sfx_prop_gimmicks_bridge_wood_rise_activate", at);
    }

    void ToggleLoop()
    {
        if (loop != null && UKismetSystemLibrary.IsValid(loop)) { loop.FadeOut(1.5f); loop = null; return; }
        var pawn = World.Player(this);
        if (pawn == null) return;
        loop = ModSounds.PlayGameOn(this, "sfx_prop_brazier_gimmick_flameflutter_loop_Play", pawn);
        if (loop != null) loop.Finished += LoopEnded;
    }

    void LoopEnded() => Log.Write("SoundDemo: the loop ended");
}
