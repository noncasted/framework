using System;
using Internal;

namespace Global.Publisher.CrazyGames
{
    // The moments of the game told to CrazyGames: the plays as gameplayStart / gameplayStop, the one-off moments by a
    // table to the calls of its SDK, the completion as reportGameCompletedPercentage.
    public class CrazyGamesMoments : IPlatformMoments
    {
        public CrazyGamesMoments(ICrazyGamesSdk sdk)
        {
            _sdk = sdk;
            _stop = Stop;
        }

        private static readonly ILog _log = Logs.Of<CrazyGamesMoments>();

        private readonly ICrazyGamesSdk _sdk;

        // Made once: a method group made on every play would be an allocation per play.
        private readonly Action _stop;

        private int _plays;

        public void Report(PlatformMoment moment)
        {
            switch (moment)
            {
                // The Unity SDK has no loadingStart / loadingStop (the HTML5 calls are not supported for Unity):
                // CrazyGames measures the loading of a Unity game up to its first gameplayStart, so nothing is sent.
                case PlatformMoment.Loaded:
                    _log.Info("Loaded: the loading of CrazyGames ends at the first gameplay start");
                    return;
                case PlatformMoment.HappyTime:
                    _sdk.HappyTime();
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(moment), moment, "[CrazyGamesMoments] Unknown platform moment");
            }
        }

        public void ReportCompleted(int percentage)
        {
            PlatformCompletion.ThrowIfInvalid(percentage);
            _sdk.ReportGameCompletedPercentage(percentage);
        }

        // A play whose lifetime has already ended lasted no time: nothing is sent for it.
        public void Play(IReadOnlyLifetime lifetime)
        {
            if (lifetime.IsTerminated == true)
                return;

            _plays++;

            if (_plays == 1)
                _sdk.GameplayStart();

            lifetime.Listen(_stop);
        }

        private void Stop()
        {
            _plays--;

            if (_plays == 0)
                _sdk.GameplayStop();
        }
    }
}
