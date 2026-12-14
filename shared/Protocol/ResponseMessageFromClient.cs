using MemoryPack;

namespace Shared;

// Reused by client ConnectionWriter on the hot path to avoid per-message envelope allocations.
[MemoryPackable]
public partial class ResponseMessageFromClient : IMessageFromClient
{
    [MemoryPackAllowSerialize] public INetworkContext Context { get; set; }
    public int RequestId { get; set; }
}
