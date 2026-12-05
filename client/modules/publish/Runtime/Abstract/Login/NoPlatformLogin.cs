using System;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher
{
    // Web and itch, or CrazyGames whose SDK has not initialised: no accounts, the login is never offered.
    public class NoPlatformLogin : IPlatformLogin
    {
        public UniTask<bool> IsOffered(IReadOnlyLifetime lifetime)
        {
            return UniTask.FromResult(false);
        }

        public UniTask<bool> Prompt(IReadOnlyLifetime lifetime)
        {
            throw new InvalidOperationException("[Publisher] The login is prompted on a platform without accounts");
        }
    }
}
