# Moon Foundry â€” native Offline combat and authored-room test

This solo test uses your normal Offline hero, camera, equipment, abilities and native inventory. It checks room placement against existing native walkable ground, then requests one real Bonker through the game's actor factory. It does not simulate damage or create a replacement player. The geometry is original author content.

## Install

With the game closed, copy `Mods/MoonFoundry` from `MoonFoundry-test.zip` into `Dungeons/Content/Paks/~mods/`. Blueprint Loader is required. Move `NeoCatHostingTest`, Moon Forge, Moon Gate and Star Party test folders outside `~mods` because their keys overlap. Keep the NeoCat library installed for the later hosting test; this solo test does not require a helper, a friend or a new SDK installation. Builds do not install anything automatically.

## One solo test

1. Start normally, choose **Offline**, load your own hero and enter an open, mostly flat playable area. Close menus and unpause. This preview requires standalone Offline, before enabling hosting.
2. **F6** checks three authored landmarks against the native navmesh and complete paths from the hero. If any point is unsupported, no room or enemy is created. Move to a clearer area and retry. A successful placement puts a low floor and corner pillars ahead of the hero, with blue entry and gold exit markers. The floor top is flush with the existing ground; no box jump is needed.
3. Walk to the blue marker and **F8**. The normal hero should remain possessed; movement, dodge, camera, equipment and abilities should remain normal. **F4** repeats the landmark/path check after placement.
4. **F5** requests one native Bonker at the room's checked combat point. The game's map marker assigns the type and session UID through normal registration; the handle waits for cached identity, live health and ASC startup. If the initialized actor lacks a controller, the request asks the game once to create its configured default AI controller. No controller class, team, health or session ID is fabricated.
5. Check whether the enemy moves, attacks and damages you. Attack with equipped melee, ranged and an artifact. **F9** records its native health, hostility, controller, UID, location and speed, plus your hero's identity/role. Spawn/type readiness is not proof of working AI or damage.
6. Defeat it normally. The gold exit stays locked until positive native health, health depletion and native `Destroyed` end-play were observed. Missing actors, failure, streaming removal and cleanup do not count as a kill. Native corpse retention or a missed zero-health sample can leave completion unconfirmed: save the log rather than treating that as success.
7. Walk to the gold marker and **F8**. Pick up ordinary native drops if any; inspect inventory and later reload to check persistence. The mod adds no extra items and does not acknowledge native reward persistence.
8. **F7** removes only this room and actors created by its requests. Cancelled pending requests keep a callback to remove a late-created actor. Existing world enemies and unrelated mod geometry are untouched. **F10** opens the log. Try F5 followed quickly by F7 once, and check that no late enemy remains.

Diagnostic snapshots are recorded every five seconds while an encounter exists. F9 adds a snapshot on demand. No invitation or private profile data is logged.

## Author APIs and limits

`NativeGround.Reachable(context, feet, out floor, out problem)` requires a close nav projection and complete native path. `CheckMap` checks a native-player `MapData`'s authored landmarks. These are checks of existing game navigation, not a navmesh generator.

`NativeWorld.GameplayReady` checks real local engine authority, the normal possessed Offline hero and a selected character. `SpawnGroundedEnemy` requests a registered native mob above checked ground. `NativeEncounters.Open` owns up to eight uniquely named requests; `Add`, `Start`, `Report`, `Cleared` and `Close` provide bounded lifecycle control. All positions are world feet positions. Every position is checked before the first request; partial failures are cancelled, never retried automatically.

`NativeEnemies.WatchLocal` supports host-local health observation before the engine assigns a native UID. A zero ID is explicitly not a network identity. The existing network-oriented `Watch` still refuses it. No UID is invented or written.

This is an authored area in an existing native world, not a registered new mission, cooked `.umap` or DLC campaign. Arbitrary new terrain/navigation, mission discovery/travel, native co-op actor identity/replication, late join and reward/save persistence remain work. This test deliberately does not treat the solo encounter state as a verified NeoCat protocol. NeoCat hosting and friend attachment remain separate tests.

The sample compiles current helper sources against the existing test SDK, so it does not rebuild a release SDK. Compilation and all 231 source regression checks passed. Combat and navigation need the normal in-game test above.

## Follow-up 0.1.1

The first normal playtest loaded the room, preserved the hero and produced a native 45/45-health Bonker with an SWAIController and observed movement. It stayed non-hostile with native UID zero and could not be attacked; combat is not verified. This build removes the player as the enemy factory instigator, a possible source of inherited player context, and reports targetability, reciprocal hostility, native ASC spawn state and cached type. This is a candidate correction, not a confirmed team/registration fix. Readiness text no longer treats health setup as combat readiness.


### Confirmed solo combat — November 14

The normal Offline test of Moon Foundry 0.1.1 confirmed the revised spawn context produces a hostile, targetable Bonker with native ASC spawn state, native SWAIController and observed movement. The same hero stayed possessed with role-3 authority. Native enemy health went from 45/45 to 21/45; the read-only observer subsequently recorded depletion plus Destroyed end-play and one confirmed death. The gold exit then completed, and scoped cleanup was recorded. No newer crash report was observed. Removing the player instigator is the only spawn-context change between the neutral and hostile playtests; the game now reports the spawned Bonker itself as instigator.

This confirms solo native enemy targeting, player-inflicted damage and observed death/progression. It does not individually verify all weapons/artifacts, enemy damage to the hero, ordinary drops or inventory persistence. UID remains zero and cached type remains None, so this is not native tracking/replication proof. Friend attachment was not tried in this run. Evidence is retained locally at `artifacts/playtests/moon-foundry-combat-user`.


### Follow-up 0.1.2: native enemy identity

Grounded spawns now go through the game's map marker instead of the earlier low-level factory request. An isolated engine test assigned nonzero session UIDs, matched cached UID/type, created native health and an SWAIController, and supported a strict observer. No UID is supplied by the mod. The prior 0.1.1 normal-hero combat result remains evidence for that older route; this new route needs its own normal-hero targeting, damage and death test.

Use the same F6/F5/F9/F7 sequence. F9 should now report a nonzero UID. Also check spawn-then-clear and a second encounter: cleanup must not affect unrelated actors. Moon Foundry still uses checked existing native navigation.

Build this test with `pwsh -File eng/build-native-level-test.ps1 -Sample MoonFoundry`. It links current helpers/tools without replacing a release SDK.


### Confirmed 0.1.2 solo acceptance

The normal Offline playtest completed two encounters with distinct game-assigned UIDs 83 and 84 and matching cached Bonker type. Native health dropped from 45 to 33.799999, hostility/targetability were true, and both deaths and room completions were confirmed. The normal hero stayed possessed with authority; cleanup and a final room=false report were recorded. No newer normal-profile crash was found. Evidence is in artifacts/playtests/moon-foundry-uid-user.

Friend attachment/replication, individual weapon/artifact coverage, enemy damage to the hero, inventory persistence and new terrain navigation are still separate acceptance gates.
