using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Shared;

namespace Internal;

// The connection of a player of a P2P match to the server session of the match: its control plane. The session of
// the game lives on the host (its local server); the server session keeps the seats of the players (the
// reservations, the reconnect window, the listing, the late entry, the rewards), relays the negotiation of the
// direct connections (Signaling) and the frames of the guests without one (Tunnels), and carries the services the
// host reports to (the stage of the run). Its own socket, beside the connection of the game session.
public interface ISessionControl
{
    // The index and the id of this player in the server session (its seat: the same in the session of the host).
    int LocalIndex { get; }
    Guid LocalId { get; }

    // The other players connected to the server session now, by index (an away seat is not here until it returns).
    IViewableDictionary<int, Guid> Peers { get; }

    IPeerSignaling Signaling { get; }
    IPeerTunnels Tunnels { get; }

    // The connection is lost: the match is lost for this player (a return into it follows).
    IViewableDelegate<SocketCloseInfo> Closed { get; }

    // Enters the server session with the ticket of the meta; completes once the local seat is known.
    UniTask Start(IReadOnlyLifetime lifetime, string serverUrl, string ticket);

    // A service of the server session (GetRequest): its object id and the values now; the updates of its
    // properties then go to the handler.
    UniTask<SharedSessionService.GetResponse> GetService(
        IReadOnlyLifetime lifetime,
        string key,
        IReadOnlyList<int> propertyIds,
        Action<SharedSessionObject.PropertyUpdate> onUpdate);

    void WriteProperty(int objectId, int propertyId, byte[] value);

    // The player leaves the match on purpose: the server ends its seat at once (no reconnect window).
    UniTask Leave();
}

public class SessionControl : ISessionControl
{
    public SessionControl(
        PlatformOptions platformOptions,
        IClientOutdatedNotice outdatedNotice,
        ILocalServers localServers,
        IPeerSockets peerSockets,
        NetworkProtocolHash protocolHash,
        ILog<SessionControl> log)
    {
        _log = log;

        var commands = new NetworkCommandsCollection();
        _connection = new NetworkConnection(commands,
            outdatedNotice,
            new WebSocketFactory(platformOptions, localServers, peerSockets),
            protocolHash);

        _signaling = new PeerSignaling(_connection);
        _tunnels = new PeerTunnels(_connection);

        commands.Add(new HandlerCommand<SharedSessionPlayer.LocalUpdate>(OnLocalUpdate));
        commands.Add(new HandlerCommand<SharedSessionPlayer.RemoteUpdate>(OnRemoteUpdate));
        commands.Add(new HandlerCommand<SharedSessionPlayer.RemoteAway>(OnRemoteAway));
        commands.Add(new HandlerCommand<SharedSessionPlayer.RemoteDisconnect>(OnRemoteDisconnect));
        commands.Add(new HandlerCommand<SharedSessionPeer.Signal>(_signaling.OnSignal));
        commands.Add(new HandlerCommand<SharedSessionPeer.Tunnel>(_tunnels.OnFrame));
        commands.Add(new HandlerCommand<SharedSessionObject.PropertyUpdate>(OnPropertyUpdate));
        commands.Add(new HandlerCommand<SharedSessionLatency.Pong>(_ => { }));

        // The latency probes of the other players are answered: their overlay measures this leg too.
        commands.Add(new HandlerCommand<SharedSessionLatency.PeerProbe>(probe => _connection.OneWay(PeerProbeCommand.EchoOf(probe))));
    }

    // As NetworkSession: the server sends the local seat right after the authorization.
    private static readonly TimeSpan LocalSeatTimeout = TimeSpan.FromSeconds(20);

    // As NetworkLatencyMonitor: the answers keep the silence of the server below ConnectionSilence.Limit.
    private const float PingInterval = 0.5f;

    private readonly ILog _log;
    private readonly NetworkConnection _connection;
    private readonly PeerSignaling _signaling;
    private readonly PeerTunnels _tunnels;
    private readonly ViewableDictionary<int, Guid> _peers = new();
    private readonly Dictionary<int, Action<SharedSessionObject.PropertyUpdate>> _objects = new();
    private readonly HashSet<int> _unsubscribed = new();

    private int _localIndex;
    private Guid _localId;

    public int LocalIndex => _localIndex != 0 ? _localIndex : throw new InvalidOperationException("[Network] [Control] No local seat yet");
    public Guid LocalId => _localIndex != 0 ? _localId : throw new InvalidOperationException("[Network] [Control] No local seat yet");
    public IViewableDictionary<int, Guid> Peers => _peers;
    public IPeerSignaling Signaling => _signaling;
    public IPeerTunnels Tunnels => _tunnels;
    public IViewableDelegate<SocketCloseInfo> Closed => _connection.Closed;

    public async UniTask Start(IReadOnlyLifetime lifetime, string serverUrl, string ticket)
    {
        _log.Info("Entering the server session at {ServerUrl}", serverUrl);

        await new SessionConnection(_connection, Logs.Of<SessionConnection>()).Connect(lifetime, serverUrl, ticket);

        await UniTask
              .WaitUntil(() => _localIndex != 0 || _connection.Writer.IsClosed == true, cancellationToken: lifetime.Token)
              .Timeout(LocalSeatTimeout, DelayType.Realtime);

        if (_localIndex == 0)
            throw new OperationCanceledException("[Network] [Control] The connection is lost before the local seat");

        _log.Info("Local seat {LocalIndex}", _localIndex);

        // A network lost without a close ends the match for this player as a closed connection does.
        Ping(lifetime).NoAwait();
        ConnectionSilence.Watch(lifetime, _connection).NoAwait();
    }

    public async UniTask<SharedSessionService.GetResponse> GetService(
        IReadOnlyLifetime lifetime,
        string key,
        IReadOnlyList<int> propertyIds,
        Action<SharedSessionObject.PropertyUpdate> onUpdate)
    {
        lifetime.Token.ThrowIfCancellationRequested();

        var response = await _connection.Request<SharedSessionService.GetResponse>(new SharedSessionService.GetRequest
        {
            Key = key,
            PropertiesIds = propertyIds
        });

        // The lifetime may end while GetRequest is in flight: the server has already subscribed this client,
        // so remember the object id to drop late updates rather than failing the reader.
        if (lifetime.IsTerminated == true)
        {
            _unsubscribed.Add(response.Id);
            lifetime.Token.ThrowIfCancellationRequested();
        }

        _unsubscribed.Remove(response.Id);
        _objects.Add(response.Id, onUpdate);
        lifetime.Listen(() => {
            _objects.Remove(response.Id);
            _unsubscribed.Add(response.Id);
        });

        return response;
    }

    public void WriteProperty(int objectId, int propertyId, byte[] value)
    {
        _connection.OneWay(new SharedSessionObject.SetProperty
        {
            ObjectId = objectId,
            PropertyId = propertyId,
            Value = value
        });
    }

    public async UniTask Leave()
    {
        _connection.OneWay(new SharedSessionPlayer.Leave());
        await _connection.ForceSendAll();
    }

    // The server answers Pong (ignored here): the traffic the watch of the silence counts. The time is the one of the
    // watch, so a stalled frame delays both alike.
    private async UniTask Ping(IReadOnlyLifetime lifetime)
    {
        var id = 0;
        var timer = 0f;

        while (lifetime.IsTerminated == false && _connection.Writer.IsClosed == false)
        {
            await UniTask.Yield(lifetime.Token);

            timer += ConnectionSilence.FrameDelta;

            if (timer < PingInterval)
                continue;

            timer = 0f;
            id++;
            _connection.OneWay(new SharedSessionLatency.Ping { Id = id });
        }
    }

    private void OnLocalUpdate(SharedSessionPlayer.LocalUpdate update)
    {
        if (_localIndex != 0)
            throw new InvalidOperationException($"[Network] [Control] A second LocalUpdate ({update.Index})");

        _localIndex = update.Index;
        _localId = update.Id;
    }

    // A known index: the user has returned before the server noticed its loss. Its frames belong to a new connection,
    // the tunnel and the negotiation of the old one are lost. A new index keeps its channel: the first offer of a new
    // player may come before its update.
    private void OnRemoteUpdate(SharedSessionPlayer.RemoteUpdate update)
    {
        if (_peers.ContainsKey(update.Index) == true)
            _signaling.Drop(update.Index);

        _tunnels.OnPeerGone(update.Index);
        _peers.Set(update.Index, update.Id);
    }

    // The player has lost its connection to the server (its seat waits for its return): no frame of its tunnel comes
    // any more, the tunnel and the negotiation are lost at once instead of by the silence of the session of the game.
    private void OnRemoteAway(SharedSessionPlayer.RemoteAway away)
    {
        _signaling.Drop(away.Index);
        _peers.Remove(away.Index);
        _tunnels.OnPeerGone(away.Index);
    }

    // A seat that was away first is already out of the peers.
    private void OnRemoteDisconnect(SharedSessionPlayer.RemoteDisconnect disconnect)
    {
        _signaling.Drop(disconnect.Index);

        if (_peers.ContainsKey(disconnect.Index) == true)
            _peers.Remove(disconnect.Index);

        _tunnels.OnPeerGone(disconnect.Index);
    }

    // An update of a service this player has not fetched never comes (the server sends them to the subscribers);
    // updates for a service whose local listener lifetime already ended are dropped.
    private void OnPropertyUpdate(SharedSessionObject.PropertyUpdate update)
    {
        if (_objects.TryGetValue(update.ObjectId, out var handler) == true)
        {
            handler(update);
            return;
        }

        if (_unsubscribed.Contains(update.ObjectId) == true)
        {
            _log.Debug("PropertyUpdate for unsubscribed object {ObjectId} dropped", update.ObjectId);
            return;
        }

        throw new InvalidOperationException($"[Network] [Control] An update of unknown object {update.ObjectId}");
    }

    private class HandlerCommand<T> : OneWayCommand<T> where T : INetworkContext
    {
        public HandlerCommand(Action<T> handler)
        {
            _handler = handler;
        }

        private readonly Action<T> _handler;

        protected override void Execute(IReadOnlyLifetime lifetime, T context)
        {
            _handler(context);
        }
    }
}
