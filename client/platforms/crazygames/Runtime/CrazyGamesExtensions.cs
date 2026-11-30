using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.CrazyGames
{
    public static class CrazyGamesExtensions
    {
        // PlatformType.CrazyGames: the SDK is initialised while the scope is built (its Data module is read by the init,
        // the saves load after it), then its ads and the moments of the game. Any other platform (this assembly is
        // compiled for PLATFORM_CRAZYGAMES and the editor): the NoPlatform ads and moments, the saves are the game's.
        // The choice stays inside this installer: the container generator builds the registrations of an installer
        // called in an arm of the game unconditionally, alternatives exist only between the arms of one method.
        public static async UniTask AddCrazyGames(this IScopeBuilder builder, PlatformOptions platform)
        {
            if (platform.PlatformType == PlatformType.CrazyGames)
            {
                await CrazyGamesSdk.Init();
                await builder.AddSaves(new CrazyGamesSaves(new CrazyGamesSdk()));

                builder.Register<CrazyGamesSdk>()
                       .As<ICrazyGamesSdk>();

                builder.Register<CrazyGamesAds>()
                       .As<IPlatformAds>();

                builder.Register<CrazyGamesMoments>()
                       .As<IPlatformMoments>();
            }
            else
            {
                builder.Register<NoPlatformAds>()
                       .As<IPlatformAds>();

                builder.Register<NoPlatformMoments>()
                       .As<IPlatformMoments>();
            }
        }
    }
}
