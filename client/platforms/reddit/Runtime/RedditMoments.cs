using System;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.Reddit
{
    // The moments of the game told to Reddit: Loaded is App.Ready of Reddit Journeys (POST /api/platform/journeys/app-ready,
    // once a session); Reddit has no call for the plays, the happy time and the completion.
    public class RedditMoments : IPlatformMoments
    {
        public RedditMoments(IDevvitApi api, IReadOnlyLifetime lifetime)
        {
            _api = api;
            _lifetime = lifetime;
        }

        private static readonly ILog _log = Logs.Of<RedditMoments>();

        private readonly IDevvitApi _api;
        private readonly IReadOnlyLifetime _lifetime;

        private bool _isAppReady;

        public void Report(PlatformMoment moment)
        {
            switch (moment)
            {
                case PlatformMoment.Loaded:
                    if (_isAppReady == true)
                        return;

                    _isAppReady = true;
                    SendAppReady().NoAwait();
                    return;
                case PlatformMoment.HappyTime:
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(moment), moment, "[RedditMoments] Unknown platform moment");
            }
        }

        public void Play(IReadOnlyLifetime lifetime)
        {
        }

        public void ReportCompleted(int percentage)
        {
            PlatformCompletion.ThrowIfInvalid(percentage);
        }

        // The network boundary: a lost App.Ready costs one point of the analytics, the game goes on.
        private async UniTask SendAppReady()
        {
            try
            {
                await _api.Post(_lifetime, RedditPaths.AppReady, "{}");
            }
            catch (DevvitApiException exception)
            {
                _log.Warning("App.Ready is not sent: {Message}", exception.Message);
            }
        }
    }
}
