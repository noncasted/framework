using MemoryPack;

namespace Shared;

[MemoryPackable]
public partial class OneWayMessageFromServer : IMessageFromServer
{
    [MemoryPackAllowSerialize] public required INetworkContext Context { get; init; }
}
