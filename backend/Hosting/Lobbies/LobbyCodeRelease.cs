namespace Game.Lobbies;

// The default: the code stays with the match until it is closed, then goes back to the registry.
public class LobbyCodeRelease : ILobbyCodeAfterMatch
{
    public void OnMatchLeft(LobbyMatchCode code)
    {
        // The others go on playing: the code still leads to the match.
    }

    public void OnMatchClosed(LobbyMatchCode code)
    {
        code.Release();
    }
}
