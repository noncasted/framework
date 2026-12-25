namespace Cluster.Lobbies;

// Registry "lobby code -> game server + session" of one deploy (the key is the DeployId, like
// IServiceDiscoveryStorage): game servers register their lobby sessions here, the meta resolves a code typed
// by a user. One grain per deploy makes "the code is unique among the live lobbies" a single-threaded check;
// the state is persistent, so an idle registry is not lost with the grain activation, and the records of
// old deploys are removed by IDeployCleanup.
public interface ILobbyRegistry : IGrainWithGuidKey
{
    // Returns a new code that no other registered lobby holds.
    Task<string> Register(Guid serverId, Guid sessionId);

    // Register for a lobby created by creatorId: the code of the presence of the creator (HoldPresence) when no other
    // lobby holds it, so the room keeps the code its invites carry; a new code otherwise.
    Task<string> RegisterFor(Guid serverId, Guid sessionId, Guid creatorId);

    Task<LobbyRegistryEntry?> Find(string code);

    // The code of the presence of the user (LobbyPresence): the one it holds already, taken over by holderId, or a new one.
    Task<string> HoldPresence(Guid ownerId, Guid holderId);

    // The holder is gone: the code is no longer the owner's. A lobby that holds it keeps it until its own release. The
    // release of a holder the presence was taken over from changes nothing.
    Task ReleasePresence(string code, Guid holderId);

    // The presence of the code, null when no user holds it outside a lobby.
    Task<LobbyPresence?> FindPresence(string code);

    // The lobby has started its match: the code stays taken (it is never given to a new lobby) until it is
    // released, the entry gets the match session.
    Task MarkStarted(string code, Guid sessionId, Guid matchSessionId);

    // The match of a lobby has returned its code to a new lobby of the same server (LobbyOptions.ReturnsAfterMatch): the
    // entry gets that session and loses the match - a join by the code leads to the new lobby, which releases it.
    Task MarkReturned(string code, Guid sessionId, Guid returnSessionId);

    // The session is passed to keep a late release from removing a code that already belongs to another lobby.
    // A started lobby releases its code with the same (lobby) session id when the match is closed.
    Task Release(string code, Guid sessionId);

    // What the lobby of the code (or its match) shows in the list of open lobbies. Reported by the game server
    // of the lobby, in order with the calls above for the same code (ILobbyCodeLeases). The session is the lobby
    // session that holds the code, for its match too.
    Task UpdateListing(string code, Guid sessionId, LobbyListing listing);

    // The current open lobbies; the changes are pushed on OpenLobbiesChannelId(deploy id).
    Task<OpenLobbies> GetOpenLobbies();
}
