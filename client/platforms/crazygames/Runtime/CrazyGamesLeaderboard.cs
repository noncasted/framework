using System;

namespace Global.Publisher.CrazyGames
{
    // The leaderboard of the game on CrazyGames: a score goes encrypted by the key of the portal with its plain value
    // (the portal checks its bounds and cooldown, and answers success to anything: a rejected score is seen only in the
    // portal).
    public class CrazyGamesLeaderboard : IPlatformLeaderboard
    {
        public CrazyGamesLeaderboard(ICrazyGamesSdk sdk, CrazyGamesScoreCipher cipher)
        {
            _sdk = sdk;
            _cipher = cipher;
        }

        private readonly ICrazyGamesSdk _sdk;
        private readonly CrazyGamesScoreCipher _cipher;

        public void Submit(long score)
        {
            if (score < 0)
                throw new ArgumentOutOfRangeException(nameof(score), score, "[CrazyGamesLeaderboard] A score is 0 or more");

            _sdk.SubmitScore(_cipher.Encrypt(score), score);
        }
    }
}
