using System.Collections.Generic;
using MemoryPack;

namespace Shared;

public partial class SharedSessionObject
{
    [MemoryPackable]
    public partial class SetProperty : INetworkContext
    {
        public required int ObjectId { get; init; }
        public required int PropertyId { get; init; }
        public required byte[] Value { get; init; }
    }

    // Every property the client wrote since the last sync, in one message (NetworkPropertiesCollector): the backend
    // handles each entry as a SetProperty of its own.
    [MemoryPackable]
    public partial class SetProperties : INetworkContext
    {
        public required IReadOnlyList<SetProperty> Entries { get; init; }
    }

    [MemoryPackable]
    public partial class PropertyUpdate : INetworkContext
    {
        public int ObjectId { get; init; }
        public required int PropertyId { get; init; }
        public required byte[] Value { get; init; }
        public int Version { get; init; }
    }

    [MemoryPackable]
    public partial class Event : INetworkContext
    {
        public required int ObjectId { get; init; }
        public required byte[] Value { get; init; }
    }
}
