using System;

namespace Internal;

// Wires the per-attempt inbox and opening handshake for direct and tunnel connections of a PeerPair.
internal static class PeerPairAttempts
{
    public static PeerLinkInbox CreateDirectInbox(WebRtcPeerLink link, int channelCount, IReadOnlyLifetime attempt)
    {
        var inbox = new PeerLinkInbox(channelCount, attempt);

        for (var i = 0; i < link.Channels.Count; i++)
        {
            var channel = i;
            link.Channels[i].Received.Advise(attempt, frame => inbox.Receive(channel, frame));
        }

        return inbox;
    }

    public static (IWebSocket Tunnel, PeerLinkInbox Inbox) OpenTunnel(
        ISessionControl control,
        int remoteIndex,
        int channelCount,
        bool shouldRepeatHello,
        TimeSpan helloInterval,
        IReadOnlyLifetime attempt)
    {
        var tunnel = control.Tunnels.Open(attempt, remoteIndex);
        var inbox = new PeerLinkInbox(channelCount, attempt);

        TunnelPeerLink.Listen(tunnel, inbox, remoteIndex, attempt);

        if (shouldRepeatHello == true)
            PeerTunnelHello.Repeat(tunnel, helloInterval, attempt).NoAwait();

        return (tunnel, inbox);
    }
}
