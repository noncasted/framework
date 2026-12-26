# Shared

Protocol and types used by both the Unity client and the backend: `Protocol/` (messages, union tags), `Session/` (the
real-time session), `Lobbies/` and `Matchmaking/` (lobby rooms and the session requests of the meta), `ClientTelemetry/` (the
telemetry of a client over its meta socket). The contract of a part is written with its backend: [BACKEND_SESSION.md](BACKEND_SESSION.md),
[BACKEND_HOSTING.md](BACKEND_HOSTING.md) (lobbies, matchmaking), [BACKEND_CLIENT_TELEMETRY.md](BACKEND_CLIENT_TELEMETRY.md).

## Protocol

`INetworkContext` is a plain interface; the project declares the union
(`[MemoryPackUnionFormatter(typeof(INetworkContext))] partial class NetworkContextUnion`) with the framework tags
(`NetworkContextTags`, 0-249) and its own (1000+), and registers it on start (backend: `NetworkProtocol.Register()`
in the service defaults, Unity: on load). Members of type `INetworkContext` are `[MemoryPackAllowSerialize]`.
The protocol hash belongs to the project (`ClientProtocolCheck.IsCurrent(context, hash)`). A project with real-time
sessions lists the session tags too (`NetworkContextTags.Session*`, `Entity*`, `Object*`, `Player*`, `Service*`,
`Latency*`, `Peer*`) and declares the unions over the payload interfaces of `shared/Session` the same way
(`[MemoryPackUnionFormatter(typeof(IEntityPayload))] partial class EntityPayloadUnion`, also `IEventPayload`,
`IStatePayload` when used), registered together with `NetworkContextUnion`.

## Message construction and wire format

Protocol `[MemoryPackable]` types use `init`-only properties:

- Mandatory payload properties use `public required T Prop { get; init; }` so call sites must supply them at construction.
- Optional properties (or properties stamped later by one side) use `public T Prop { get; init; }` (with explicit defaults where needed, such as `= string.Empty`).
- Types used with `ValueProperty<T>` where `T : new()` (such as `LobbyState`, `LobbyStartState`, `LobbyCountdownState`, `LobbyGameState`, `LobbyVisibilityState`) use `{ get; init; }` without `required` so `new T()` remains valid; callers replace values with `.Set(new LobbyState { ... })` rather than mutating in place.
- The only `[MemoryPackable]` types that keep `{ get; set; }` are `OneWayMessageFromClient` and `ResponseMessageFromClient`, which `ConnectionWriter` reuses on the client hot path to avoid per-message envelope allocations.

Use `[ZeroPaddedNullableLong]` for nullable 64-bit integers such as `SharedClientTelemetry.Mark.DurationMs`.
The existing 16 wire bytes hold a presence flag, seven padding bytes and the little-endian value. Readers
accept older data with arbitrary padding. Writers zero it so Unity and the backend produce identical bytes.

`required` / `init` is purely a compile-time C# constraint and does not change the MemoryPack member order, binary wire layout, or `ProtocolHash`.
