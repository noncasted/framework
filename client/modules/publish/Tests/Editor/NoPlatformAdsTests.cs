using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace Global.Publisher.Tests
{
    // A platform without ads answers every placement of the game at once: nothing waits for an ad that never comes and
    // nothing is rewarded.
    public class NoPlatformAdsTests
    {
        [Test]
        public void IsNotSupported_NoRewardedOffered()
        {
            var ads = new NoPlatformAds();

            Assert.IsFalse(ads.IsSupported);
            Assert.IsFalse(ads.IsRewardedAvailable);
            Assert.IsFalse(ads.IsPlaying.Value);
        }

        [Test]
        public void Midgame_CompletesAtOnce()
        {
            var midgame = new NoPlatformAds().Midgame();

            Assert.AreEqual(UniTaskStatus.Succeeded, midgame.Status);
        }

        [Test]
        public void Rewarded_IsUnavailableAtOnce()
        {
            var ads = new NoPlatformAds();

            var rewarded = ads.Rewarded();

            Assert.AreEqual(UniTaskStatus.Succeeded, rewarded.Status);
            Assert.AreEqual(RewardedAdResult.Unavailable, rewarded.GetAwaiter().GetResult());
            Assert.IsFalse(ads.IsPlaying.Value);
        }
    }
}
