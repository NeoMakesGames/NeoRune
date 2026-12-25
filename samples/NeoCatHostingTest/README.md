# NeoCat Offline hosting test

This experimental test hosts an already loaded Offline world. It preserves the host's normal hero and world and forwards native game UDP through Tailcat. Both PCs need the matching NeoCat preview, this test mod, Blueprint Loader and Native Loader. Helpers start from NeoCat's mod folder and exit with the game.

The native adapter is not tied to a game build: it finds the engine's object and name tables, field offsets (by property name) and the game instance's listen-server function in the running game. If any of them cannot be identified unambiguously, hosting is refused with a named reason (`engine-objects-not-found`, `engine-fields-not-found` or `listen-function-not-found`) rather than guessing.

## First: host alone

1. With the game closed, install the folders from the test archive. Move older test mods outside `~mods`. This test uses separate Home/End/Insert/Delete/PageUp/PageDown keys and can stay installed alongside Moon Foundry. Keep Blueprint Loader.
2. Start normally, choose **Offline**, select your existing character and enter camp. Finish loading, close menus and unpause.
3. Press **Delete** for the initial diagnostics. Press **Home** to host. Wait for `hosting`, then walk and fight normally. Your hero and location should stay unchanged.
4. Press **Delete** again. The host should report `server=true`, `standalone=false`, the same possessed native hero and one player before a friend joins.

## Then: friend joins

1. Both PCs use the same archive. The friend also loads their normal character into **Offline camp** first. Both players finish normal character loading and close menus before hosting/joining.
2. Host presses **End** to copy the private invitation and shares it with the friend. The invitation grants access; keep it out of public logs/posts.
3. Friend copies that invitation to their clipboard and presses **Insert**. There is no old-relay gameplay fallback or alternative raw-travel fallback.
4. Press **Delete** on both PCs after loading. Successful attachment requires the friend's native client world and possessed client hero, plus both names in the native roster. `hosting` or increasing packet counters alone does not confirm co-op.
5. Check mutual movement, ordinary attacks and damage. If attachment and movement work, host presses **NumPad9** once for a native Bonker. Check its AI, damage, defeat and ordinary drops on both PCs; these outcomes are still experimental.
6. **PageUp** opens the log. **PageDown** closes the invitation/UDP route; return to the menu to stop the native world listener. Restart the game before switching host/join roles.

Invites are shared explicitly because two independent Offline worlds do not yet have a common in-game party through which to exchange an address.

## Verified and pending

Verified locally: the guarded native listen call preserves the same world and possessed hero in an isolated engine-only world; the game stays running and binds its UDP port. Encrypted Tailcat packet round trips, datagram boundaries, empty and maximum-size packets, invalid invitations, and native helper lifetime are checked separately.

The normal in-game solo test on November 14 confirmed hosting after ordinary Offline character startup: the native listener preserved the possessed hero, authority remained role 3, the world changed from standalone to listening, the invite became ready, and the native roster contained the host. No new crash report was observed. The isolated copied-profile automatic startup still remains in `CheckPrerequisitesLoginState`; this automation limitation is separate from the successful normal startup. The first friend test reached UDP route readiness but the native local-server attachment refused both Offline-client attempts. Attachment is not yet verified. Native co-op combat, rewards, persistence and level travel are not yet confirmed. No server authority flags, login states, entitlement checks or saved character IDs are fabricated.

If Moon Foundry is installed, test it first in standalone Offline. F7 clears its room/encounter before Home starts hosting. Moon Foundry rooms and encounter state are not yet synchronized to a joining friend; the friend phase verifies native connection/roster/movement first.

## Follow-up 0.1.2 / NeoCat 0.5.1

Each key action now displays and logs receipt. The Mods tab offers Host, Copy, Join and Diagnostics event buttons: click one, then close menus to execute it in gameplay. If no library response arrives, the test reports that explicitly. Host/join/close actions queue behind a pending status check instead of disappearing. Joining on the already-hosting PC reports the role conflict explicitly; the friend must join from their own initialized Offline world. The friend's no-visible-response report does not identify a transport or native-attachment failure stage, so this build improves that diagnosis without claiming successful joining.


## Follow-up 0.1.3 / NeoCat 0.5.2: direct native connection

Both PCs start in normal **Offline camp**, with their normal heroes loaded and menus closed. Host with Home, wait for invite ready, then End copies it. Friend copies the invite and uses Insert, or the **Join copied invite** Mods-tab button followed by closing menus.

The rejected API was the wrong handoff: UOnlineUtil.AttachToLocalServer builds a request to Minecraft's development party-manager /attach endpoint, rather than connecting directly to this game's UDP listener. The native implementation contains the development party routes and a GamePort/UDP server descriptor. This build removes that API from the join path. After normal character initialization and successful Tailcat UDP setup, the local controller requests the ordinary engine ClientTravel connection to the private loopback proxy. This is the primary path, not an automatic fallback. No development backend, authority/login modification or old gameplay relay fallback is used.

Earlier direct-travel experiments targeted uninitialized listen worlds and crashed. This test instead requires a normally initialized Offline host preserving its real hero/world. That removes the earlier invalid-host setup, but is not proof that a remote player's character initialization now succeeds. Two-PC joining, host stability, roster and mutual movement remain acceptance gates.

Diagnostics distinguish missing native world, missing local platform user, local proxy/readiness failure, travel request, observed level transition and final client/roster state. Only local user index and loopback endpoint are logged, never invitations or credentials. Requesting travel is not reported as successful connection. An existing Online camp cannot be reported as joined merely because it already has a client hero: the state must observe requested travel and a roster of at least two.

The Mods tab now also has **Show hosting log** and **Close invitation** buttons. Close all menus after clicking an action. Test joining, both roster names and mutual movement first. Do not spawn enemies or load test rooms until attachment is confirmed.

This candidate is built and checked, but requires two-PC acceptance. If it fails, keep both PCs' logs; the host's NativeWorld/roster results and the friend's transition/proxy counters identify the next stage.
