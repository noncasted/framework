using Cysharp.Threading.Tasks;
using Global.Publisher.Itch;
using Internal;

namespace Global.Publisher.CrazyGames
{
    public static class CrazyGamesExtensions
    {
        // PlatformType.CrazyGames: the SDK is initialised while the scope is built (its Data module is read by the init,
        // the saves load after it), then its ads, the moments of the game and the invites. An SDK that has not
        // initialised in PlatformOptions.SdkInitTimeout (its script blocked) leaves the session without the platform:
        // the NoPlatform ads, moments and invites, the saves of itch (PlayerPrefs), for the whole session. Any other
        // platform (this assembly is compiled for PLATFORM_CRAZYGAMES and the editor): the NoPlatform ads, moments and
        // invites, the saves are the game's.
        // The choice stays inside this installer: the container generator builds the registrations of an installer
        // called in an arm of the game unconditionally, alternatives exist only between the arms of one method.
        public static async UniTask AddCrazyGames(this IScopeBuilder builder, PlatformOptions platform)
        {
            if (platform.PlatformType == PlatformType.CrazyGames
                && await CrazyGamesStart.Init(new CrazyGamesSdk(), platform.SdkInitTimeout) == true)
            {
                await builder.AddSaves(new CrazyGamesSaves(new CrazyGamesSdk()));

                builder.Register<CrazyGamesSdk>()
                       .As<ICrazyGamesSdk>();

                builder.Register<CrazyGamesAds>()
                       .As<IPlatformAds>();

                builder.Register<CrazyGamesMoments>()
                       .As<IPlatformMoments>();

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

                builder.Register<NoPlatformInvites>()
                       .As<IPlatformInvites>();
            }
        }
    }
}
