# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

### `IPlatformInvites`: invite kinds, Instant Multiplayer, joinable lobbies; CrazyGames invites

Who: client, every game that uses `IPlatformInvites` (peace-data-reborn: `LobbyInvitePresence`, `LobbyButtonsView`,
`JoinPanelView`) and every game that calls `AddCrazyGames` (neon-dodge).
Why: CrazyGames invites (task `crazygames_coop` of neon-dodge): a link instead of a dialog, a launch for Instant
Multiplayer, a lobby the friends may join only while it has seats. The interface of `publish` changed:

- `bool IsSupported` is removed -> `InviteKind Invite` (`None` / `Dialog` / `Link`): `Dialog` -> `OpenInviteDialog(code)`
  (Steam), `Link` -> new `string MakeInviteLink(code)` (CrazyGames), `None` -> neither (`NoPlatformInvites`).
- new `bool IsInstantMultiplayer`: the platform launched the game to play with friends at once (CrazyGames); the game opens
  a new private lobby instead of its menu. False on Steam and in `NoPlatformInvites`.
- `ShowInLobby(lifetime, code)` -> `ShowInLobby(lifetime, code, IViewableProperty<bool> isJoinable)`: the friends may join
  from the platform only while `isJoinable` is true (Steam sets the `connect` rich presence only then).
- `AddCrazyGames` registers `IPlatformInvites` in both of its arms: `CrazyGamesInvites` (also `IScopeSetup`: the launch
  params `room` -> `JoinRequest`, the join room listener, `updateRoom` / `leftRoom`) when the SDK initialised, else
  `NoPlatformInvites`. It is the only alternative with `IScopeSetup` of the installer: the scope that calls it may have no
  other group of alternatives with `IScopeSetup` (C-DI-6 of `COMMON_CONTAINER.md`).
- the fork `client/packages/com.crazygames.sdk`: `CrazySDK.Game.IsInstantMultiplayer` reads `SDK.game.isInstantMultiplayer`
  of the HTML5 SDK (new `IsInstantMultiplayerSDK` of the jslib), the URL param `instantJoin` only as the fallback
  (`FORK.md`).

Search: `git grep -nE 'IPlatformInvites|IsSupported|ShowInLobby|OpenInviteDialog|AddCrazyGames' -- 'client/Assets/*.cs'`

Do:
- `_invites.IsSupported == true` -> `_invites.Invite == InviteKind.Dialog` where the code opens the dialog (Steam),
  `_invites.Invite != InviteKind.None` where it only shows the lobby to the platform; a game with CrazyGames shows
  `MakeInviteLink(code)` for `InviteKind.Link`.
- `ShowInLobby(lifetime, code)` -> `ShowInLobby(lifetime, code, isJoinable)`: joinable while the lobby has a free seat and
  its match has not started (a `ViewableProperty<bool>` of the lobby; `new ViewableProperty<bool>(true)` keeps the old
  behaviour).
- An own `IPlatformInvites` (a fake of the tests) implements `Invite`, `IsInstantMultiplayer` and `MakeInviteLink`.
- Every platform registers an `IPlatformInvites` once a scope injects it: a game calling `AddCrazyGames` gets it there and
  registers `NoPlatformInvites` only in the arm without that call (neon-dodge: the `#else` arm of `AddPublisher`, the
  website and itch.io); do not add a second group of alternatives with `IScopeSetup` next to it.
- A game on CrazyGames reads `JoinRequest` (`ConsumeJoinRequest` once taken) and `IsInstantMultiplayer` at the start of its
  loop (neon-dodge: `Flow.Loop.PageEntry`).

Check: the client compiles; on Steam the "Join game" of a friend's list disappears while the lobby is full or started;
in a CrazyGames build a launch with `?room=<code>` in the invite params joins that lobby.

### Lobby codes: the presence of a user, `EntryStatus.Waiting`

What changed:
- `ILobbyRegistry` / `ILobbyCodes`: `HoldPresence(ownerId, holderId)` (a code held by a user outside any lobby, the same
  one for the same user, taken over by the newest holder), `ReleasePresence(code, holderId)` (a stale holder releases
  nothing), `FindPresence(code)` (`LobbyPresence`), `RegisterFor(serverId, sessionId, creatorId)`: a lobby created by the
  owner of a presence takes that code when no lobby holds it, and the code goes back to the presence when the lobby
  releases it (invites already sent keep leading to the owner). New codes avoid lobbies and presences.
- `LobbySessions.Create` registers through `RegisterFor` with the creator.
- `LobbyRegistryState` stores `Presences` (old rows load with none).
- `SharedSessionRequests.EntryStatus.Waiting = 4`: the code is a presence without a room; the game tells the owner and the
  joiner asks again (the protocol hash of a game changes).

Search: `git grep -nE ': ILobbyCodes|EntryStatus' -- 'backend/*.cs' 'client/Assets/*.cs'`

Do:
- An own `ILobbyCodes` (a fake of the tests) implements `RegisterFor`, `HoldPresence`, `ReleasePresence`, `FindPresence`.
- A `switch` over `EntryStatus` handles `Waiting` (a game without presences never gets it).
- Update the protocol golden and `ProtocolHash` of the game.

Check: backend and client compile; the protocol tests of the game pass.

### CrazyGames: the latest `ShowInLobby` wins

No action: `CrazyGamesInvites.ShowInLobby` called while another show lasts replaces it (a hand-over of two lobbies, e.g. the
presence of the player and its room); the end of a replaced show no longer calls `leftRoom` and its `isJoinable` no
longer calls `updateRoom`, whichever lifetime ends first.

### Lobbies: a running match published by a code (`ILobbySessions.CreateRunning`)

A player alone in a run of its own can publish it under its code (its presence code when it holds one) for late players:
`ISessionRequester.CreateRunning(userId)` (meta) -> `SessionPayloads.RunningCreate` -> `ILobbySessions.CreateRunning` on
a game server -> the game's `IRunningMatchFactory.Create(lobbySessionId, ownerId)` (a match with the owner's place). The
lobby that carried the code is closed at once; the code stays with the match until it is closed
(`ILobbyCodeLeases.PassToMatch(..., isClosedOnly: true)`: a late player leaving does not return the code), then goes on
as after any match of a lobby (`ILobbyCodeAfterMatch`). Others enter by `JoinMatch` of the code when `ILobbyEntryPolicy`
lets them. `AddSessionHosting` registers `RunningMatchFactory.None` unless the game registers its own (TryAdd).

Search: `git grep -nE 'new LobbySessions\(|: ISessionRequester|: ILobbySessions|: ILobbyCodeLeases' -- 'backend/*.cs'`

Do:
- `new LobbySessions(...)` (tests): pass an `IRunningMatchFactory` after the entry policy (`new RunningMatchFactory.None()`).
- An own `ISessionRequester` / `ILobbySessions` / `ILobbyCodeLeases` (fakes) implements `CreateRunning` / the new
  optional parameter of `PassToMatch`.

Check: the backend compiles; the hosting tests pass.

### `AddResolution(isOwnPage)`: a build in the page of a portal

Who: client, every game that calls `AddResolution()` (neon-dodge).
Why: CrazyGames does not serve the `index.html` of the build: it loads `Build/*.loader.js` into a page of its own, so
`render-resolution.js` (inlined into `index.html` by `RenderResolutionInjection`) is not there and
`WebRenderResolution.jslib` threw `render-resolution.js is not in the page` at the start. `AddResolution` takes
`bool isOwnPage`: true -> `WebRenderPixelRatio` as before (the page script must be there, it still throws without it);
false -> `NoRenderPixelRatio`: the engine keeps the pixel ratio of the browser, the setting changes nothing.

Search: `git grep -n 'AddResolution()' -- 'client/Assets/*.cs'`

Do:
- `builder.AddResolution()` -> `builder.AddResolution(isOwnPage: <the build runs in its own index.html>)`; false for a
  build a portal hosts in its own page (neon-dodge: `platform != PlatformType.CrazyGames`).
- Any other jslib of the game that reads a global of the template (`window.loadingScreen` of the cover, ...) has a
  variant for such a build too: the page of the portal has none of the template.

Check: the build of the portal boots on a page with only the Unity loader (neon-dodge: `tools/p2p/run.mjs --scenario
cg-bare`), the web build keeps its resolution setting.

### `IPlatformMoments.ReportCompleted`, `IPlatformLeaderboard`; CrazyGames completion, leaderboard and auth listener

Who: client, every game that implements `IPlatformMoments` (a fake of its tests included) or calls `AddCrazyGames`
(neon-dodge); a game whose scope injects the new `IPlatformLeaderboard`.
Why: the QA checklist of the CrazyGames Developer Portal (task `crazygames_coop` of neon-dodge): game completion, the
leaderboard score and the auth listener. `publish` has two new concepts any platform may have:

- `IPlatformMoments.ReportCompleted(int percentage)`: how much of the game the player has completed, 0..100 (out of the
  range throws); `PlatformCompletion.Of(done, total)` rounds down. CrazyGames -> `reportGameCompletedPercentage`,
  `NoPlatformMoments` checks the range only.
- `IPlatformLeaderboard.Submit(long score)` with `NoPlatformLeaderboard`. `AddCrazyGames` registers it in every case:
  `CrazyGamesLeaderboard` (the score encrypted by `CrazyGamesScoreCipher` + the plain value -> `submitScore`) when the SDK
  has initialised and the new `PlatformOptions.CrazyGamesLeaderboardKey` (core, the OptionsContainer asset) is set, else
  `NoPlatformLeaderboard`. A key that is not 32 bytes of base64 throws while the scope is built.
- `ICrazyGamesSdk`: `ReportGameCompletedPercentage`, `SubmitScore(encrypted, score)`, `AddAuthListener` /
  `RemoveAuthListener` (a login while the game runs; a logout reloads the page by itself).

Search: `git grep -nE ': IPlatformMoments|: ICrazyGamesSdk|AddCrazyGames|NoPlatformInvites' -- 'client/Assets/*.cs'`

Do:
- An own `IPlatformMoments` implements `ReportCompleted` (a fake records it).
- Register `NoPlatformLeaderboard` as `IPlatformLeaderboard` next to `NoPlatformInvites` in the arm without
  `AddCrazyGames` when a scope injects it (neon-dodge: the `#else` arm of `AddPublisher`).
- A game on CrazyGames with a leaderboard sets `CrazyGamesLeaderboardKey` in its OptionsContainer to the Encryption Key of
  the Leaderboard settings of the portal; a game with the Data module reacts to a login (`AddAuthListener` through its
  user service): its services hold the guest saves (neon-dodge reloads the page).

Check: the client compiles; on CrazyGames the preview of the portal logs `reportGameCompletedPercentage` at the start and
`submitScore` after a result.

### Event sources: a subscription whose lifetime ends during a pass is skipped

Who: client and backend, every game (behaviour of `common/Reactive/Events`: `EventSource*`, `ViewableDelegate*`,
`LifetimedValue<T>` / `ViewableProperty<T>` and everything built on them).
Why: a handler that ends the lifetime of a later subscription of the same source during the same pass (a run ended
inside the event that ends it) used to have that later handler still called once, with its lifetime already over
(neon-dodge: `[SpriteText] ... set while not shown` at the squad result). Now the rest of the pass skips a subscription
removed during it; a subscription added during a pass is still first called by the next pass, as before.

Search: `git grep -nE 'DuringInvoke|DuringPass|after (its|the) lifetime' -- '*Tests*'` (tests that pinned the old
call-after-end), then the handlers that terminate a lifetime inside a handler of the same source:
`git grep -nE '(Advise|View|ViewTrue|AdviseTrue|ViewNotNull)\(.*Terminate\(\)' -- 'client/Assets/*.cs' 'backend/*.cs'`.

Do:
- A test that counted one more call of a handler whose lifetime ended earlier in the same pass expects no call.
- Code that relied on that last call (a final value delivered to a subscription its sibling had just ended) takes the
  value before ending the lifetime, or subscribes on a lifetime that outlives the pass.

Check: the tests of the game pass (pixel-swarm, mines-leader, peace-data-reborn, gamejam-autobattler: no test named after
the old behaviour by the search above at their HEAD of 2026-12-03).
