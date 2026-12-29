# Network client

Module `network` (`Internal.Network`, namespace `Internal`): the root scope calls
`AddNetwork(NetworkOptions, ProtocolHash.Value)` (the options asset belongs to the project), connections come
with `AddNetworkConnection` / `AddSessionServices`. Entities of the local user with a backend id come to
`ListenRemote`, the ones its client created before a reconnect to `ListenRestored`. Also the offline local server
(`offline://` urls, `ILocalServers`), latency monitor and watchdog (the backend answers `Ping`), and
`RemoteStateMachine`. A request is a span of the running trace unless its message is `IUnprofiledRequest` (what repeats through the
whole game: the telemetry). `Internal.Network` has no uGUI / TMP: the debug overlay of the latency monitor is the assembly
`Internal.Network.Overlay` (only with `com.unity.ugui`, `FRAMEWORK_TMP`), plugged by the session scope of a game with
`AddNetworkLatencyOverlay(NetworkOverlayOptions)` next to `AddSessionServices`.

A cancelled session startup owns only its own attempt. Its delayed completion cannot start callbacks on a retry
or end the retry. Property sync retains the dirty values of live objects while the writer is closed and advances
their versions only when the writer accepts a send.

The sessions, the host client included: [BACKEND_SESSION.md](BACKEND_SESSION.md). Lobbies and matchmaking: [BACKEND_HOSTING.md](BACKEND_HOSTING.md).
