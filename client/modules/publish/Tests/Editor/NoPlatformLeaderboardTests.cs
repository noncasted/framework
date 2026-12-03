using System;
using NUnit.Framework;

namespace Global.Publisher.Tests
{
    public class NoPlatformLeaderboardTests
    {
        [TestCase(0L)]
        [TestCase(999_999_999_999_999L)]
        public void Submit_Score_IsAccepted(long score)
        {
            Assert.DoesNotThrow(() => new NoPlatformLeaderboard().Submit(score));
        }

        [Test]
        public void Submit_Negative_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new NoPlatformLeaderboard().Submit(-1));
        }
    }
}
