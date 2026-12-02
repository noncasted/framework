using System;

namespace Global.Publisher
{
    // Web and itch, or a platform leaderboard the game has no key for: the score goes nowhere.
    public class NoPlatformLeaderboard : IPlatformLeaderboard
    {
        public void Submit(long score)
        {
            if (score < 0)
                throw new ArgumentOutOfRangeException(nameof(score), score, "[Publisher] A score is 0 or more");
        }
    }
}
