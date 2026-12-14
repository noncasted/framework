using Internal;

namespace Global.Publisher
{
    // Optional scope setup: reload after a platform login so the game starts with the new profile and its saves.
    public class PlatformLogin : IScopeSetup
    {
        public PlatformLogin(IPlatformUser user, IPageReload reload)
        {
            _user = user;
            _reload = reload;
        }

        private static readonly ILog _log = Logs.Of<PlatformLogin>();

        private readonly IPlatformUser _user;
        private readonly IPageReload _reload;

        public void OnSetup(IReadOnlyLifetime lifetime)
        {
            _user.ListenLogin(lifetime, OnLogin);
        }

        private void OnLogin()
        {
            _log.Info("The user has logged in to the platform: the page reloads to read the account and its saves");
            _reload.Reload();
        }
    }
}
