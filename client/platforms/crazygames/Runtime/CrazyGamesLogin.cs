using CrazyGames;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.CrazyGames
{
    // "Log in with CrazyGames" for a guest of the portal (the account rules of CrazyGames: guests always play, the login
    // is offered, never required, no logout in the game). After a login the auth listeners of the SDK are called: the
    // game reloads its page there and starts as the account.
    public class CrazyGamesLogin : IPlatformLogin
    {
        public CrazyGamesLogin(ICrazyGamesSdk sdk)
        {
            _sdk = sdk;
        }

        private const string AlreadySignedInError = "userAlreadySignedIn";
        private const string CancelledError = "userCancelled";

        private static readonly ILog _log = Logs.Of<CrazyGamesLogin>();

        private readonly ICrazyGamesSdk _sdk;

        public async UniTask<bool> IsOffered(IReadOnlyLifetime lifetime)
        {
            if (_sdk.IsUserAccountAvailable == false)
                return false;

            var (isCanceled, username) = await _sdk.GetUsername()
                                                   .AttachExternalCancellation(lifetime.Token)
                                                   .SuppressCancellationThrow();

            return isCanceled == false && username == null;
        }

        public async UniTask<bool> Prompt(IReadOnlyLifetime lifetime)
        {
            var completion = new UniTaskCompletionSource<bool>();
            _sdk.ShowAuthPrompt(OnAnswer);

            var (isCanceled, isLoggedIn) = await completion.Task
                                                           .AttachExternalCancellation(lifetime.Token)
                                                           .SuppressCancellationThrow();

            return isCanceled == false && isLoggedIn == true;

            void OnAnswer(SdkError error, PortalUser user)
            {
                if (error != null && error.code != CancelledError && error.code != AlreadySignedInError)
                    _log.Warning("The CrazyGames login failed: {Code} {Message}", error.code, error.message);

                completion.TrySetResult(error == null || error.code == AlreadySignedInError);
            }
        }
    }
}
