using Internal;

namespace Global.Publisher
{
    // Invites of the friends of the platform into a lobby: Steam (the overlay invite dialog and "Join game" of the
    // friends list), CrazyGames (an invite link, the room data of the friends drawer, Instant Multiplayer). The lobby is
    // the code of the game (Shared.LobbyCode): the platform only carries it. Where the platform has no invites the game
    // shows the code to share by hand.
    public interface IPlatformInvites
    {
        // How the user invites: Dialog -> OpenInviteDialog, Link -> MakeInviteLink, None -> neither (a platform without
        // invites: nothing but the getters may be called then).
        InviteKind Invite { get; }

        // The platform launched the game to play with friends at once (CrazyGames Instant Multiplayer): the game opens
        // a new private lobby with the default settings instead of its menu.
        bool IsInstantMultiplayer { get; }

        // The code of a lobby the user asked to join from the platform (an accepted invite, "Join game", the launch
        // of the game by an invite); null when there is none. Stays until Consume: the menu joins it once it is on
        // its main screen.
        IViewableProperty<string> JoinRequest { get; }

        void ConsumeJoinRequest();

        // While the lifetime lasts the user is shown in the lobby; friends can join it from the platform while
        // isJoinable is true (the lobby is full or its run started -> false).
        void ShowInLobby(IReadOnlyLifetime lifetime, string lobbyCode, IViewableProperty<bool> isJoinable);

        // The dialog of the platform to pick the friends to invite (Invite == Dialog).
        void OpenInviteDialog(string lobbyCode);

        // A link that opens the game in the lobby (Invite == Link).
        string MakeInviteLink(string lobbyCode);
    }
}
