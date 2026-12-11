namespace Global.Publisher.CrazyGames
{
    // The offline mode of the CrazyGames app (SDK.game.isOfflineMode; false in the editor). Registered only when the SDK
    // has initialised: the SDK throws on a call before its init.
    public class CrazyGamesOfflineMode : IPlatformOfflineMode
    {
        public CrazyGamesOfflineMode(ICrazyGamesSdk sdk)
        {
            _sdk = sdk;
        }

        private readonly ICrazyGamesSdk _sdk;

        public bool IsOffline => _sdk.IsOfflineMode;
    }
}
