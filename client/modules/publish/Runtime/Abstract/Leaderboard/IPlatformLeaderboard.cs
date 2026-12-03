namespace Global.Publisher
{
    // The leaderboard of the platform the game is published on (CrazyGames: one per game, weekly seasons), apart from a
    // leaderboard of the game's own backend. The game submits its score here, never to an SDK; NoPlatformLeaderboard
    // where the platform has none or the game has no key for it.
    public interface IPlatformLeaderboard
    {
        // A whole score of the player, 0 or more; the platform keeps the best one by its own rules.
        void Submit(long score);
    }
}
