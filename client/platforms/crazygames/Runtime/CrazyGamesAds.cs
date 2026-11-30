using System;
using CrazyGames;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.CrazyGames
{
    // The midgame and rewarded video ads of CrazyGames. The SDK mutes the audio listener and sets Time.timeScale to 0 from
    // the request to the end by itself; the updaters of the game run on the unscaled clock, so the game stands by
    // IsPlaying (the pause of the game), not by the SDK.
    public class CrazyGamesAds : IPlatformAds
    {
        public CrazyGamesAds(ICrazyGamesSdk sdk)
        {
            _sdk = sdk;
        }

        // The session shows no ads (Basic Launch, Kids mode, offline): it stays so, the error comes for every request.
        private const string AdsDisabledError = "adsDisabled";

        // Blocked by an adblocker the SDK did not detect in advance.
        private const string AdblockError = "adblock";

        private static readonly ILog _log = Logs.Of<CrazyGamesAds>();

        private readonly ICrazyGamesSdk _sdk;
        private readonly ViewableProperty<bool> _isPlaying = new(false);

        private bool _isRequested;
        private bool _isDisabled;

        public bool IsSupported => true;
        public IViewableProperty<bool> IsPlaying => _isPlaying;

        // Detecting counts as available: the detection ends soon after the init, a request before it fails at worst.
        public bool IsRewardedAvailable => _isRequested == false && HasAds() == true;

        public UniTask Midgame()
        {
            ThrowIfRequested();

            if (HasAds() == false)
                return UniTask.CompletedTask;

            return Request(CrazyAdType.Midgame).AsUniTask();
        }

        public UniTask<RewardedAdResult> Rewarded()
        {
            ThrowIfRequested();

            if (HasAds() == false)
                return UniTask.FromResult(RewardedAdResult.Unavailable);

            return Request(CrazyAdType.Rewarded);
        }

        private bool HasAds()
        {
            return _isDisabled == false && _sdk.AdblockStatus != AdblockStatus.Present;
        }

        // The SDK drops a request made while another one goes on without calling back: the caller would wait forever.
        private void ThrowIfRequested()
        {
            if (_isRequested == true)
                throw new InvalidOperationException("[CrazyGamesAds] An ad is requested while another one has not ended");
        }

        // Every request ends by exactly one of the error and the finish of the SDK; the start comes only for an ad shown.
        private UniTask<RewardedAdResult> Request(CrazyAdType type)
        {
            var completion = new UniTaskCompletionSource<RewardedAdResult>();
            _isRequested = true;

            _sdk.RequestAd(type, OnStarted, OnError, OnFinished);

            return completion.Task;

            void OnStarted()
            {
                _isPlaying.Set(true);
            }

            void OnError(SdkError error)
            {
                // unfilled and adCooldown are usual: the game goes on without the ad.
                _log.Info("{Type} ad not shown: {Code} {Message}", type, error.code, error.message);

                if (error.code == AdsDisabledError)
                    _isDisabled = true;

                var isUnavailable = error.code == AdsDisabledError || error.code == AdblockError;
                End(isUnavailable == true ? RewardedAdResult.Unavailable : RewardedAdResult.Failed);
            }

            void OnFinished()
            {
                End(RewardedAdResult.Granted);
            }

            void End(RewardedAdResult result)
            {
                _isRequested = false;
                _isPlaying.Set(false);
                completion.TrySetResult(result);
            }
        }
    }
}
