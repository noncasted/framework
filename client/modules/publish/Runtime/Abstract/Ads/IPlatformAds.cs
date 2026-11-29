using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher
{
    // Video ads of the platform the game is published on (CrazyGames: the midgame and rewarded ads of its SDK). The game
    // places the ads and asks here, never an SDK; NoPlatformAds where the platform shows none (web, itch).
    // One ad at a time: a request while another one has not ended is an error, because an SDK may drop the second
    // request without ever calling back (CrazyGames does).
    public interface IPlatformAds
    {
        // False where the platform has no ads: Midgame completes at once and Rewarded is Unavailable there.
        bool IsSupported { get; }

        // True from the start of an ad on the screen to its end or failure: the game stands and is muted meanwhile.
        // A request that never shows an ad (cooldown, adblock) leaves it false.
        IViewableProperty<bool> IsPlaying { get; }

        // Whether a rewarded ad may be offered now; a cheap read, made when a button of a reward is shown. False where
        // the session has no ads (adblock, ads disabled), so the button is hidden instead of doing nothing.
        bool IsRewardedAvailable { get; }

        // Completes when the ad has ended, failed or was not shown: the game goes on in every case.
        UniTask Midgame();

        // Granted only when the ad was watched to its end; any other result gives no reward.
        UniTask<RewardedAdResult> Rewarded();
    }
}
