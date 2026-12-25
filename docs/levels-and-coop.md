# Maps, enemies and co-op combat

> **Experimental in 2.0.** Every API on this page gives warning `NR0100` when a mod uses it, and may change in 2.1. Accept that with
> `<NoWarn>$(NoWarn);NR0100</NoWarn>` in the `.csproj`. The rest of the SDK is stable.

NeoRune 2.0 can place your own rooms in the game's world, have the player's normal hero play through them, and tie the game's own enemies to their progress.

## What works today

| | State |
|---|---|
| Authored rooms with collision, played by the real hero with their own equipment | Confirmed in game, solo |
| Ordered goals ("reach this marker") | Confirmed in game, solo |
| Spawning a game enemy, fighting it, and detecting its death | Confirmed in game, solo and Offline |
| Cooked streaming levels from `Levels/*.json` | Confirmed loading and unloading in an isolated run; not yet played through by a hero |
| The same goals and fights shared between two players | **Not confirmed.** Needs the separate [NeoCat](tailcat-multiplayer.md) mod |
| Item rewards (`InventoryRewards`) | **Not confirmed** that items arrive and stay after a restart |
| New missions in the game's mission list, campaigns, custom items | Not supported (custom items are planned for 2.1) |

These tests ran on earlier 2.0 builds, before game version 1.2.2.0.

**Where the game has authority.** Online, the game's own server owns heroes and enemies, and it doesn't have your mod. Placing rooms is local to each player who has the mod. Spawning enemies works only where your own game is in charge, which today means **Offline**: `NativeWorld.CanSpawn(this)` tells you.

## Which API to use

| You want | Use | Sample |
|---|---|---|
| Rooms and goals for the normal hero | `NativeLevels` | [Moon Gate](../samples/MoonGate/README.md) |
| A goal that opens after a fight with enemies already in the world | `NativeCombat` with `NativeLevels` | [Moon Forge](../samples/NativeCombatDemo/README.md) |
| Your own encounter with the game's enemies, Offline | `NativeEncounters` | |
| Only the geometry | `Maps.Load` | |
| Actors of your own classes in a streamed level | `MapRooms` with a `Levels` folder | |
| A model on a game enemy | `NativeEnemies.AttachView` | Moon Forge |
| A separate avatar with its own health and enemies (a prototype) | `Encounters` | [Crystal Arena](../samples/CrystalArena/README.md) |

## A room for the normal hero

Put models in the `Models` folder and describe the room in `Maps/my-room.json`:

```json
{
  "version": 1,
  "title": "My room",
  "entry": [0, 0, 80],
  "player": { "mode": "native" },
  "props": [
    { "model": "floor", "at": [800, 0, 0], "scale": [16, 10, 0.2], "solid": true }
  ]
}
```

Positions are centimetres from the map's origin. `props` take the same fields as [layouts](writing-mods.md#layouts-models-placed-in-levels). With `"mode": "native"` the player keeps their own hero, so model and stat overrides and the map's own `enemies` are build errors.

```csharp
NativeLevelSession? level;
KeyListener? place, use, remove;

protected override void ReceiveBeginPlay()
{
    level = NativeLevels.Open(this);
    if (level == null) return;                    // no NeoCat, or the game isn't ready
    level.Goal("seal", new FVector { X = 400, Z = 80 }, 170);     // id, position in the map, radius
    level.Goal("exit", new FVector { X = 1500, Z = 80 }, 170);
    level.Changed += OnChanged;
    place = Input.OnKey(this, "F6");
    if (place != null) place.Pressed += Place;
    use = Input.OnKey(this, "F8");
    if (use != null) use.Pressed += Use;
    remove = Input.OnKey(this, "F7");
    if (remove != null) remove.Pressed += Remove;
}

void Place()
{
    var hero = World.Player(this);
    if (hero == null || level == null) return;
    var at = hero.K2_GetActorLocation();
    at.X += 350;
    if (!level.Start("my-room", at, 0)) GameUI.Toast(this, level.Problem, 5);
}

void Use() => level?.Interact();                  // completes the current goal when the hero is near it
void OnChanged() { if (level != null) Log.Write($"{level.Progress} of {level.GoalCount}"); }
void Remove() => level?.Stop();                   // removes the room; the hero isn't moved
```

- `NativeLevels` needs NeoCat installed, also when playing alone. Declare `<NeoRuneRequires>NeoCat&gt;=0.4.0</NeoRuneRequires>`.
- Register the goals in the same order on every player's game, before `Start`. At most sixteen.
- In a party, the leader places the room. Everyone needs the same version of the mod.
- `Start`, `Goal` and `Interact` return `false` when they can't; `Problem` says why.
- The terrain under the room stays. Place rooms on open, flat ground.

## Fights as goals

`NativeCombat` watches game enemies that already exist. It never changes their health, damage or loot.

```csharp
fight = NativeCombat.Open(this, "gate-fight");
level.GoalAfterCombat("gold-seal", new FVector { X = 1200, Z = 80 }, 170, fight);

// later, once the room is placed: up to a few hostile enemies near the hero
fight.Bind(nearby, level.Epoch);
```

An enemy counts as defeated when it was seen alive, its health ran out, and the game removed it. One that streams out or disappears doesn't count. Enemies that keep their corpse or change phase (bosses) may never be confirmed, so choose ordinary ones.

`fight.SetAppearance("golem")` shows one of your models on those enemies for everyone with the mod.

## Spawning enemies (Offline)

```csharp
fight = NativeEncounters.Open(this);              // null unless this game is in charge and the hero is ready
if (fight == null) return;
fight.Changed += OnFight;
if (!fight.Add("bonker-a", "SW.Mob.Bonker", map.ToWorld(new FVector { X = 700 })) || !fight.Start())
    Log.Write(fight.Problem);
```

- Up to eight enemies, each by the game's own type tag. Each position must be on ground the hero can walk to, or nothing is spawned. `NativeGround.CheckMap` checks a whole map's points first.
- `Cleared` is true once every enemy's death is confirmed.
- `Close()` removes only the enemies this encounter spawned, and gives no credit for them. Call it in `ReceiveEndPlay`.

New floors aren't walkable for enemies by themselves. For streamed rooms, `NativeNavigation.Open` asks the game to build navigation; check the result with `NativeNavRegion.Path`.

## Streamed levels

`Levels/my_room.json` places actors of your mod's own classes in a level that the game streams:

```json
{ "version": 1, "actors": [ { "name": "RoomFloor", "class": "StreamedRoom", "at": [0, 0, 0] } ] }
```

`class` is an `AActor` class in your mod, which creates its own meshes. Load it with `MapRooms.LoadMod(this, "my_room", location, rotation)`, wait until `IsReady`, and call `Unload()` when you're done. Loading is per player: nothing is synchronized.

## Item rewards

`InventoryRewards.Request(this, token, itemTag)` asks the game for one of its existing items. The token names this reward (for example `"gate-first-clear"`), and is saved: the same token is never requested twice, even after a restart, so a player can't get it again by mistake. `InventoryRewards.LogInventory(this)` lists the tags of what the player carries.

The receipt's `Status` is `Queued`, `Requested`, `InventoryObserved`, `Unconfirmed` or `Failed`. Only `InventoryObserved` means the item was seen in the inventory. Don't tell the player they got an item before that.

## Encounters with a separate avatar

`Encounters.Open(this, coOp)` runs a self-contained fight: its own avatar, health, camera and controls, and enemies the mod simulates. It's a prototype and not the way to make levels for the normal hero. Pass `false` to play it without NeoCat.

These maps describe the avatar and enemies:

```json
{
  "version": 1, "title": "Arena", "entry": [0, 0, 80],
  "player": { "model": "hero", "health": 100, "damage": 25, "speed": 350, "range": 180, "cooldown": 0.45 },
  "props": [ { "model": "floor", "at": [0, 0, 0], "solid": true } ],
  "enemies": [ { "id": "golem-a", "enemy": "golem", "at": [400, 0, 80] } ],
  "navigation": { "nodes": [], "edges": [] }
}
```

with each enemy in `Enemies/golem.json`:

```json
{
  "version": 1, "model": "golem", "health": 150, "speed": 135, "damage": 12, "range": 130, "aggro": 2000, "cooldown": 1.2,
  "idle": "idle", "walk": "walk", "attack": "attack", "death": "death", "rewards": []
}
```

The real hero stays where they were and can still be hurt, so start from a safe place. Without navigation nodes, enemies walk straight at the player; `edges` are pairs of node indices.

## Limits and errors

A map holds up to 4096 props, 32 enemies and 256 navigation nodes; an enemy up to eight reward tags. File names use letters, digits, `-`, `_` and subfolders (in `Levels`, no `-`).

| Code | Meaning |
|---|---|
| NR3040 | A file in `Maps` is invalid (the message says what). |
| NR3041 | A file in `Enemies` is invalid. |
| NR3042 | A file name that can't be used. |
| NR3050 | A file in `Levels` can't be made into a level: invalid, or it names a class the mod doesn't have. |
