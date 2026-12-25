# Star Party — NeoRune + NeoCat example

A complete example NeoRune mod using the separately installed NeoCat library. Folder/project ID `TailcatDemo` is retained so existing co-op installs keep the same network identity; the displayed title is NeoCat Star Party.

Requires Blueprint Loader, Native Loader and NeoCat >= 0.3.0 on both PCs. NeoCat is published/distributed separately. This sample does not embed its networking implementation. Install the sample beside NeoCat; use matching sample versions in the same co-op party.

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

Build the NeoRune SDK locally first, then run `dotnet build samples/TailcatDemo -p:NeoRuneInstall=false` from the repository root. Output is `samples/TailcatDemo/bin/NeoRune/Pak`. Install its files under `~mods/TailcatDemo` while the game is closed. Install NeoCat separately using its own package instructions.

F5 ping, F6 shared starburst/chime, F7 ten-message reliability burst, F8 crystal colour, F9 shared motion theme, F10 logs. Wait for Tailcat connected on both PCs. F8 remains effective in both themes; F9 changes motion. Effects have no collision and are cosmetic, not authoritative game logic.

The library-only NeoCat archive contains no sample effects or key bindings. `NeoCat-native-test.zip` is a convenience development bundle containing both separate mods and the Native Loader dependency.
