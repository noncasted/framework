using Shared;

namespace Game.Hosting;

// The meta side of the session requests: every call is answered by its result (the response of the meta command: no
// separate projection, so a late result can't be taken for the answer to the next request). Ok carries the ticket of
// the user into the session; the user id is the one of the authenticated meta socket.
public interface ISessionRequester
{
    // A public match session with a free place in the queue of the game (0 by default; the queues never mix), or the
    // lobby of the late players of a running one (Result.IsLobby).
    Task<SharedSessionRequests.Result> Request(Guid userId, int queue);

    // A new private match session for the user alone, without a lobby and a code.
    Task<SharedSessionRequests.Result> CreateSolo(Guid userId);

    // A new private lobby session, the user gets a place in it and its code.
    Task<SharedSessionRequests.Result> CreateLobby(Guid userId);

    // A running match of the user alone published under a code (its presence code when it has one): the user hosts it,
    // the others enter it by JoinMatch of the code (ILobbySessions.CreateRunning). Ok carries the match and the code.
    Task<SharedSessionRequests.Result> CreateRunning(Guid userId);

    // A place in the lobby session that holds the code (in the lobby of the late players, if the lobby has started
    // its match); the refusal (NotFound / Full / Started) is a result too.
    Task<SharedSessionRequests.Result> JoinLobby(Guid userId, string code);

    // A place in the running match of the code, for a player in the lobby of its late players. Ok carries the address
    // of the match; NotFound - the match is over, Full - no free place, Started - it can't be entered now.
    Task<SharedSessionRequests.Result> JoinMatch(Guid userId, string code);

    // A ticket into a session the user got without a result: the match its lobby has started. The place is checked
    // by the game server on the entry.
    string IssueTicket(Guid userId, Guid sessionId);
}
