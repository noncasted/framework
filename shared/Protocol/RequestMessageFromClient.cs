using MemoryPack;

namespace Shared;

[MemoryPackable]
public partial class RequestMessageFromClient : IMessageFromClient
{
    [MemoryPackAllowSerialize] public required INetworkContext Context { get; init; }
    public required int RequestId { get; init; }
}
