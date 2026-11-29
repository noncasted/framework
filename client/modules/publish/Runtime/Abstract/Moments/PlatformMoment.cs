namespace Global.Publisher
{
    // One-off moments of the game a platform wants to hear about. The values are explicit: a new moment takes the next
    // free value, an existing one never changes. A platform maps them by a table to its SDK and ignores the ones it
    // has no call for.
    public enum PlatformMoment
    {
        // The start of the game has ended: the menu can be used (CrazyGames measures its loading time by it).
        Loaded = 1,

        // A rare big success of the player, worth a celebration of the platform (CrazyGames: happytime).
        HappyTime = 2
    }
}
