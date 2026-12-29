using Cluster.Discovery;
using Infrastructure;
using Infrastructure.State;
using Microsoft.Extensions.Logging;

namespace Cluster.Lobbies;

// Runs on the non-reentrant registry grain. Reads, writes and timer ticks reconcile the same persisted visibility.
internal sealed class OpenLobbiesPublisher
{
    public OpenLobbiesPublisher(Guid deploy, State<LobbyRegistryState> state, IServiceDiscoveryStorage discovery,
        IMessaging messaging, ILogger logger)
    {
        _channel = new OpenLobbiesChannelId(deploy);
        _state = state;
        _discovery = discovery;
        _messaging = messaging;
        _logger = logger;
    }

    private readonly OpenLobbiesChannelId _channel;
    private readonly State<LobbyRegistryState> _state;
    private readonly IServiceDiscoveryStorage _discovery;
    private readonly IMessaging _messaging;
    private readonly ILogger _logger;
    private bool _pending;

    public async Task CheckListedServers(CancellationToken cancellation)
    {
        try
        {
            var state = await Reconcile();
            if (_pending)
                await Send(state);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "[LobbyRegistry] Check of the servers of the listed lobbies failed, retrying next tick");
        }
    }

    public async Task Publish()
    {
        _pending = true;
        await Send(await Reconcile());
    }

    public async Task<OpenLobbies> Snapshot() => Create(await Reconcile());

    private async Task Send(LobbyRegistryState state)
    {
        await _messaging.PublishChannel(_channel, Create(state));
        _pending = false;
    }

    private async Task<LobbyRegistryState> Reconcile()
    {
        var state = await _state.ReadValue();
        var hidden = state.Entries.Values.Where(entry => entry.Listing.IsListed)
                          .Select(entry => entry.ServerId).ToHashSet();

        if (hidden.Count > 0)
        {
            var members = await _discovery.Get();
            hidden.ExceptWith(members.Keys);
        }

        if (hidden.SetEquals(state.HiddenServers))
            return state;

        await _state.Write(value =>
        {
            value.HideServers(hidden);
            value.AdvanceListingVersion();
        });

        _pending = true;
        return state;
    }

    private static OpenLobbies Create(LobbyRegistryState state)
    {
        var lobbies = new OpenLobbies
        {
            Version = state.ListingVersion
        };

        foreach (var (code, entry) in state.Entries)
        {
            if (entry.Listing.IsListed == false || state.HiddenServers.Contains(entry.ServerId))
                continue;

            lobbies.Entries.Add(new OpenLobby
            {
                Code = code,
                ServerId = entry.ServerId,
                Listing = entry.Listing
            });
        }

        return lobbies;
    }
}
