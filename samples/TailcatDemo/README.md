# Star Party — NeoRune + NeoCat example

A complete example of a co-op mod: crystals around each player, with colours and themes the party shares. In the game it's called NeoCat Star Party.

Needs Blueprint Loader, and NeoCat 0.3.0 or newer with Native Loader, on every player's PC.

## What the example teaches

- `Net.Start(this)` obtains the thin SDK client; null means the dependency or game context is unavailable.
- `TailcatReady` gates the interactive ping/starburst; disconnected networking does not send gameplay over the bootstrap relay.
- `Send` / `Received` carry transient starbursts, ping/pong and the ten-message reliability test.
- `Share` / `Shared` / `SharedChanged` synchronize each player's chosen crystal colour.
- `SetState` / `State` / `StateChanged` synchronize the party-wide orbit/disco theme.
- `Peers` identifies players running this mod. The game's own replicated pawns provide visual positions; the sample sends no per-frame position stream.
- `ReceiveEndPlay` unsubscribes event handlers and destroys visual actors.

`ModActor.cs` contains networking, input and notifications. `Visuals.cs` maps shared values/state onto per-player halos and reuses a bounded set of visual actors. `Crystal.cs` builds eight-triangle procedural crystals without duplicate backfaces. `Images` supplies coloured unlit swatches with explicit white vertex tints. `Sounds/starburst.wav` is an original synthesized effect played positionally for a received starburst.

## Build and play

Install [NeoCat](../../docs/tailcat-multiplayer.md), close the game and run `dotnet build` in this folder. Every player needs the same version of the sample.

Wait until the sample says it's connected on both PCs, then:

| Key | |
|---|---|
| F5 | Ping the other players |
| F6 | A starburst and a chime that everyone sees and hears |
| F7 | Send ten messages and check that all arrive |
| F8 | Change your crystal colour |
| F9 | Change the party's motion theme |
| F10 | Show the log |

The effects are only visual and have no collision.
