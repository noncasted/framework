using MemoryPack;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace Shared;

// Latency probes of a session, for the network overlay of the client.
// Ping: client -> backend -> the same client, the round trip to the backend.
// Peer probe: client A -> backend -> every other client B -> backend -> A. The backend stamps the probe with its
// own clock on the way to B and measures the B leg when the echo comes back, so A splits the whole loop into its
// own leg and the leg of B without synchronized clocks.
public static partial class SharedSessionLatency
{
    [MemoryPackable]
    public partial class Ping : INetworkContext
    {
        public required int Id { get; init; }
    }

    [MemoryPackable]
    public partial class Pong : INetworkContext
    {
        public required int Id { get; init; }
    }

    [MemoryPackable]
    public partial class PeerProbe : INetworkContext
    {
        public required int Id { get; init; }

        // Written by the backend.
        public int SenderIndex { get; init; }
        public long ServerTimestamp { get; init; }
    }

    [MemoryPackable]
    public partial class PeerEcho : INetworkContext
    {
        // Copied from the probe by the responder.
        public required int Id { get; init; }
        public required int SenderIndex { get; init; }
        public required long ServerTimestamp { get; init; }

        // Ping of the responder to the backend.
        public required float ResponderPingMs { get; init; }

        // Written by the backend: backend -> responder -> backend.
        public int ResponderIndex { get; init; }
        public float ResponderLegMs { get; init; }
    }
}
