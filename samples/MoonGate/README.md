# Moon Gate

Two connected rooms placed in the world, with three goals and a gate, played by your own hero with their normal equipment, camera and controls. It shows `NativeLevels`, which is **experimental in 2.0** (warning NR0100, accepted in the project file). See [Maps, enemies and co-op combat](../../docs/levels-and-coop.md).

Rooms, gate and goals are confirmed in solo play. Two players sharing them is not confirmed yet.

## Play

Needs Blueprint Loader and [NeoCat](../../docs/tailcat-multiplayer.md) 0.4.0 or newer, also when playing alone. Close the game and run `dotnet build -p:NeoRuneInstall=true` (the project doesn't install by default). Don't keep Moon Forge, Star Party or Crystal Arena installed at the same time: they use the same keys.

Stand in a wide, flat, clear outdoor area. The rooms are 16 by 10 metres.

| Key | |
|---|---|
| F6 | Place the rooms 3.5 metres from you (in a party: the leader does this) |
| F8 | Use the goal you're standing at: blue seal, gold seal, then the exit |
| F7 | Remove the rooms. Step off the platform first |
| F9, F10 | Write diagnostics to the log, show the log |

In co-op, everyone installs the same build. If something looks wrong, such as rubber-banding or a gate that stays closed for one player, press F9 on both PCs and keep both logs.

## In the code

- `Maps/moon-gate.json` describes the rooms, with `"player": { "mode": "native" }`.
- `ModActor.cs` registers the goals with `NativeLevels.Open` and `Goal`, places the rooms with `Start`, and reacts to `Changed`.
