using System;
using Internal;

namespace Global.Publisher
{
    // Web and itch: nobody listens to the moments of the game.
    public class NoPlatformMoments : IPlatformMoments
    {
        public void Report(PlatformMoment moment)
        {
            if (Enum.IsDefined(typeof(PlatformMoment), moment) == false)
                throw new ArgumentOutOfRangeException(nameof(moment), moment, "[Publisher] Unknown platform moment");
        }

        public void Play(IReadOnlyLifetime lifetime)
        {
        }

        public void ReportCompleted(int percentage)
        {
            PlatformCompletion.ThrowIfInvalid(percentage);
        }
    }
}
