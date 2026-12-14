using System.Collections.Generic;
using MemoryPack;

namespace Shared;

public static partial class SharedSessionEntity
{
    [MemoryPackable]
    public partial class CreateRequest : INetworkContext
    {
        public required int Id { get; init; }
        public IReadOnlyList<SharedSessionObject.PropertyUpdate> Properties { get; init; }
        [MemoryPackAllowSerialize] public required IEntityPayload Payload { get; init; }
    }

    [MemoryPackable]
    public partial class CreateResponse : INetworkContext
    {
        public required int EntityId { get; init; }
    }

    [MemoryPackable]
    public partial class CreatedOverview : INetworkContext
    {
        public required int OwnerId { get; init; }
        public required int EntityId { get; init; }
        public IReadOnlyList<SharedSessionObject.PropertyUpdate> Properties { get; init; }
        [MemoryPackAllowSerialize] public required IEntityPayload Payload { get; init; }
    }

    [MemoryPackable]
    public partial class Destroy : INetworkContext
    {
        public required int EntityId { get; init; }
    }

    [MemoryPackable]
    public partial class DestroyUpdate : INetworkContext
    {
        public required int EntityId { get; init; }
    }
}
