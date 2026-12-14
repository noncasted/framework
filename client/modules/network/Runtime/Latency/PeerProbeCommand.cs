using Shared;

namespace Internal;

// A probe of another client: answered at once, the echo goes back through the backend.
public class PeerProbeCommand : OneWayCommand<SharedSessionLatency.PeerProbe>
{
    public PeerProbeCommand(INetworkConnection connection, INetworkLatencyMonitor monitor)
    {
        _connection = connection;
        _monitor = monitor;
    }

    private readonly INetworkConnection _connection;
    private readonly INetworkLatencyMonitor _monitor;

    protected override void Execute(IReadOnlyLifetime lifetime, SharedSessionLatency.PeerProbe context)
    {
        _connection.OneWay(EchoOf(context, _monitor.PingMs));
    }

    // The answer to a probe of another player, also from a client without a latency monitor (a peer host).
    public static SharedSessionLatency.PeerEcho EchoOf(SharedSessionLatency.PeerProbe probe, float responderPingMs = 0)
    {
        return new SharedSessionLatency.PeerEcho
        {
            Id = probe.Id,
            SenderIndex = probe.SenderIndex,
            ServerTimestamp = probe.ServerTimestamp,
            ResponderPingMs = responderPingMs
        };
    }
}
