using Cluster.Discovery;
using Infrastructure;
using Infrastructure.State;
using Microsoft.Extensions.Logging;

namespace Cluster.Lobbies;

public class LobbyRegistry : Grain, ILobbyRegistry
{
    public LobbyRegistry(
        [State] State<LobbyRegistryState> state,
        IMessaging messaging,
        ILogger<LobbyRegistry> logger)
    {
        _state = state;
        _messaging = messaging;
        _logger = logger;
    }

    private readonly State<LobbyRegistryState> _state;
    private readonly IMessaging _messaging;
    private readonly ILogger<LobbyRegistry> _logger;

    private OpenLobbiesPublisher _listings = null!;

    // How often the servers of the listed lobbies are checked in the discovery of the deploy.
    public static readonly TimeSpan ListedServersCheckInterval = TimeSpan.FromSeconds(5);

    // A server that stops without releasing its lobbies (a crash) changes no entry, so nothing would advance the
    // version and the watchers would keep its lobbies. Kept alive: a deactivated registry would miss the crash.
    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        var deploy = this.GetPrimaryKey();
        _listings = new OpenLobbiesPublisher(deploy, _state, GrainFactory.GetGrain<IServiceDiscoveryStorage>(deploy),
            _messaging, _logger);
        this.RegisterGrainTimer(
            _listings.CheckListedServers,
            new GrainTimerCreationOptions(ListedServersCheckInterval, ListedServersCheckInterval) { KeepAlive = true });

        return Task.CompletedTask;
    }

    public Task<string> Register(Guid serverId, Guid sessionId)
    {
        return RegisterFor(serverId, sessionId, Guid.Empty);
    }

    public async Task<string> RegisterFor(Guid serverId, Guid sessionId, Guid creatorId)
    {
        var code = string.Empty;

        await _state.Write(state =>
        {
            var presence = creatorId == Guid.Empty ? null : state.FindPresenceOf(creatorId);

            // A presence code already held by a lobby (a room of the code left by its owner, still played by the
            // others): the new room gets its own code, the old one keeps the presence code.
            code = presence != null && state.Entries.ContainsKey(presence) == false
                ? presence
                : LobbyCodeGenerator.GenerateUnique(state.IsTaken);

            state.Add(code, new LobbyRegistryEntry
            {
                ServerId = serverId,
                SessionId = sessionId
            });
        });

        _logger.LogInformation("[LobbyRegistry] Code {Code} registered for session {SessionId} on server {ServerId}",
            code,
            sessionId,
            serverId);

        return code;
    }

    public async Task<LobbyRegistryEntry?> Find(string code)
    {
        var state = await _state.ReadValue();
        return state.Entries.GetValueOrDefault(code);
    }

    public async Task<string> HoldPresence(Guid ownerId, Guid holderId)
    {
        if (ownerId == Guid.Empty || holderId == Guid.Empty)
            throw new ArgumentException($"A presence needs an owner and a holder: {ownerId}, {holderId}");

        var code = string.Empty;

        await _state.Write(state =>
        {
            var held = state.FindPresenceOf(ownerId);

            if (held != null)
            {
                code = held;
                state.Presences[held].TakeOver(holderId);
                return;
            }

            code = LobbyCodeGenerator.GenerateUnique(state.IsTaken);
            state.AddPresence(code, new LobbyPresence { OwnerId = ownerId });
            state.Presences[code].TakeOver(holderId);
        });

        _logger.LogInformation("[LobbyRegistry] Code {Code} is the presence of user {UserId}, holder {HolderId}",
            code,
            ownerId,
            holderId);

        return code;
    }

    public async Task ReleasePresence(string code, Guid holderId)
    {
        var state = await _state.ReadValue();

        if (state.Presences.TryGetValue(code, out var presence) == false || presence.HolderId != holderId)
        {
            _logger.LogInformation("[LobbyRegistry] Presence {Code} is not held by {HolderId} any more: kept", code, holderId);
            return;
        }

        await _state.Write(value => value.RemovePresence(code));

        _logger.LogInformation("[LobbyRegistry] Presence {Code} of user {UserId} released", code, presence.OwnerId);
    }

    public async Task<LobbyPresence?> FindPresence(string code)
    {
        var state = await _state.ReadValue();
        return state.Presences.GetValueOrDefault(code);
    }

    public async Task MarkStarted(string code, Guid sessionId, Guid matchSessionId)
    {
        if (matchSessionId == Guid.Empty)
            throw new ArgumentException("The match session of a started lobby is empty", nameof(matchSessionId));

        var state = await _state.ReadValue();

        if (state.Entries.TryGetValue(code, out var entry) == false || entry.SessionId != sessionId)
            throw new InvalidOperationException($"Lobby code {code} is not held by session {sessionId}");

        if (entry.MatchSessionId != Guid.Empty)
        {
            throw new InvalidOperationException(
                $"Lobby code {code} is already marked as started with match {entry.MatchSessionId}");
        }

        await _state.Write(value => value.Entries[code].MarkStarted(matchSessionId));

        _logger.LogInformation("[LobbyRegistry] Code {Code} of session {SessionId} is held for match {MatchSessionId}",
            code,
            sessionId,
            matchSessionId);
    }

    public async Task MarkReturned(string code, Guid sessionId, Guid returnSessionId)
    {
        if (returnSessionId == Guid.Empty)
            throw new ArgumentException("The returned lobby session of a code is empty", nameof(returnSessionId));

        var state = await _state.ReadValue();

        if (state.Entries.TryGetValue(code, out var entry) == false || entry.SessionId != sessionId)
            throw new InvalidOperationException($"Lobby code {code} is not held by session {sessionId}");

        // The listing was of the match: the new lobby reports itself.
        var wasListed = entry.Listing.IsListed;

        await _state.Write(value =>
        {
            value.Remove(code);

            value.Add(code, new LobbyRegistryEntry
            {
                ServerId = entry.ServerId,
                SessionId = returnSessionId
            });

            if (wasListed == true)
                value.AdvanceListingVersion();
        });

        _logger.LogInformation("[LobbyRegistry] Code {Code} of session {SessionId} is returned to session {ReturnSessionId}",
            code,
            sessionId,
            returnSessionId);

        if (wasListed == true)
            await _listings.Publish();
    }

    public async Task Release(string code, Guid sessionId)
    {
        var state = await _state.ReadValue();

        if (state.Entries.TryGetValue(code, out var entry) == false || entry.SessionId != sessionId)
            throw new InvalidOperationException($"Lobby code {code} is not held by session {sessionId}");

        var wasListed = entry.Listing.IsListed;

        await _state.Write(value =>
        {
            value.Remove(code);

            if (wasListed == true)
                value.AdvanceListingVersion();
        });

        _logger.LogInformation("[LobbyRegistry] Code {Code} released by session {SessionId}", code, sessionId);

        if (wasListed == true)
            await _listings.Publish();
    }

    public async Task UpdateListing(string code, Guid sessionId, LobbyListing listing)
    {
        var state = await _state.ReadValue();

        if (state.Entries.TryGetValue(code, out var entry) == false || entry.SessionId != sessionId)
            throw new InvalidOperationException($"Lobby code {code} is not held by session {sessionId}");

        // Only a change of the list itself is pushed: the players of a closed lobby come and go unseen.
        var isListChanged = entry.Listing.IsListed == true || listing.IsListed == true;

        await _state.Write(value =>
        {
            value.Entries[code].UpdateListing(listing);

            if (isListChanged == true)
                value.AdvanceListingVersion();
        });

        if (isListChanged == true)
            await _listings.Publish();
    }

    public Task<OpenLobbies> GetOpenLobbies()
    {
        return _listings.Snapshot();
    }
}
