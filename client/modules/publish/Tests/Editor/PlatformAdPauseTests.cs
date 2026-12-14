using Cysharp.Threading.Tasks;
using Internal;
using NUnit.Framework;
using UnityEngine;

namespace Global.Publisher.Tests
{
    public class PlatformAdPauseTests
    {
        private Lifetime _scope;
        private GameObject _object;
        private Updater _updater;
        private FakePlatformAds _ads;

        [SetUp]
        public void SetUp()
        {
            _scope = new Lifetime();
            _object = new GameObject(nameof(PlatformAdPauseTests));
            _updater = _object.AddComponent<Updater>();
            _ads = new FakePlatformAds();

            new PlatformAdPause(_ads, _updater).OnSetup(_scope);
        }

        [TearDown]
        public void TearDown()
        {
            _scope.Terminate();
            Object.DestroyImmediate(_object);
        }

        [Test]
        public void NoAd_SpeedUntouched()
        {
            Assert.AreEqual(1f, _updater.Speed.Value);
        }

        [Test]
        public void Ad_StopsTheUpdater_UntilItsEnd()
        {
            _ads.Show();
            Assert.AreEqual(0f, _updater.Speed.Value);

            _ads.End();
            Assert.AreEqual(1f, _updater.Speed.Value);
        }

        [Test]
        public void TwoAds_EachPausesOnce()
        {
            _ads.Show();
            _ads.End();
            _ads.Show();
            _ads.End();

            Assert.AreEqual(1f, _updater.Speed.Value);
        }

        [Test]
        public void SpeedSetDuringAd_ComesBackAfterIt()
        {
            _updater.SetSpeed(0.5f);
            _ads.Show();
            _updater.SetSpeed(2f);

            Assert.AreEqual(0f, _updater.Speed.Value);

            _ads.End();
            Assert.AreEqual(2f, _updater.Speed.Value);
        }

        [Test]
        public void OtherPause_OutlivesTheAd()
        {
            _ads.Show();
            _updater.Pause();

            _ads.End();
            Assert.AreEqual(0f, _updater.Speed.Value, "another owner still holds its pause");

            _updater.Continue();
            Assert.AreEqual(1f, _updater.Speed.Value);
        }

        [Test]
        public void ScopeEndsDuringAd_PauseReleased()
        {
            _ads.Show();

            _scope.Terminate();

            Assert.AreEqual(1f, _updater.Speed.Value);
            _ads.End();
            Assert.AreEqual(1f, _updater.Speed.Value);
        }

        private class FakePlatformAds : IPlatformAds
        {
            private readonly ViewableProperty<bool> _isPlaying = new(false);

            public bool IsSupported => true;
            public IViewableProperty<bool> IsPlaying => _isPlaying;
            public bool IsRewardedAvailable => true;

            public void Show() => _isPlaying.Set(true);
            public void End() => _isPlaying.Set(false);

            public UniTask Midgame() => throw new System.NotSupportedException();
            public UniTask<RewardedAdResult> Rewarded() => throw new System.NotSupportedException();
        }
    }
}
