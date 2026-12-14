using MemoryPack;

namespace Shared;

[MemoryPackable]
public partial class RequestMessageFromServer : IMessageFromServer
{
    [MemoryPackAllowSerialize] public required INetworkContext Context { get; init; }
    public required int RequestId { get; init; }
}
