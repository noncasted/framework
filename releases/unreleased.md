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
