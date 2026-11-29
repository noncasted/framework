using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher
{
    // Web and itch: no ads. The game places its ads on every platform, so the calls are answered, not refused.
    public class NoPlatformAds : IPlatformAds
    {
        private readonly ViewableProperty<bool> _isPlaying = new(false);

        public bool IsSupported => false;
        public IViewableProperty<bool> IsPlaying => _isPlaying;
        public bool IsRewardedAvailable => false;

        public UniTask Midgame()
        {
            return UniTask.CompletedTask;
        }

        public UniTask<RewardedAdResult> Rewarded()
        {
            return UniTask.FromResult(RewardedAdResult.Unavailable);
        }
    }
}
