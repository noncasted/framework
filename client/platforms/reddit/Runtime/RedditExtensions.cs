using Cysharp.Threading.Tasks;
using Global.Publisher.Itch;
using Internal;

namespace Global.Publisher.Reddit
{
    public static class RedditExtensions
    {
        // One request of the Devvit server (it has 30 s itself, its Redis answers in milliseconds).
        private const float RequestTimeoutSeconds = 15f;

        // The name of the Reddit user of the editor (EditorPlatformRoutes).
        private const string EditorUserName = "editor";

        // PlatformType.Reddit: the Devvit server of the page (IDevvitApi; in the editor a table of the platform routes in
        // memory with a logged in user), the page (IRedditPage), the user read once here (RedditUser), the saves on the
        // server for a logged in user or the saves of itch (PlayerPrefs of the page) for a logged out viewer, the moments
        // (App.Ready), the login offered to a logged out viewer; no ads, banners, invites or leaderboard of the platform,
        // the guest auth (the server knows the user from its context, the client has no credential). Any other platform
        // (this assembly is compiled for PLATFORM_REDDIT and the editor): the NoPlatform ads, moments, banners, invites,
        // leaderboard, login and the guest auth, the saves are the game's.
        // The choice stays inside this installer: the container generator builds the registrations of an installer
        // called in an arm of the game unconditionally, alternatives exist only between the arms of one method.
        public static async UniTask AddReddit(this IScopeBuilder builder, PlatformOptions platform)
        {
            if (platform.PlatformType == PlatformType.Reddit)
            {
                var api = CreateApi();
                var user = await RedditUser.Read(api, builder.ScopeLifetime);

                if (user.IsLoggedIn == true)
                    await builder.AddSaves(new RedditSaves(api, builder.ScopeLifetime));
                else
                    await builder.AddItchSaves();

                builder.RegisterInstance(api);
                builder.RegisterInstance(user);

#if UNITY_WEBGL && !UNITY_EDITOR
                builder.Register<WebRedditPage>()
                       .As<IRedditPage>();
#else
                builder.Register<EditorRedditPage>()
                       .As<IRedditPage>();
#endif

                builder.Register<RedditMoments>()
                       .As<IPlatformMoments>();

                builder.Register<RedditLogin>()
                       .As<IPlatformLogin>();
            }
            else
            {
                // The generated container takes every RegisterInstance of an installer as written: a game that calls
                // AddReddit in an arm of its own (the editor compiles it with the other publishers) would find no
                // IDevvitApi / RedditUser on another platform. Nothing there uses them: the API of the editor (this arm
                // never runs in a PLATFORM_REDDIT player) and a logged out user.
                builder.RegisterInstance(CreateApi());
                builder.RegisterInstance(RedditUser.LoggedOut);

                builder.Register<NoPlatformMoments>()
                       .As<IPlatformMoments>();

                builder.Register<NoPlatformLogin>()
                       .As<IPlatformLogin>();
            }

            // The same on Reddit and elsewhere.
            builder.Register<NoPlatformAds>()
                   .As<IPlatformAds>();

            builder.Register<NoPlatformBanners>()
                   .As<IPlatformBanners>();

            builder.Register<NoPlatformInvites>()
                   .As<IPlatformInvites>();

            builder.Register<NoPlatformLeaderboard>()
                   .As<IPlatformLeaderboard>();

            builder.Register<GuestPlatformAuth>()
                   .As<IPlatformAuth>();
        }

        private static IDevvitApi CreateApi()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return new WebDevvitApi(new DevvitApiOptions(RequestTimeoutSeconds));
#else
            var api = new EditorDevvitApi();
            EditorPlatformRoutes.Add(api, EditorUserName);
            return api;
#endif
        }
    }
}
