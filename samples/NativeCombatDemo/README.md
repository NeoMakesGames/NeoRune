# Moon Forge

Moon Gate's rooms with a fight in the middle: the second goal stays locked until you defeat real game enemies. It shows `NativeCombat`, which is **experimental in 2.0** (warning NR0100, accepted in the project file). See [Maps, enemies and co-op combat](../../docs/levels-and-coop.md).

The enemies' health, damage, movement and loot stay the game's. The mod only watches them. Sharing the fight between two players is not confirmed yet.

## Play

Needs Blueprint Loader and [NeoCat](../../docs/tailcat-multiplayer.md) 0.4.0 or newer, also when playing alone. Close the game and run `dotnet build -p:NeoRuneInstall=true` (the project doesn't install by default). Don't keep Moon Gate, Star Party or Crystal Arena installed at the same time: they use the same keys.

Find a flat, open area with a few ordinary enemies. Avoid bosses and enemies that revive.

| Key | |
|---|---|
| F6 | Place the rooms (in a party: the leader does this) |
| F8 | Use the goal you're standing at |
| F5 | Pick up to three living enemies within 20 metres for the fight |
| F4 | Show them as golems, or change them back |
| F7 | Remove the rooms and end the fight. The enemies stay |
| F9, F10 | Write diagnostics to the log, show the log |

An enemy counts once it was seen alive, ran out of health, and was removed by the game, so credit can come a little after it falls. Enemies that walk away or stream out don't count.

## In the code

- `NativeCombat.Open` makes the fight, `Bind` picks the enemies, `SetAppearance` changes how they look.
- `GoalAfterCombat` makes a goal that waits for the fight.
