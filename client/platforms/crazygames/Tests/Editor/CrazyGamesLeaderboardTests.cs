using System;
using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    // A score reaches the SDK encrypted by the key with its plain value.
    public class CrazyGamesLeaderboardTests
    {
        private const string Key = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

        [Test]
        public void Submit_SendsEncryptedAndPlain()
        {
            var sdk = new FakeCrazyGamesSdk();

            new CrazyGamesLeaderboard(sdk, new CrazyGamesScoreCipher(Key)).Submit(1234);

            Assert.That(sdk.Scores.Count, Is.EqualTo(1));
            Assert.That(sdk.Scores[0].Score, Is.EqualTo(1234L));

            var encrypted = Convert.FromBase64String(sdk.Scores[0].Encrypted);
            Assert.That(encrypted.Length, Is.EqualTo(CrazyGamesScoreCipher.IvBytes + 4 + 1), "IV, 4 digits, the marker");
        }

        [Test]
        public void Submit_Negative_ThrowsAndSendsNothing()
        {
            var sdk = new FakeCrazyGamesSdk();
            var leaderboard = new CrazyGamesLeaderboard(sdk, new CrazyGamesScoreCipher(Key));

            Assert.Throws<ArgumentOutOfRangeException>(() => leaderboard.Submit(-1));
            Assert.That(sdk.Scores, Is.Empty);
        }
    }
}
