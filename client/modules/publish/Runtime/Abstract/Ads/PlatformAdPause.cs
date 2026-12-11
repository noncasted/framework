using Internal;

namespace Global.Publisher
{
    // Optional scope setup: the updater pauses while a platform video ad plays. This counted pause composes with its
    // other pauses and restores the requested speed when the last pause ends.
    public class PlatformAdPause : IScopeSetup
    {
        public PlatformAdPause(IPlatformAds ads, IUpdater updater)
        {
            _ads = ads;
            _updater = updater;
        }

        private readonly IPlatformAds _ads;
        private readonly IUpdater _updater;

        public void OnSetup(IReadOnlyLifetime lifetime)
        {
            _ads.IsPlaying.ViewTrue(lifetime, Pause);
        }

        // The lifetime ends when the ad ends or with the scope.
        private void Pause(IReadOnlyLifetime adLifetime)
        {
            _updater.Pause();
            adLifetime.Listen(_updater.Continue);
        }
    }
}
