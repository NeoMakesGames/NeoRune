# Crystal Arena

A self-contained fight against three golems, with its own avatar, health, camera and controls. It shows `Encounters`, which is **experimental in 2.0** (warning NR0100, accepted in the project file) and a prototype: to make levels for the player's normal hero, start from [Moon Gate](../MoonGate/README.md) instead. See [Maps, enemies and co-op combat](../../docs/levels-and-coop.md).

Clearing the arena alone is confirmed. Co-op and item rewards are not confirmed yet.

## Play

Needs Blueprint Loader and [NeoCat](../../docs/tailcat-multiplayer.md) 0.4.0 or newer. Close the game and build. Don't keep Moon Gate, Moon Forge or Star Party installed at the same time: they use the same keys.

Start from a safe place: your real hero stays where they were and can still be hurt.

| Key | |
|---|---|
| F6 | Enter the arena |
| WASD, left mouse, Space | Move, attack the nearest enemy, dodge |
| F7 or Escape | Leave (for the whole party) |
| F8 | Before entering: log the item tags in your inventory |

## In the code

- `Maps/arena.json`: the arena, the avatar's numbers and where the golems start.
- `Enemies/golem.json`: the golem's model, numbers and rewards. The rewards list is empty. To try one, put an item tag that F8 logged in it.
- `ModActor.cs`: `Encounters.Open(this, true)`, `Start` and `Stop`. With `false`, it runs without NeoCat.

The models, textures and animations were made for this sample.
