using MemoryPack;

namespace Shared;

// MemoryPack copies unmanaged Nullable<long> as a 16-byte struct. A property getter can leave the seven
// bytes between the flag and the number uninitialised on Unity CoreCLR. Keep the layout of existing clients.
public sealed class ZeroPaddedNullableLongFormatter : MemoryPackFormatter<long?>
{
    public override void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref long? value)
    {
        writer.WriteUnmanaged(value.HasValue, (byte)0, (ushort)0, 0u, value.GetValueOrDefault());
    }

    public override void Deserialize(ref MemoryPackReader reader, scoped ref long? value)
    {
        reader.ReadUnmanaged(out bool hasValue, out byte _, out ushort _, out uint _, out long number);
        value = hasValue ? number : null;
    }
}
