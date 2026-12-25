using System;
using System.Collections.Generic;
using NeoRune;
using UE.Engine;

namespace HelloNeoRune;

public enum Mood { Calm, Happy = 5, Excited }

/// <summary>A struct of the mod: becomes an Unreal struct (data only, no methods).</summary>
public struct Pet
{
    public string Name;
    public int Age;
    public Mood Mood;
}

/// <summary>
/// A tour of the C# NeoRune supports. Nothing shows in the game: everything goes to the log.
/// Reach the main menu, then run "neorune log HelloNeoRune". (For a mod you can see on screen, see HelloScreen.)
/// </summary>
public class ModActor : AActor
{
    int counter = 41;
    List<Pet> pets = new();

    /// <summary>A property with a body: compiled as a get_Oldest function.</summary>
    string Oldest
    {
        get
        {
            var best = new Pet();
            foreach (var p in pets) if (p.Age > best.Age) best = p;
            return best.Name;
        }
    }

    protected override void ReceiveBeginPlay()
    {
        Log.Clear();
        counter++;
        Log.Write($"counter={counter}");

        int sum = 0;
        for (int i = 1; i <= 10; i++) sum += i;
        Log.Write("sum=" + sum);

        var list = new List<int> { 3, 4 };
        list.Add(5);
        int total = 0;
        foreach (var x in list) total += x;
        Log.Write($"list count={list.Count} total={total} second={list[1]}");

        var ages = new Dictionary<string, int>();
        ages.Add("Ana", 31);
        ages.Add("Bo", 27);
        foreach (var (name, age) in ages) Log.Write($"{name} is {age}");

        pets.Add(new Pet { Name = "Rex", Age = 3, Mood = Mood.Happy });
        pets.Add(new Pet { Name = "Tom", Age = 7, Mood = Mood.Excited });
        foreach (var p in pets) Log.Write($"{p.Name}: age {p.Age}, mood {(int)p.Mood}{(p.Mood == Mood.Excited ? " (excited)" : "")}");
        Log.Write($"oldest={Oldest} doubled={Double(21)}");
        int Double(int x) => x * 2;

        Log.Write($"level={World.LevelName(this)}");
        var pawn = World.Player(this);
        Log.Write(pawn != null ? $"pawn={UKismetSystemLibrary.GetObjectName(pawn)}" : "no pawn");
        Log.Write($"half={Half(7.0)} max={Math.Max(3, 9)} even={(IsEven(10) ? "yes" : "no")}");

        Timer.Start(this, nameof(OnTimer), 2f, loop: false);
    }

    void OnTimer() => Log.Write("timer fired");

    double Half(double v) => v / 2;

    static bool IsEven(int n) => n % 2 == 0;
}
