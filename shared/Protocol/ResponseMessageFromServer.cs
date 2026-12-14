using MemoryPack;

namespace Shared;

[MemoryPackable]
public partial class ResponseMessageFromServer : IMessageFromServer
{
    [MemoryPackAllowSerialize] public required INetworkContext Context { get; init; }
    public required int RequestId { get; init; }
}
