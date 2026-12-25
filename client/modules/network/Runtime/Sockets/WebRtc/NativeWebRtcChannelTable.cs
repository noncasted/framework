#if UNITY_EDITOR || !UNITY_WEBGL
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Internal;

// Thread-safe channel table of NativeWebRtcPeer: tracks native channel ids, open states, and disposal races between
// the main thread and libdatachannel callback threads.
internal sealed class NativeWebRtcChannelTable
{
    public NativeWebRtcChannelTable(int count, IReadOnlyList<WebRtcChannelSpec> specs)
    {
        _specs = specs;
        _ids = new int[count];
        _opened = new bool[count];

        for (var i = 0; i < _ids.Length; i++)
            _ids[i] = NoChannel;
    }

    private const int NoChannel = -1;

    private readonly IReadOnlyList<WebRtcChannelSpec> _specs;
    private readonly int[] _ids;
    private readonly bool[] _opened;

    // Synchronizes channel registration, open tracking and Dispose: whichever arrives second sees the other.
    private readonly object _gate = new();

    private bool _isDisposed;

    public IReadOnlyList<WebRtcChannelSpec> Specs => _specs;

    public void EnsureSingleChannelAvailable(string label)
    {
        lock (_gate)
        {
            ThrowIfDisposed();

            if (_ids[0] != NoChannel)
                throw new InvalidOperationException($"[Network] [NativeWebRtc] The channel is already created: {label}");
        }
    }

    public void EnsureAllChannelsAvailable()
    {
        lock (_gate)
        {
            ThrowIfDisposed();

            for (var i = 0; i < _ids.Length; i++)
            {
                if (_ids[i] != NoChannel)
                    throw new InvalidOperationException("[Network] [NativeWebRtc] The channels are already created");
            }
        }
    }

    public bool TryAccept(int index, int channel, out bool isDuplicate)
    {
        isDuplicate = false;

        lock (_gate)
        {
            if (_isDisposed == false && _ids[index] == NoChannel)
            {
                _ids[index] = channel;
                return true;
            }

            if (_isDisposed == false)
                isDuplicate = true;
        }

        return false;
    }

    public bool MarkOpened(int channel)
    {
        var index = IndexOf(channel);

        if (index < 0)
            return false;

        lock (_gate)
        {
            if (_opened[index] == true)
                return false;

            _opened[index] = true;

            for (var i = 0; i < _opened.Length; i++)
            {
                if (_opened[i] == false)
                    return false;
            }

            return true;
        }
    }

    public int ResolveIndex(int channel, out string unknownLabel)
    {
        unknownLabel = null;

        // One channel: any label of the peer is the channel.
        if (_specs == null)
            return 0;

        var label = ChannelLabel(channel);

        for (var i = 0; i < _specs.Count; i++)
        {
            if (_specs[i].Label == label)
                return i;
        }

        unknownLabel = label;
        return -1;
    }

    public int IndexOf(int channel)
    {
        for (var i = 0; i < _ids.Length; i++)
        {
            if (Volatile.Read(ref _ids[i]) == channel)
                return i;
        }

        return -1;
    }

    public int ChannelId(int channel)
    {
        if ((uint)channel >= (uint)_ids.Length)
            throw new ArgumentOutOfRangeException(nameof(channel), channel, "[Network] [NativeWebRtc] No such channel");

        var id = Volatile.Read(ref _ids[channel]);

        if (id < 0)
            throw new InvalidOperationException($"[Network] [NativeWebRtc] The channel {channel} is not created");

        return id;
    }

    // Returns the snapshot of live native channel ids on first Dispose, null on subsequent calls.
    public int[] TakeAllOnDispose()
    {
        lock (_gate)
        {
            if (_isDisposed == true)
                return null;

            _isDisposed = true;
            var channels = (int[])_ids.Clone();

            for (var i = 0; i < _ids.Length; i++)
                _ids[i] = NoChannel;

            return channels;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_isDisposed == true)
            throw new InvalidOperationException("[Network] [NativeWebRtc] The peer is disposed");
    }

    private static string ChannelLabel(int channel)
    {
        var size = NativeWebRtcApi.Check(NativeWebRtcApi.GetDataChannelLabel(channel, IntPtr.Zero, 0), "channel label size");
        var buffer = Marshal.AllocHGlobal(size);

        try
        {
            NativeWebRtcApi.Check(NativeWebRtcApi.GetDataChannelLabel(channel, buffer, size), "channel label");
            return Marshal.PtrToStringUTF8(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
#endif
