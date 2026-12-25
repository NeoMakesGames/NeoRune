# Playing together with NeoCat

NeoCat is a separate mod that connects the players of a co-op party, so that the same mod on each player's game can share values and messages. Mods use it through the SDK's `Net` class. Mods that don't use `Net` or the co-op level APIs don't need it.

> **Coming soon.** NeoCat has no public download yet. It will come out separately, marked experimental, after more testing with two players. Its source is in the NeoRune repository.

## Install

Every player needs:

1. [Blueprint Loader](https://www.nexusmods.com/minecraftdungeons2/mods/2).
2. The `NeoCat` folder in `Paks\~mods`.
3. Native Loader: its `winmm.dll` next to the game's executable, in `Dungeons\Binaries\Win64` (Steam) or `WinGDK` (Xbox app, Minecraft Launcher). The NeoCat download includes it. Keep the one you have if it's already installed.

NeoCat starts and stops with the game. There is nothing else to run.

## Use it in a mod

Declare that your mod needs it:

```xml
<NeoRuneRequires>NeoCat&gt;=0.3.0</NeoRuneRequires>
```

```csharp
net = Net.Start(this);
if (net == null) return;                 // NeoCat isn't installed, or the game isn't ready
net.Received += OnMessage;
net.Share("look", "gold_armor");         // a value of this player, for everyone
net.Send("wave", "");                    // a one-off message
net.SetState("round", "2");              // a value for the whole party
```

Remove your handlers in `ReceiveEndPlay`. [Writing mods](writing-mods.md#playing-together) explains each kind of value, and the [Star Party sample](../samples/TailcatDemo/README.md) uses all of them.

- `net.NeoCatAvailable` and `net.TailcatReady` say whether NeoCat is there and whether the players are connected.
- Join co-op the normal way. The players' games find each other on their own, which can take a few seconds.
- Every player needs the same mod, in the same version.

Blueprint mods can use the class `/Game/Mods/NeoCat/API.API_C`: `Version`, `Open`, `Send`, `Share`, `Shared`, `SetState`, `State`.

## How it connects

To find each other, the games exchange connection details through public topics on [ntfy.sh](https://ntfy.sh). After that, messages go directly between the players, or through a Tailscale DERP relay when their networks don't allow a direct connection. NeoCat doesn't touch player names, aim or movement. In a two-player test, a round trip took 19 to 103 ms.

NeoRune and NeoCat have no servers of their own, and nothing goes to their author. The relays are Tailscale's free public ones: they're rate-limited and come without a guarantee, and the traffic through them is encrypted end to end. On a direct connection, the players' computers can see each other's IP address, as in any peer-to-peer game. Tell your players this on your mod's page.

Messages sent while disconnected wait (up to 512) and are delivered after reconnecting. They don't survive closing the game. Players who join later get the shared values and party state, not old messages.

**Treat what arrives as untrusted.** NeoCat doesn't prove who a player is, and another player's mod can send anything. Don't use it for something that must not be faked.

## Building NeoCat

For maintainers: `eng/build-native-loader.ps1` builds the pinned Native Loader (Visual Studio C++ tools), and `eng/build-native-multiplayer.ps1 -RebuildCompanion` builds NeoCat. `eng/test-neocat-native.py` and `eng/test-tailcat.py` check startup, shutdown and real traffic on one PC.
