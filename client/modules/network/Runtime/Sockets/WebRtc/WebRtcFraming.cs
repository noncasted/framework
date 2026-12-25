using System;
using System.Buffers;
using System.Runtime.CompilerServices;

namespace Internal;

// A data channel carries messages up to a size (MaxMessageSize of the peers, 64 KB taken as the most for every
// browser), while a frame of the session may be larger (the schema of a floor, the entities of a seat). A frame
// goes as parts, each with a one byte header: More - the frame goes on in the next part, Last - it ends here. The
// channel is reliable and ordered, so the parts of a frame come together and in order.
public static class WebRtcFraming
{
    public const byte Last = 0;
    public const byte More = 1;

    public const int HeaderSize = 1;
    public const int MaxPartSize = 64 * 1024;

    // Covers standard WebRTC/SCTP MTU (~1200 B) on the stack without renting from ArrayPool.
    private const int InlinePartCapacity = 1280;

    public delegate void PartHandler(ReadOnlySpan<byte> part);

    // The largest payload of one part for a channel of maxMessageSize.
    public static int PayloadSize(int maxMessageSize)
    {
        if (maxMessageSize <= HeaderSize)
            throw new ArgumentOutOfRangeException(nameof(maxMessageSize), maxMessageSize, "No room for a payload");

        return Math.Min(maxMessageSize, MaxPartSize) - HeaderSize;
    }

    public static void Split(ReadOnlySpan<byte> frame, int payloadSize, PartHandler send)
    {
        Split(frame, payloadSize, send, static (part, handler) => handler(part));
    }

    public static void Split<TState>(
        ReadOnlySpan<byte> frame,
        int payloadSize,
        TState state,
        ReadOnlySpanAction<byte, TState> send)
    {
        var maxPartLength = HeaderSize + Math.Min(payloadSize, frame.Length);

        if (maxPartLength <= InlinePartCapacity)
        {
            Unsafe.SkipInit(out InlinePartBuffer inline);
            SplitIntoBuffer(frame, payloadSize, inline, state, send);
            return;
        }

        var rented = ArrayPool<byte>.Shared.Rent(maxPartLength);

        try
        {
            SplitIntoBuffer(frame, payloadSize, rented, state, send);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static void SplitIntoBuffer<TState>(
        ReadOnlySpan<byte> frame,
        int payloadSize,
        Span<byte> buffer,
        TState state,
        ReadOnlySpanAction<byte, TState> send)
    {
        var offset = 0;

        do
        {
            var count = Math.Min(payloadSize, frame.Length - offset);
            var isLast = offset + count == frame.Length;

            buffer[0] = isLast == true ? Last : More;
            frame.Slice(offset, count).CopyTo(buffer.Slice(HeaderSize, count));
            send(buffer.Slice(0, HeaderSize + count), state);

            offset += count;
        }
        while (offset < frame.Length);
    }

    [InlineArray(InlinePartCapacity)]
    private struct InlinePartBuffer
    {
        private byte _element0;
    }
}
