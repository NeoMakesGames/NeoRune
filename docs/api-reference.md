# API reference

Every public type and member of the `NeoRune` namespace, generated from the SDK's doc comments (`neorune apidocs`).
The [SDK reference](sdk-reference.md) explains them by topic, with examples.

## AssetAttribute

*class*: Puts a class, Blueprint interface, struct or enum of the mod at a path of your choosing (instead of /Game/Mods/<Mod>/<Name>), so other mods and Blueprints can load it by that path: `[Asset("/Game/Mods/Shared/BPI_Greeter")]`. The asset is named after the path's last part. A struct can keep another struct's identity with `Guid` and its fields' exact names with [UName].

| Member | |
|---|---|
| `string Path {get;}` |  |
| `string? Guid {get;set;}` | A struct's GUID ("8C0A1B2C-..."), as the struct it stands in for has it. Default: made from the path. |
| `AssetAttribute(string path)` |  |

## BFL_ModSettings

*class*: Blueprint Loader 2.0's BFL_ModSettings. The parameter order is what the game calls: inputs, then the hidden world context, then the outputs (checked against Blueprint Loader's own cooked calls).

| Member | |
|---|---|
| `static void SetModSetting(UObject mod, string id, string value, UObject worldContext)` |  |
| `static void SetModSettingBool(UObject mod, string id, bool value, UObject worldContext)` |  |
| `static void SetModSettingNumber(UObject mod, string id, double value, UObject worldContext)` |  |
| `static void SetModSettingInt(UObject mod, string id, int value, UObject worldContext)` |  |
| `static void SetModKeybind(UObject mod, string id, FKey key, FKey secondaryKey, UObject worldContext)` |  |
| `static void GetModSetting(UObject mod, string id, string fallback, UObject worldContext, out string value, out bool found)` |  |
| `static void GetModSettingBool(UObject mod, string id, bool fallback, UObject worldContext, out bool value, out bool found)` |  |
| `static void GetModSettingNumber(UObject mod, string id, double fallback, UObject worldContext, out double value, out bool found)` |  |
| `static void GetModSettingInt(UObject mod, string id, int fallback, UObject worldContext, out int value, out bool found)` |  |

## CombatBody

*class*: The visible, solid body of a player avatar or enemy in a NeoCat-hosted encounter. It only shows and moves what the host simulates: it never deals native game damage or changes the inventory.

| Member | |
|---|---|
| `ModModel? Visual` |  |
| `float Health` |  |
| `float MaxHealth` |  |
| `int Phase` |  |
| `FVector Desired` |  |
| `double DesiredYaw` |  |
| `bool Remote` |  |
| `double LastAttack` |  |
| `double LastInput` |  |
| `double DownAt` |  |
| `double MoveX` |  |
| `double MoveY` |  |
| `int InputSequence` |  |
| `int LastInputSequence` |  |
| `int LastSnapshot` |  |
| `double RespawnAt` |  |
| `bool Predicted` |  |
| `bool AttackPressed` |  |
| `EnemyData? Enemy` |  |
| `CombatBody? AttackTarget` |  |
| `double AttackUntil` |  |
| `double DashUntil` |  |
| `double NextDash` |  |
| `bool Build(string model, FVector at, float health)` |  |
| `void Authority(bool value)` |  |
| `void Predict()` |  |
| `void Step(double x, double y, float speed, float dt)` |  |
| `void Reposition(FVector position)` |  |
| `override void ReceiveTick(float delta)` |  |

## CombatHud

*class*: The status line shown during a NeoCat-hosted encounter.

| Member | |
|---|---|
| `bool Build()` |  |
| `void Status(string value)` |  |

## CombatView

*class*: The local player's camera, input and HUD for a `CombatBody` avatar in a NeoCat-hosted encounter. It only reads input: the host simulation owns the body's movement and health.

| Member | |
|---|---|
| `CombatBody? Body` |  |
| `event TimerEvent ExitRequested` |  |
| `bool Begin(CombatBody body)` |  |
| `double MoveX()` |  |
| `double MoveY()` |  |
| `bool Attack()` |  |
| `bool Dodge()` |  |
| `void Status(string value)` |  |
| `void HideNativePlayers()` |  |
| `override void ReceiveTick(float delta)` |  |

## CombatWire

*static class*: Escapes values for encounter network messages. Internal plumbing.

| Member | |
|---|---|
| `static string Encode(string value)` |  |
| `static string Decode(string value)` |  |
| `static bool Number(string text)` |  |
| `static bool Input(string epoch, string term, string packet, int lastSequence)` |  |
| `static bool Integer(string text)` |  |
| `static double Distance(FVector a, FVector b)` |  |
| `static bool Position(string x, string y, string z)` |  |
| `static bool InWorld(FVector p)` |  |
| `static FVector Vector(string x, string y, string z)` |  |
| `static bool Clear(UObject context, CombatBody a, CombatBody b)` |  |

## CompileWithAttribute

*class*: SDK use: when the marked class is compiled into a mod, also compile the named class of the same namespace. For a class that's only loaded by path at run time (and so never referenced), e.g. code that depends on a game plugin.

| Member | |
|---|---|
| `string ClassName {get;}` |  |
| `CompileWithAttribute(string className)` |  |

## Coroutine

*static class*: Coroutines: step-by-step code without chains of timer callbacks. A coroutine is a method of your class returning `IEnumerator`; each `yield return` pauses it. (example in the source) `yield return null` waits for the next frame and `yield break` ends the coroutine. Waiting uses the game's timers, so nothing runs while a coroutine waits (and game time stops while the game is paused). Starting a coroutine that is already running restarts it. Its locals are fields of the class behind the scenes, so each coroutine runs once at a time per object.

| Member | |
|---|---|
| `static void Start(IEnumerator routine)` | Runs the coroutine's first step now (until its first yield). Restarts it if it was running. |
| `static void Stop(IEnumerator routine)` | Stops the coroutine (the arguments in `Stop(Countdown(0))` are ignored). |
| `static bool IsRunning(IEnumerator routine)` | Whether the coroutine is running (waiting counts as running). |
| `static object? Wait(float seconds)` | Use as `yield return Coroutine.Wait(seconds)`: continues after that much game time. |
| `static void ResumeAfter(UObject owner, string functionName, float seconds)` | Used by the compiled coroutines: calls the coroutine's function again after seconds (0: the next frame). |
| `static void Cancel(UObject owner, string functionName)` | Used by the compiled coroutines: cancels a pending step. |

## Debug

*static class*: Debugging helpers that write to the mod's log (see `Log`).

| Member | |
|---|---|
| `static void DumpActor(AActor? actor)` | Logs an actor and each of its components: class, mesh, attach parent and socket, relative transform and visibility. The quickest way to see how the game builds something, e.g. which socket a piece of armor is attached to. |

## Encounters

*static class*: Starts NeoCat-hosted encounters on an authored map (`ModEncounter`).

| Member | |
|---|---|
| `static ModEncounter? Open(UObject context, bool coOp)` | One encounter controller per mod/level. Co-op uses the separately installed NeoCat library. |

## EnemyData

*class*: A custom enemy definition from the mod's `Enemies` folder: its model, stats, animations and rewards.

| Member | |
|---|---|
| `List<string> ModelNames` |  |
| `List<float> Stats` |  |
| `List<string> Animations` |  |
| `List<string> Rewards` |  |
| `bool Valid { get; }` |  |

## FName

*struct*: An Unreal FName. Converts implicitly from string literals.

| Member | |
|---|---|
| `static implicit operator FName(string value)` |  |
| `override string ToString()` |  |
| `static bool operator ==(FName a, FName b)` |  |
| `static bool operator !=(FName a, FName b)` |  |
| `static FName None { get; }` |  |
| `bool Equals(FName other)` |  |
| `override bool Equals(object? obj)` |  |
| `override int GetHashCode()` |  |

## FText

*struct*: An Unreal FText (localized display text). Converts implicitly from string.

| Member | |
|---|---|
| `static implicit operator FText(string value)` |  |
| `override string ToString()` |  |

## GameChannels

*static class*: The game's message channels (its SW.GMR gameplay tags), for `Listen`. Where a channel says "Payload", that type was checked in game: listen with it (`StructOf{T}`) and read it with `Read{T}`. For the others, `LogAll` shows when they fire. Generated from the game's tag config (build 25754144).

| Member | |
|---|---|
| `const string All ` | SW.GMR. |
| `const string Ability ` | SW.GMR.Ability. |
| `const string AbilityActivationFailed ` | SW.GMR.Ability.ActivationFailed. Payload: `FSWAbilityFailPayload`. |
| `const string AbilityCooldownChanged ` | SW.GMR.Ability.CooldownChanged. |
| `const string AbilityCooldownEnded ` | SW.GMR.Ability.CooldownEnded. |
| `const string AccountLink ` | SW.GMR.AccountLink. |
| `const string AccountLinkCompleted ` | SW.GMR.AccountLink.Completed. |
| `const string AccountLinkInternal ` | SW.GMR.AccountLink.Internal. |
| `const string AccountLinkInternalCodeChanged ` | SW.GMR.AccountLink.Internal.CodeChanged. |
| `const string AccountLinkToggle ` | SW.GMR.AccountLink.Toggle. |
| `const string AccountLinkUpdate ` | SW.GMR.AccountLink.Update. |
| `const string AccountUnLink ` | SW.GMR.AccountUnLink. |
| `const string AccountUnLinkCompleted ` | SW.GMR.AccountUnLink.Completed. |
| `const string AccountUnLinkUpdate ` | SW.GMR.AccountUnLink.Update. |
| `const string ActorTornOff ` | SW.GMR.ActorTornOff. Payload: `FActorTornOffPayload`. |
| `const string Area ` | SW.GMR.Area. |
| `const string AreaReset ` | SW.GMR.Area.Reset. |
| `const string ArenaFight ` | SW.GMR.ArenaFight. |
| `const string ArenaFightEvent ` | SW.GMR.ArenaFight.Event. |
| `const string Blocked ` | SW.GMR.Blocked. |
| `const string BlockedPlayers ` | SW.GMR.Blocked.Players. |
| `const string BlockedPlayersUpdate ` | SW.GMR.Blocked.Players.Update. |
| `const string Character ` | SW.GMR.Character. |
| `const string CharacterSelect ` | SW.GMR.Character.Select. |
| `const string CharacterSelectResult ` | SW.GMR.Character.Select.Result. |
| `const string CharacterSelectStart ` | SW.GMR.Character.Select.Start. |
| `const string CharacterSelectionFlow ` | SW.GMR.CharacterSelectionFlow. |
| `const string CharacterSelectionFlowAborted ` | SW.GMR.CharacterSelectionFlow.Aborted. |
| `const string CharacterSelectionFlowFailedWithError ` | SW.GMR.CharacterSelectionFlow.FailedWithError. |
| `const string CharacterSelectionFlowSucceeded ` | SW.GMR.CharacterSelectionFlow.Succeeded. |
| `const string CheckPrivileges ` | SW.GMR.CheckPrivileges. |
| `const string CheckPrivilegesBegin ` | SW.GMR.CheckPrivileges.Begin. Payload: `FEmptyMessage`. |
| `const string CheckPrivilegesEnd ` | SW.GMR.CheckPrivileges.End. Payload: `FEmptyMessage`. |
| `const string Client ` | SW.GMR.Client. |
| `const string ClientApply ` | SW.GMR.Client.Apply. |
| `const string ClientApplyLoadout ` | SW.GMR.Client.Apply.Loadout. Payload: `FClientLoadoutPayload`. |
| `const string ClientMove ` | SW.GMR.Client.Move. |
| `const string ClientMoveCorrection ` | SW.GMR.Client.Move.Correction. |
| `const string CloneAndSelectCharacter ` | SW.GMR.CloneAndSelectCharacter. |
| `const string CloneAndSelectCharacterFailedWithError ` | SW.GMR.CloneAndSelectCharacter.FailedWithError. |
| `const string CloneAndSelectCharacterSucceeded ` | SW.GMR.CloneAndSelectCharacter.Succeeded. |
| `const string CreateAndSelectCharacter ` | SW.GMR.CreateAndSelectCharacter. |
| `const string CreateAndSelectCharacterFailedWithError ` | SW.GMR.CreateAndSelectCharacter.FailedWithError. |
| `const string CreateAndSelectCharacterSucceeded ` | SW.GMR.CreateAndSelectCharacter.Succeeded. |
| `const string Disconnect ` | SW.GMR.Disconnect. |
| `const string DisconnectTimer ` | SW.GMR.Disconnect.Timer. |
| `const string DisconnectTimerStart ` | SW.GMR.Disconnect.Timer.Start. |
| `const string DisconnectTimerStop ` | SW.GMR.Disconnect.Timer.Stop. |
| `const string DoorMapMarker ` | SW.GMR.DoorMapMarker. |
| `const string DoorMapMarkerRequestAdd ` | SW.GMR.DoorMapMarker.RequestAdd. |
| `const string DoorMapMarkerRequestRemove ` | SW.GMR.DoorMapMarker.RequestRemove. |
| `const string Force ` | SW.GMR.Force. |
| `const string ForceSpawnVolume ` | SW.GMR.Force.SpawnVolume. |
| `const string ForceSpawnVolumeCooldown ` | SW.GMR.Force.SpawnVolume.Cooldown. |
| `const string Friend ` | SW.GMR.Friend. |
| `const string FriendInvite ` | SW.GMR.Friend.Invite. |
| `const string FriendInviteSent ` | SW.GMR.Friend.Invite.Sent. |
| `const string FriendIsJoinable ` | SW.GMR.Friend.IsJoinable. |
| `const string Friends ` | SW.GMR.Friends. |
| `const string FriendsUpdate ` | SW.GMR.Friends.Update. |
| `const string Game ` | SW.GMR.Game. |
| `const string GameContext ` | SW.GMR.Game.Context. |
| `const string GameContextChange ` | SW.GMR.Game.Context.Change. |
| `const string GameMatch ` | SW.GMR.Game.Match. |
| `const string GameMatchServerRequested ` | SW.GMR.Game.Match.ServerRequested. |
| `const string GameMatchStart ` | SW.GMR.Game.Match.Start. |
| `const string GudianceLine ` | SW.GMR.GudianceLine. |
| `const string GudianceLineTrigger ` | SW.GMR.GudianceLine.Trigger. Payload: `FEmptyMessage`. |
| `const string Inventory ` | SW.GMR.Inventory. |
| `const string InventoryAssetsLoaded ` | SW.GMR.Inventory.AssetsLoaded. |
| `const string InventoryChanged ` | SW.GMR.Inventory.Changed. |
| `const string Item ` | SW.GMR.Item. |
| `const string ItemEquipped ` | SW.GMR.Item.Equipped. Payload: `FPlayerItemEntryPayload`. |
| `const string ItemHighlight ` | SW.GMR.Item.Highlight. |
| `const string LiveEventQuests ` | SW.GMR.LiveEventQuests. |
| `const string LiveEventQuestsUpdate ` | SW.GMR.LiveEventQuests.Update. |
| `const string LobbyTakeover ` | SW.GMR.LobbyTakeover. |
| `const string LobbyTakeoverFetched ` | SW.GMR.LobbyTakeover.Fetched. (Its payload struct, LobbyTakeoverFetchedPayload, went away in 1.2.2.0.) |
| `const string Login ` | SW.GMR.Login. |
| `const string LoginBrowser ` | SW.GMR.Login.Browser. |
| `const string LoginBrowserClose ` | SW.GMR.Login.Browser.Close. |
| `const string LoginBrowserURL ` | SW.GMR.Login.Browser.URL. |
| `const string LoginBrowserURLChanged ` | SW.GMR.Login.Browser.URL.Changed. |
| `const string Matchmake ` | SW.GMR.Matchmake. |
| `const string MatchmakeCancel ` | SW.GMR.Matchmake.Cancel. |
| `const string MatchmakeComplete ` | SW.GMR.Matchmake.Complete. |
| `const string MatchmakeStart ` | SW.GMR.Matchmake.Start. |
| `const string MinecartStation ` | SW.GMR.MinecartStation. |
| `const string MinecartStationDiscover ` | SW.GMR.MinecartStation.Discover. |
| `const string MinecartStationInteract ` | SW.GMR.MinecartStation.Interact. |
| `const string MinecartStationInteractBegin ` | SW.GMR.MinecartStation.Interact.Begin. |
| `const string MinecartStationInteractEnd ` | SW.GMR.MinecartStation.Interact.End. |
| `const string NMT ` | SW.GMR.NMT. |
| `const string NMTSecondaryPlayerRemoved ` | SW.GMR.NMT.SecondaryPlayerRemoved. |
| `const string NMTSecondaryPlayerRemovedReceive ` | SW.GMR.NMT.SecondaryPlayerRemoved.Receive. |
| `const string Onboarding ` | SW.GMR.Onboarding. |
| `const string OnboardingComplete ` | SW.GMR.Onboarding.Complete. Payload: `FOnboardingPayload`. |
| `const string OnboardingCompleteActionList ` | SW.GMR.Onboarding.Complete.ActionList. |
| `const string OnboardingCompleteBanner ` | SW.GMR.Onboarding.Complete.Banner. |
| `const string OnboardingCompleteCustom ` | SW.GMR.Onboarding.Complete.Custom. |
| `const string OnboardingCompleteInWorld ` | SW.GMR.Onboarding.Complete.InWorld. |
| `const string OnboardingCompletePanel ` | SW.GMR.Onboarding.Complete.Panel. |
| `const string OnboardingCompleteTextPanel ` | SW.GMR.Onboarding.Complete.TextPanel. |
| `const string OnboardingCompleteToast ` | SW.GMR.Onboarding.Complete.Toast. |
| `const string OnboardingCompleteTutorialEntry ` | SW.GMR.Onboarding.Complete.TutorialEntry. |
| `const string OnboardingDismiss ` | SW.GMR.Onboarding.Dismiss. |
| `const string OnboardingFeelingLonely ` | SW.GMR.Onboarding.FeelingLonely. |
| `const string OnboardingStart ` | SW.GMR.Onboarding.Start. Payload: `FOnboardingPayload`. |
| `const string OnboardingStartActionList ` | SW.GMR.Onboarding.Start.ActionList. |
| `const string OnboardingStartBanner ` | SW.GMR.Onboarding.Start.Banner. |
| `const string OnboardingStartCustom ` | SW.GMR.Onboarding.Start.Custom. |
| `const string OnboardingStartInWorld ` | SW.GMR.Onboarding.Start.InWorld. |
| `const string OnboardingStartPanel ` | SW.GMR.Onboarding.Start.Panel. |
| `const string OnboardingStartTextPanel ` | SW.GMR.Onboarding.Start.TextPanel. |
| `const string OnboardingStartToast ` | SW.GMR.Onboarding.Start.Toast. |
| `const string OnboardingStartTutorialEntry ` | SW.GMR.Onboarding.Start.TutorialEntry. |
| `const string Party ` | SW.GMR.Party. |
| `const string PartyJoin ` | SW.GMR.Party.Join. |
| `const string PartyJoinAttempted ` | SW.GMR.Party.Join.Attempted. |
| `const string PartyMatchmaking ` | SW.GMR.Party.Matchmaking. |
| `const string PartyMatchmakingRequest ` | SW.GMR.Party.Matchmaking.Request. |
| `const string PartyMatchmakingRequestTaking ` | SW.GMR.Party.Matchmaking.Request.Taking. |
| `const string PartyMatchmakingRequestTakingLong ` | SW.GMR.Party.Matchmaking.Request.Taking.Long. |
| `const string PartyServer ` | SW.GMR.Party.Server. |
| `const string PartyServerRequest ` | SW.GMR.Party.Server.Request. |
| `const string PartyServerRequestTaking ` | SW.GMR.Party.Server.Request.Taking. |
| `const string PartyServerRequestTakingLong ` | SW.GMR.Party.Server.Request.Taking.Long. |
| `const string PartySign ` | SW.GMR.Party.Sign. |
| `const string PartySignOut ` | SW.GMR.Party.Sign.Out. |
| `const string PartySignOutPlayer ` | SW.GMR.Party.Sign.Out.Player. |
| `const string PartyUpdate ` | SW.GMR.Party.Update. |
| `const string PartyVoting ` | SW.GMR.PartyVoting. |
| `const string PartyVotingCancelled ` | SW.GMR.PartyVoting.Cancelled. |
| `const string PartyVotingComplete ` | SW.GMR.PartyVoting.Complete. |
| `const string PartyVotingEnded ` | SW.GMR.PartyVoting.Ended. |
| `const string PartyVotingStart ` | SW.GMR.PartyVoting.Start. |
| `const string PartyVotingVotesUpdated ` | SW.GMR.PartyVoting.VotesUpdated. |
| `const string Pawn ` | SW.GMR.Pawn. |
| `const string PawnLocal ` | SW.GMR.Pawn.Local. |
| `const string PawnLocalPossessed ` | SW.GMR.Pawn.Local.Possessed. |
| `const string PawnLocalUnpossessed ` | SW.GMR.Pawn.Local.Unpossessed. |
| `const string PawnOnline ` | SW.GMR.Pawn.Online. |
| `const string PawnOnlinePossessed ` | SW.GMR.Pawn.Online.Possessed. |
| `const string PawnOnlineUnpossessed ` | SW.GMR.Pawn.Online.Unpossessed. |
| `const string Platform ` | SW.GMR.Platform. |
| `const string PlatformFTUE ` | SW.GMR.Platform.FTUE. |
| `const string PlatformFTUECrossplay ` | SW.GMR.Platform.FTUE.Crossplay. |
| `const string PlatformFTUECrossplayEnabled ` | SW.GMR.Platform.FTUE.Crossplay.Enabled. |
| `const string PlatformNet ` | SW.GMR.Platform.Net. |
| `const string PlatformNetConnect ` | SW.GMR.Platform.Net.Connect. |
| `const string PlatformNetDisconnect ` | SW.GMR.Platform.Net.Disconnect. |
| `const string PlatformPrivileges ` | SW.GMR.Platform.Privileges. |
| `const string PlatformPrivilegesUpdated ` | SW.GMR.Platform.Privileges.Updated. |
| `const string Player ` | SW.GMR.Player. |
| `const string PlayerCharacter ` | SW.GMR.Player.Character. |
| `const string PlayerCharacterActive ` | SW.GMR.Player.Character.Active. |
| `const string PlayerCharacterUpdate ` | SW.GMR.Player.Character.Update. |
| `const string PlayerDamage ` | SW.GMR.Player.Damage. |
| `const string PlayerDamageNumber ` | SW.GMR.Player.Damage.Number. |
| `const string PlayerInactivity ` | SW.GMR.Player.Inactivity. |
| `const string PlayerInactivityCountdown ` | SW.GMR.Player.Inactivity.Countdown. |
| `const string PlayerInactivityCountdownStart ` | SW.GMR.Player.Inactivity.Countdown.Start. |
| `const string PlayerInactivityCountdownStop ` | SW.GMR.Player.Inactivity.Countdown.Stop. |
| `const string PlayerController ` | SW.GMR.PlayerController. |
| `const string PlayerControllerLogin ` | SW.GMR.PlayerController.Login. |
| `const string PlayerControllerLogout ` | SW.GMR.PlayerController.Logout. |
| `const string PlayerControllerPreLogout ` | SW.GMR.PlayerController.PreLogout. |
| `const string PlayerTeleportCompleted ` | SW.GMR.PlayerTeleportCompleted. |
| `const string PlayerTeleportCompletedTelemetry ` | SW.GMR.PlayerTeleportCompletedTelemetry. Payload: `FTeleportCompleteTelemetryMessage`. |
| `const string PlayerTeleportStarted ` | SW.GMR.PlayerTeleportStarted. Payload: `FEmptyMessage`. |
| `const string PrivilegeCheck ` | SW.GMR.PrivilegeCheck. |
| `const string PrivilegeCheckComplete ` | SW.GMR.PrivilegeCheck.Complete. |
| `const string Quest ` | SW.GMR.Quest. |
| `const string QuestAcceptance ` | SW.GMR.Quest.Acceptance. |
| `const string QuestAcceptanceShowUpdate ` | SW.GMR.Quest.Acceptance.ShowUpdate. |
| `const string RedeemCode ` | SW.GMR.RedeemCode. |
| `const string RedeemCodeFailed ` | SW.GMR.RedeemCode.Failed. |
| `const string RedeemCodeSucceeded ` | SW.GMR.RedeemCode.Succeeded. |
| `const string SaveGame ` | SW.GMR.SaveGame. |
| `const string SaveGameBegin ` | SW.GMR.SaveGame.Begin. |
| `const string SaveGameError ` | SW.GMR.SaveGame.Error. |
| `const string Secondary ` | SW.GMR.Secondary. |
| `const string SecondaryPlayer ` | SW.GMR.Secondary.Player. |
| `const string SecondaryPlayerInput ` | SW.GMR.Secondary.Player.Input. |
| `const string SecondaryPlayerInputConnected ` | SW.GMR.Secondary.Player.Input.Connected. |
| `const string SecondaryPlayerInputConnectedChanged ` | SW.GMR.Secondary.Player.Input.Connected.Changed. |
| `const string SecondaryPlayerRemoved ` | SW.GMR.Secondary.Player.Removed. |
| `const string SecondaryPlayerRemovedInactivity ` | SW.GMR.Secondary.Player.Removed.Inactivity. |
| `const string SecondaryPlayerRequest ` | SW.GMR.Secondary.Player.Request. |
| `const string SecondaryPlayerRequestLeave ` | SW.GMR.Secondary.Player.Request.Leave. |
| `const string SelectActiveCharacter ` | SW.GMR.SelectActiveCharacter. |
| `const string SelectActiveCharacterFailedWithError ` | SW.GMR.SelectActiveCharacter.FailedWithError. |
| `const string SelectActiveCharacterSucceeded ` | SW.GMR.SelectActiveCharacter.Succeeded. |
| `const string Server ` | SW.GMR.Server. |
| `const string ServerApply ` | SW.GMR.Server.Apply. |
| `const string ServerApplyLoadout ` | SW.GMR.Server.Apply.Loadout. |
| `const string ServerLoad ` | SW.GMR.Server.Load. |
| `const string ServerLoadCharacter ` | SW.GMR.Server.Load.Character. |
| `const string ServerLoadCharacterError ` | SW.GMR.Server.Load.Character.Error. |
| `const string Session ` | SW.GMR.Session. |
| `const string SessionInvites ` | SW.GMR.Session.Invites. |
| `const string SessionInvitesUpdate ` | SW.GMR.Session.Invites.Update. |
| `const string Set ` | SW.GMR.Set. |
| `const string SetOnline ` | SW.GMR.Set.Online. |
| `const string SetOnlineDataTable ` | SW.GMR.Set.Online.DataTable. |
| `const string SetOnlineDataTableText ` | SW.GMR.Set.Online.DataTable.Text. |
| `const string Settings ` | SW.GMR.Settings. |
| `const string SettingsApplied ` | SW.GMR.Settings.Applied. Payload: `FSettingChangedPayload`. |
| `const string SettingsAppliedColorToken ` | SW.GMR.Settings.Applied.ColorToken. Payload: `FColorTokenMessage`. |
| `const string SettingsAppliedDualsenseAdaptiveTrigger ` | SW.GMR.Settings.Applied.DualsenseAdaptiveTrigger. |
| `const string SettingsAppliedEventLog ` | SW.GMR.Settings.Applied.EventLog. |
| `const string SettingsAppliedEventLogMessageSound ` | SW.GMR.Settings.Applied.EventLog.MessageSound. |
| `const string SettingsAppliedGamepadVibration ` | SW.GMR.Settings.Applied.GamepadVibration. |
| `const string SettingsAppliedGfx ` | SW.GMR.Settings.Applied.Gfx. |
| `const string SettingsAppliedGfxPostProssesQuality ` | SW.GMR.Settings.Applied.Gfx.PostProssesQuality. |
| `const string SettingsAppliedGfxShadowQuality ` | SW.GMR.Settings.Applied.Gfx.ShadowQuality. |
| `const string SettingsAppliedGfxTextureQuality ` | SW.GMR.Settings.Applied.Gfx.TextureQuality. |
| `const string SettingsAppliedGfxVisualEffectQuality ` | SW.GMR.Settings.Applied.Gfx.VisualEffectQuality. |
| `const string SettingsAppliedHigh ` | SW.GMR.Settings.Applied.High. |
| `const string SettingsAppliedHighContrast ` | SW.GMR.Settings.Applied.High.Contrast. |
| `const string SettingsAppliedHighContrastMode ` | SW.GMR.Settings.Applied.High.Contrast.Mode. Payload: `FHighContrastMessage`. |
| `const string SettingsAppliedInventory ` | SW.GMR.Settings.Applied.Inventory. |
| `const string SettingsAppliedInventoryMiniInventoryAsPrimary ` | SW.GMR.Settings.Applied.Inventory.MiniInventoryAsPrimary. |
| `const string SettingsAppliedInvincibility ` | SW.GMR.Settings.Applied.Invincibility. |
| `const string SettingsAppliedReadableFont ` | SW.GMR.Settings.Applied.ReadableFont. |
| `const string SettingsAppliedReduceUIMotion ` | SW.GMR.Settings.Applied.ReduceUIMotion. |
| `const string SettingsAppliedShow ` | SW.GMR.Settings.Applied.Show. |
| `const string SettingsAppliedShowSouls ` | SW.GMR.Settings.Applied.Show.Souls. |
| `const string SettingsAppliedShowSoulsCost ` | SW.GMR.Settings.Applied.Show.Souls.Cost. |
| `const string SettingsAppliedSubtitles ` | SW.GMR.Settings.Applied.Subtitles. |
| `const string SettingsAppliedSubtitlesBackgroundOpacity ` | SW.GMR.Settings.Applied.Subtitles.BackgroundOpacity. |
| `const string SettingsAppliedSubtitlesColor ` | SW.GMR.Settings.Applied.Subtitles.Color. |
| `const string SettingsAppliedSubtitlesSize ` | SW.GMR.Settings.Applied.Subtitles.Size. |
| `const string SettingsDifficultyLevel ` | SW.GMR.Settings.DifficultyLevel. |
| `const string SettingsDifficultyLevelChanged ` | SW.GMR.Settings.DifficultyLevel.Changed. |
| `const string SettingsLoaded ` | SW.GMR.Settings.Loaded. Payload: `FSettingsLoadedPayload`. |
| `const string SettingsOnboarding ` | SW.GMR.Settings.Onboarding. |
| `const string SettingsOnboardingEnabled ` | SW.GMR.Settings.Onboarding.Enabled. |
| `const string ShowCredits ` | SW.GMR.ShowCredits. |
| `const string SoulImbalance ` | SW.GMR.SoulImbalance. |
| `const string SoulImbalanceAppliedToPlayer ` | SW.GMR.SoulImbalance.AppliedToPlayer. |
| `const string SoulImbalanceRemovedFromPlayer ` | SW.GMR.SoulImbalance.RemovedFromPlayer. |
| `const string SoulStatedMob ` | SW.GMR.SoulStatedMob. |
| `const string SoulStatedMobAdded ` | SW.GMR.SoulStatedMob.Added. |
| `const string SoulStatedMobDespawn ` | SW.GMR.SoulStatedMob.Despawn. |
| `const string SoulStatedMobHighlight ` | SW.GMR.SoulStatedMob.Highlight. |
| `const string SoulStatedMobRemoved ` | SW.GMR.SoulStatedMob.Removed. |
| `const string SoulStatedMobSpawn ` | SW.GMR.SoulStatedMob.Spawn. |
| `const string SoulStorm ` | SW.GMR.SoulStorm. |
| `const string SoulStormDamageThreshold ` | SW.GMR.SoulStorm.DamageThreshold. |
| `const string SoulStormEnd ` | SW.GMR.SoulStorm.End. |
| `const string SoulStormEnter ` | SW.GMR.SoulStorm.Enter. |
| `const string SoulStormExit ` | SW.GMR.SoulStorm.Exit. |
| `const string SoulStormNewWave ` | SW.GMR.SoulStorm.NewWave. |
| `const string SoulStormSpawn ` | SW.GMR.SoulStorm.Spawn. |
| `const string SoulStormUpdate ` | SW.GMR.SoulStorm.Update. |
| `const string TimePhase ` | SW.GMR.TimePhase. |
| `const string TimePhaseChanged ` | SW.GMR.TimePhase.Changed. Payload: `FTimePhasePayload`. |
| `const string TutorialLog ` | SW.GMR.TutorialLog. |
| `const string TutorialLogOpen ` | SW.GMR.TutorialLog.Open. |
| `const string TutorialLogOpenConfirmation ` | SW.GMR.TutorialLog.Open.Confirmation. |
| `const string TutorialLogOpenRequest ` | SW.GMR.TutorialLog.Open.Request. |
| `const string UI ` | SW.GMR.UI. |
| `const string UIAction ` | SW.GMR.UI.Action. |
| `const string UIActionDispatched ` | SW.GMR.UI.Action.Dispatched. |
| `const string UIAsyncTask ` | SW.GMR.UI.AsyncTask. |
| `const string UIAsyncTaskCompleted ` | SW.GMR.UI.AsyncTask.Completed. Payload: `FOnlineAsyncTaskMessage`. |
| `const string UIAsyncTaskQueued ` | SW.GMR.UI.AsyncTask.Queued. Payload: `FOnlineAsyncTaskMessage`. |
| `const string UICompanion ` | SW.GMR.UI.Companion. |
| `const string UICompanionTeleport ` | SW.GMR.UI.Companion.Teleport. |
| `const string UIConflicting ` | SW.GMR.UI.Conflicting. |
| `const string UIConflictingSave ` | SW.GMR.UI.Conflicting.Save. |
| `const string UIConflictingSaveDialog ` | SW.GMR.UI.Conflicting.Save.Dialog. |
| `const string UIConflictingSaveDialogPrompt ` | SW.GMR.UI.Conflicting.Save.Dialog.Prompt. |
| `const string UIConflictingSaveDialogPromptResult ` | SW.GMR.UI.Conflicting.Save.Dialog.Prompt.Result. |
| `const string UICutscene ` | SW.GMR.UI.Cutscene. |
| `const string UICutsceneDelay ` | SW.GMR.UI.Cutscene.Delay. |
| `const string UICutsceneDelayComplete ` | SW.GMR.UI.Cutscene.Delay.Complete. |
| `const string UICutsceneDelayStart ` | SW.GMR.UI.Cutscene.Delay.Start. |
| `const string UIDialog ` | SW.GMR.UI.Dialog. |
| `const string UIDialogAlert ` | SW.GMR.UI.Dialog.Alert. |
| `const string UIDialogAlertShow ` | SW.GMR.UI.Dialog.Alert.Show. |
| `const string UIDialogContent ` | SW.GMR.UI.Dialog.Content. |
| `const string UIDialogContentShow ` | SW.GMR.UI.Dialog.Content.Show. |
| `const string UIDialogSimple ` | SW.GMR.UI.Dialog.Simple. |
| `const string UIDialogSimpleModal ` | SW.GMR.UI.Dialog.Simple.Modal. |
| `const string UIDialogSimpleModalShow ` | SW.GMR.UI.Dialog.Simple.Modal.Show. |
| `const string UIDifficulty ` | SW.GMR.UI.Difficulty. |
| `const string UIDifficultyOpen ` | SW.GMR.UI.Difficulty.Open. |
| `const string UIEmote ` | SW.GMR.UI.Emote. |
| `const string UIEmotePerformed ` | SW.GMR.UI.Emote.Performed. |
| `const string UIEventLog ` | SW.GMR.UI.EventLog. |
| `const string UIEventLogClose ` | SW.GMR.UI.EventLog.Close. |
| `const string UIEventLogNewMessage ` | SW.GMR.UI.EventLog.NewMessage. |
| `const string UIEventLogOpen ` | SW.GMR.UI.EventLog.Open. |
| `const string UIEventLogRemoveOldest ` | SW.GMR.UI.EventLog.RemoveOldest. |
| `const string UIEventLogToggleActive ` | SW.GMR.UI.EventLog.ToggleActive. |
| `const string UIGame ` | SW.GMR.UI.Game. |
| `const string UIGameMode ` | SW.GMR.UI.Game.Mode. |
| `const string UIGameModeSelect ` | SW.GMR.UI.Game.Mode.Select. |
| `const string UIGameModeSelectResult ` | SW.GMR.UI.Game.Mode.Select.Result. |
| `const string UIInGameNotifications ` | SW.GMR.UI.InGameNotifications. |
| `const string UIInGameNotificationsPlayer ` | SW.GMR.UI.InGameNotifications.Player. |
| `const string UIInGameNotificationsPlayerLevelUp ` | SW.GMR.UI.InGameNotifications.Player.LevelUp. |
| `const string UIInGameNotificationsPlayerThreatIncreased ` | SW.GMR.UI.InGameNotifications.Player.ThreatIncreased. |
| `const string UIIndicator ` | SW.GMR.UI.Indicator. |
| `const string UIIndicatorAdd ` | SW.GMR.UI.Indicator.Add. Payload: `FIndicatorAddPayload`. |
| `const string UIIndicatorDiscover ` | SW.GMR.UI.Indicator.Discover. |
| `const string UIIndicatorRemove ` | SW.GMR.UI.Indicator.Remove. |
| `const string UIItemCollection ` | SW.GMR.UI.ItemCollection. |
| `const string UIItemCollectionCompleted ` | SW.GMR.UI.ItemCollection.Completed. |
| `const string UINPCDialogue ` | SW.GMR.UI.NPCDialogue. |
| `const string UINetwork ` | SW.GMR.UI.Network. |
| `const string UINetworkDisconnected ` | SW.GMR.UI.Network.Disconnected. |
| `const string UINetworkDisconnectedDialog ` | SW.GMR.UI.Network.Disconnected.Dialog. |
| `const string UIOnPrimaryPlayerHashSet ` | SW.GMR.UI.OnPrimaryPlayerHashSet. Payload: `FOnPrimaryPlayerHashSetPayload`. |
| `const string UIOndoorMarkersRequestCompleted ` | SW.GMR.UI.OndoorMarkersRequestCompleted. Payload: `FDoorContentsPayload`. |
| `const string UIOnline ` | SW.GMR.UI.Online. |
| `const string UIOnlineOnline ` | SW.GMR.UI.Online.Online. |
| `const string UIOnlineOnlineStart ` | SW.GMR.UI.Online.Online.Start. |
| `const string UIOnlineOnlineStartGame ` | SW.GMR.UI.Online.Online.Start.Game. |
| `const string UIOnlineOnlineStartGameAborted ` | SW.GMR.UI.Online.Online.Start.Game.Aborted. |
| `const string UIOnlineOnlineStartGameCompleted ` | SW.GMR.UI.Online.Online.Start.Game.Completed. |
| `const string UIOpen ` | SW.GMR.UI.Open. |
| `const string UIOpenPressAnyKey ` | SW.GMR.UI.Open.PressAnyKey. |
| `const string UIOverindulgence ` | SW.GMR.UI.Overindulgence. |
| `const string UIOverindulgenceNotification ` | SW.GMR.UI.Overindulgence.Notification. |
| `const string UIPing ` | SW.GMR.UI.Ping. |
| `const string UIPingPerformed ` | SW.GMR.UI.Ping.Performed. |
| `const string UIPlayer ` | SW.GMR.UI.Player. |
| `const string UIPlayerDied ` | SW.GMR.UI.Player.Died. |
| `const string UIPlayerTeleported ` | SW.GMR.UI.Player.Teleported. |
| `const string UIPlayerMap ` | SW.GMR.UI.PlayerMap. |
| `const string UIPlayerMapIsGuest ` | SW.GMR.UI.PlayerMap.IsGuest. |
| `const string UISingleOndoorMarkerRequestCompleted ` | SW.GMR.UI.SingleOndoorMarkerRequestCompleted. Payload: `FDoorContentsSinglePayload`. |
| `const string UITalisman ` | SW.GMR.UI.Talisman. |
| `const string UITalismanLevelUp ` | SW.GMR.UI.Talisman.LevelUp. |
| `const string UITalismanXPGained ` | SW.GMR.UI.Talisman.XPGained. |
| `const string UITeleport ` | SW.GMR.UI.Teleport. |
| `const string UITutorialLog ` | SW.GMR.UI.TutorialLog. |
| `const string UITutorialLogCurrency ` | SW.GMR.UI.TutorialLog.Currency. |
| `const string UIVendor ` | SW.GMR.UI.Vendor. |
| `const string UIVendorLevelUp ` | SW.GMR.UI.Vendor.LevelUp. |
| `const string UIVendorVillageMerchant ` | SW.GMR.UI.Vendor.VillageMerchant. |
| `const string UIVendorVillageMerchantItemsGenerated ` | SW.GMR.UI.Vendor.VillageMerchant.ItemsGenerated. |
| `const string UIVendorVillageMerchantRefreshCompleted ` | SW.GMR.UI.Vendor.VillageMerchant.RefreshCompleted. |
| `const string UIVignette ` | SW.GMR.UI.Vignette. |
| `const string UIVignetteMessage ` | SW.GMR.UI.Vignette.Message. |
| `const string UIVignetteMessageStart ` | SW.GMR.UI.Vignette.Message.Start. |
| `const string UIVignetteMessageStop ` | SW.GMR.UI.Vignette.Message.Stop. |
| `const string UIVignetteType ` | SW.GMR.UI.Vignette.Type. |
| `const string UIVignetteTypeEnderman ` | SW.GMR.UI.Vignette.Type.Enderman. |
| `const string UIVignetteTypeSoulConstruct ` | SW.GMR.UI.Vignette.Type.SoulConstruct. |
| `const string UIVignetteTypeWarden ` | SW.GMR.UI.Vignette.Type.Warden. |
| `const string User ` | SW.GMR.User. |
| `const string UserLocal ` | SW.GMR.User.Local. |
| `const string UserLocalAbort ` | SW.GMR.User.Local.Abort. |
| `const string UserLocalAdded ` | SW.GMR.User.Local.Added. |
| `const string UserLocalJoin ` | SW.GMR.User.Local.Join. Payload: `FPlayerEventLocalUserJoinMessage`. |
| `const string UserLocalLeave ` | SW.GMR.User.Local.Leave. |
| `const string UserLocalLeaveStart ` | SW.GMR.User.Local.Leave.Start. |
| `const string UserLogged ` | SW.GMR.User.Logged. |
| `const string UserLoggedIn ` | SW.GMR.User.Logged.In. |
| `const string UserOnline ` | SW.GMR.User.Online. |
| `const string UserOnlineJoin ` | SW.GMR.User.Online.Join. |
| `const string UserOnlineJoining ` | SW.GMR.User.Online.Joining. |
| `const string UserOnlineJoiningParty ` | SW.GMR.User.Online.Joining.Party. |
| `const string UserOnlineJoiningPartyNotification ` | SW.GMR.User.Online.Joining.Party.Notification. |
| `const string UserOnlineLeave ` | SW.GMR.User.Online.Leave. |
| `const string UserOnlineLeaving ` | SW.GMR.User.Online.Leaving. |
| `const string UserOnlineLeavingParty ` | SW.GMR.User.Online.Leaving.Party. |
| `const string UserOnlineLeavingPartyNotification ` | SW.GMR.User.Online.Leaving.Party.Notification. |
| `const string UserOnlineNewLeader ` | SW.GMR.User.Online.NewLeader. |
| `const string UserParty ` | SW.GMR.User.Party. |
| `const string UserPartyJoin ` | SW.GMR.User.Party.Join. Payload: `FPlayerEventPartyUserJoinMessage`. |
| `const string UserPartyJoinVia ` | SW.GMR.User.Party.Join.Via. |
| `const string UserPartyJoinViaOut ` | SW.GMR.User.Party.Join.Via.Out. |
| `const string UserPartyJoinViaOutOf ` | SW.GMR.User.Party.Join.Via.Out.Of. |
| `const string UserPartyJoinViaOutOfGame ` | SW.GMR.User.Party.Join.Via.Out.Of.Game. |
| `const string UserPartyJoinViaOutOfGameInvite ` | SW.GMR.User.Party.Join.Via.Out.Of.Game.Invite. |
| `const string UserPartyJoinViaOutOfGameInviteWhen ` | SW.GMR.User.Party.Join.Via.Out.Of.Game.Invite.When. |
| `const string UserPartyJoinViaOutOfGameInviteWhenOffline ` | SW.GMR.User.Party.Join.Via.Out.Of.Game.Invite.When.Offline. |
| `const string UserPartyLeave ` | SW.GMR.User.Party.Leave. |
| `const string World ` | SW.GMR.World. |
| `const string WorldReset ` | SW.GMR.World.Reset. |
| `const string WorldTransition ` | SW.GMR.World.Transition. |
| `const string WorldTransitionBegin ` | SW.GMR.World.Transition.Begin. Payload: `FWorldTransitionMessage`. |
| `const string WorldTransitionEnd ` | SW.GMR.World.Transition.End. Payload: `FWorldTransitionMessage`. |

## GameEventLog

*class*: Made by `LogAll`: logs the channel of every message the game sends.

| Member | |
|---|---|
| `void Start()` |  |

## GameEvents

*static class*: The game's own events: it broadcasts what happens (an item picked up, a level up, a status applied...) as messages on channels (gameplay tags, see `GameChannels`), each with a struct payload. Listen to one instead of checking the game state on a timer: (example in the source) A listener lasts until the level ends or `Stop`. `LogAll` logs every message the game sends, with its channel and payload type, to find the ones you need.

| Member | |
|---|---|
| `static UScriptStruct StructOf<T>() where T : struct` | The Unreal struct type of a payload struct, for `Listen`. |
| `static bool Read<T>(UAsyncAction_ListenForGameplayMessage? message, out T payload) where T : struct` | The payload of a received message, in its struct type. Only works on a listener made with that same payload type (the game checks it): false otherwise, and always false on a listener with no payload type. |
| `static UAsyncAction_ListenForGameplayMessage? Listen(UObject context, string channel, UScriptStruct? payloadType, bool includeSubChannels)` | Listens to a channel: `OnMessageReceived` fires for each message with that payload type. `payloadType` null gets every message whatever its type, but then `Read` can't get the payload; `includeSubChannels` also gets the channels under it ("SW.GMR.Inventory" gets "SW.GMR.Inventory.Changed"...). |
| `static void Stop(UAsyncAction_ListenForGameplayMessage? listener)` | Stops a listener. |
| `static GameEventLog? LogAll(UObject context)` | Logs every message the game sends from now on (its channel), until the level ends. For finding channels. |

## GameKit

*static class*: Widgets that look exactly like the game's own: they are new copies of the game's widget classes, taken from a widget of that kind that is on screen (the main menu, the pause menu, the inventory...). No asset paths are written in your mod, so they keep working after game updates. Each helper returns null when no such game widget is around: fall back to `Ui` then. (example in the source) Copies are Trail steps ("neorune crash" names one that crashed).

| Member | |
|---|---|
| `static UUserWidget? Copy(UObject context, TSubclassOf<UUserWidget> codeClass)` | A new widget of the same Blueprint class as a game widget on screen that derives from `codeClass` (e.g. UAS_SpicewoodButtonSingleAction, the game's single-action button). Only the game's own widgets are copied, never another mod's. Null when there is none. |
| `static UCommonButtonBase? Button(UObject context, string label)` | A button like the game's menu buttons, with a label. Subscribe to its OnButtonBaseClicked (a method taking the button). Null when no game button is on screen. |
| `static UCommonTextBlock? Text(UObject context, string text)` | Text in the game's own text style: the style the game's buttons use (font, size, colour, shadow). Null when no game button is on screen to take the style from. |
| `static void LogAvailable(UObject context)` | Logs the game's widget classes on screen that the kit can copy (button, list entry and tab classes). |
| `static UCommonButtonBase? FindTextButton(UObject context)` | A game button with a text label: the game's text buttons (".../Button/Role/Text/...", like the main menu's) first, then any other with a text block in it. Invisible and tab buttons are skipped. |

## GameLayers

*static class*: The layers of the game's screen, bottom to top. Each is a stack of screens: open yours with `Open` on the layer the game uses for the same kind of screen.

| Member | |
|---|---|
| `const string InGame ` | The HUD. |
| `const string InGameMenu ` | Screens opened in a level: inventory, map, collectibles. The layer for a mod's own menu in a level. |
| `const string InGameOnboarding ` |  |
| `const string Menu ` | Main menu screens and full-screen menus (settings). |
| `const string Activity ` |  |
| `const string ContextMenu ` |  |
| `const string Modal ` | Dialogs, over everything else. |
| `const string TopTemporary ` |  |
| `const string System ` | The system (pause) menu. |
| `const string Onboarding ` |  |
| `const string Cutscene ` |  |

## GameSlot

*class*

| Member | |
|---|---|
| `void Start(string slot, TSubclassOf<ModWidget> widget, int order)` |  |
| `UUserWidget? Widget { get; }` | The widget the slot made, or null while the slot's screen doesn't exist (or before the widget went in). |
| `void Remove()` | Takes the widget out of the slot. |

## GameSlots

*static class*: The game's UI slots (UI extension points): places in its screens that take widgets from anyone. Put a widget into one with `AddToSlot` and the game lays it out with its own content there. `LogSlots` logs the slots that exist right now.

| Member | |
|---|---|
| `const string QuestTracker ` |  |
| `const string MiniMap ` |  |
| `const string Hotbar ` |  |
| `const string Party ` |  |
| `const string LootTicker ` |  |
| `const string EventLog ` |  |
| `const string BossHealthBars ` |  |
| `const string SoulImbalance ` |  |
| `const string SoulStormTracker ` |  |
| `const string TopTemporary ` |  |
| `const string TopTemporaryNotifications ` |  |
| `const string SideTemporaryNotifications ` |  |
| `const string BottomTemporaryNotifications ` |  |
| `const string SideIngameToast ` |  |
| `const string FullscreenWithinSafeZone ` | The whole screen, inside the safe zone (away from TV edges). |
| `const string FullscreenOutsideSafeZone ` | The whole screen, edge to edge. |
| `const string Toasts ` |  |
| `const string Notification ` |  |
| `const string Throbber ` |  |
| `const string SystemMenu ` | The system (pause) menu. |

## GameSoundIndex

*class*: The game's sound events by lowercase name, read from the asset registry once per level (shared by all callers).

| Member | |
|---|---|
| `Dictionary<string, FAssetData> Events ` |  |
| `static GameSoundIndex? For(UObject context)` |  |

## GameToast

*class*: Made by `AddToSlot`: a widget in one of the game's slots.

| Member | |
|---|---|
| `void Start(GameSlot? toastSlot, string message, float duration)` |  |
| `void Remove()` | Takes the toast away now. |

## GameUI

*static class*: The game's own UI: put widgets into its slots and into panels of its screens, and open menus on its layers. (example in the source)

| Member | |
|---|---|
| `static FGameplayTag Tag(string name)` | A gameplay tag by name, e.g. a slot from `GameSlots` or a layer from `GameLayers`. |
| `static UUIExtensionSubsystem? Slots(UObject context)` | The game's slot registry for the current level. |
| `static GameToast? Toast(UObject context, string text)` | Puts a widget into one of the game's slots (`GameSlots`) until the level ends or `Remove`. The slot creates the widget from its class: a `ModWidget`, which builds its content when it's created. It fills the slot: align your content inside it. A higher priority puts it first. The widget goes in once the slot exists (the HUD's slots a moment into a level, the pause menu's when it opens): adding one while the game builds that screen can crash it. |
| `static GameToast? Toast(UObject context, string text, float seconds)` | A short message in the game's toast area (its activity toasts), like "Settings saved". It goes away after `seconds` (counted from when it shows); toasts shown together stack. Nothing runs once it's gone. |
| `static GameSlot? AddToSlot(UObject context, string slot, TSubclassOf<ModWidget> widget, int priority)` |  |
| `static void LogSlots(UObject context)` | Logs the slots that exist right now (the ones of the screens on show), to find where yours can go. |
| `static UCommonActivatableWidget? Open(UObject context, string layer, TSubclassOf<UCommonActivatableWidget> screen)` | Opens a screen on one of the game's layers (`GameLayers`), like the game opens its own: the layer creates it from its class, shows it over the screens under it and routes input to it. Derive it from `ModMenu`, which builds its content and closes with Esc or the gamepad's B. Returns the screen, or null without a player. |
| `static void Close(UCommonActivatableWidget? screen)` | Closes a screen opened with `Open` (or one of the game's). |
| `static PanelInjector? AddToPanel(UObject context, TSubclassOf<UUserWidget> screen, string panel, TSubclassOf<UUserWidget> widget, int index)` | Adds a widget to a named panel of one of the game's screens each time that screen appears, at a position (0 first, -1 last), until the level ends. The widget is created from its class: derive it from `ModWidget`. The screen's widget names are the ones `Dump` logs. |
| `static UUserWidget? FindOnScreen(UObject context, TSubclassOf<UUserWidget> widgetClass)` | The first visible widget of a class, e.g. one of the game's screens, or null. |
| `static UWidget? Find(UUserWidget? root, string name)` | The widget called `name` inside `root`, also inside the widgets it's made of, or null. When a name is used more than once, search from a widget closer to the one you want. |
| `static UWidget? FindOfClass(UUserWidget? root, TSubclassOf<UWidget> widgetClass)` | The first widget of a class inside `root` (e.g. a game button's text), or null. |
| `static bool Insert(UPanelWidget? panel, UWidget? child, int index)` | Adds a widget to one of the game's panels at a position: 0 first, -1 last. In vertical and horizontal boxes it gets the spacing of its neighbour, so it lines up with the game's own children. Other panels add it at the end. |
| `static bool InsertNextTo(UWidget? sibling, UWidget? child, bool after)` | Adds a widget next to one of the game's widgets in its panel: before it or after it. |
| `static void Dump(UUserWidget? root, int depth)` | Logs a widget's tree: each widget's name and class, indented, into the widgets it's made of, down to `depth` levels of user widgets. Use the names with `Find` and `AddToPanel`. |
| `static string ClassPath(UObject? obj)` | The path of an object's class, e.g. /Game/Spicewood/UI/HUD/W_PlayerHUD.W_PlayerHUD_C. |

## Http

*class*: Web requests. The game has no HTTP functions of its own for mods; this uses the request sender of Unreal's Movie Render Pipeline plugin, which ships with the game. Keep one in a field: (example in the source) Responses arrive later, on the game thread. Safe without the plugin: everything that touches it is in a separate class loaded by path when Create runs, so if a game version lacked the plugin, Create returns null and the rest of the mod still loads.

| Member | |
|---|---|
| `event HttpEvent Responded` |  |
| `static Http? Create(UObject owner)` | A request sender, or null when this game version can't send web requests. |
| `int Get(string url)` | Sends a GET request; returns its number (or -1 when it couldn't be sent). |
| `int Post(string url, string body, string contentType)` | Sends a POST request with a body, e.g. contentType "application/json"; returns its number (or -1). |
| `int Send(string url, string verb, string body, Dictionary<string, string> headers)` | Any verb with your own headers; returns the request number (or -1). |
| `void Deliver(int request, int status, string body)` | Called by the sender when a response arrives. |

## HttpEvent

*delegate*: The handler of `Responded`: a method taking the `HttpResponse`. (Mapped to an Engine event type with one object parameter, so subscribing doesn't make the mod depend on the HTTP plugin.)

| Member | |
|---|---|
| `delegate void HttpEvent(HttpResponse response)` |  |

## HttpResponse

*class*: A response to an `Http` request.

| Member | |
|---|---|
| `int Request` | The number Get/Post/Send returned for the request. |
| `int Status` | The HTTP status: 200 = OK. |
| `string Body` |  |

## HttpSender

*class*: The part of Http that uses the Movie Render Pipeline plugin. Only loaded by path (see Http.Init).

| Member | |
|---|---|
| `override bool Start(Http http)` |  |
| `override int Send(string url, string verb, string body, Dictionary<string, string> headers)` |  |

## HttpSenderBase

*class*: What Http calls on its sender. Abstract, so the calls go by name and Http needs no import of HttpSender.

| Member | |
|---|---|
| `abstract bool Start(Http owner)` |  |
| `abstract int Send(string url, string verb, string body, Dictionary<string, string> headers)` |  |

## Images

*static class*: The mod's own pictures. Put PNG or JPG files in an `Images` folder next to the .csproj: the build packs them into the mod, and `Load` turns one into a texture for `Image` or `UImage.SetBrushFromTexture`. (example in the source) Loading decodes the file, so load each picture once and keep the texture in a field.

| Member | |
|---|---|
| `static UTexture2D? Load(UObject context, string file)` | A picture from the mod's Images folder (e.g. "icon.png", "icons/sword.png"), or null if it isn't there. |

## IModResettable

*interface*: For a [ModSetting.Widget] widget that saves its own values: shows the page's Reset button even when the page has no other settings.

## IModSettings

*interface*: The settings page events of Blueprint Loader 2.0's Mods tab. Implement it on ModActor (and on [ModSetting.Widget] widgets) and write the methods you need; the others do nothing. Needs Blueprint Loader 2.0 or newer.

## Input

*static class*: Keys without checking them every frame: the game's input system calls your method when the key is pressed. (example in the source) With a Keybind setting, start a new listener when the player picks another key: (example in the source) Key names are Unreal's: "F7", "M", "LeftShift", "Gamepad_FaceButton_Top"... Keys reach mods while the player is in the game (not while a menu has the keyboard, and not while the game is paused). A listener ends with the level.

| Member | |
|---|---|
| `static KeyListener? OnKey(UObject context, string key)` |  |
| `static KeyListener? OnKey(UObject context, FKey key)` |  |

## IntrinsicAttribute

*class*: Methods marked with this are implemented by the NeoRune compiler directly (an instruction or a fixed call sequence) instead of being compiled from their C# body.

| Member | |
|---|---|
| `string Id {get;}` |  |
| `IntrinsicAttribute(string id)` |  |

## InventoryRewardDriver

*class*: Drives pending reward requests on a timer. Internal plumbing for `InventoryRewards`.

| Member | |
|---|---|
| `void Start(InventoryRewardLedger value)` |  |

## InventoryRewardJournal

*class*: Saved record of the reward tokens already requested, so a reward is never requested twice, even after a restart.

| Member | |
|---|---|
| `List<string> Attempted` |  |
| `List<string> Observed` |  |

## InventoryRewardLedger

*class*: The pending and finished reward requests of this game session, backed by the `InventoryRewardJournal`.

| Member | |
|---|---|
| `void LoadJournal()` |  |
| `InventoryRewardReceipt? Request(string token, string itemTag)` |  |
| `void Pump(UObject context)` |  |
| `void LevelEnded()` |  |

## InventoryRewardReceipt

*class*: The result of one `Request`: its token, item tag, status and details.

| Member | |
|---|---|
| `string Token` |  |
| `string ItemTag` |  |
| `InventoryRewardStatus Status` |  |
| `string Detail` |  |
| `FSWSessionUID ItemId` |  |

## InventoryRewards

*static class*: Requests existing game items through the game's inventory API. A void native call is never reported as proof of a grant. Repeated tokens do not reissue the native operation, including after a restart. Custom item registration belongs to 2.1.

| Member | |
|---|---|
| `static void LogInventory(UObject context)` | Lists existing inventory type tags so authors can configure real rewards instead of guessing tags. |
| `static InventoryRewardReceipt? Request(UObject context, string token, string itemTag)` |  |

## InventoryRewardStatus

*enum*: How far a reward request got. Only `InventoryObserved` means the item was seen in the inventory.

## KeyListener

*class*: Made by `OnKey`: raises Pressed and Released for its key.

| Member | |
|---|---|
| `event TimerEvent Pressed` |  |
| `event TimerEvent Released` |  |
| `void Listen(APlayerController player, FKey key)` |  |
| `void Stop()` | Stops listening (and removes the listener). |

## LayoutData

*class*: Every model the mod's layouts place (made by the build from the Layouts folder).

| Member | |
|---|---|
| `List<string> Levels` |  |
| `List<string> Models` |  |
| `List<FVector> Locations` |  |
| `List<FVector> Rotations` | Pitch, yaw and roll in degrees. |
| `List<FVector> Scales` |  |
| `List<int> Solid` | 1 = solid, 0 = not. |

## Layouts

*static class*: Models placed in the game's levels by JSON files in a `Layouts` folder next to the .csproj: (example in the source) Call `Place` when a level starts (ReceiveBeginPlay). To find places, stand there and call `Here`: it puts the model at your feet and logs the line to paste into the file.

| Member | |
|---|---|
| `static int Place(UObject context)` | Places the layouts' models that belong in this level. Returns how many it placed. |
| `static void Here(UObject context, string model)` | Puts a model where the player stands, facing the way they face, and logs the layout line for it (level, position at their feet, yaw) to paste into a Layouts file. |

## Log

*static class*: Debug log for mods. Shipping builds ignore Print String, so lines are appended to %LOCALAPPDATA%\Dungeons2\Saved\SaveGames\NeoRune_<Mod>.sav (Steam) or the Xbox app version's save storage; read them with "neorune log <Mod>", which looks in both, or on screen with `Show`. Each Write saves the file: to log every frame, use a `LogBuffer`.

| Member | |
|---|---|
| `static void Write(string line)` |  |
| `static void WriteAll(List<string> lines)` | Appends several lines with one save. |
| `static List<string> ReadLines()` | The lines logged so far. |
| `static void Clear()` | Deletes the log file (e.g. at the start of a session). |
| `static LogViewer? Show(UObject context)` | Shows the log on screen (last lines, refreshed every second) with Copy and Close buttons. Copy puts the whole log on the clipboard, so players can paste it into a bug report, also on the Xbox app version. |

## LogBuffer

*class*: Collects log lines in memory and saves them at most every 2 seconds, so a mod can log from code that runs every frame. Keep it in a field: `log = LogBuffer.Create(this);`, then `log.Write(...)`. Lines not saved yet are lost when the level unloads: call `Flush` in ReceiveEndPlay.

| Member | |
|---|---|
| `List<string> Pending ` |  |
| `static LogBuffer? Create(UObject owner)` |  |
| `void Write(string line)` |  |
| `void Flush()` | Saves the pending lines now. |

## LogViewer

*class*: The on-screen log opened by `Show`.

| Member | |
|---|---|
| `static LogViewer? Open(UObject context)` |  |
| `void Close()` | Removes the viewer from the screen. |

## MapData

*class*: An authored map from the mod's `Maps` folder: entry point, props, spawns, navigation and player settings.

| Member | |
|---|---|
| `List<string> Info` |  |
| `List<FVector> Entry` |  |
| `List<string> PropModels` |  |
| `List<FVector> PropLocations` |  |
| `List<FVector> PropRotations` |  |
| `List<FVector> PropScales` |  |
| `List<int> PropSolid` |  |
| `List<float> PlayerStats` |  |
| `List<string> SpawnIds` |  |
| `List<string> SpawnEnemies` |  |
| `List<FVector> SpawnLocations` |  |
| `List<FVector> NavNodes` |  |
| `List<int> NavEdges` |  |
| `bool NativePlayers { get; }` |  |
| `bool Valid { get; }` |  |

## MapNavigation

*static class*: Bounded breadth-first routes through map-authored bidirectional navigation edges.

| Member | |
|---|---|
| `static FVector Next(ModMap map, FVector from, FVector target)` |  |

## MapRoom

*class*: A caller-owned asynchronous room request. Request acceptance does not mean the room is ready.

| Member | |
|---|---|
| `string Package` |  |
| `ULevelStreamingDynamic? Stream` |  |
| `bool UnloadRequested` |  |
| `bool IsLoaded { get; }` |  |
| `bool IsReady { get; }` |  |
| `bool Owns(AActor actor)` | True only for an actor whose native outer is this request's loaded level. |
| `void Unload()` | Requests removal of only this room. Removal is asynchronous; this does not unload other mods' rooms. |

## MapRooms

*static class*: Load a cooked room by package path at a world transform, including rooms authored in Levels/*.json. Streaming does not generate navigation or establish co-op authority. Keep the returned handle and unload it when the room is no longer needed.

| Member | |
|---|---|
| `static MapRoom? LoadMod(UObject context, string name, FVector location, FRotator rotation)` |  |
| `static MapRoom? Load(UObject context, string package, FVector location, FRotator rotation)` | Requests asynchronous streaming. Null means the path/request was rejected, not an async load failure. |

## Maps

*static class*: Authored model maps. Scoped ownership means unloading a map never clears unrelated model placements.

| Member | |
|---|---|
| `static bool ContentName(string name)` |  |
| `static MapData? Data(string name)` |  |
| `static EnemyData? Enemy(string name)` |  |
| `static ModMap? Load(UObject context, string name, FVector origin, float yaw)` |  |

## Materials

*static class*: Materials for your own meshes and models, made from the game's master materials (a mod can't compile new materials, but it can make instances of the game's and set their parameters): (example in the source) Each call makes a new material instance: make one per look and reuse it. The result is a UMaterialInstanceDynamic, so its parameters can be changed later (SetVectorParameterValue("Colour", ...), SetTextureParameterValue("BaseColour", ...)).

| Member | |
|---|---|
| `const string Character ` | The game's character material (its mobs and heroes): texture parameter "BaseColour". |
| `const string Props ` | The game's prop material: texture parameter "BaseColour". |
| `const string SolidColour ` | A lit single colour: vector parameter "Colour". |
| `const string UnlitTexture ` | The engine's unlit textured material (texture parameter "SlateUI"): pictures that glow. |
| `const string CutoutTexture ` | The same, with holes where the picture is clear. |
| `const string SeeThroughTexture ` | The same, see-through where the picture is. |
| `const string SolidColourUnlit ` | An unlit (glowing) single colour: vector parameter "Colour". |
| `static UMaterialInstanceDynamic? GlowingTexture(UObject context, UTexture? texture)` | A picture that glows (unlit): not darkened by shade. |
| `static UMaterialInstanceDynamic? Cutout(UObject context, UTexture? texture)` | A picture with holes where it's clear (unlit). |
| `static UMaterialInstanceDynamic? SeeThrough(UObject context, UTexture? texture)` | A see-through picture: as clear as its pixels are (unlit). |
| `static UMaterialInstanceDynamic? WithTexture(UObject context, UTexture? texture, string material, string parameter)` | An instance of a material with a texture parameter set. |
| `static UMaterialInstanceDynamic? Colour(UObject context, FLinearColor colour)` | A lit material of one colour. |
| `static UMaterialInstanceDynamic? Glowing(UObject context, FLinearColor colour)` | An unlit material of one colour: it glows at full brightness in the dark. |
| `static UMaterialInstanceDynamic? Textured(UObject context, UTexture? texture)` | A material showing a picture (e.g. Images.Load), lit like the game's characters. |
| `static UMaterialInstanceDynamic? Textured(UObject context, UTexture? texture, string material)` | A material showing a picture, made from any game material with a "BaseColour" texture (Character, Props). |
| `static UMaterialInstanceDynamic? Create(UObject context, string material)` | A new instance of any of the game's materials, by path ("/Game/.../M_X.M_X"), to set its parameters yourself. |
| `static UMaterialInterface? Load(string material)` | One of the game's materials (or material instances) by path, as it is. Null if there's none. |
| `static void Apply(UMeshComponent? mesh, UMaterialInterface? material)` | Puts a material on every slot of a mesh. |

## ModAssert

*static class*: Checks for `ModTestsAttribute` tests: each throws `ModAssertException` when it fails.

| Member | |
|---|---|
| `static void True(bool condition, string message = "expected true")` |  |
| `static void False(bool condition, string message = "expected false")` |  |
| `static void Equal<T>(T expected, T actual, string? message = null)` |  |
| `static void NotEqual<T>(T unexpected, T actual, string? message = null)` |  |
| `static void Near(double expected, double actual, double tolerance = 1e-6)` | Two numbers within `tolerance` of each other. |
| `static void Fail(string message)` |  |

## ModAssertException

*class*: A failed `ModAssert` check.

| Member | |
|---|---|
| `ModAssertException(string message)` |  |

## ModelData

*class*: A converted Blockbench model (made by the build; see `Models`).

| Member | |
|---|---|
| `List<string> BoneNames` |  |
| `List<int> BoneParents` |  |
| `List<FVector> BoneLocations` |  |
| `List<FQuat> BoneRotations` |  |
| `List<FVector> BoneScales` | Each bone's rest scale. |
| `List<ModelMesh> Meshes` |  |
| `int TextureCount` |  |
| `List<string> AnimNames` |  |
| `List<float> AnimLengths` |  |
| `List<int> AnimLoops` | 0 = once, 1 = loop, 2 = hold the last frame (as set in Blockbench). |
| `List<int> AnimFirstFrames` |  |
| `List<int> AnimFrameCounts` |  |
| `List<FVector> FrameLocations` | Baked at 30 frames a second: index (first frame + frame) * bone count + bone. |
| `List<FQuat> FrameRotations` |  |
| `List<FVector> FrameScales` |  |
| `List<int> BoxBones` | Collision boxes: the bone each is on, its centre and rotation relative to the bone, half its size. |
| `List<FVector> BoxCenters` |  |
| `List<FVector> BoxExtents` |  |
| `List<FQuat> BoxRotations` |  |
| `List<int> TextureFrames` | Frames of each texture (1 for a still one; the others are <n>_<frame>.png) and seconds per frame. |
| `List<float> TextureFrameSeconds` |  |
| `List<int> TextureLooks` | How each texture is drawn: 0 lit, 1 glowing, 2 cut out where clear, 3 see-through. |
| `List<string> LocatorNames` | Named points on bones (Blockbench locators). |
| `List<int> LocatorBones` |  |
| `List<FVector> LocatorLocations` |  |
| `List<FQuat> LocatorRotations` |  |
| `List<int> EventAnims` | Things that happen in animations: the animation, the time, the kind (0 the mod's sound, 1 a marker, 2 a game sound) and the name. |
| `List<float> EventTimes` |  |
| `List<int> EventKinds` |  |
| `List<string> EventValues` |  |

## ModelKit

*class*: One model built for the game: a static mesh per part (made at run time from the model's data, shared by every copy) and a material per texture.

| Member | |
|---|---|
| `ModelData? Data` |  |
| `string Model` |  |
| `List<UStaticMesh> Meshes ` | A static mesh per part of `Meshes`; empty when the game couldn't build them (then each copy builds its own meshes). |
| `List<UMaterialInstanceDynamic> Materials ` | The material of each texture of the model (Materials.Textured). |
| `List<FTransform> BoneRest ` | Each bone's rest pose relative to the model's root. |
| `List<UTexture2D> Frames ` | Every texture frame (a still texture has one); a texture's first frame is at FirstFrame[texture]. |
| `List<int> FirstFrame ` |  |
| `bool UsesStaticMeshes { get; }` |  |
| `void Build(ModelData data, string model)` |  |
| `void Flip(UObject context)` | Shows the frame of each animated texture for the current time. Every copy of the model shares the materials, so they all animate together; models call this as they tick. |
| `static FTransform RestPose(ModelData data, int bone)` | A bone's rest transform relative to its parent. |
| `UMaterialInterface? Material(int texture)` | The material of a part's texture (null if it has none). |

## ModelLibrary

*class*: The mod's built models, kept for the whole game session (one per mod).

| Member | |
|---|---|
| `Dictionary<string, ModelKit> Kits ` |  |
| `static ModelLibrary? Get(UObject context)` | The mod's library, made the first time. |
| `ModelKit? Kit(string model)` |  |

## ModelMesh

*class*: The faces of one bone of a model that use one texture.

| Member | |
|---|---|
| `int Bone` |  |
| `int Texture` |  |
| `List<FVector> Vertices` |  |
| `List<FVector> Normals` |  |
| `List<FVector2D> Uvs` |  |
| `List<int> Triangles` |  |

## Models

*static class*: 3D models: put Blockbench (.bbmodel), glTF (.gltf/.glb) or .obj files in a `Models` folder next to the .csproj. The build converts each (cubes, mesh elements, bones, textures, animations, collision boxes) and the game builds it the first time it's used; later copies share it: (example in the source) Textures are drawn with the game's character material (lit like its mobs) and stay pixel-sharp.

| Member | |
|---|---|
| `static ModelData? Data(string model)` | The converted data of one of the mod's models ("tophat" for Models/tophat.bbmodel), or null. |
| `static ModelKit? Kit(UObject context, string model)` | A model built for the game (its meshes and materials), made the first time it's asked for and kept for the whole game session. Null if there's no such model. |
| `static ModModel? Spawn(UObject context, string model, FVector location)` | Spawns one of the mod's models at a place. Null if there's no such model. |
| `static int Place(UObject context, string model, FVector location, FRotator rotation, float scale, bool collide)` | Places a still copy of a model (no animations): cheaper than `Spawn` (no actor of its own; every copy shares the model's meshes), so a level can hold hundreds. `collide` makes it solid (players stop at its boxes and enemies walk around them). Returns the copy's number in the level, or -1. |
| `static int Place(UObject context, string model, FTransform at, bool collide)` | Places a still copy of a model at a transform (see the other overload). |
| `static void ClearPlaced(UObject context)` | Removes every copy of every model placed with `Place` in this level. |

## ModEncounter

*class*

| Member | |
|---|---|
| `ModMap? Map` |  |
| `string Epoch` |  |
| `string Problem` |  |
| `string LastDefeatedEnemy` |  |
| `bool Completed` |  |
| `event TimerEvent Cleared` |  |
| `event TimerEvent EnemyDefeated` | Host-only notification. Built-in configured reward claims are handled separately with receipts. |
| `string Me { get; }` |  |
| `bool IsHost { get; }` |  |
| `bool Ready { get; }` |  |
| `bool Begin(bool coOp)` |  |
| `bool Start(string map, FVector origin, float yaw)` |  |
| `void Stop()` | Requests a party-wide stop. Native game view/input is restored on every participating client. |
| `override void ReceiveTick(float delta)` |  |

## ModEventBus

*class*: The widget holding the shared channel of `ModEvents` (never shown).

| Member | |
|---|---|
| `UEditableText? Build()` |  |

## ModEventListener

*class*: Receives `ModEvents` messages: subscribe to `Received`.

| Member | |
|---|---|
| `event ModMessage Received` |  |
| `void Attach(UEditableText channel)` | Starts receiving the channel's messages (delegates bind methods of the object that binds them). |
| `void OnText(FText text)` |  |

## ModEvents

*static class*: Messages between NeoRune mods: one mod sends a named message with a text value, every mod listening gets it right away (no polling). (example in the source) Prefix names with your mod's name. The value is text: send numbers with ToString and read them with int.Parse, or several values joined with a separator. A listener ends with its owner (ModActor: the level), so listen in ReceiveBeginPlay. Every mod built with NeoRune 1.0 or later can talk to every other.

| Member | |
|---|---|
| `static void Send(UObject context, string name, string value)` | Sends a message to every listening mod (including this one). |
| `static ModEventListener? Listen(UObject owner)` | A listener: subscribe to its Received. Null if the game isn't ready (no game instance). |

## ModMap

*class*: A loaded authored map. It owns the props it placed, and `Unload` removes only those.

| Member | |
|---|---|
| `string MapName` |  |
| `MapData? Data` |  |
| `FTransform Origin` |  |
| `bool Closed` |  |
| `List<AActor> Owned ` |  |
| `bool Build(string name, MapData data, FVector origin, float yaw)` |  |
| `FVector ToWorld(FVector point)` |  |
| `FVector EntryPoint()` |  |
| `void Unload()` |  |

## ModMenu

*class*: A mod's own screen, opened on one of the game's layers like the game's screens: (example in the source) It's built on the game's own screen class: while it's open it takes the mouse and menu input, the game's back action (Esc, or B on a gamepad) closes it, and the game's fades and dialogs cover it. Build its content in `Build`.

| Member | |
|---|---|
| `override void OnInitialized()` |  |
| `override FEventReply OnKeyDown(FGeometry MyGeometry, FKeyEvent InKeyEvent)` | Esc and the gamepad's B close the screen. The game's own screens close through input actions a mod's class doesn't have, so the keys are handled here. |
| `void Close()` | Closes the screen. |

## ModMessage

*delegate*: The handler of `Received`: a method taking the message's name and value.

| Member | |
|---|---|
| `delegate void ModMessage(string name, string value)` |  |

## ModModel

*class*: A spawned model: a component per bone, a mesh per part. Remove it with K2_DestroyActor.

| Member | |
|---|---|
| `ModelData? Data` |  |
| `ModelKit? Kit` |  |
| `string Model` |  |
| `List<USceneComponent> Bones ` | The bones' components (index as in Data.BoneNames). Bone 0 is the model's root. |
| `List<UMeshComponent> Meshes ` | The mesh of each part (static mesh components, or procedural meshes when the game couldn't build static ones). |
| `List<UBoxComponent> Boxes ` | The collision boxes, while `Collide` is on. |
| `event ModMessage Marker` | A timeline keyframe of the playing animation was reached: (the keyframe's text, the model's name). |
| `event ModMessage Finished` | An animation that doesn't loop ended: (the animation's name, the model's name). |
| `void Build(ModelKit kit, FVector location)` |  |
| `USceneComponent? Bone(string name)` | A bone's component by its Blockbench name (null if there's none): move or turn it yourself. |
| `USceneComponent? Locator(string name)` | A named point of the model (a Blockbench locator), as a component that moves with its bone: attach things to it. Null if there's no such locator. |
| `void Collide(bool solid)` | Makes the model solid (players, enemies and shots stop at it) or not. Its collision is a box per cube (only the cubes of a group named "collision", when it has one); the boxes move with its animations. |
| `void AttachTo(USceneComponent? parent, string socket)` | Follows a component (a mesh, optionally at one of its sockets or bones, e.g. "J_Head"). |
| `void AttachTo(USceneComponent? parent, string socket, FVector offset)` | Follows a component at a socket or bone, moved by `offset` (world space, cm: Z is up). The model goes to the socket's place but keeps standing the way it was spawned (bones' axes are often sideways), then turns with it. |
| `void SetMaterial(UMaterialInterface? material)` | Puts one material on every part of the model (e.g. Materials.Colour). |
| `bool Play(string name, bool loop)` | Plays an animation by name, blending into it over 0.15 s. Looping animations loop; loop = true makes any animation loop. |
| `bool Play(string name, bool loop, float blendSeconds)` | Plays an animation by name, blending from the current pose over `blendSeconds` (0 = at once). |
| `void Stop()` | Stops the animation and blends back to the rest pose over 0.15 s. |
| `void Stop(float blendSeconds)` | Stops the animation and returns to the rest pose over `blendSeconds` (0 = at once). |
| `bool IsPlaying { get; }` |  |
| `void Wobble(float amount)` | Makes the model sway and bounce as it moves (0 = off, 1 = normal, 2 = a lot): like a hat on a running head. |
| `override void ReceiveTick(float DeltaSeconds)` |  |

## ModPropSet

*class*: Every copy of one model placed in a level with `Place`: a static mesh component per part of each copy, all sharing the model's meshes and materials (the engine draws identical meshes together), and the collision boxes of the solid ones. Sits at the world's origin.

| Member | |
|---|---|
| `string Model` |  |
| `bool OwnedByMap` |  |
| `ModelKit? Kit` |  |
| `List<UStaticMeshComponent> Parts ` | The meshes of every copy (empty when the game couldn't build static meshes: then each copy is a `ModModel`). |
| `List<ModModel> Copies ` |  |
| `List<UBoxComponent> Boxes ` |  |
| `int Count` |  |
| `void Setup(ModelKit kit)` |  |
| `override void ReceiveTick(float DeltaSeconds)` |  |
| `int Add(FTransform at, bool collide)` | Adds a copy at a world transform. Returns its number. |

## Mods

*static class*: Other mods: whether one is installed (its ModActor class exists).

| Member | |
|---|---|
| `static bool IsInstalled(string mod)` |  |

## ModSave

*static class*: Saved data of your own, kept across sessions and restarts: any struct (yours, with lists and dictionaries in it, or a game struct), saved under a name. (example in the source) Each save is a file (SaveGames/NeoRune_<Mod>_<name>.sav, or the Xbox app's save storage). Fields are saved by name, so a later version of the mod can add or remove fields: the others still load. Saving writes the file, so save when something changed, not every frame. For settings the player picks, use `ModSettings`.

| Member | |
|---|---|
| `static bool Load<T>(string name, out T data) where T : struct` | Reads the data saved under `name`; false (and the default value) when there is none. |
| `static bool Save<T>(string name, T data) where T : struct` | Saves the data under `name`; false if the game couldn't write it. |
| `static bool Exists(string name)` |  |
| `static void Delete(string name)` |  |
| `static string Slot(string name)` | The save slot of a name: NeoRune_<Mod>_<name>. |

## ModSetting

*static class*: Entries of the mod's page in the Mods tab of the game's settings (Blueprint Loader 2.0). Put them on the ModActor class, in the order they're shown. Settings with an id send their value to `IModSettings.OnSettingChanged` (keybinds to `OnKeybindChanged`), and Blueprint Loader saves them.

## ModSettings

*static class*: Reading the values sent to `OnSettingChanged`, and saving values in Blueprint Loader 2.0's settings. Saving under a setting's id changes that setting (e.g. a key that toggles an option). Saving and reading need Blueprint Loader 2.0 or newer; `Settings` works without it.

| Member | |
|---|---|
| `static bool ToBool(string value)` | A toggle's value: "true" or "false". |
| `static double ToNumber(string value)` | A slider's value, e.g. "0.75". |
| `static int ToInt(string value)` | A select's option index, e.g. "2". |
| `static FLinearColor ToColour(string value)` | A colour's value ("#FF8800" or "#FF8800CC") as the linear colour widgets use; white if it isn't one. |
| `static void Set(UObject mod, string id, string value)` | Saves a text value. Pass the mod's actor (or widget) as `mod`. |
| `static void SetBool(UObject mod, string id, bool value)` |  |
| `static void SetNumber(UObject mod, string id, double value)` |  |
| `static void SetInt(UObject mod, string id, int value)` |  |
| `static void SetKeybind(UObject mod, string id, FKey key, FKey secondaryKey)` |  |
| `static string Get(UObject mod, string id, string fallback)` | A saved text value, or `fallback` when nothing is saved under the id. |
| `static bool GetBool(UObject mod, string id, bool fallback)` |  |
| `static double GetNumber(UObject mod, string id, double fallback)` |  |
| `static int GetInt(UObject mod, string id, int fallback)` |  |

## ModSound

*class*: A playing sound from `ModSounds`. It removes itself when the sound ends.

| Member | |
|---|---|
| `UAkAudioEvent? Event` |  |
| `AActor? Target` | The actor the sound plays on (this one for sounds at a place). |
| `int PlayingId` | Wwise's id of this playback (0 if it didn't start). |
| `event TimerEvent Finished` | Raised when the sound ends (also when stopped). |
| `bool Post(UAkAudioEvent e, AActor target)` | Plays the event on `target`. A sound whose bank isn't loaded starts once it is (up to 3 s later). |
| `bool IsPlaying { get; }` | Whether it's playing (false while its bank is still loading, and after it ends). |
| `void Stop()` | Stops it now. |
| `void FadeOut(float seconds)` | Fades it out over `seconds` and stops it. |

## ModSounds

*static class*: Sounds for mods. This game plays all of its sound through Wwise (it has no Unreal audio), so these do too. (example in the source) Sounds follow the game's volume settings like its own.

| Member | |
|---|---|
| `static UAkAudioEvent? GameEvent(UObject context, string name)` | One of the game's sound events by name (e.g. "sfx_prop_gimmick_ButtonClick_Play"), or null. |
| `static void LogGameSounds(UObject context, string part)` | Logs the names of the game's sounds that contain `part` (all of them for ""). |
| `static ModSound? PlayGame(UObject context, string name)` | Plays a game sound on the player (or in the menu, where there's no player). Null if the game has no sound by that name. |
| `static ModSound? PlayGameAt(UObject context, string name, FVector location)` | Plays a game sound at a place. |
| `static ModSound? PlayGameOn(UObject context, string name, AActor actor)` | Plays a game sound on an actor: it follows the actor and stops when the actor goes. |
| `static UAkAudioEvent? FileEvent(UObject context, string file)` | One of the mod's own sounds from its Sounds folder ("click.wav", "music/theme.mp3"; the extension can be left out). The build turned it into a Wwise sound at /Game/Mods/<Mod>/Sounds/. Null if there's no such sound. |
| `static ModSound? PlayFile(UObject context, string file)` | Plays one of the mod's sounds on the player (or in the menu). |
| `static ModSound? PlayFileAt(UObject context, string file, FVector location)` | Plays one of the mod's sounds at a place. |
| `static ModSound? PlayFileOn(UObject context, string file, AActor actor)` | Plays one of the mod's sounds on an actor (it follows the actor). |
| `static ModSound? Play(UObject context, UAkAudioEvent? e)` | Plays a sound event on the player (or at the origin in the menu). |
| `static ModSound? PlayAt(UObject context, UAkAudioEvent? e, FVector location)` |  |
| `static ModSound? PlayOn(UObject context, UAkAudioEvent? e, AActor actor)` |  |

## ModTestsAttribute

*class*: A class of tests for "neorune test": its public methods without parameters are run as normal .NET code, outside the game, so the mod's logic (formatting, parsing, LINQ, your own structs and helpers) can be checked before playing. It's never part of the mod: the mod compiler and the editor rules leave it alone, so it can use exceptions, `ModAssert` and anything else from .NET. (example in the source) Code that calls the game (game classes, Log, World...) can't run there: such a test fails and says so.

## ModWidget

*class*: A widget that builds its own content when it's created: for widgets the game creates from their class (a slot with `AddToSlot`, a panel with `AddToPanel`), or ones you create with `Create`.

| Member | |
|---|---|
| `override void OnInitialized()` |  |

## NativeCombat

*static class*: Ties existing, game-owned enemies to authored level progression. It never creates or damages game actors.

| Member | |
|---|---|
| `static NativeCombatSession? Open(UObject context, string id)` | Bind existing server-owned enemies to authored progression. Never creates or damages game actors. |

## NativeCombatSession

*class*: A group of live, game-owned enemies that counts as cleared once each one's real health is depleted and the game destroys it. Read `Problem` when a call returns false.

| Member | |
|---|---|
| `string Id` |  |
| `string Scope` |  |
| `string Epoch` |  |
| `string Problem` |  |
| `string Appearance` |  |
| `int Count` |  |
| `int Defeated` |  |
| `event TimerEvent Changed` |  |
| `NetSession? Network` |  |
| `bool Cleared { get; }` |  |
| `bool Begin(string id)` |  |
| `bool Bind(List<AMobCharacter> mobs, string scope)` | The elected peer selects live, game-owned hostile mobs. Scope should be the current native-level epoch. |
| `bool SetAppearance(string model)` | Optional shared skin; the underlying actor, health, movement, targeting and loot stay native. |
| `void Stop()` |  |
| `override void ReceiveTick(float delta)` |  |
| `void Report()` |  |

## NativeCombatWire

*static class*: Lossless signed decimal wire form of a uint64 session UID (bit-preserving, not a float conversion).

| Member | |
|---|---|
| `static bool Tag(string text)` |  |
| `static bool Id(string text)` |  |

## NativeControls

*static class*: Normal locally owned player commands. The game's movement/ability systems retain server validation.

| Member | |
|---|---|
| `static APlayerCharacter? LocalHero(UObject context)` |  |
| `static EPathFollowingRequestResult MoveTo(UObject context, FVector feetPoint, float radius)` | Requests native pathfinding to a feet/world point. Acceptance is not arrival or a server acknowledgement. |
| `static void Stop(UObject context)` |  |
| `static FVector Feet(APlayerCharacter hero)` |  |
| `static bool RequestAbility(UObject context, int handle)` | Activates only a currently granted handle on the actual local hero through the normal GAS API. |
| `static void LogAbilities(UObject context)` | Read-only discovery. Never guesses an ability tag or activates abilities while listing. |

## NativeEncounter

*class*: A scoped encounter that spawns and observes game-native enemies on an authoritative (Offline or listen-server) world.

| Member | |
|---|---|
| `string Problem` |  |
| `bool Started` |  |
| `bool Closed` |  |
| `int Defeated` |  |
| `int Initialized` |  |
| `int TargetingReady` |  |
| `bool Blocked` |  |
| `event TimerEvent Changed` |  |
| `List<NativeEnemySpawn> Requests ` |  |
| `int Count { get; }` |  |
| `bool Cleared { get; }` |  |
| `bool Add(string id, string nativeType, FVector worldFeet)` |  |
| `bool Start()` |  |
| `override void ReceiveTick(float delta)` |  |
| `void Report()` |  |
| `void Close()` | Only actors created by these requests are removed. This is cancellation, never death credit. |

## NativeEncounters

*static class*: Scoped native-host spawning and read-only combat observations. Does not simulate damage or invent session IDs.

| Member | |
|---|---|
| `static NativeEncounter? Open(UObject context)` |  |

## NativeEnemies

*static class*: Appearance bridge for an existing game-owned enemy. Does not fabricate a server entity or replace its loot/AI.

| Member | |
|---|---|
| `static bool IsGameOwned(UObject context, AMobCharacter entity)` |  |
| `static string Id(AMobCharacter entity)` |  |
| `static AMobCharacter? Find(UObject context, string id)` |  |
| `static NativeEnemy? Watch(UObject context, AMobCharacter entity)` |  |
| `static NativeEnemy? WatchLocal(UObject context, AMobCharacter entity)` | Host-local observation can precede a native session UID. Never use its zero ID as a network identity. |
| `static NativeEnemyView? AttachView(UObject context, AMobCharacter entity, string model)` |  |

## NativeEnemy

*class*: Read-only observation of game-owned combat. Unloading or a missing attribute is never a kill.

| Member | |
|---|---|
| `AMobCharacter? Entity` |  |
| `string Id` |  |
| `float Health` |  |
| `float MaxHealth` |  |
| `bool KnownHealth` |  |
| `bool SeenAlive` |  |
| `bool Depleted` |  |
| `bool Dead` |  |
| `bool Missing` |  |
| `bool Ended` |  |
| `EEndPlayReason EndReason` |  |
| `bool HasNetworkIdentity { get; }` |  |
| `event TimerEvent Damaged` |  |
| `event TimerEvent Died` |  |
| `bool Bind(AMobCharacter entity)` |  |
| `bool BindLocal(AMobCharacter entity)` |  |
| `override void ReceiveTick(float delta)` |  |

## NativeEnemySpawn

*class*: Asynchronous request handle. Native spawn acceptance/AI are unverified until an authoritative-world test.

| Member | |
|---|---|
| `AMobCharacter? Entity` |  |
| `bool Finished` |  |
| `bool Initialized` |  |
| `NativeEnemy? Observation` |  |
| `bool CheckDefaultController` |  |
| `bool Cancelled` |  |
| `string NativeId` |  |
| `string Problem` |  |
| `event TimerEvent Changed` |  |
| `bool BeginRegistered(string typeTag, FVector position)` |  |
| `bool Begin(string typeTag, FVector position)` |  |
| `override void ReceiveTick(float delta)` |  |
| `void Cancel()` | Cancellation owns only this request's actor. Keep a pending callback alive to clean up a late spawn. |

## NativeEnemyView

*class*: Shows a mod model on an existing game-owned enemy. The enemy's AI, health and loot stay the game's.

| Member | |
|---|---|
| `AMobCharacter? Entity` |  |
| `bool Bind(AMobCharacter entity, string name)` |  |
| `override void ReceiveTick(float delta)` |  |

## NativeGround

*static class*: Native navigation checks for authored landmarks. Does not build navigation or move any actor.

| Member | |
|---|---|
| `static bool Reachable(UObject context, FVector requestedFeet, out FVector feet, out string problem)` | Only accept a nearby projected floor and a complete native path from the actual hero. |
| `static bool CheckMap(UObject context, MapData data, FTransform origin, out string problem)` | Check an authored map's landmarks; a pass is not a new navmesh or native mission registration. |

## NativeLevels

*static class*: Experimental authored regions played by the actual game hero. No possession, teleport or input/camera replacement.

| Member | |
|---|---|
| `static NativeLevelSession? Open(UObject context)` |  |
| `static APlayerCharacter? Player(UObject context, string name)` | A real native pawn from the game's player roster, never a NeoCat position proxy. |

## NativeLevelSession

*class*: An authored level region played by the real hero, with ordered proximity goals shared through NeoCat. Listen to `Changed` and read `Progress`.

| Member | |
|---|---|
| `NetSession? Network` |  |
| `ModMap? Map` |  |
| `string Epoch` |  |
| `string Problem` |  |
| `int Progress` |  |
| `event TimerEvent Changed` |  |
| `int GoalCount { get; }` |  |
| `bool Complete { get; }` |  |
| `bool Ready { get; }` |  |
| `bool Begin()` |  |
| `bool Goal(string id, FVector localPoint, float radius)` | Register the same ordered objective contract on every peer before starting. Goals use native pawn proximity. |
| `bool GoalAfterCombat(string id, FVector localPoint, float radius, NativeCombatSession? combat)` | An objective cannot advance until the named native encounter has cleared in this map's epoch. |
| `bool Start(string name, FVector origin, float yaw)` |  |
| `void Stop()` |  |
| `bool Interact()` | Request the current objective. The elected peer checks the game's own native pawn position. |
| `override void ReceiveTick(float delta)` |  |

## NativeNavigation

*static class*: Bounded native dynamic navigation for loaded, mod-owned rooms. Does not replace the hero or change global navigation settings.

| Member | |
|---|---|
| `static NativeNavRegion? Open(UObject context, MapRoom room, FVector center, FVector extent)` |  |

## NativeNavRegion

*class*: Owns one bounds volume and invoker. Requests are asynchronous; use Path to verify actual generated navigation.

| Member | |
|---|---|
| `MapRoom? Room` |  |
| `ANavMeshBoundsVolume? Bounds` |  |
| `bool Closed` |  |
| `string Problem` |  |
| `FVector Center` |  |
| `FVector Extent` |  |
| `bool Build(MapRoom room, FVector center, FVector extent)` |  |
| `bool Project(FVector requested, out FVector feet)` |  |
| `bool Path(FVector start, FVector end, AActor? agent)` |  |
| `override void ReceiveTick(float delta)` |  |
| `void Close()` |  |

## NativeWorld

*static class*: Checks for, and requests, native enemy spawns. Spawning works only where the game itself has authority (Offline or a listen server).

| Member | |
|---|---|
| `static bool CanSpawn(UObject context)` | Engine authority, not NeoCat leader election. Online dedicated-server clients do not qualify. |
| `static bool GameplayReady(UObject context)` |  |
| `static NativeEnemySpawn? SpawnGroundedEnemy(UObject context, string typeTag, FVector feet)` | Spawn above a checked native floor in an initialized Offline/listen world. The game's factory handles collision and AI. |
| `static NativeEnemySpawn? SpawnRegisteredEnemy(UObject context, string typeTag, FVector position)` | Use the game's map-spawn marker so its ordinary registration assigns the native UID and cached type. |
| `static void Report(UObject context)` |  |
| `static NativeEnemySpawn? SpawnEnemy(UObject context, string typeTag, FVector position)` | Experimental native type-system spawn on a genuinely authoritative world only. Never sends a forged server request. |

## NeoCatWire

*static class*: NeoCat's versioned local API frames. These stay inside one game process; they are not network packets.

| Member | |
|---|---|
| `const string Requests ` |  |
| `const string Events ` |  |
| `static string Frame(string mod, string op, string from, string key, string value)` |  |
| `static string Escape(string text)` |  |
| `static string Decode(string text)` |  |

## NeoRuneExperimentalAttribute

*class*: Marks an SDK API as experimental: it works in the cases its documentation names but hasn't passed in-game acceptance, and may change in a minor release. Using it from a mod gives warning NR0100, which a mod that accepts that silences with <NoWarn>$(NoWarn);NR0100</NoWarn>.

| Member | |
|---|---|
| `string Reason {get;}` | What is experimental and why, shown in the warning. |
| `NeoRuneExperimentalAttribute(string reason)` |  |

## NeoRuneLogData

*class*: Storage for `Log`: SaveGames/NeoRune_<Mod>.sav.

| Member | |
|---|---|
| `List<string> Lines ` |  |

## NeoRunePerfData

*class*: Storage for `Profiler`: SaveGames/NeoRune_<Mod>_Perf.sav.

| Member | |
|---|---|
| `List<string> Lines ` |  |

## NeoRuneSettingsData

*class*: Storage for `Settings`: SaveGames/NeoRune_<Mod>_Settings.sav.

| Member | |
|---|---|
| `Dictionary<string, string> Values ` |  |

## NeoRuneTrailData

*class*: Storage for `Trail`: SaveGames/NeoRune_<Mod>_Trail.sav.

| Member | |
|---|---|
| `List<string> Steps ` |  |

## Net

*static class*: Thin client for the separately installed NeoCat library mod. NeoCat owns all networking and transport state.

| Member | |
|---|---|
| `static NetSession? Start(UObject context)` |  |

## NetDriver

*class*

| Member | |
|---|---|
| `void Drive(NetSession value)` |  |

## NetEvent

*delegate*

| Member | |
|---|---|
| `delegate void NetEvent(NetMessage message)` |  |

## NetMessage

*class*

| Member | |
|---|---|
| `string From` |  |
| `string Key` |  |
| `string Value` |  |

## NetSession

*class*: A local API handle and event adapter. Connections, packet queues, peer discovery and party state belong to NeoCat.

| Member | |
|---|---|
| `event NetEvent Received` |  |
| `event NetEvent SharedChanged` |  |
| `event NetEvent StateChanged` |  |
| `event NetEvent PeersChanged` |  |
| `string Me` |  |
| `string Leader` |  |
| `string Relay` |  |
| `string TailcatHost` |  |
| `bool UseTailcat` |  |
| `bool TailcatReady` |  |
| `bool NeoCatAvailable` |  |
| `List<string> Players ` |  |
| `List<string> Peers ` |  |
| `bool IsLeader { get; }` |  |
| `void Begin()` |  |
| `void Pump()` |  |
| `void LevelStarted()` |  |
| `void Share(string key, string value)` |  |
| `string Shared(string player, string key)` |  |
| `void Send(string channel, string value)` |  |
| `void SetState(string key, string value)` |  |
| `string State(string key)` |  |
| `void SelfTest(UObject context)` |  |

## PanelInjector

*class*: Made by `AddToPanel`: adds a widget to a panel of each new screen of a class.

| Member | |
|---|---|
| `void Start(TSubclassOf<UUserWidget> screen, string panel, TSubclassOf<UUserWidget> widget, int position)` |  |
| `void Stop()` | Stops adding the widget to new screens. |

## PausableTimer

*class*: A timer that keeps running while the game is paused (the game's timers, and so `Timer`, stop then, e.g. under pause mods). It counts real time. (example in the source) It's an actor in the level: it ends with the level, or call `Stop`.

| Member | |
|---|---|
| `event TimerEvent Fired` |  |
| `static PausableTimer? Start(UObject context, float seconds, bool loop)` |  |
| `void Stop()` | Stops the timer and removes it. |
| `override void ReceiveTick(float deltaSeconds)` |  |

## Profiler

*class*: Profiling builds only (`dotnet build -p:NeoRuneProfile=true`): every function of the mod counts its calls and time, and this saves the counters every 5 seconds for "neorune perf". The compiler starts it with the mod; there is nothing to call. Normal builds don't contain it, so they don't pay for it.

| Member | |
|---|---|
| `static void Start(UObject context)` |  |

## RpcAttribute

*class*: A remote procedure call: calling the method sends the call over the network, and it runs where `Target` says. The class must be replicated (an actor with SetReplicates(true), or a component with SetIsReplicated(true)). The method returns nothing; its parameters are sent by value. Most mods want `NeoRune.Net` instead.

| Member | |
|---|---|
| `RpcTarget Target {get;}` |  |
| `bool Reliable {get;set;}` | Reliable calls arrive, in order. Unreliable ones may be dropped (fine for frequent updates like positions). |
| `RpcAttribute(RpcTarget target)` |  |

## RpcTarget

*enum*: Where a `RpcAttribute` method runs.

## ScreenWidget

*class*: Base class for a mod's own widget on screen. `ShowAt` puts it either under the game's UI (on the player's screen, so the game's fades, loading screens and dialogs cover it like the game's own widgets) or above all of it (on the viewport: clickable over the game's menus, but not covered by fades). A shown widget puts itself back if the game rebuilds its UI and takes it off the screen; `Hide` takes it off for good.

| Member | |
|---|---|
| `const int UnderGameUI ` | Under the game's UI: covered by its fades and dialogs, but the game's menus take its clicks. |
| `const int AboveGameUI ` | Above all of the game's UI (on the viewport): clickable over its menus, but fades don't cover it. |
| `void ShowAt(FVector2D position)` | Shows the widget under the game's UI with its top left corner at a position (pixels at 1080p, scaled with the UI). |
| `void ShowAt(FVector2D offset, FVector2D anchor, int zOrder)` | Shows the widget at an offset from an anchor point of the screen: (0, 0) top left, (0.5, 0) top centre, (1, 1) bottom right. The widget is aligned the same way, so with (1, 0) its right edge sits on the screen's right edge; move it in with a negative offset, e.g. (-16, 16). zOrder: `UnderGameUI` for things to look at, `AboveGameUI` for anything with buttons. If the player doesn't exist yet (right at the start of a level), it's shown as soon as it does. |
| `void Hide()` | Takes the widget off the screen for good (RemoveFromParent alone would be undone by ShowAt's check). |

## ScriptOnlyAttribute

*class*: Marks a game function as unsafe to call from mods: AngelScript-implemented (non-native) functions crash the game when called from Blueprint bytecode.

## Settings

*static class*: A mod's settings. Mods can't read text or config files (the game has no file-reading functions for them), so settings live in a save game, changed from your own in-game options with `Set`, and players can override any of them with a launch option: -<Mod>.<key>=value (e.g. -BetterArmor.HideHelmet=true in Steam's launch options). Each Get reads the save, so read your settings once, e.g. in ReceiveBeginPlay.

| Member | |
|---|---|
| `static string Get(string key, string fallback)` | The launch option -<Mod>.<key>=value if given, else the saved value, else fallback. |
| `static int GetInt(string key, int fallback)` |  |
| `static bool GetBool(string key, bool fallback)` | true / 1 / yes / on (any case) are true. |
| `static void Set(string key, string value)` | Saves a value (launch options still win over it). |
| `static void Remove(string key)` |  |

## SoundPlayer

*class*: Plays sound assets for `PlayAsset` (Wwise needs a callback method). Lives with the level.

| Member | |
|---|---|
| `static SoundPlayer? For(UObject context)` |  |
| `void Play(UObject? sound)` |  |

## Sounds

*static class*: The game's own UI sounds. The game names them with tags (SW.UI.Audio...), the same ones its screens use: (example in the source) `LogTags` logs the game's UI sound tags. The game has no single "button click" sound (its menus each have their own), so Click, Hover and Confirm are the hero selection's, which suit most menus.

| Member | |
|---|---|
| `const string ClickTag ` |  |
| `const string HoverTag ` |  |
| `const string ConfirmTag ` |  |
| `const string ForbiddenTag ` |  |
| `const string ToastTag ` |  |
| `const string MenuOpenTag ` | The pause menu opening and closing (ModMenu uses them). |
| `const string MenuCloseTag ` |  |
| `static void Play(UObject context, string audioTag)` | Plays one of the game's UI sounds by its tag (SW.UI.Audio...). |
| `static void Click(UObject context)` |  |
| `static void Hover(UObject context)` |  |
| `static void Confirm(UObject context)` |  |
| `static void Forbidden(UObject context)` | The game's "can't do that" sound. |
| `static void LogTags(UObject context)` | Logs the game's UI sound tags (for `Play`), by the list they're in. |
| `static void PlayAsset(UObject context, UObject? sound)` | Plays a sound asset of the game: a sound (USoundBase) or a Wwise event (UAkAudioEvent). |

## Timer

*static class*: Game-time timers that call a method of the mod by name (use nameof). They stop while the game is paused.

| Member | |
|---|---|
| `static FTimerHandle Start(UObject owner, string functionName, float seconds, bool loop)` | Calls owner.functionName after seconds (repeatedly when loop is true). |
| `static void Stop(UObject owner, string functionName)` |  |

## TimerEvent

*delegate*: The handler of `Fired`: a method without parameters.

| Member | |
|---|---|
| `delegate void TimerEvent()` |  |

## ToastWidget

*class*: The look of `Toast`: the game's font on a dark panel.

| Member | |
|---|---|
| `void Show(string text)` |  |

## Trail

*static class*: Breadcrumbs for crash reports: the last few things a mod did, kept on disk so they survive a crash. "neorune crash" lines them up with the game's newest crash report and names the mod (and the step) that was running. Every NeoRune mod already leaves one when its ModActor starts in a level, and the SDK marks its risky steps (adding widgets to the game's UI, opening menus). Mark your own risky code the same way: Trail.Begin("spawn pets"); SpawnPets(); Trail.End("spawn pets"); A step that began but never ended is what the crash interrupted. Each call saves a small file, so use it for things that happen now and then (setup, level changes, menus), never every frame.

| Member | |
|---|---|
| `static void Begin(string step)` |  |
| `static void End(string step)` |  |
| `static void Mark(string what)` | Records that something happened (no matching End needed). |

## Translations

*static class*: Your mod's text in the player's language. Put a Translations folder next to the .csproj with one file per language, named by its code (en.txt, de.txt, fr.txt, pt-BR.txt...), each with "key = value" lines: (example in the source) Then `Translations.Get("saved")` gives the text in the game's current language: the exact one (pt-BR), else its main language (pt), else English (en.txt), else the key itself. A key missing from a language falls back to English. The files are built into the mod. Changing the game's language takes effect at once.

| Member | |
|---|---|
| `static string Get(string key)` | The text for `key` in the game's language. |
| `static string Get(string key, string value)` | The text for `key` with {0} replaced by `value`. |
| `static string Get(string key, string value0, string value1)` | The text for `key` with {0} and {1} replaced. |
| `static string Culture { get; }` | The game's language right now, like "en-US" or "de-DE". |

## TSoftClassPtr

*interface*: A soft (path) reference to a class deriving from T.

## TSoftObjectPtr

*interface*: A soft (path) reference to an asset of type T; load it with UKismetSystemLibrary.LoadAsset_Blocking.

## TSubclassOf

*interface*: A class reference restricted to T or its subclasses (TSubclassOf<T>). Covariant like in Unreal: a TSubclassOf<ADerived> can be passed where TSubclassOf<ABase> is expected. Use null for "no class".

## TuneEvent

*delegate*: The handler of `Changed`: a method without parameters.

| Member | |
|---|---|
| `delegate void TuneEvent()` |  |

## Tuner

*class*: Live tuning: change a running mod's numbers, text and switches from the command line, without restarting the game. (example in the source) Then, while the game runs: `neorune tune MyMod` and type `opacity=0.5`. Every value has the default you pass in code, which is what the mod uses when nobody is tuning (and what a Release build always uses). Only Debug builds (the default of dotnet build) listen, and only while "neorune tune" runs: they look for its flag file once a second (one file check) and ask it for changes over a local connection. Release builds (dotnet build -c Release, or <NeoRuneLiveTuning>false</NeoRuneLiveTuning>) don't listen at all. Tuned values aren't saved: put the ones you like in the code.

| Member | |
|---|---|
| `const int Port ` | Port of "neorune tune" on this computer. |
| `event TuneEvent Changed` | Runs after a value changed (the values are already updated). |
| `Dictionary<string, string> Values ` |  |
| `Dictionary<string, string> Defaults ` | Every key the code asked for, with its default: sent to "neorune tune" so it can list them. |
| `static Tuner? Start(UObject owner)` |  |
| `double Number(string key, double fallback)` |  |
| `int Whole(string key, int fallback)` |  |
| `string Text(string key, string fallback)` |  |
| `bool Switch(string key, bool fallback)` |  |

## TWeakObjectPtr

*struct*: A weak object reference (does not keep the object alive).

| Member | |
|---|---|
| `T? Get()` |  |
| `static implicit operator TWeakObjectPtr<T>(T? value)` |  |

## UClassAttribute

*class*: Binds a C# class to an Unreal class (native, AngelScript or Blueprint).

| Member | |
|---|---|
| `string Path {get;}` |  |
| `UClassAttribute(string path)` |  |

## UDelegateAttribute

*class*: Binds a delegate type to a UFunction delegate signature.

| Member | |
|---|---|
| `string Path {get;}` |  |
| `UDelegateAttribute(string path)` |  |

## UEnumAttribute

*class*: Binds a C# enum to an Unreal enum.

| Member | |
|---|---|
| `string Path {get;}` |  |
| `UEnumAttribute(string path)` |  |

## UFunctionAttribute

*class*: Binds a method to a UFunction. Signature lists the parameters in declaration order as "name:descriptor:flags" separated by ';' (flags = hex EPropertyFlags); see NeoRune.Assets.UType.Parse.

| Member | |
|---|---|
| `string Name {get;}` |  |
| `uint Flags {get;}` |  |
| `string Signature {get;}` |  |
| `UFunctionAttribute(string name, uint flags, string signature)` |  |

## Ui

*static class*: Building widgets in code. Each widget needs an outer: the widget tree it goes into (`ModMenu` and `ModWidget` pass theirs to Build). Text uses the game's font, since the engine's default font isn't always in the game.

| Member | |
|---|---|
| `static UWidgetTree? Tree(UUserWidget widget)` | A widget's tree, made if it has none yet (widgets made in code start without one). |
| `static UUserWidget? Create(UObject context, TSubclassOf<UUserWidget> widgetClass)` | Creates a widget of a class for the local player: one of yours (a `ModWidget`) or one of the game's. |
| `static UUserWidget? GameWidget(UObject context, string classPath)` | Creates one of the game's widgets by its class path, e.g. so yours look like the game's. Null when the class doesn't exist (game updates can move them). `Dump` logs the class of each widget on screen. |
| `static UTextBlock? Text(UObject? outer, string text, int size)` | White text in the game's font. |
| `static UTextBlock? Text(UObject? outer, string text, int size, FLinearColor color)` | Text in the game's font, in a colour. |
| `static FSlateFontInfo DefaultFont(UTextBlock text, float size)` | The font for a mod's text, at a size: the text block's own font with the size changed (set it with `text.SetFont`). The game's font helper, `UMinimapHelpersLibrary.GetDefaultFont`, went away in 1.2.2.0, and a font loaded by path may not be cooked into the game, so this uses no game function and holds across updates. Change the size through it: setting a fresh `FSlateFontInfo` without a font object shows nothing. |
| `static void StyleLike(UTextBlock? text, UTextBlock? gameText)` | Makes text look like one of the game's text blocks: its font, size and colour. |
| `static USizeBox? Image(UObject? outer, UTexture2D? texture, float width, float height)` | A picture (e.g. from `Load`) at a size in pixels; 0, 0 is the texture's own size. It's a box with the image centred inside, so it keeps its size in a column or row instead of stretching to fill it. |
| `static UVerticalBox? Column(UObject? outer)` | Children one under the other. |
| `static UHorizontalBox? Row(UObject? outer)` | Children side by side. |
| `static UBorder? Panel(UObject? outer, UWidget? content, FLinearColor background, float padding)` | Content on a coloured background, with padding around it. |
| `static UButton? Button(UObject? outer, string label, int size)` | A plain button with a label. Subscribe to its OnClicked. |
| `static UOverlay? Center(UObject? outer, UWidget? content, float width)` | Puts content in the middle of the space it gets (a menu's whole screen), `width` wide (0: as wide as the content wants). |
| `static FLinearColor Color(float r, float g, float b, float a)` | A colour from red, green, blue and alpha (0 to 1). |
| `static FSlateColor SlateColor(FLinearColor color)` | A colour as the widgets' colour type. |
| `static FMargin Margin(float all)` | The same padding on every side. |

## UNameAttribute

*class*: Overrides the mod-visible name of a variable or function in the generated Blueprint.

| Member | |
|---|---|
| `string Name {get;}` |  |
| `UNameAttribute(string name)` |  |

## Unreal

*static class*: Compiler built-ins.

| Member | |
|---|---|
| `static string ModName { get; }` | The name of the mod being compiled (its folder under Content/Mods). |
| `static bool DataTableRow<T>(object? table, FName rowName, out T row) where T : struct` | Reads a data table row into a struct of the table's row type (UE's "Get Data Table Row"). Returns false when the row does not exist or T does not match the table. |
| `static TSubclassOf<T> ClassOf<T>() where T : class` | The Unreal class object of T. |
| `static TSubclassOf<T> ClassAt<T>(string path) where T : class` | The class at a constant asset path, e.g. "/Game/Foo/BP_Bar.BP_Bar_C". It's a hard dependency of the mod's package: if the class doesn't exist, the mod fails to load. Use `LoadClass{T}` for classes that may be missing. |
| `static TSubclassOf<T>? LoadClass<T>(string path) where T : class` | Loads the class at an asset path when this runs, e.g. another mod's "/Game/Mods/Other/ModActor.ModActor_C". Returns null when the class doesn't exist or isn't a T, so optional dependencies can't break the mod. |
| `static T ObjectAt<T>(string path) where T : class` | A reference to an existing game object (asset) by path, resolved at load time. |

## UPropertyAttribute

*class*: Binds a field or property to a UProperty of the given type descriptor. `owner` is the struct that declares the property when it differs from the containing C# struct (fields inherited from a super struct are flattened into the derived struct, since C# structs can't inherit).

| Member | |
|---|---|
| `string Name {get;}` |  |
| `string Type {get;}` |  |
| `string? Owner {get;}` |  |
| `UPropertyAttribute(string name, string type, string? owner = null)` |  |

## UStructAttribute

*class*: Binds a C# struct to an Unreal script struct.

| Member | |
|---|---|
| `string Path {get;}` |  |
| `int Size {get;}` |  |
| `UStructAttribute(string path, int size)` |  |

## WidgetEvent

*delegate*: The handler of `Found`: a method taking the widget.

| Member | |
|---|---|
| `delegate void WidgetEvent(UUserWidget widget)` |  |

## WidgetWatcher

*class*: Reports each widget of a class once, as the game creates it: hook its buttons or add your own children in the handler, and it won't run again for the same widget. Unreal has no "widget created" event, so it checks a few times a second (also while the game is paused). (example in the source) It's an actor in the level: it ends with the level, or call `Stop`.

| Member | |
|---|---|
| `event WidgetEvent Found` |  |
| `static WidgetWatcher? Start(UObject context, TSubclassOf<UUserWidget> widgetClass, float seconds)` |  |
| `void Stop()` | Stops watching and removes the watcher. |

## World

*static class*: Common lookups in the current level.

| Member | |
|---|---|
| `static APawn? Player(UObject context)` | The first local player's pawn (null in menus without a character). In local co-op this is player 1 only: use `Players` for everyone on this screen. |
| `static List<APawn> Players(UObject context)` | The pawns of all players on this screen: one normally, more in local co-op, none in menus without a character. Players of other games in online co-op aren't included. Players can join and leave, so call it again rather than keeping the list. |
| `static APlayerController? PlayerController(UObject context)` | The first local player's controller (player 1 in local co-op). |
| `static string LevelName(UObject context)` | Name of the current level, e.g. "Menu_Spicewood". |
| `static double RealTime(UObject context)` | Seconds since the level started, unaffected by pause. |
| `static List<AActor> FindAll(UObject context, TSubclassOf<AActor> actorClass)` | All actors of a class in the level. |
| `static AActor? Spawn(UObject context, TSubclassOf<AActor> actorClass, FVector location)` | Spawns an actor of the given class at a location. |

