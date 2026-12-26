using System.Buffers.Binary;
using MemoryPack;
using Shared;
using Xunit;

namespace Framework.Tests.Protocol;

public class TelemetryMarkTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(4294967297L)]
    [InlineData(long.MaxValue)]
    public void DurationKeepsItsWireLayoutAndClearsPadding(long? duration)
    {
        var mark = new SharedClientTelemetry.Mark { Time = 7, Name = "load", DurationMs = duration };
        var expected = MemoryPackSerializer.Serialize(mark);
        var tail = expected.AsSpan()[^16..];
        Assert.Equal(duration.HasValue ? 1 : 0, tail[0]);
        Assert.Equal(new byte[7], tail[1..8].ToArray());
        Assert.Equal(duration.GetValueOrDefault(), BinaryPrimitives.ReadInt64LittleEndian(tail[8..]));

        // An older client can have sent nonzero padding, including inside an array.
        var batch = new SharedClientTelemetry.Batch { SessionId = Guid.Empty, Marks = [mark] };
        var bytes = MemoryPackSerializer.Serialize(batch);
        bytes.AsSpan()[^15..^8].Fill(0xcd);
        var received = MemoryPackSerializer.Deserialize<SharedClientTelemetry.Batch>(bytes)!;
        var restored = Assert.Single(received.Marks);
        Assert.Equal(duration, restored.DurationMs);
        Assert.Equal(expected, MemoryPackSerializer.Serialize(restored));
        Assert.Equal(MemoryPackSerializer.Serialize(batch), MemoryPackSerializer.Serialize(received));
    }
}
