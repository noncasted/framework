using CrazyGames;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.CrazyGames
{
    // The user of the CrazyGames portal for the backend of the game: the token of a logged in user as the ticket (asked
    // anew for every request: the SDK caches and refreshes it), no ticket for a guest of the portal, a domain without
    // accounts or a failure of the SDK - the game goes on with its own guest then.
    public class CrazyGamesPlatformAuth : IPlatformAuth
    {
        public CrazyGamesPlatformAuth(ICrazyGamesSdk sdk)
        {
            _sdk = sdk;
        }

        // A guest of the portal: the usual answer, not a failure.
        private const string NotAuthenticatedError = "userNotAuthenticated";

        private static readonly ILog _log = Logs.Of<CrazyGamesPlatformAuth>();

        private readonly ICrazyGamesSdk _sdk;

        public PlatformAuthType Type => PlatformAuthType.CrazyGames;

        public async UniTask<PlatformCredentials> GetCredentials(IReadOnlyLifetime lifetime)
        {
            if (_sdk.IsUserAccountAvailable == false)
                return Guest();

            var completion = new UniTaskCompletionSource<string>();
            _sdk.GetUserToken(OnToken);

            var (isCanceled, token) = await completion.Task
                                                      .AttachExternalCancellation(lifetime.Token)
                                                      .SuppressCancellationThrow();

            if (isCanceled == true || token == null)
                return Guest();

            return new PlatformCredentials(Type, token, null);

            void OnToken(SdkError error, string answer)
            {
                if (error != null && error.code != NotAuthenticatedError)
                    _log.Warning("No token of the CrazyGames user: {Code} {Message}", error.code, error.message);

                completion.TrySetResult(error == null ? answer : null);
            }
        }

        private PlatformCredentials Guest()
        {
            return new PlatformCredentials(Type, null, null);
        }
    }
}
