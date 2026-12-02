namespace Global.Publisher
{
    // How the user invites friends into a lobby on the platform (IPlatformInvites.Invite).
    public enum InviteKind
    {
        // No invites: the game shows the code of the lobby to share by hand.
        None,

        // The platform has its own dialog to pick the friends (Steam overlay): IPlatformInvites.OpenInviteDialog.
        Dialog,

        // The platform makes a link that opens the game in the lobby (CrazyGames): IPlatformInvites.MakeInviteLink,
        // the game shows or copies it.
        Link
    }
}
