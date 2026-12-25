#if UNITY_EDITOR || !UNITY_WEBGL
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Internal;

// IWebRtcPeer and IWebRtcChannels on libdatachannel (Windows, Linux: the desktop players and editors). The library
// calls back from its own threads: the events go to the events object from there, WebRtcPeerLink and WebRtcPeerSocket
// queue them for the main thread. A peer created with IWebRtcPeerEvents carries one channel (IWebRtcPeer), one
// created with IWebRtcChannelEvents carries every channel of the options (IWebRtcChannels).
public class NativeWebRtcPeer : IWebRtcPeer, IWebRtcChannels
{
    public NativeWebRtcPeer(WebRtcPeerOptions options, IWebRtcPeerEvents events)
        : this(options, events, null, 1, null)
    {
    }

    public NativeWebRtcPeer(WebRtcPeerOptions options, IWebRtcChannelEvents events)
        : this(options, null, events, options.Channels.Count, options.Channels)
    {
    }

    private NativeWebRtcPeer(
        WebRtcPeerOptions options,
        IWebRtcPeerEvents events,
        IWebRtcChannelEvents channelEvents,
        int channelCount,
        IReadOnlyList<WebRtcChannelSpec> specs)
    {
        _events = events;
        _channelEvents = channelEvents;
        _channels = new NativeWebRtcChannelTable(channelCount, specs);
        _connection = -1;

        NativeWebRtcLibrary.Initialize();

        _key = NativeWebRtcCallbacks.Register(this);

        try
        {
            _connection = CreateConnection(options);
            NativeWebRtcApi.SetUserPointer(_connection, (IntPtr)_key);

            Check(NativeWebRtcApi.SetLocalDescriptionCallback(_connection, NativeWebRtcCallbacks.OnDescriptionCallback), "description");
            Check(NativeWebRtcApi.SetLocalCandidateCallback(_connection, NativeWebRtcCallbacks.OnCandidateCallback), "candidate");
            Check(NativeWebRtcApi.SetStateChangeCallback(_connection, NativeWebRtcCallbacks.OnStateCallback), "state");
            Check(NativeWebRtcApi.SetDataChannelCallback(_connection, NativeWebRtcCallbacks.OnDataChannelCallback), "data channel");
        }
        catch
        {
            NativeWebRtcCallbacks.Unregister(_key);

            if (_connection >= 0)
                NativeWebRtcApi.DeletePeerConnection(_connection);

            throw;
        }
    }

    private readonly IWebRtcPeerEvents _events;
    private readonly IWebRtcChannelEvents _channelEvents;
    private readonly NativeWebRtcChannelTable _channels;
    private readonly int _key;
    private readonly int _connection;

    // Once: a channel closed and the state change of the connection both report the loss.
    private int _isLost;

    public int MaxMessageSize => Check(NativeWebRtcApi.MaxMessageSize(_channels.ChannelId(0)), "max message size");

    public void CreateChannel(string label)
    {
        if (_channelEvents != null)
            throw new InvalidOperationException("[Network] [NativeWebRtc] The peer carries several channels: CreateChannels");

        _channels.EnsureSingleChannelAvailable(label);

        var channel = Check(NativeWebRtcApi.CreateDataChannel(_connection, NativeWebRtcApi.Utf8(label)),
            "create data channel");

        SetupChannel(channel);
    }

    public void CreateChannels()
    {
        if (_channelEvents == null)
            throw new InvalidOperationException("[Network] [NativeWebRtc] The peer carries one channel: CreateChannel");

        _channels.EnsureAllChannelsAvailable();

        var specs = _channels.Specs;

        // All of them before the negotiation starts: the first one raises it.
        for (var i = 0; i < specs.Count; i++)
        {
            var init = NativeWebRtcApi.DataChannelInit.Of(specs[i].Mode);
            var channel = Check(NativeWebRtcApi.CreateDataChannelEx(_connection, NativeWebRtcApi.Utf8(specs[i].Label), ref init),
                $"create data channel '{specs[i].Label}'");

            SetupChannel(channel);
        }
    }

    public void SetRemoteDescription(string type, string sdp)
    {
        Check(NativeWebRtcApi.SetRemoteDescription(_connection, NativeWebRtcApi.Utf8(sdp), NativeWebRtcApi.Utf8(type)),
            "set remote description");
    }

    public void AddRemoteCandidate(string candidate, string mid)
    {
        Check(NativeWebRtcApi.AddRemoteCandidate(_connection, NativeWebRtcApi.Utf8(candidate), NativeWebRtcApi.Utf8(mid)),
            "add remote candidate");
    }

    public void Send(ReadOnlySpan<byte> message)
    {
        Send(0, message);
    }

    public void Send(int channel, ReadOnlySpan<byte> message)
    {
        byte empty = 0;
        var channelId = _channels.ChannelId(channel);
        var result = message.IsEmpty
            ? NativeWebRtcApi.SendMessage(channelId, ref empty, 0)
            : NativeWebRtcApi.SendMessage(channelId, ref MemoryMarshal.GetReference(message), message.Length);

        Check(result, "send");
    }

    // IWebRtcChannels: the property of IWebRtcPeer is the channel 0, and C# keeps one name per type.
    int IWebRtcChannels.MaxMessageSize(int channel)
    {
        return Check(NativeWebRtcApi.MaxMessageSize(_channels.ChannelId(channel)), "max message size");
    }

    public int BufferedAmount(int channel)
    {
        return Check(NativeWebRtcApi.GetBufferedAmount(_channels.ChannelId(channel)), "buffered amount");
    }

    public void Dispose()
    {
        var channels = _channels.TakeAllOnDispose();

        if (channels == null)
            return;

        // Out of the table first: a callback that is still running finds no peer and drops its event.
        NativeWebRtcCallbacks.Unregister(_key);

        foreach (var channel in channels)
        {
            if (channel >= 0)
                NativeWebRtcApi.Delete(channel);
        }

        NativeWebRtcApi.DeletePeerConnection(_connection);
    }

    internal void LocalDescription(string type, string sdp)
    {
        if (_channelEvents != null)
            _channelEvents.OnLocalDescription(type, sdp);
        else
            _events.OnLocalDescription(type, sdp);
    }

    internal void LocalCandidate(string candidate, string mid)
    {
        if (_channelEvents != null)
            _channelEvents.OnLocalCandidate(candidate, mid);
        else
            _events.OnLocalCandidate(candidate, mid);
    }

    // The library hands over a channel of the peer: the index comes from its label, the label of the offer of the
    // other side.
    internal void SetupChannel(int channel)
    {
        var index = _channels.ResolveIndex(channel, out var unknownLabel);

        if (index < 0)
        {
            // A peer of another version or a bug: the whole connection is lost, as it is when a channel closes.
            NativeWebRtcApi.Check(NativeWebRtcApi.Delete(channel), "delete a channel of an unknown label");
            Lost($"unknown channel label: {unknownLabel}");
            return;
        }

        if (_channels.TryAccept(index, channel, out var isDuplicate) == false)
        {
            // The library keeps a channel it handed over until it is deleted, and this peer will not hold it.
            NativeWebRtcApi.Check(NativeWebRtcApi.Delete(channel), "delete a channel the peer does not keep");

            if (isDuplicate == false)
                return;

            if (_channelEvents != null)
            {
                Lost($"duplicate channel label: {_channels.Specs[index].Label}");
                return;
            }

            throw new InvalidOperationException($"[Network] [NativeWebRtc] A second data channel: {channel}");
        }

        NativeWebRtcApi.SetUserPointer(channel, (IntPtr)_key);

        Check(NativeWebRtcApi.SetOpenCallback(channel, NativeWebRtcCallbacks.OnOpenCallback), "open");
        Check(NativeWebRtcApi.SetClosedCallback(channel, NativeWebRtcCallbacks.OnClosedCallback), "closed");
        Check(NativeWebRtcApi.SetErrorCallback(channel, NativeWebRtcCallbacks.OnErrorCallback), "error");
        Check(NativeWebRtcApi.SetMessageCallback(channel, NativeWebRtcCallbacks.OnMessageCallback), "message");

        // The channel of the peer may be open before its callback is set.
        if (NativeWebRtcApi.IsOpen(channel) == true)
            Opened(channel);
    }

    internal void Opened(int channel)
    {
        if (_channels.MarkOpened(channel) == false)
            return;

        if (_channelEvents != null)
            _channelEvents.OnOpen();
        else
            _events.OnOpen();
    }

    internal void Message(int channel, byte[] bytes)
    {
        if (_channelEvents == null)
        {
            _events.OnMessage(bytes);
            return;
        }

        var index = _channels.IndexOf(channel);

        if (index < 0)
            return;

        _channelEvents.OnMessage(index, bytes);
    }

    internal void Lost(string reason)
    {
        if (Interlocked.Exchange(ref _isLost, 1) == 0)
        {
            if (_channelEvents != null)
                _channelEvents.OnLost(reason);
            else
                _events.OnLost(reason);
        }
    }

    private static int CreateConnection(WebRtcPeerOptions options)
    {
        var servers = new IntPtr[options.IceServers.Count];
        var serversHandle = default(GCHandle);

        try
        {
            for (var i = 0; i < servers.Length; i++)
                servers[i] = Marshal.StringToCoTaskMemUTF8(options.IceServers[i]);

            serversHandle = GCHandle.Alloc(servers, GCHandleType.Pinned);

            var configuration = new NativeWebRtcApi.Configuration(
                servers.Length > 0 ? serversHandle.AddrOfPinnedObject() : IntPtr.Zero,
                servers.Length);

            // The library copies the configuration.
            return Check(NativeWebRtcApi.CreatePeerConnection(ref configuration), "create peer connection");
        }
        finally
        {
            if (serversHandle.IsAllocated == true)
                serversHandle.Free();

            foreach (var server in servers)
                Marshal.FreeCoTaskMem(server);
        }
    }

    private static int Check(int result, string call)
    {
        return NativeWebRtcApi.Check(result, call);
    }
}
#endif
