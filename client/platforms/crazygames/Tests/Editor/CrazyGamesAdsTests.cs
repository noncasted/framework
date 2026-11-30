using System;
using System.Collections.Generic;
using CrazyGames;
using Cysharp.Threading.Tasks;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    // An ad plays from its start to its end or failure, a reward is granted only for an ad watched to the end, a session
    // without ads offers no reward and requests none, one ad at a time.
    public class CrazyGamesAdsTests
    {
        private Lifetime _lifetime;
        private FakeCrazyGamesSdk _sdk;
        private CrazyGamesAds _ads;

        [SetUp]
        public void SetUp()
        {
            _lifetime = new Lifetime();
            _sdk = new FakeCrazyGamesSdk();
            _ads = new CrazyGamesAds(_sdk);
        }

        [TearDown]
        public void TearDown()
        {
            _lifetime.Terminate();
        }

        [Test]
        public void IsSupported_RewardedAvailable_NotPlaying()
        {
            Assert.IsTrue(_ads.IsSupported);
            Assert.IsTrue(_ads.IsRewardedAvailable);
            Assert.IsFalse(_ads.IsPlaying.Value);
        }

        [Test]
        public void Rewarded_PlaysFromStartToFinish_Granted()
        {
            var playing = Follow();

            var rewarded = _ads.Rewarded();

            Assert.AreEqual(CrazyAdType.Rewarded, _sdk.RequestedType);
            Assert.IsFalse(_ads.IsPlaying.Value, "requested, not shown yet");
            Assert.IsFalse(_ads.IsRewardedAvailable, "one ad at a time");

            _sdk.StartAd();
            Assert.IsTrue(_ads.IsPlaying.Value);
            Assert.AreEqual(UniTaskStatus.Pending, rewarded.Status);

            _sdk.FinishAd();
            Assert.AreEqual(RewardedAdResult.Granted, Result(rewarded));
            Assert.IsFalse(_ads.IsPlaying.Value);
            Assert.IsTrue(_ads.IsRewardedAvailable);
            CollectionAssert.AreEqual(new[] { false, true, false }, playing);
        }

        [TestCase("unfilled")]
        [TestCase("adCooldown")]
        [TestCase("other")]
        public void Rewarded_Error_Failed(string code)
        {
            var rewarded = _ads.Rewarded();

            _sdk.FailAd(code);

            Assert.AreEqual(RewardedAdResult.Failed, Result(rewarded));
            Assert.IsTrue(_ads.IsRewardedAvailable, "a failed ad does not end the ads of the session");
        }

        [Test]
        public void Rewarded_ErrorAfterStart_FailedAndStopsPlaying()
        {
            var rewarded = _ads.Rewarded();
            _sdk.StartAd();

            _sdk.FailAd("other");

            Assert.AreEqual(RewardedAdResult.Failed, Result(rewarded));
            Assert.IsFalse(_ads.IsPlaying.Value);
        }

        [Test]
        public void Rewarded_AdblockError_Unavailable()
        {
            var rewarded = _ads.Rewarded();

            _sdk.FailAd("adblock");

            Assert.AreEqual(RewardedAdResult.Unavailable, Result(rewarded));
        }

        [Test]
        public void AdsDisabled_NoRewardOffered_NoNextRequest()
        {
            var rewarded = _ads.Rewarded();
            _sdk.FailAd("adsDisabled");

            Assert.AreEqual(RewardedAdResult.Unavailable, Result(rewarded));
            Assert.IsFalse(_ads.IsRewardedAvailable);

            var next = _ads.Rewarded();
            var midgame = _ads.Midgame();

            Assert.AreEqual(RewardedAdResult.Unavailable, Result(next));
            Assert.AreEqual(UniTaskStatus.Succeeded, midgame.Status);
            Assert.AreEqual(1, _sdk.Requests);
        }

        [Test]
        public void Adblock_NoRewardOffered_NoRequest()
        {
            _sdk.DetectAdblock(AdblockStatus.Present);

            Assert.IsFalse(_ads.IsRewardedAvailable);
            Assert.AreEqual(RewardedAdResult.Unavailable, Result(_ads.Rewarded()));
            Assert.AreEqual(UniTaskStatus.Succeeded, _ads.Midgame().Status);
            Assert.AreEqual(0, _sdk.Requests);
        }

        [Test]
        public void Adblock_StillDetecting_RewardOffered()
        {
            _sdk.DetectAdblock(AdblockStatus.Detecting);

            Assert.IsTrue(_ads.IsRewardedAvailable);
        }

        [Test]
        public void Midgame_CompletesOnFinish()
        {
            var midgame = _ads.Midgame();

            Assert.AreEqual(CrazyAdType.Midgame, _sdk.RequestedType);
            _sdk.StartAd();
            Assert.IsTrue(_ads.IsPlaying.Value);
            Assert.AreEqual(UniTaskStatus.Pending, midgame.Status);

            _sdk.FinishAd();

            Assert.AreEqual(UniTaskStatus.Succeeded, midgame.Status);
            Assert.IsFalse(_ads.IsPlaying.Value);
        }

        [Test]
        public void Midgame_CompletesOnError()
        {
            var midgame = _ads.Midgame();

            _sdk.FailAd("unfilled");

            Assert.AreEqual(UniTaskStatus.Succeeded, midgame.Status);
        }

        // The SDK drops a second request without ever calling back: refused before it reaches the SDK.
        [Test]
        public void SecondRequest_WhileOneGoesOn_Throws()
        {
            _ads.Midgame();

            Assert.Throws<InvalidOperationException>(() => _ads.Rewarded());
            Assert.Throws<InvalidOperationException>(() => _ads.Midgame());
            Assert.AreEqual(1, _sdk.Requests);
        }

        [Test]
        public void NextRequest_AfterTheEnd_IsMade()
        {
            _ads.Midgame();
            _sdk.FinishAd();

            var rewarded = _ads.Rewarded();
            _sdk.FinishAd();

            Assert.AreEqual(RewardedAdResult.Granted, Result(rewarded));
            Assert.AreEqual(2, _sdk.Requests);
        }

        private List<bool> Follow()
        {
            var values = new List<bool>();
            _ads.IsPlaying.View(_lifetime, values.Add);
            return values;
        }

        private static RewardedAdResult Result(UniTask<RewardedAdResult> task)
        {
            Assert.AreEqual(UniTaskStatus.Succeeded, task.Status);
            return task.GetAwaiter().GetResult();
        }
    }
}
