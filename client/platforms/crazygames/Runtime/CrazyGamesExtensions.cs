using Cysharp.Threading.Tasks;
using Global.Publisher.Itch;
using Internal;

namespace Global.Publisher.CrazyGames
{
    public static class CrazyGamesExtensions
    {
        private static readonly ILog _log = Logs.Of(typeof(CrazyGamesExtensions));

        // PlatformType.CrazyGames: the SDK is initialised while the scope is built (its Data module is read by the init,
        // the saves load after it), then its ads, the moments of the game, the invites and the leaderboard. An SDK that
        // has not initialised in PlatformOptions.SdkInitTimeout (its script blocked) leaves the session without the
        // platform: the NoPlatform ads, moments, invites and leaderboard, the saves of itch (PlayerPrefs), for the whole
        // session. Any other platform (this assembly is compiled for PLATFORM_CRAZYGAMES and the editor): the NoPlatform
        // ads, moments, invites and leaderboard, the saves are the game's. The user: the CrazyGames token and login with
        // the SDK, else the guest of the game (GuestPlatformAuth, NoPlatformLogin).
        // The choice stays inside this installer: the container generator builds the registrations of an installer
        // called in an arm of the game unconditionally, alternatives exist only between the arms of one method.
        public static async UniTask AddCrazyGames(this IScopeBuilder builder, PlatformOptions platform)
        {
            var isInitialized = platform.PlatformType == PlatformType.CrazyGames
                                && await CrazyGamesStart.Init(new CrazyGamesSdk(), platform.SdkInitTimeout) == true;

            builder.AddCrazyGamesLeaderboard(isInitialized, platform.CrazyGamesLeaderboardKey);

            if (isInitialized == true)
            {
                await builder.AddSaves(new CrazyGamesSaves(new CrazyGamesSdk()));

                builder.Register<CrazyGamesSdk>()
                       .As<ICrazyGamesSdk>();

                builder.Register<CrazyGamesAds>()
                       .As<IPlatformAds>();

                builder.Register<CrazyGamesMoments>()
                       .As<IPlatformMoments>();

                // The user of the portal for the backend of the game (the token of a logged in user) and the login
                // offered to a guest of the portal.
                builder.Register<CrazyGamesPlatformAuth>()
                       .As<IPlatformAuth>();

                builder.Register<CrazyGamesLogin>()
                       .As<IPlatformLogin>();

                builder.Register<CrazyGamesBanners>()
                       .As<IPlatformBanners>();

                // The only alternative with a phase in this installer (C-DI-6): the scope that calls it may have no
                // other group of alternatives with IScopeSetup.
                builder.Register<CrazyGamesInvites>()
                       .As<IPlatformInvites>()
                       .As<IScopeSetup>();
            }
            else
            {
                if (platform.PlatformType == PlatformType.CrazyGames)
                    await builder.AddItchSaves();

                builder.Register<NoPlatformAds>()
                       .As<IPlatformAds>();

                builder.Register<NoPlatformMoments>()
                       .As<IPlatformMoments>();

                builder.Register<GuestPlatformAuth>()
                       .As<IPlatformAuth>();

                builder.Register<NoPlatformLogin>()
                       .As<IPlatformLogin>();

                builder.Register<NoPlatformBanners>()
                       .As<IPlatformBanners>();

                builder.Register<NoPlatformInvites>()
                       .As<IPlatformInvites>();
            }
        }

        // The leaderboard of CrazyGames when the SDK has initialised and the game has its key (PlatformOptions), else
        // none: the leaderboard is an invite-only feature of the portal, a game without it submits nothing. A key that is
        // not 32 bytes of base64 throws here, at the start.
        private static void AddCrazyGamesLeaderboard(this IScopeBuilder builder, bool isInitialized, string key)
        {
            if (isInitialized == true && string.IsNullOrEmpty(key) == false)
            {
                builder.Register<CrazyGamesLeaderboard>()
                       .WithParameter(new CrazyGamesScoreCipher(key))
                       .As<IPlatformLeaderboard>();
            }
            else
            {
                if (isInitialized == true)
                    _log.Info("No CrazyGames leaderboard key in PlatformOptions: the scores are not submitted");

                builder.Register<NoPlatformLeaderboard>()
                       .As<IPlatformLeaderboard>();
            }
        }
    }
}
