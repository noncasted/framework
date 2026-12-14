using MemoryPack;

namespace Shared;

// Reused by client ConnectionWriter on the hot path to avoid per-message envelope allocations.
[MemoryPackable]
public partial class OneWayMessageFromClient : IMessageFromClient
{
    [MemoryPackAllowSerialize] public INetworkContext Context { get; set; }
}
