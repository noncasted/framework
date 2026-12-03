using System;

namespace Global.Publisher
{
    // The share of the game completed (IPlatformMoments.ReportCompleted): a whole percent, 0..100.
    public static class PlatformCompletion
    {
        public const int Max = 100;

        public static void ThrowIfInvalid(int percentage)
        {
            if (percentage < 0 || percentage > Max)
                throw new ArgumentOutOfRangeException(nameof(percentage), percentage, "[Publisher] The completion is 0..100");
        }

        // The whole percent of done out of total, rounded down: 100 only when everything is done.
        public static int Of(int done, int total)
        {
            if (total <= 0)
                throw new ArgumentOutOfRangeException(nameof(total), total, "[Publisher] Nothing to complete");

            if (done < 0 || done > total)
                throw new ArgumentOutOfRangeException(nameof(done), done, $"[Publisher] Done is 0..{total}");

            return done * Max / total;
        }
    }
}
