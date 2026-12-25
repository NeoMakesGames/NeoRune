# C# subset

Mods are compiled to Unreal's Blueprint bytecode, not run on .NET. NeoRune therefore supports the part of C# that maps cleanly onto Blueprints. Anything else is a **build error**. Most are also flagged in the editor while you type (`NR1xxx`), and the compiler reports the rest with file and line (`NR0001`). Nothing unsupported silently compiles.

## Type mapping

| C# | Unreal | Notes |
|---|---|---|
| `bool` | `bool` | |
| `byte`, `sbyte` | `uint8`, `int8` | |
| `short`, `ushort` | `int16`, `uint16` | storage only, no arithmetic |
| `int`, `uint` | `int32`, `uint32` | `uint` storage only |
| `long`, `ulong` | `int64`, `uint64` | `ulong`: storage, `==`/`!=` and `(ulong)` casts from `long` (same bits) only |
| `float` | `float` | math runs in `double`, like Blueprints |
| `double` | `double` | |
| `string` | `FString` | |
| `NeoRune.FName` / `NeoRune.FText` | `FName` / `FText` | implicit conversion from `string` |
| game class (`AActor`, `UObject`...) | object reference | nullable |
| your class deriving from a game class | Blueprint class in your mod | |
| your struct | user-defined struct in your mod | fields and auto-properties are stored; methods, computed properties and constructors work too |
| game struct (`FVector`...) | `UStruct` | value type |
| game enum | `UEnum` | |
| your own enum | its underlying integer (`int`, or `byte` with `enum E : byte`) | no `UEnum` is generated; `ToString()` and `$"{e}"` give the number |
| `NeoRune.TSubclassOf<T>` | `TSubclassOf<T>` / class reference | covariant: `TSubclassOf<ACharacter>` → `TSubclassOf<AActor>` |
| `NeoRune.TSoftObjectPtr<T>`, `TSoftClassPtr<T>` | soft references | |
| `NeoRune.TWeakObjectPtr<T>` | weak reference | `.Get()` |
| `List<T>` | `TArray<T>` | copied when assigned or read from a game property; passed by reference to your own methods, like C# |
| `Dictionary<K,V>` | `TMap<K,V>` | as `List<T>` |
| `HashSet<T>` | `TSet<T>` | as `List<T>` |
| `T[]` | `TArray<T>` | one dimension; `new[] { ... }`, `new T[n]`, `a[i]`, `Length` |
| `IEnumerable<T>`, `IReadOnlyList<T>` | `TArray<T>` | LINQ results and sequence parameters (a `HashSet` passed as one is copied) |
| game delegate types | Unreal delegates | bind methods of your class |

## Supported

**Declarations**
- Classes deriving from game classes; `abstract` base classes (merged into their subclasses).
- Instance fields, `const` fields, auto-properties.
- Properties with bodies (`int X { get => ...; set { ... } }`, `bool Alive => hp > 0;`): compiled as `get_X`/`set_X` functions, including `+=` and `++` on them.
- Methods: instance and `static`, parameters, `out`/`ref` parameters, return values, overloads, expression bodies.
- **Static fields and static auto-properties** (`static int loads;`, also in `static class`es): one value for the whole game session, kept across levels (see below).
- **Methods, computed properties and constructors in your structs** (`public void Move(int by) { X += by; }`, `public int Sum => X + Y;`, `new Point(1, 2)`). Calling a method on a field or local changes that variable, like C#.
- **Coroutines**: methods returning `IEnumerator` with `yield return Coroutine.Wait(seconds)` (see below).
- Overriding game events (`override void ReceiveBeginPlay()`), calling `base.` implementations (of game events and of your own classes' methods).
- Your own interfaces: Blueprint interfaces (methods only; a default body makes a method optional). `x is IFoo`, `x as IFoo` and calls through them work on any object.
- Blueprint function libraries: public static methods of a class deriving from `UBlueprintFunctionLibrary`.
- Field initializers on actor classes (they run at the start of `ReceiveBeginPlay`).

**Statements**
- Locals (`var` and explicit), assignments, compound assignments, `++`/`--`.
- `if`/`else`, `while`, `do`/`while`, `for`, `break`, `continue`, `return`.
- `foreach` over `List<T>`, `HashSet<T>` and `Dictionary<K,V>` (`var pair` with `pair.Key`/`pair.Value`, or `var (key, value)`), and over `map.Keys`/`map.Values`. Sets and maps are copied before the loop, so changing them inside the loop is allowed.
- `switch` statements on integers, enums, strings and names, with pattern labels (`case > 10:`, `case var x when x > 0:`).
- `yield return Coroutine.Wait(seconds)`, `yield return null` and `yield break` in coroutines.

**Expressions**
- Arithmetic, comparison, logical (`&&`, `||` short-circuit), bitwise operators on integers, including shifts (`<<`, `>>` on `int` and `long`; not `>>>`).
- `?:`, `??`, `?.`, `is T x`, `is not T x`, `is null`, `as`, casts.
- `switch` expressions with constant, relational (`< 0`), `and`/`or`/`not`, type, `var` and `_` patterns and `when` guards. No match gives the default value.
- String concatenation and interpolation (`$"..."`, with number formats `0`, `0.0`, `0.##`, `F2`, `N0`), `nameof`.
- `new` for structs and collections, with object/collection initializers; `default`.
- Calls to game functions (static and instance), your methods, SDK helpers.
- `Math.Abs/Min/Max/Clamp/Sqrt/Sin/Cos/Tan/Pow/Floor/Ceiling/Round/Truncate/Exp/Log/Atan2`.
- `string` members: `Length`, `Contains`, `StartsWith`, `EndsWith`, `ToUpper`, `ToLower`, `Trim`, `TrimStart`, `TrimEnd`, `Substring`, `IndexOf`, `LastIndexOf`, `Replace`, `Split`, `PadLeft`, `PadRight`, `Equals`, `string.Join`, `string.Format` (constant format), `string.Concat`, `string.IsNullOrEmpty`, `string.IsNullOrWhiteSpace`, `ToString()` on numbers, bools, names, text, objects, vectors and rotators. `StringComparison.OrdinalIgnoreCase` (and the other `IgnoreCase` values) works on `Equals`, `Contains`, `StartsWith`, `EndsWith`, `IndexOf` and `Replace`; a `char` constant (`','`) works wherever a one-character string does.
- `int.Parse`, `long.Parse`, `double.Parse`, `float.Parse` and their `TryParse` (`if (int.TryParse(text, out var n))`). Unreal reads the leading number: `Parse` gives 0 for text that isn't a number.
- **LINQ** over lists, arrays and sets: `Where`, `Select`, `Any`, `All`, `Count`, `First`/`FirstOrDefault`, `Last`/`LastOrDefault`, `ElementAt`, `Contains`, `Sum`, `Average`, `Min`, `Max`, `OrderBy`, `OrderByDescending`, `Distinct`, `Skip`, `Take`, `Reverse`, `ToList`, `ToArray`, `Enumerable.Range` (see below).
- Delegates: `event += Method`, `-= Method`, method groups as delegate arguments, and lambdas that don't capture locals (`button.OnClicked += () => clicks++;`).
- Events in your classes (`public event TimerEvent Changed;`, with a game event type), raised with `Changed()` or `Changed?.Invoke()`.
- Local functions (compiled as functions of the class; they can't capture the enclosing method's locals either).

## Not supported (and what to do instead)

| Feature | Rule | Instead |
|---|---|---|
| `try`/`catch`/`throw` | NR1001 | Check values (`if (x == null) return;`). |
| Lambdas and local functions that use the enclosing method's locals or parameters | NR1002 | Store the value in a field first. Lambdas that only use fields and their own parameters work (as event handlers and delegate arguments), and so do local functions. |
| `async`/`await`, `Task`, `Thread.Sleep`, Blueprint `Delay` | NR1003 | A coroutine (`yield return Coroutine.Wait(seconds)`), or `NeoRune.Timer.Start(this, nameof(Method), seconds, loop)`. |
| LINQ methods not in the list above (`GroupBy`, `Aggregate`, `ThenBy`, `SelectMany`...), query syntax (`from x in ...`), LINQ over a `Dictionary` | NR1004 | `foreach` loops; method syntax for the supported ones. |
| Calling AngelScript functions that return a value or have out parameters | NR1006 | They're called through a delegate, which brings nothing back. Read the value from a property. (AngelScript functions that return nothing can be called.) |
| Generic methods in mod code | NR1007 | Write separate methods. |
| `goto`, `lock`, `using`, `unsafe`, `fixed` | NR1008 | |
| `typeof(T)` | NR1009 | `Unreal.ClassOf<T>()`. |
| Types with no Unreal equivalent (`object`, `Func<>`, `Task`, multi-dimensional arrays, BCL classes) | NR1010 | Use the mapped types above. |
| Your own delegate types | NR0001 | Use game types, or classes deriving from `UObject`/`USaveGame`. (Your own structs and enums work since 0.2, interfaces since 1.6.) |
| Properties, events or static members in your own interfaces | NR0001 | Methods only (Blueprint interfaces have only functions). |
| A struct constructor without parameters, `: this(...)` constructor initializers | NR0001 | `new Point()` is the default value; set fields with an object initializer. |
| A property mixing an auto-accessor with a body (`{ get; set { ... } }`), indexers on your classes | NR0001 | Give both accessors bodies with a backing field, or use methods. |
| `KeyValuePair` outside a `foreach` over a `Dictionary` | NR0001 | Use `pair.Key`/`pair.Value` inside the loop, or pass the key and value separately. |
| Field initializers on non-actor classes | NR0001 | Set values after creating the object. Collection `= new()` and `= null!` are fine (they are the default). |
| Exceptions from .NET semantics | | No `NullReferenceException`: calling a method on `null` does nothing and returns the default value. Integer overflow wraps. Division by zero returns 0. |

## LINQ

LINQ runs right away as plain loops: there are no iterator objects and nothing is lazy. `xs.Where(...)` builds a new list
when that line runs, so it's as fast as the `foreach` you'd write by hand, and changing `xs` afterwards doesn't change the
result. The lambdas are copied into the loop, so unlike other lambdas they may use the method's locals:

```csharp
int min = settings.MinLevel;
var names = items.Where(i => i.Level >= min).OrderByDescending(i => i.Level).Select(i => i.Name).Take(5).ToList();
```

Each lambda must be a single expression (`x => ...`). `First`, `Last`, `Min`, `Max` and `Average` on an empty list give
the default value (0, `null`, `""`) instead of throwing. `OrderBy` keeps equal keys in their order; it suits lists of up to a
few hundred items. Strings can't be sort keys (Unreal has no string ordering function): sort by a number instead.

## Coroutines

A coroutine is a method of your class returning `System.Collections.IEnumerator`. Each `yield return` pauses it:

```csharp
using System.Collections;

IEnumerator Countdown(int from)
{
    for (int i = from; i > 0; i--)
    {
        Log.Write($"{i}...");
        yield return Coroutine.Wait(1f);   // one second of game time
    }
    Log.Write("Go!");
}

protected override void ReceiveBeginPlay() => Coroutine.Start(Countdown(3));
```

- `yield return Coroutine.Wait(seconds)` continues after that much game time (it stops while the game is paused);
  `yield return null` continues on the next frame; `yield break` ends it.
- `Coroutine.Start(Countdown(3))` runs it up to its first `yield` right away. Starting it again while it runs restarts it.
  `Coroutine.Stop(Countdown(0))` stops it and `Coroutine.IsRunning(Countdown(0))` tells whether it runs (the arguments
  are ignored there).
- Nothing runs while a coroutine waits: each step is a game timer.
- A coroutine's locals and parameters are fields of the class behind the scenes, so each coroutine runs once at a time per
  object, and it ends with its object (the `ModActor` ends with the level).

## Static fields

Static fields and static auto-properties keep one value for the **whole game session**: unlike the fields of `ModActor`,
they survive level changes. They live on `ModActor`'s class default object (the template Unreal keeps for each class).
Their initializers (`static int loads = 10;`) run once, at the first `ReceiveBeginPlay` of `ModActor`.

```csharp
public class ModActor : AActor
{
    static int levelsLoaded;
    protected override void ReceiveBeginPlay() => Log.Write($"level {++levelsLoaded} this session");
}
```

They aren't saved when the game closes (use `Settings` or a save game for that). Don't keep actors or widgets in them
across levels: those are destroyed with the level.

## Semantics that differ from .NET

- **Collections are values.** `var b = a;` copies the list/map/set (Unreal semantics).
- **Only objects can be null.** Lists, maps, sets, strings and structs are values: `x == null` and `x is null` are `false`, and `x ?? fallback` is `x`. So `obj?.GetItems() ?? new List<T>()` gives the list, or an empty one when `obj` is null. Weak references: use `.Get() == null`.
- **Null objects don't throw.** Calls on a `null` object are skipped and return default values, like Blueprints.
- **Each level load starts fresh.** Blueprint Loader creates a new `ModActor` per level, so instance fields reset. Static fields don't.
- **`float` math is done in `double`** and converted back, as in Blueprints since UE5.
- **Strings compare case-sensitively** with `==` (`EqualEqual_StrStr`).
