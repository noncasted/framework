#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace Internal.Playtest;

// Opt-in game domain state probe resolved from any active DI scope during playtest snapshots.
public interface IPlaytestProbe
{
    string Key { get; }
    object Capture();
}
#endif
