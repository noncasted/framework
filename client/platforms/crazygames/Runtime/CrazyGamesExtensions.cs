using Cysharp.Threading.Tasks;
using Global.Publisher.Itch;
using Internal;

namespace Global.Publisher.CrazyGames
{
    public static class CrazyGamesExtensions
    {
        private static readonly ILog _log = Logs.Of(typeof(CrazyGamesExtensions));

        // Initialize the SDK while building the CrazyGames scope and load its Data module before installing its services.
        // A timeout selects platform-neutral services and PlayerPrefs saves for the entire session. Other platforms keep
        // their own saves. Register the game's default clipboard before calling this installer if the game uses one.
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

                builder.Register<CrazyGamesUser>()
                       .As<IPlatformUser>();

                builder.Register<CrazyGamesOfflineMode>()
                       .As<IPlatformOfflineMode>();

                builder.Register<CrazyGamesClipboardCopy>()
                       .As<IClipboardCopy>();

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

                builder.Register<PlatformUser>()
                       .As<IPlatformUser>();

                builder.Register<NoPlatformOfflineMode>()
                       .As<IPlatformOfflineMode>();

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
