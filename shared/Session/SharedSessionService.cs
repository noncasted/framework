using System.Collections.Generic;
using MemoryPack;

namespace Shared;

public partial class SharedSessionService
{
    [MemoryPackable]
    public partial class GetRequest : INetworkContext
    {
        public required string Key { get; init; }
        public IReadOnlyList<int> PropertiesIds { get; init; }
    }

    [MemoryPackable]
    public partial class GetResponse : INetworkContext
    {
        public required string Key { get; init; }
        public required int Id { get; init; }
        public required IReadOnlyList<SharedSessionObject.PropertyUpdate> Properties { get; init; }
    }

    [MemoryPackable]
    public partial class Overview : INetworkContext
    {
        public required string Key { get; init; }
        public required IReadOnlyList<SharedSessionObject.PropertyUpdate> Properties { get; init; }
    }
}
