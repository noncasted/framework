using System;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.CrazyGames
{
    // The start of the SDK with a limit: true when it has initialised within the timeout, false when it has not (its
    // script blocked by an adblocker or the network). The answer is final for the session: an init that ends later is
    // left alone, the services chosen at the start stay.
    public static class CrazyGamesStart
    {
        private static readonly ILog _log = Logs.Of(typeof(CrazyGamesStart));

        public static async UniTask<bool> Init(ICrazyGamesSdk sdk, TimeSpan timeout)
        {
            // Realtime: an ad of the SDK sets Time.timeScale to 0, the start must not wait on the scaled clock.
            var isTimedOut = await sdk.Init().TimeoutWithoutException(timeout, DelayType.Realtime);

            if (isTimedOut == true)
            {
                _log.Warning(
                    "The CrazyGames SDK did not initialise in {Seconds} s (its script is blocked?): the session runs without ads and moments, the saves are local",
                    timeout.TotalSeconds);
                return false;
            }

            return true;
        }
    }
}
