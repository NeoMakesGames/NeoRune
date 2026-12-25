# Writing mods

A NeoRune mod is ordinary C#. You write classes that derive from game classes, override game events and call game functions. NeoRune compiles them into the same Blueprint bytecode the game's own Blueprints use, so the game sees a normal Blueprint mod.

- [How a mod runs](#how-a-mod-runs)
- [The game API](#the-game-api)
- [Events](#events)
- [Calling game functions](#calling-game-functions)
- [Properties](#properties)
- [Objects, casts and null](#objects-casts-and-null)
- [Structs](#structs)
- [Enums](#enums)
- [Strings, names and text](#strings-names-and-text)
- [Collections](#collections)
- [Your own methods and fields](#your-own-methods-and-fields)
- [Timers](#timers)
- [Delegates (game events)](#delegates-game-events)
- [Assets and data tables](#assets-and-data-tables)
- [Saving data](#saving-data)
- [More than one class](#more-than-one-class)
- [Web requests](#web-requests)
- [The Mods tab: mod info and a settings page](#the-mods-tab-mod-info-and-a-settings-page)
- [Settings (no config files)](#settings-no-config-files)
- [Sharing code between mods](#sharing-code-between-mods)
- [UI: adding widgets](#ui-adding-widgets)
- [AngelScript classes](#angelscript-classes)
- [Pictures](#pictures)

## How a mod runs

Blueprint Loader looks in `Paks\~mods` for mods and spawns each mod's `ModActor` **every time a level loads** (main menu, hub, missions). Your mod therefore needs:

- a class named `ModActor`,
- deriving from `AActor` (directly or through your own abstract base class).

Each level load gives you a fresh `ModActor`, so fields start from their initial values again. Use [a save file](#saving-data) for anything that must survive level changes.

Mods only run on the local player's game. Nothing is sent to other players. In local co-op several players share that one game and your one `ModActor`: see [Local co-op](#local-co-op).

Every NeoRune mod also shows a faint **"N NeoRune mods loaded"** at the bottom right of the main menu, counting the NeoRune mods installed (built with 0.4.1 or newer; older ones aren't counted). It appears once, however many there are, and sits under the game's UI. NeoRune adds it to the start of `ModActor.ReceiveBeginPlay`; you don't write any code for it.

## The game API

The SDK ships C# bindings for every class, struct, enum and function that Unreal's reflection system exposes in the game: about 18,000 types. They are generated from the game itself, so they match the installed version.

Types follow Unreal's C++ naming, with one namespace per Unreal module:

| Unreal | C# |
|---|---|
| `/Script/Engine.Actor` | `UE.Engine.AActor` (actors get `A`) |
| `/Script/Engine.GameplayStatics` | `UE.Engine.UGameplayStatics` (other classes get `U`) |
| `/Script/CoreUObject.Vector` | `UE.CoreUObject.FVector` (structs get `F`) |
| `/Script/Engine.ECollisionChannel` | `UE.Engine.ECollisionChannel` |
| `/Script/SWCoreGameplay.*` | `UE.SWCoreGameplay.*` (game modules too) |

Useful namespaces: `UE.Engine` (actors, gameplay statics, math/string/system libraries), `UE.CoreUObject` (`UObject`, `FVector`, `FRotator`...), `UE.UMG` (widgets), `UE.GameplayTags`, `UE.GameplayAbilities`, and the game's own `UE.SWCoreGameplay`, `UE.InventorySystem`, `UE.SpicewoodGAS`, `UE.Dungeons`, `UE.Angelscript`.

Use your editor's autocomplete and "go to definition" to explore. Every member carries its Unreal name and type in an attribute, which is what the compiler uses.

## Events

Game events are `virtual` methods on the bindings. Override them:

```csharp
public class ModActor : AActor
{
    protected override void ReceiveBeginPlay() { /* level loaded */ }

    public override void ReceiveTick(float DeltaSeconds) { /* every frame */ }

    protected override void ReceiveEndPlay(EEndPlayReason EndPlayReason) { /* level unloading */ }
}
```

Overriding `ReceiveTick` enables ticking automatically. Ticking runs every frame, so prefer [timers](#timers) for anything that doesn't need it.

Call the parent implementation with `base.ReceiveBeginPlay()` if a game class needs it. The engine's own events are empty, so you normally don't.

## Calling game functions

Static functions (Unreal's function libraries) are called on the class:

```csharp
var pawn = UGameplayStatics.GetPlayerPawn(this, 0);   // player 1 only, see "Local co-op" below
UGameplayStatics.SetGlobalTimeDilation(this, 0.5f);   // slow motion
double t = UGameplayStatics.GetRealTimeSeconds(this);
```

Many functions take a `WorldContextObject`. Pass `this`.

Instance functions are called on objects:

```csharp
var location = pawn.K2_GetActorLocation();
pawn.SetActorHiddenInGame(true);
```

`out` and `ref` parameters work as in C#. Use `out var`, or `out _` to ignore one:

```csharp
UGameplayStatics.GetAllActorsOfClass(this, Unreal.ClassOf<APawn>(), out var pawns);
```

Parameters with default values in C++ have no defaults in the bindings, so pass every argument.

### Local co-op

In local co-op every player on the screen is a local player of the same game. `UGameplayStatics.GetPlayerPawn(this, 0)` and `World.Player(this)` are always player 1, so a mod that only uses them does nothing for player 2. To do something for everyone on the screen, go through `World.Players`:

```csharp
foreach (var pawn in World.Players(this))
    Log.Write(UKismetSystemLibrary.GetObjectName(pawn));
```

- Players can join and leave while a level runs, so ask for the list when you need it instead of keeping it from `ReceiveBeginPlay`.
- Keep what your mod remembers (a held key, a chosen item) per player, not in one field for all of them.
- When code reacts to one player's menu, use that player: a widget's `GetOwningPlayerPawn()` is the player it belongs to.

## Properties

Game properties are C# properties. You can read and write them, including ones Blueprints normally can't see:

```csharp
float speed = character.CharacterMovement.MaxWalkSpeed;
character.CharacterMovement.MaxWalkSpeed = speed * 2;
```

## Objects, casts and null

Objects are references and can be `null`. Casting uses `is`/`as` and never throws: a failed cast gives `null`.

```csharp
if (pawn is ACharacter character) { ... }
var box = widget.GetParent() as UVerticalBox;
if (box == null) return;
box?.ClearChildren();                       // ?. works too
```

Get a class object with `Unreal.ClassOf<T>()`. It returns a `TSubclassOf<T>`, which converts to `TSubclassOf<TBase>` like in Unreal:

```csharp
var save = UGameplayStatics.CreateSaveGameObject(Unreal.ClassOf<MySave>()) as MySave;
```

## Structs

Structs are value types, as in Unreal. Create them with object initializers and change their fields freely:

```csharp
var v = new FVector { X = 100, Y = 0, Z = 50 };
v.Z += 10;
var color = new FSlateColor
{
    SpecifiedColor = new FLinearColor { R = 1, G = 0.5f, B = 0, A = 1 },
    ColorUseRule = ESlateColorStylingMode.UseColor_Specified,
};
```

`new FVector()` or `default` gives the zero value. Many structs also have `Make…`/`Break…` helpers in the libraries (`UKismetMathLibrary.MakeTransform`...).

### Your own structs

Since 0.2 you can declare structs in the mod. Each one becomes an Unreal struct asset (`/Game/Mods/<Mod>/<Name>`), so it works in fields, locals, parameters, collections and save games:

```csharp
public struct Pet
{
    public string Name;
    public int Age;
    public bool Favorite { get; set; }
}

List<Pet> pets = new();
pets.Add(new Pet { Name = "Rex", Age = 3 });
```

Mod structs hold data only: fields and auto-properties, no methods or constructors (put those in your class). Create them with object initializers.

## Enums

Enums are C# enums: `ESlateVisibility.Collapsed`, `EHorizontalAlignment.HAlign_Center`. Compare them with `==` and use them in `switch`.

You can declare your own enums too (since 0.2), including `[Flags]` enums used with `|` and `&`:

```csharp
public enum Mode { Off, Nearby, Everywhere }

public class ModActor : AActor
{
    Mode mode = Mode.Nearby;
    ...
    switch (mode) { case Mode.Off: return; ... }
}
```

They're stored as their underlying integer type (`int` unless you write `enum Mode : byte`), so they work in fields, save games, parameters and collections. The one difference from .NET is that `mode.ToString()` and `$"{mode}"` give the number, not the name.

## Strings, names and text

| C# | Unreal | Notes |
|---|---|---|
| `string` | `FString` | `+`, `$"..."` interpolation, `==`, `.Length`, `.Contains`, `.StartsWith`, `.ToUpper()`, `.Substring`... |
| `FName` | `FName` | converts implicitly from string literals: `FName row = "Pickaxe";` `.ToString()` |
| `FText` | `FText` | converts implicitly from `string`: `textBlock.SetText("Hello")`. `.ToString()` |

Numbers, booleans, names, objects, vectors and rotators format themselves in interpolated strings. Format numbers with the usual specifiers: `{distance:0.0}`, `{damage:0.##}`, `{gold:N0}` (grouping), `{ratio:F2}`.

## Collections

| C# | Unreal |
|---|---|
| `List<T>` | `TArray<T>` |
| `Dictionary<K, V>` | `TMap<K, V>` |
| `HashSet<T>` | `TSet<T>` |

Supported members: `List` (`Count`, indexer, `Add`, `Insert`, `Remove`, `RemoveAt`, `Clear`, `Contains`, `IndexOf`, `foreach`, collection initializers); `Dictionary` (`Count`, indexer get/set, `Add`, `Remove`, `ContainsKey`, `TryGetValue`, `Clear`, `Keys`, `Values`, `foreach`); `HashSet` (`Count`, `Add`, `Remove`, `Contains`, `Clear`, `foreach`).

```csharp
foreach (var (name, kills) in killsByPlayer)
    Log.Write($"{name}: {kills}");

foreach (var pair in killsByPlayer)
    if (pair.Value == 0) killsByPlayer.Remove(pair.Key); // fine: the loop walks a copy
```

A `foreach` over a `Dictionary` or `HashSet` walks a copy taken when the loop starts (`Map_Keys`/`Map_Values`, `Set_ToArray`). Changes made inside the loop are allowed and don't affect it, unlike .NET, where they throw. `map.Keys` and `map.Values` are copies too, as lists.

> **Collections are values, like in Unreal.** `var copy = list;` copies the list. Changing `copy` doesn't change `list`. This differs from normal C#. The editor warns (NR1011) when a change to a copy is never used.

## Your own methods and fields

Fields become Blueprint variables. Methods become Blueprint functions and can take parameters, `out`/`ref` parameters and return values. `static` helper methods are fine too, and the SDK's helpers are static methods.

```csharp
public class ModActor : AActor
{
    int kills;
    double multiplier = 1.5;          // initializers run at the start of ReceiveBeginPlay

    double Scale(double x) => x * multiplier;
    static bool IsEven(int n) => n % 2 == 0;
}
```

Limits: no static fields (Blueprints have no static state; use `const` or an instance field), and no generic methods. Properties can be auto-properties (`public int X { get; set; }`, a Blueprint variable) or have bodies (`public bool Alive => hp > 0;`, compiled as `get_Alive`/`set_...` functions). Field initializers are only allowed on actor classes. They run at the start of `ReceiveBeginPlay`. See [C# subset](csharp-subset.md).

## Timers

Run a method later, or repeatedly, with `NeoRune.Timer`:

```csharp
protected override void ReceiveBeginPlay()
{
    Timer.Start(this, nameof(Poll), 0.2f, loop: true);
}

void Poll() { ... }
```

`Timer.Stop(this, nameof(Poll))` cancels it. Timers are tied to the actor and stop when the level unloads. There is no `async`/`await` or `Delay`: use timers instead.

The game's timers don't run while the game is paused, including under pause mods. A UI mod that must keep updating in a paused menu uses a `PausableTimer`, which counts real time:

```csharp
PausableTimer? poll;

protected override void ReceiveBeginPlay()
{
    poll = PausableTimer.Start(this, 0.25f, loop: true);
    if (poll != null) poll.Fired += Poll;
}
```

`poll.Stop()` ends it. It's an actor in the level, so it also ends with the level.

## Delegates (game events)

Unreal multicast delegates show up as C# events. Subscribe with a method of your class whose parameters match:

```csharp
button.OnClicked += OnButtonClicked;
button.OnHovered += OnButtonHovered;

void OnButtonClicked() => Log.Write("clicked");
```

`-=` unsubscribes. Handlers must be methods of the class itself, lambdas, or local functions:

```csharp
button.OnClicked += () => { clicks++; Log.Write($"clicked {clicks}"); };
textBox.OnTextCommitted += OnNameEntered;   // handler parameters match the event: (FText text, ETextCommit how)

void OnNameEntered(FText text, ETextCommit how) { if (how == ETextCommit.OnEnter) Log.Write($"name: {text}"); }
```

A lambda or local function becomes a function of your class, so it can use fields but not the enclosing method's locals or parameters (Blueprint functions have no closures). Put what it needs in a field first. Because a lambda has no name, `-=` can't remove it: use a method when you need to unsubscribe.

Your classes can declare events too, using a game event type (or `NeoRune.TimerEvent` for no parameters), and raise them like C# events:

```csharp
public event TimerEvent Changed;

void Update() { ...; Changed?.Invoke(); }
```

Other classes subscribe with `+=`, as with game events. Your own delegate types aren't supported: Unreal needs a signature that exists in the game.

## Game messages (instead of checking on a timer)

The game announces what happens (an item equipped, the inventory changed, a level loading, the time of day changing, an ability failing...) as messages on channels. `GameChannels` lists all 388 of them. Listen to one, and your method runs only when it happens, with no timer and no work in between:

```csharp
using UE.GameplayMessageRuntime;
using UE.GameplayTags;
using UE.InventorySystem;

protected override void ReceiveBeginPlay()
{
    var equips = GameEvents.Listen(this, GameChannels.ItemEquipped, GameEvents.StructOf<FPlayerItemEntryPayload>(), false);
    if (equips != null) equips.OnMessageReceived += OnEquip;
}

void OnEquip(UAsyncAction_ListenForGameplayMessage? message, FGameplayTag channel)
{
    if (GameEvents.Read(message, out FPlayerItemEntryPayload equip)) Log.Write($"{equip.Player} equipped an item");
}
```

- Each message carries a struct (its payload). `GameEvents.Read` only gets it when the listener was made with that same type: the game checks it. Channels whose payload type was checked in game say so in their `GameChannels` documentation, e.g. `ItemEquipped` → `FPlayerItemEntryPayload`, `WorldTransitionBegin`/`End` → `FWorldTransitionMessage`, `TimePhaseChanged` → `FTimePhasePayload`.
- With `null` as the type, the listener gets every message on the channel, but can't read payloads. That's enough when you only need to know that something happened.
- The last argument `true` also gets the channels under it (`GameChannels.Inventory` gets `InventoryChanged`, `InventoryAssetsLoaded`...). The handler's `channel` says which one fired.
- Listeners end with the level. `GameEvents.Stop(listener)` ends one sooner.
- To find channels, call `GameEvents.LogAll(this)` in `ReceiveBeginPlay`, play, and read `neorune log <YourMod>`: it logs every message's channel.

## Assets and data tables

Reference a game asset by path. It is resolved when your mod loads:

```csharp
var mesh = Unreal.ObjectAt<UStaticMesh>("/Engine/EngineMeshes/Sphere.Sphere");
```

Or load one at runtime from a path:

```csharp
var table = UKismetSystemLibrary.LoadAsset_Blocking(
    UKismetSystemLibrary.Conv_SoftObjPathToSoftObjRef(
        UKismetSystemLibrary.MakeSoftObjectPath("/Game/Spicewood/AutoGenerated/ODT/ODT_Package.DT_MeleePropertyDefinition"))) as UDataTable;
```

Classes work the same way. `Unreal.ClassAt<T>("path")` is resolved when your mod loads, so the mod fails to load if the class is missing. For a class that might not be there, such as one from another mod the player may not have installed, use `Unreal.LoadClass<T>`: it loads when the code runs and returns `null` if the class is missing or isn't a `T`.

```csharp
var radar = Unreal.LoadClass<AActor>("/Game/Mods/EnemyRadar/ModActor.ModActor_C");
if (radar != null) Log.Write("EnemyRadar is installed");
```

Read a data table row into the table's row struct with `Unreal.DataTableRow`:

```csharp
if (Unreal.DataTableRow(table, "Pickaxe", out FMeleePropertyTableRow row))
{
    foreach (var hit in row.AttackVariants.Variants) { ... hit.Damage ... }
}
```

Row structs include the fields of the structs they derive from. For example, `FMeleePropertyTableRow` has `TypeTag`, `Traits`, `ActorReference` and `KeyValues` from `FItemPropertyBaseTableRow`, and you read them like any other field. Since 0.2: older SDKs left them out, and you had to read them with `GetDataTableColumnAsString`.

Soft references (`TSoftObjectPtr<T>`, `TSoftClassPtr<T>`) in game data are loaded with `UKismetSystemLibrary.LoadAsset_Blocking(row.Montage) as UAnimMontage`, or `LoadClassAsset_Blocking(row.ActorReference)` for classes.

## Saving data

Derive a class from `USaveGame` with the fields you want to keep, then use the game's save functions. Saves go to `%LOCALAPPDATA%\Dungeons2\Saved\SaveGames\<slot>.sav`.

```csharp
public class MyModSave : USaveGame
{
    public int TimesLoaded;
    public List<string> Hidden = new();
}

// load or create
var save = UGameplayStatics.LoadGameFromSlot("MyMod", 0) as MyModSave
           ?? UGameplayStatics.CreateSaveGameObject(Unreal.ClassOf<MyModSave>()) as MyModSave;
save.TimesLoaded++;
UGameplayStatics.SaveGameToSlot(save, "MyMod", 0);
```

## More than one class

Every non-abstract class in your project that derives from a game class becomes its own Blueprint inside your mod's folder, like `MyModSave` above. Classes can use each other's fields and methods. Abstract classes are merged into the classes that derive from them, so you can share code through a base class.

## Web requests

The game has no HTTP functions for mods. `NeoRune.Http` uses the request sender of Unreal's Movie Render Pipeline, which ships with the game:

```csharp
Http? http;

protected override void ReceiveBeginPlay()
{
    http = Http.Create(this);
    if (http == null) return;                 // no request sender in this game build
    http.Responded += OnResponse;
    http.Get("https://example.com/data.json");
}

void OnResponse(HttpResponse response)
{
    if (response.Status == 200) Log.Write(response.Body);
}
```

`Get` and `Post` return a request number, which the response carries too (`response.Request`), so you can tell several requests apart. Responses arrive later, on the game thread.

Using `Http` doesn't make your mod depend on the plugin. Everything that touches it is in a separate class that `Http.Create` loads by path when it runs. If a game version lacked the plugin, `Create` returns `null` and the rest of your mod still loads, so check for `null` and leave web features out in that case.

## The Mods tab: mod info and a settings page

Blueprint Loader 2.0 adds a **Mods** tab to the game's settings. It lists every mod with its name, version, author and description, and can show a settings page for each mod. Blueprint Loader saves the values for you.

### Mod info

NeoRune fills in the Mods tab entry from your `.csproj`:

```xml
<Project Sdk="NeoRune.Sdk/1.0.0">
  <PropertyGroup>
    <NeoRuneModTitle>Better Armor</NeoRuneModTitle>              <!-- default: the mod name -->
    <Version>1.2</Version>                                       <!-- or NeoRuneModVersion -->
    <NeoRuneModAuthor>Your Name</NeoRuneModAuthor>
    <NeoRuneModAuthorUrl>https://www.nexusmods.com/users/123</NeoRuneModAuthorUrl>
    <NeoRuneModDescription>Hides your helmet.\nSecond line.</NeoRuneModDescription>
  </PropertyGroup>
</Project>
```

`\n` in the description is a line break. Every mod gets this entry, settings or not; with Blueprint Loader 1.x it's simply ignored.

### A settings page

Describe the page with `[ModSetting.X]` attributes on `ModActor`, in the order they're shown, and implement `IModSettings` to get the values:

```csharp
[ModSetting.Heading("Effect")]
[ModSetting.Toggle("enabled", "Black and White", Default = true, Description = "Turns the effect on or off.")]
[ModSetting.Slider("strength", "Strength", Default = 1, Step = 0.05, Percentage = true)]
[ModSetting.Keybind("toggle_key", "Toggle Key", Default = "F8")]
public class ModActor : AActor, IModSettings
{
    // The same defaults as the settings: Blueprint Loader only sends the ones the player changed.
    bool enabled = true;
    double strength = 1;
    FKey toggleKey = new FKey { KeyName = "F8" };

    public void OnSettingChanged(string id, string value)
    {
        if (id == "enabled") enabled = ModSettings.ToBool(value);
        else if (id == "strength") strength = ModSettings.ToNumber(value);
    }

    public void OnKeybindChanged(string id, FKey key, FKey secondaryKey)
    {
        if (id == "toggle_key") toggleKey = key;
    }

    public void OnSettingsReset() { enabled = true; strength = 1; toggleKey = new FKey { KeyName = "F8" }; }
}
```

- **`OnSettingChanged(id, value)`** runs when the player changes a setting, and also when the mod loads, for every setting that isn't on its default. That's why the fields start with the same defaults as the settings. The value is text: turn it into what you need with `ModSettings.ToBool`, `ToNumber`, `ToInt` and `ToColour`.
- **`OnKeybindChanged(id, key, secondaryKey)`** is the same for keybinds. Listen to the key with `Input.OnKey(this, key)` (stop the previous listener first): the game calls your method when it's pressed, with nothing running every frame.
- **`OnButtonPressed(id)`** runs when an event button is clicked, and **`OnSettingsReset()`** when the player resets the mod: set your fields back to their defaults.
- Write only the methods you need: the others do nothing.

The settings are:

| Attribute | Shows | Value sent |
|---|---|---|
| `Heading(label)` | a heading | |
| `Text(label)` | a paragraph | |
| `Spacer(height = 16)` | empty space | |
| `Toggle(id, label)` `Default` | a switch | `"true"` / `"false"` |
| `Slider(id, label)` `Default`, `Min`, `Max` (1), `Step`, `ValueWidth`, `Percentage` | a slider (`Percentage`: show 0 to 1 as a percentage) | the number, e.g. `"0.75"` |
| `Select(id, label, options...)` `Default` | a choice | the option's index, e.g. `"2"` |
| `UrlButton(label, url)` `ButtonText` | a button opening a web page | |
| `EventButton(id, label)` `ButtonText` | a button | `OnButtonPressed` |
| `Keybind(id, label)` `Default`, `Secondary` | a key (Unreal key names: `"F8"`, `"K"`, `"Gamepad_FaceButton_Top"`) | `OnKeybindChanged` |
| `TextInput(id, label)` `Default`, `Placeholder` | a text box | the text |
| `Colour(id, label)` `Default`, `Options`, `HexInput` | a colour (the game's colours, or your `Options` as hex) | a hex colour, e.g. `"#FF8800"` |
| `Widget(id, typeof(MyWidget))` | your own widget (a `UUserWidget` class of your mod) | |

Every attribute also takes a `Description`. Ids must be unique within the mod; the build tells you about duplicates, bad colours and out-of-range defaults.

**Saving values yourself.** `ModSettings.Set`, `SetBool`, `SetNumber`, `SetInt` and `SetKeybind` save a value in Blueprint Loader's settings, and `Get`, `GetBool`, `GetNumber` and `GetInt` read one back. Pass `this` as the mod. Saving under a setting's id changes that setting, so a key that toggles an option can flip the toggle on the page too. Saving doesn't call `OnSettingChanged`, so change your field as well:

```csharp
enabled = !enabled;
ApplyEffect();
ModSettings.SetBool(this, "enabled", enabled);
```

Reset only resets the settings on the page.

**Custom widgets.** A `[ModSetting.Widget]` widget is created each time the page opens. Implement `IModSettings` on the widget class to get the same events plus `OnWidgetAdded(id)`, and `IModResettable` if it saves its own values, so the page shows its Reset button.

The `SettingsDemo` sample builds a banner set up entirely from its settings page. A mod with a settings page needs Blueprint Loader 2.0 or newer: with an older Blueprint Loader it doesn't load. Mods without `[ModSetting]` attributes, `IModSettings` or `ModSettings` calls run with any version.

## Settings (no config files)

The Mods tab above is the easiest way to give a mod settings. `Settings` works with any Blueprint Loader version and also reads launch options.

Mods can't read text or config files: the game has no file-reading functions for them, only `UKismetSystemLibrary.FileExists` and image loading (`UKismetRenderingLibrary.ImportFileAsTexture2D`). NeoRune's `Settings` gives you the two ways settings can reach a mod:

```csharp
protected override void ReceiveBeginPlay()
{
    hideHelmet = Settings.GetBool("HideHelmet", false);
    radius = Settings.GetInt("Radius", 1500);
}

void OnHideHelmetToggled(bool on) => Settings.Set("HideHelmet", on ? "true" : "false");   // from your in-game option
```

- **Saved settings:** `Settings.Set(key, value)` stores a value in the mod's settings save game (`SaveGames\NeoRune_<Mod>_Settings.sav`). Give players an in-game option that calls it.
- **Launch options:** players can set any setting without an in-game option by adding `-<Mod>.<key>=value` to the game's launch options, e.g. `-BetterArmor.HideHelmet=true` in Steam (*Properties → Launch options*). A launch option wins over the saved value.

`Get`, `GetInt` and `GetBool` read the save each time, so read your settings once (for example in `ReceiveBeginPlay`) and keep them in fields. For settings that change often, fetch them with `Http`.

## Playing together

Multiplayer mods require the separately installed [NeoCat library/API mod](tailcat-multiplayer.md). Declare `<NeoRuneRequires>NeoCat&gt;=0.3.0</NeoRuneRequires>`. The SDK is a thin client; NeoCat owns the connection between players. It needs Blueprint Loader and Native Loader, and starts with the game. NeoCat's public download is coming soon.

In co-op, the same mod can share player values, send messages and keep party state. NeoCat uses ntfy only to exchange connection descriptors while connecting, then stops. Your messages go directly between the players, or through a Tailscale DERP relay when a direct connection isn't possible.

```csharp
NetSession? net;

protected override void ReceiveBeginPlay()
{
    net = Net.Start(this);                     // the mod's session (the same one in every level); keep it in a field
    if (net == null) return;
    net.SharedChanged += OnShared;             // another player's shared value changed (or they left: Value is "")
    net.Received += OnMessage;                 // a message from Send
    net.StateChanged += OnState;               // a party value changed
    net.PeersChanged += OnPeers;               // a player with the mod joined or left (Key "joined" / "left")
    net.Share("look", "golden_armor");         // mine, for everyone (players who join later get it too)
}

void OnShared(NetMessage m) => Log.Write($"{m.From}'s {m.Key} is now {m.Value}");
void OnMessage(NetMessage m) { if (m.Key == "wave") Log.Write($"{m.From} waved"); }
void OnState(NetMessage m) => Log.Write($"party {m.Key} = {m.Value}");
void OnPeers(NetMessage m) => Log.Write($"{m.From} {m.Key}");

void Wave() => net?.Send("wave", "");              // to everyone with the mod
void NextRound() => net?.SetState("round", "2");   // a party value (kept by the leader)
```

- **Shared values** (`Share`, `Shared(player, key)`, `SharedChanged`): each player's own values. Use them for anything others should see about you: looks, chosen options, a status. They reach players who join later.
- **Messages** (`Send`, `Received`): one-off events. A player who isn't there when it's sent never gets it.
- **Party values** (`SetState`, `State(key)`, `StateChanged`): one value for the whole party, kept by the **leader** (`Leader`, `IsLeader`; every game picks the same player). Anyone can set one: a player who isn't the leader asks the leader, who applies it and tells everyone.
- **Who's there:** `Me`, `Players` (the other players in the session) and `Peers` (those of them with this mod).
- **Speed:** wait for `TailcatReady` on both PCs. Connected transport checks every 0.1 seconds; measure actual latency in your session. Disconnected messages stay queued.
- **Text only:** keys and values are strings (join several values with a separator; up to a few KB at a time). Treat what arrives as untrusted: another player's mod sends it.
- **Alone,** application data stays queued. `net.SelfTest(this)` checks an established Tailcat route and logs the result.
- Everyone needs the same mod (it's matched by the mod's name).

## Assets other mods can use

### Assets at fixed paths

A mod's classes, structs and enums live at `/Game/Mods/<Mod>/<Name>`. `[Asset]` puts one at a path of your choosing, so other mods and Blueprints can load it by that path, for example a stand-in for an asset another mod provides:

```csharp
[Asset("/Game/Mods/Shared/BP_Greeter")]           // the class /Game/Mods/Shared/BP_Greeter.BP_Greeter_C
public class Greeter : AActor { ... }

[Asset("/Game/Mods/Shared/E_Mood")]               // a Blueprint enum (E_Mood::Happy...)
public enum Mood { Happy, Grumpy, Sleepy = 5 }

[Asset("/Game/Mods/Shared/S_Point", Guid = "0123456789ABCDEF0011223344556677")]
public struct Point
{
    [UName("X_2_0123456789ABCDEF0011223344556677")] public int X;   // the exact field name of the struct it stands in for
    public int Y;
}
```

- The asset is named after the path's last part (`BP_Greeter`, `E_Mood`); the C# name doesn't matter.
- An enum with `[Asset]` becomes a Blueprint enum (values 0 to 254); other enums of the mod stay plain numbers.
- A Blueprint struct's fields have generated names (`X_2_<guid>`, as tools like FModel show them): to stand in for one, give each field its name with `[UName]` and the struct its `Guid`.
- Two mods that put an asset at the same path replace each other's: pick paths only your mod uses, or exactly the one you stand in for.

### Blueprint interfaces

An interface declared in the mod is a Blueprint interface (at `/Game/Mods/<Mod>/<Name>`, or its `[Asset]` path). Classes implement it as in C#, and other mods' classes and Blueprints can too:

```csharp
[Asset("/Game/Mods/Shared/BPI_Greeter")]
public interface IGreeter
{
    string Greet(string who);
    int Count() => 0;          // a default body: implementing it is optional
}

if (someActor is IGreeter greeter) Log.Write(greeter.Greet("you"));
```

Calling a method through an interface works like Blueprint's interface message: on an object that doesn't implement it, nothing happens (and the result is the default). Interfaces hold methods only, without `ref`/`out` parameters.

### Function libraries

Public static methods of a class deriving from `UBlueprintFunctionLibrary` become static Blueprint functions other mods and Blueprints can call (`/Game/Mods/<Mod>/MathLib.MathLib_C:Twice`), with Blueprint's hidden `__WorldContext` input:

```csharp
public class MathLib : UBlueprintFunctionLibrary
{
    public static int Twice(int x) => x * 2;
}
```

They're in the mod whether or not it calls them. Other static methods are still compiled into the classes that call them.

## Sharing code between mods

To use the same code in several mods, keep it in a folder next to them and add it to each mod's `.csproj`:

```xml
<Project Sdk="NeoRune.Sdk/1.0.0">
  <ItemGroup>
    <Compile Include="..\Shared\**\*.cs" />
  </ItemGroup>
</Project>
```

Each mod compiles its own copy: shared classes end up in that mod's folder (`/Game/Mods/<Mod>/...`), so mods using the same shared code never clash, and a player doesn't need anything besides the mods themselves. Put the shared code in its own namespace (e.g. `namespace Shared;`). Referencing another C# project (`<ProjectReference>`) isn't supported: the code has to be compiled into each mod.

## UI: adding widgets

### Your own widget on screen

To show something on its own, give the mod an empty widget class deriving from `NeoRune.ScreenWidget`, build its content in code, and call `ShowAt`. The `HelloScreen` sample does exactly this:

```csharp
public class BannerWidget : ScreenWidget { }

var widget = UWidgetBlueprintLibrary.Create(this, Unreal.ClassOf<BannerWidget>(), World.PlayerController(this)) as BannerWidget;
var tree = widget.WidgetTree;   // create one with SpawnObject(Unreal.ClassOf<UWidgetTree>(), widget) if null
var text = UGameplayStatics.SpawnObject(Unreal.ClassOf<UTextBlock>(), tree) as UTextBlock;
text.SetText("Hello");
tree.RootWidget = text;

widget.ShowAt(new FVector2D { X = 0, Y = 40 }, new FVector2D { X = 0.5, Y = 0 }, ScreenWidget.UnderGameUI);  // top centre, 40 px down
```

`ShowAt(offset, anchor, zOrder)` places the widget relative to an anchor point of the screen: (0, 0) is the top left, (0.5, 0) the top centre, (1, 1) the bottom right. `ShowAt(position)` is the top-left version. `ScreenWidget.UnderGameUI` (the default) puts it on the player's screen *under* the game's UI, so the game's fades, loading screens and dialogs cover it like the game's own widgets. That suits things to look at, but once the main menu is up the game's UI takes every click on the player's screen. A widget with buttons needs `ScreenWidget.AboveGameUI`, which puts it on the viewport above all of the game's UI: fades don't cover it. After logging in, though, the main menu still takes the clicks on its left side, top and bottom centre: put buttons on the right side of the screen (the log viewer sits at the bottom right). `ShowAt` also waits for the player if the level has only just started, so you can call it straight from `ReceiveBeginPlay`.

Notes:
- Set the size with `Ui.DefaultFont`, which sizes the text block's own font (`Ui.Text` does this for you). The game's font helper, `UMinimapHelpersLibrary.GetDefaultFont()`, went away in 1.2.2.0:

  ```csharp
  text.SetFont(Ui.DefaultFont(text, 22));
  ```
- `widget.Hide()` takes it off the screen. Until then the widget checks every half second that it is still on screen and puts itself back if the game rebuilt its UI, so a plain `RemoveFromParent()` would be undone.

### Building widgets in code

`Ui` makes the common widgets, with the game's font: `Ui.Text(outer, "Hello", 24)`, `Ui.Column(outer)`, `Ui.Row(outer)`, `Ui.Panel(outer, content, Ui.Color(0, 0, 0, 0.8f), 12)` (a background with padding), `Ui.Button(outer, "Close", 20)` and `Ui.Image(outer, texture, width, height)` (see [Pictures](#pictures)). The outer is the widget tree the widget goes into.

For a widget that something else creates from its class (a slot of the game, a layer, a panel), derive it from **`ModWidget`** and build its content in `Build`, which runs when it's created:

```csharp
public class TrackerNote : ModWidget
{
    protected override UWidget? Build(UWidgetTree tree) =>
        Ui.Panel(tree, Ui.Text(tree, "My mod is on", 18), Ui.Color(0, 0, 0, 0.6f), 6);
}
```

### The game's slots

The game's screens have **slots** that take widgets from anyone: the quest tracker, the minimap, the party list, the toasts, the pause menu and more (`GameSlots` lists them). A widget you put in one is laid out by the game with its own content there, and it's back each time that screen is made again:

```csharp
GameUI.AddToSlot(this, GameSlots.QuestTracker, Unreal.ClassOf<TrackerNote>(), 0);
GameUI.AddToSlot(this, GameSlots.SystemMenu, Unreal.ClassOf<PauseNote>(), 0);
```

- The widget must be a `ModWidget`: a widget with no content of its own crashes the game in some slots.
- The widget fills its slot (in the full-screen slots, the whole screen): align your content inside it.
- A higher priority puts it before other widgets in the same slot.
- The slots belong to the level: add them in `ReceiveBeginPlay`. The widget goes in once its slot exists (the HUD's a moment into the level, the pause menu's when it's opened): adding a widget while the game is still building that screen can crash it.
- `AddToSlot` returns a `GameSlot`: `slot.Remove()` takes the widget out again, `slot.Widget` is the widget the slot made (null while its screen doesn't exist). `GameUI.LogSlots(this)` logs the slots that exist right now.

### Your own menus

A **`ModMenu`** is a screen like the game's own: `GameUI.Open` puts it on one of the game's layers (`GameLayers`), where it takes the mouse and menu input, the game's fades and dialogs cover it, and **Esc** or the gamepad's **B** closes it.

```csharp
public class MyMenu : ModMenu
{
    protected override UWidget? Build(UWidgetTree tree)
    {
        var column = Ui.Column(tree);
        column?.AddChildToVerticalBox(Ui.Text(tree, "My menu", 28));
        var close = Ui.Button(tree, "Close", 20);
        if (close != null) { close.OnClicked += Close; column?.AddChildToVerticalBox(close); }
        return Ui.Panel(tree, column, Ui.Color(0, 0, 0, 0.85f), 24);
    }
}

GameUI.Open(this, GameLayers.InGameMenu, Unreal.ClassOf<MyMenu>());   // in a level; GameLayers.Menu on the main menu
```

`Close()` (or `GameUI.Close(menu)`) closes it from code. The `GameUIDemo` sample opens one with F7 and adds to the quest tracker and the pause menu.

### Inside the game's screens

To put a widget into a particular panel of one of the game's screens, give `GameUI.AddToPanel` the screen's class, the panel's name and your `ModWidget` class. It adds the widget each time that screen appears, at a position (0 first, -1 last), spaced like the panel's own children:

```csharp
GameUI.AddToPanel(this, Unreal.ClassOf<UAS_SomeScreen>(), "ButtonList", Unreal.ClassOf<MyButton>(), -1);
```

The panel names are the ones in the game's widget blueprints. `GameUI.Dump(screen, 3)` logs a screen's widget tree, with each widget's name and class, three levels of user widgets deep; read it with `neorune log`. `GameUI.FindOnScreen(this, cls)` finds a screen on show, `GameUI.Find(screen, "name")` a widget inside it, and `GameUI.Insert(panel, widget, index)` / `GameUI.InsertNextTo(sibling, widget, after)` add one there yourself.

You can also find the game's widgets and add your own children to them by hand. Find the widget class you want to extend (the bindings for `UE.Angelscript` list the game's UI classes), then:

```csharp
UWidgetBlueprintLibrary.GetAllWidgetsOfClass(this, out var found, Unreal.ClassOf<UUserWidget>(), false);
foreach (var widget in found)
{
    if (widget.GetParent() is not UVerticalBox box) continue;
    var text = UGameplayStatics.SpawnObject(Unreal.ClassOf<UTextBlock>(), box) as UTextBlock;
    text?.SetText("Hello from my mod");
    box.AddChildToVerticalBox(text);
}
```

Widgets come and go as menus open and close, and Unreal has no "widget created" event. A `WidgetWatcher` does the looking for you: it checks a few times a second (also while the game is paused) and reports each new widget of a class **once**, so hooking its buttons or adding your children happens exactly once per widget:

```csharp
WidgetWatcher? menus;

protected override void ReceiveBeginPlay()
{
    menus = WidgetWatcher.Start(this, Unreal.ClassOf<UAS_ContextMenu_Activatable>(), 0.25f);
    if (menus != null) menus.Found += OnMenu;
}

void OnMenu(UUserWidget widget)
{
    if (widget is not UAS_ContextMenu_Activatable menu) return;
    // add your option, hook buttons...
}
```

Widgets the game keeps and reuses (a menu that's hidden and shown again) are reported only the first time; check their state yourself when it matters.

Copy fonts and colors from the game's own text blocks (`textBlock.Font`, `textBlock.ColorAndOpacity`) so your text matches.

## AngelScript classes

Much of the game's UI and gameplay is written in AngelScript (`UE.Angelscript.UAS_*` classes). You can cast to these classes, read and write their properties, pass them around, and call their functions:

```csharp
partyCode.OnPartyCodeCopy(partyCode.PartyCodeInvisibleButton);   // copies the party code, like clicking it
```

A Blueprint call to an AngelScript function would crash the game (the bindings mark them `[ScriptOnly]`), so NeoRune calls them the way a game event reaches them, through a delegate. That way nothing comes back: functions that **return a value or have out parameters can't be called** (error `NR1006`); read the value from a property instead. Almost all of the game's AngelScript functions return nothing.

## Pictures

Put PNG or JPG files in an **`Images`** folder next to the `.csproj` (subfolders are fine). The build packs them into the mod, and `Images.Load` turns one into a texture:

```csharp
var picture = Images.Load(this, "icon.png");          // or "icons/sword.png"
column.AddChildToVerticalBox(Ui.Image(tree, picture, 64, 64));
```

`Ui.Image` shows it at a size in pixels (0, 0 for its own size) and keeps that size in columns and rows. `Images.Load` returns null when the file isn't there. Loading decodes the file: load each picture once and keep the texture in a field.

## Sounds

The game plays all of its sound through Wwise, and `ModSounds` plays through it too, so mod sounds follow the game's volume settings like its own.

**The game's sounds** (about 4,900), by the name of their Wwise event:

```csharp
ModSounds.PlayGame(this, "sfx_prop_gimmicks_bridge_wood_rise_activate");                 // on the player
ModSounds.PlayGameAt(this, "sfx_prop_gimmicks_bridge_wood_drop_activate", location);     // at a place
var fire = ModSounds.PlayGameOn(this, "sfx_prop_brazier_gimmick_flameflutter_loop_Play", brazier);  // follows an actor
fire?.FadeOut(1.5f);                                   // a looping sound plays until you stop it
ModSounds.LogGameSounds(this, "bridge");               // logs the names that contain "bridge"
```

**Your own sounds:** put `.wav`, `.mp3`, `.ogg`, `.flac`, `.m4a`/`.aac` or `.wma` files in a **`Sounds`** folder next to the `.csproj` (subfolders are fine). The build turns each one into a Wwise sound inside the mod, and you play it by its file name:

```csharp
ModSounds.PlayFile(this, "levelup.wav");               // or "music/theme.mp3"; the extension can be left out
ModSounds.PlayFileAt(this, "boom.ogg", location);
var s = ModSounds.PlayFileOn(this, "hum.wav", pawn);
if (s != null) s.Finished += HumEnded;                 // when it ends (or is stopped)
```

Every call returns a `ModSound` (null if there's no such sound): `Stop()`, `FadeOut(seconds)`, `IsPlaying`, the `Finished` event. Mod sounds play on the game's sound effects bus, so the Sound Effects and Master sliders apply to them. A sound the level hasn't loaded yet starts a moment later, once it's loaded.

Two files that would get the same name (`click.wav` and `click.mp3`) are a build error (`NR3011`), and a file that can't be read or decoded is `NR3010`, naming the file.

## Materials

A mod can't compile new materials, but it can make instances of the game's own master materials and set their parameters. `Materials` does that for your meshes and models:

```csharp
var black = Materials.Colour(this, new FLinearColor { R = 0.02f, G = 0.02f, B = 0.02f, A = 1 });   // lit, like the world
var glow = Materials.Glowing(this, new FLinearColor { R = 1, G = 0.2f, B = 0.1f, A = 1 });          // unlit: glows
var skin = Materials.Textured(this, Images.Load(this, "golem.png"));                               // lit like the game's mobs
var crate = Materials.Textured(this, Images.Load(this, "crate.png"), Materials.Props);              // lit like its props
mesh.SetMaterial(0, black);
```

Pictures can also glow or have holes (these are unlit):

```csharp
var sign = Materials.GlowingTexture(this, picture);   // not darkened by shade
var leaves = Materials.Cutout(this, picture);         // holes where the picture is clear
var glass = Materials.SeeThrough(this, picture);      // as clear as its pixels
```

Each call makes a new material instance: make one per look and reuse it. The result is a `UMaterialInstanceDynamic`, so you can change it later (`SetVectorParameterValue("Colour", ...)`, `SetTextureParameterValue("BaseColour", ...)`). `Materials.Create(this, path)` makes an instance of any of the game's materials, and `Materials.Load(path)` loads one as it is.

## 3D models

Put model files in a **`Models`** folder next to the `.csproj` (subfolders are fine):

- **Blockbench** (`.bbmodel`, from [Blockbench](https://www.blockbench.net)): cubes (rotation, inflate, per-face and box UV), mesh elements, groups (they become bones), locators, textures (embedded or next to the file), animations.
- **glTF** (`.gltf` with its `.bin` and pictures, or one `.glb`), as Blender and most 3D tools export it: nodes become bones, each material's base colour texture (or colour), animations, skinned meshes.
- **OBJ** (`.obj` with its `.mtl` and pictures): one still mesh, a texture or colour per material.

The build converts each file to a model named after it (`Models/props/crate.bbmodel` is `"props/crate"`). The first time the game uses a model it builds its meshes and materials, and every later copy shares them.

```csharp
var pawn = World.Player(this) as ACharacter;
var hat = Models.Spawn(this, "tophat", pawn.K2_GetActorLocation());   // Models/tophat.bbmodel
hat?.AttachTo(pawn.Mesh, "J_Head_Socket", new FVector { Z = 20 });    // follows the hero's head, 20 cm up
hat?.Play("idle", true);                                              // an animation, looping
hat?.Wobble(1);                                                        // sways and bounces as it moves (0 off, 2 a lot)

Models.Place(this, "crate", location, new FRotator { Yaw = 45 }, 1.5f, true);   // a still, solid copy
```

- **Size and axes:** 16 Blockbench units are 1 m; glTF and OBJ are in metres (as Blender exports them). Up is the game's up, and the model's front (Blockbench's north, glTF's +Z) faces the way its actor faces.
- **Spawned models** (`Models.Spawn`) are actors (`ModModel`): animate them, attach them, move them (`K2_SetActorLocation`, `K2_SetActorRotation`, `SetActorScale3D`), remove them (`K2_DestroyActor`). `AttachTo(component, socket, offset)` puts one on a socket or bone of a mesh (`pawn.Mesh.GetAllSocketNames()` lists them) and keeps it upright; `offset` is in cm, Z up.
- **Placed models** (`Models.Place`) are still copies with no actor of their own: the cheap way to fill a level (hundreds are fine). `Models.ClearPlaced(this)` removes them all.
- **Collision:** `Collide(true)` on a spawned model, or `true` as `Place`'s last argument, makes it solid: players stop at it and enemies walk around it. Each Blockbench cube is a box (a mesh element its bounding box); a glTF or OBJ part its bounding box. For other shapes, put boxes in a group (Blockbench) or node / object (glTF, OBJ) named **`collision`**: then only those collide, and they aren't drawn. Collision boxes move with the animations.
- **Animations:** `Play(name, loop)` blends into the animation over 0.15 s (`Play(name, loop, seconds)` to choose, 0 for at once); `Stop()` blends back to the rest pose; `IsPlaying`. Blockbench rotation, position and scale keyframes play with linear, smooth (catmull-rom) and step interpolation (Molang expressions count as 0, warning `NR3021`); glTF with linear, step and cubic spline. Animations are baked at 30 frames a second.
- **Animation events:** a Blockbench **sound** keyframe plays the mod's sound of that name (from the `Sounds` folder), or else the game's sound of that name, on the model. A **timeline** keyframe raises `Marker` with its text. `Finished` is raised when an animation that doesn't loop ends:
  ```csharp
  hat.Marker += OnMarker;           // void OnMarker(string text, string model)
  hat.Finished += OnFinished;       // void OnFinished(string animation, string model)
  ```
- **Bones and locators:** `Bone("name")` is a group's (or glTF node's) component, to move or turn it yourself. `Locator("name")` is a Blockbench locator's point, a component to attach things to (`other.AttachTo(hat.Locator("feather"), "None")`).
- **Looks:** textures are drawn lit, like the game's mobs, and stay pixel-sharp. A texture with clear pixels is cut out there (holes); one with half-clear pixels is see-through; Blockbench's **Emissive** render mode (or a glTF unlit or emissive material) glows. Cut-out, see-through and glowing parts are drawn unlit. **Animated textures** (Blockbench frames stacked top to bottom, with their frame time and order) play by themselves, every copy in step. `SetMaterial(material)` puts one material on the whole model.
- **Faces** are drawn from the outside only, as in Blockbench (a mesh face that shows inside-out needs "Invert Face" in Blockbench; in Blender, recalculate normals).
- **glTF skins** are attached rigidly: each triangle follows the joint that moves it most. Right for blocky characters; smoothly skinned ones crease at the joints.
- A model that can't be read is error `NR3020`, a texture without a picture warning `NR3021` (the part shows magenta), two files with the same name (`crate.bbmodel` and `crate.glb`) error `NR3024`.

## Layouts (models placed in levels)

JSON files in a **`Layouts`** folder next to the `.csproj` place models when a level starts:

```json
{
  "level": "Overworld",
  "props": [
    { "model": "crate", "at": [23075, 112015, 302], "yaw": 180 },
    { "model": "lamp", "at": [23200, 112015, 302], "scale": 1.5, "solid": false },
    { "model": "banner", "at": [23300, 112015, 302], "pitch": 0, "roll": 10, "scale": [1, 1, 2], "level": "*" }
  ]
}
```

```csharp
protected override void ReceiveBeginPlay()
{
    Layouts.Place(this);   // places this level's props (returns how many)
}
```

- `"level"` (for the file, or one prop) is the level's name (`World.LevelName`): the whole open world is **`Overworld`**, the main menu `Menu_Spicewood`; `"*"` is every level.
- `"at"` is the place in cm, at the model's feet; `"pitch"`, `"yaw"`, `"roll"` are degrees; `"scale"` a number or `[x, y, z]`; `"solid"` (default `true`) as `Place`'s collision.
- **Finding places:** stand where a model should go and call `Layouts.Here(this, "crate")` (on a key, say): it shows the model at your feet, facing your way, and logs the line to paste into the file (`neorune log <Mod>`).
- Comments (`//`) and trailing commas are fine. A layout that places a model the mod doesn't have is error `NR3022`; one that can't be read `NR3023`. Explicit text fields must be nonempty strings, transforms must contain finite numbers, scale components must be nonzero, and `solid` must be a JSON boolean. Missing optional fields still use their documented defaults. Inconsistent cooked layout arrays are rejected before placement.
