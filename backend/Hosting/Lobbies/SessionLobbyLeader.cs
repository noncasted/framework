using Game.Session;
using Internal;

namespace Game.Lobbies;

// The session owner: the first user in, then the next by index.
internal class SessionLobbyLeader : ILobbyLeader
{
    public SessionLobbyLeader(ISessionOwner owner)
    {
        _owner = owner;
    }

    private readonly ISessionOwner _owner;

    public IViewableProperty<IUser> Owner => _owner.Owner;

    public void Start(IReadOnlyLifetime lifetime)
    {
        // The session owner follows the users from the creation of the session.
    }
}
