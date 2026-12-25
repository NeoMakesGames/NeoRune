using NeoRune;
using UE.CoreUObject;
using UE.Engine;

namespace AssetInteropDemo;

[Asset("/Game/Mods/AssetInteropShared/BPI_Greeter")]
public interface IGreeter
{
    string Greet(string who);
    int Count() => 0;
}

[Asset("/Game/Mods/AssetInteropShared/S_Point", Guid = "0123456789ABCDEF0011223344556677")]
public struct Point
{
    [UName("X_2_0123456789ABCDEF0011223344556677")] public int X;
    public int Y;
}

[Asset("/Game/Mods/AssetInteropShared/E_Mood")]
public enum Mood { Happy, Grumpy, Sleepy = 5 }

[Asset("/Game/Mods/AssetInteropShared/BP_Greeter")]
public class Greeter : AActor, IGreeter
{
    public string Greet(string who) => "hello " + who;
    public int Count() => 7;
}

public class MathLib : UBlueprintFunctionLibrary
{
    public static int Twice(int x) => x * 2;
    public static int Quad(int x) => Twice(Twice(x));
}

public class Animal : AActor
{
    public virtual string Sound() => "...";
}

public class Dog : Animal
{
    public override string Sound() => "woof " + base.Sound();
}

/// <summary>NeoRune 1.6 check: everything runs when a level starts; the result is a toast and "[interop]" lines in the log.</summary>
public class ModActor : AActor, IModSettings
{
    int none = 41;
    Point point;
    Mood mood = Mood.Sleepy;
    int passed;
    int failed;

    protected override void ReceiveBeginPlay()
    {
        Log.Write($"[interop] ===== level {World.LevelName(this)}");
        Timer.Start(this, nameof(Run), 2f, false);
    }

    void Check(string what, bool ok, string detail)
    {
        if (ok) passed++; else failed++;
        Log.Write($"[interop] {(ok ? "PASS" : "FAIL")} {what}: {detail}");
    }

    void Run()
    {
        // A field called none.
        none++;
        Check("field called none", none == 42, $"{none}");

        // Interface tests against the game's (Blueprint Loader's) interface and one of the mod's: no corruption.
        UObject self = this;
        bool settings = self is IModSettings;
        Check("this is IModSettings", settings, $"{settings}");
        var greeter = World.Spawn(this, Unreal.ClassOf<Greeter>(), new FVector()) as Greeter;
        UObject? g = greeter;
        bool isGreeter = g is IGreeter;
        bool selfIsGreeter = self is IGreeter;
        Check("interface tests", isGreeter && !selfIsGreeter, $"greeter {isGreeter}, ModActor {selfIsGreeter}");
        if (g is IGreeter gi) Check("interface call", gi.Greet("you") == "hello you" && gi.Count() == 7, $"{gi.Greet("you")} {gi.Count()}");
        else Check("interface call", false, "no greeter");
        IGreeter? viaCast = self as IGreeter;
        Check("as IGreeter on a non-greeter", viaCast == null, $"{viaCast == null}");
        // The object is still fine after the tests (they used to write past the variable).
        Check("this still works", UKismetSystemLibrary.IsValid(this) && none == 42, World.LevelName(this));

        // [Asset] paths: loaded by path, as another mod would.
        var byPath = UKismetSystemLibrary.LoadClassAsset_Blocking(UKismetSystemLibrary.Conv_SoftClassPathToSoftClassRef(
            UKismetSystemLibrary.MakeSoftClassPath("/Game/Mods/AssetInteropShared/BP_Greeter.BP_Greeter_C")));
        Check("class at its path", byPath != null, byPath != null ? UKismetSystemLibrary.GetClassDisplayName(byPath) : "not found");
        var bpi = UKismetSystemLibrary.LoadClassAsset_Blocking(UKismetSystemLibrary.Conv_SoftClassPathToSoftClassRef(
            UKismetSystemLibrary.MakeSoftClassPath("/Game/Mods/AssetInteropShared/BPI_Greeter.BPI_Greeter_C")));
        Check("interface at its path", bpi != null, bpi != null ? UKismetSystemLibrary.GetClassDisplayName(bpi) : "not found");

        // The struct and the enum.
        point.X = 3; point.Y = 4;
        Check("struct", point.X + point.Y == 7, $"{point.X},{point.Y}");
        Check("enum", mood == Mood.Sleepy && (int)mood == 5, $"{(int)mood}");
        mood = Mood.Grumpy;
        Check("enum set", mood == Mood.Grumpy, $"{(int)mood}");

        // Function library.
        int q = MathLib.Quad(3);
        Check("function library", q == 12, $"{q}");

        // base.X() runs the base's body.
        var dog = World.Spawn(this, Unreal.ClassOf<Dog>(), new FVector()) as Dog;
        var sound = dog != null ? dog.Sound() : "no dog";
        Check("base call", sound == "woof ...", sound);
        dog?.K2_DestroyActor();
        greeter?.K2_DestroyActor();

        var text = failed == 0 ? $"NR16: all {passed} checks passed" : $"NR16: {failed} of {passed + failed} checks FAILED (F10... see the log)";
        Log.Write($"[interop] {text}");
        GameUI.Toast(this, text, 8f);
    }
}
