# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

### `LobbySessions` / `LobbyReturns`: shared `ILobbyReservations`

Who: backend tests that construct `LobbySessions` or `LobbyReturns` directly (`AddLobbies` registers `ILobbyReservations` automatically in hosts).

Search:
```bash
git grep -n "new LobbySessions\|new LobbyReturns"
```

Change: create one `var reservations = new LobbyReservations(NullLogger<LobbyReservations>.Instance);` and pass it to both `new LobbySessions(..., reservations)` and `new LobbyReturns(..., reservations)`.

### `IClientTelemetryReader.GetErrorGroup(string fingerprint)`

Who: backend tests with a hand-written fake implementing `IClientTelemetryReader`.

Search:
```bash
git grep -n ": .*IClientTelemetryReader"
```

Change: implement `Task<TelemetryGlobalErrorGroup?> GetErrorGroup(string fingerprint)` on the fake.

### `DeploymentState<T>`: `DeployId` property instead of `_deployId` field

Who: backend classes deriving directly from `DeploymentState<T>` and reading `_deployId`.

Search:
```bash
git grep -n "_deployId"
```

Change: read `DeployId` instead of `_deployId`.

### `IStateStorage.Delete<T>(key)` rejects compound-key states

Who: backend code calling `Delete<T>(key)` or `Delete<T>(keys)` on a state registered with `GuidAndString` or `IntegerAndString`.

Search:
```bash
git grep -n "\.Delete<"
```

Change: pass the extension explicitly via `Delete<T>(key, extension)`.

### `IBehaviourNode.Reset(float time)`

Who: client games with custom `IBehaviourNode` implementations or direct calls to `IBehaviourNode.Reset()` (`BehaviourTree.Reset()` keeps its 0-arg signature).

Search:
```bash
git grep -n "IBehaviourNode\|\.Reset()" -- 'client/Assets'
```

Change: update `IBehaviourNode.Reset()` implementations and direct calls to accept/pass `float time`.

### `IPlatformUser.GetName(lifetime)` and `GetAvatarUrl(lifetime)`

Who: client games calling `IPlatformUser.GetName()` / `GetAvatarUrl()` or implementing `IPlatformUser` (including test fakes).

Search:
```bash
git grep -n "GetName(\|GetAvatarUrl(\|IPlatformUser" -- 'client/Assets'
```

Change: pass the caller's `IReadOnlyLifetime` to `GetName(lifetime)` / `GetAvatarUrl(lifetime)` and update custom `IPlatformUser` implementations.

### `FWR001`: `[MemoryPackable]` types no longer blanket-exempt

Who: games with `[MemoryPackable]` types using public `{ get; set; }` properties or public mutable fields (only `Shared.OneWayMessageFromClient` and `Shared.ResponseMessageFromClient` remain exempt for `{ get; set; }`).

Search:
```bash
git grep -n -A 25 "\[MemoryPackable" -- 'client/Assets' 'backend' 'shared'
```

Change: replace public `{ get; set; }` on `[MemoryPackable]` types with `{ get; init; }` (or `{ get; private set; }`) and remove public mutable fields.

### `ContainerGenerator`: stricter validation and `IGeneratedScope.OnDisposed`

Who: all games consuming the client core (`ContainerGenerator.dll` updated).

Search:
```bash
git grep -n "RegisterComponent(.*Transient\|Register<.*MonoBehaviour\|Register<.*ScriptableObject" -- 'client/Assets'
```

Change: rebuild the client so generated containers implement `IGeneratedScope.OnDisposed(Action)` and emit slot-counted `constructed` / `injections` coverage arrays; replace any `RegisterComponent(..., ServiceLifetime.Transient)` with Singleton and any `Register<UnityEngine.Object>()` with `RegisterComponent` / `RegisterInstance`.

### `RunDelay`, `RunUpdateAction`, `Tween`, `ShakePosition`, `Curve`: exact crossing tick and negative time validation

Who: client games and tests using timed updater waits, tweens, or curves.

Search:
```bash
git grep -n "RunDelay\|RunUpdateAction\|new Curve(" -- 'client/Assets'
```

Change: `RunDelay(lifetime, time)` and `RunUpdateAction(lifetime, time, callback)` now complete on the exact tick where accumulated delta reaches `time` (one tick earlier than before) and throw `ArgumentOutOfRangeException` on negative or `NaN` durations (same for `Tween`, `ShakePosition`, `Curve`, and `CurveInstance`).


