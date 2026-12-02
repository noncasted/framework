using Internal;

namespace Global.Publisher
{
    // The moments of the game told to the platform it is published on (CrazyGames: gameplay start / stop, happy time,
    // the end of the loading, the share of the game completed). The game reports them here, never to an SDK; NoPlatformMoments where nobody
    // listens.
    public interface IPlatformMoments
    {
        // An undefined value is an error.
        void Report(PlatformMoment moment);

        // The player plays while the lifetime lasts (not in a menu, a pause, a result screen), so a start always has
        // its stop. Plays may overlap: the platform hears the start when the first one begins and the stop when the
        // last one ends (a counter, 0 -> 1 starts, 1 -> 0 stops), never two starts in a row.
        void Play(IReadOnlyLifetime lifetime);

        // How much of the game the player has completed, 0..100 (CrazyGames: reportGameCompletedPercentage). The game
        // reports it when it changes and once at the start from the saved progress; a value outside 0..100 is an error.
        void ReportCompleted(int percentage);
    }
}
