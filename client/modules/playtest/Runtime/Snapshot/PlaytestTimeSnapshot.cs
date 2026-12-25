#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace Internal.Playtest;

public sealed class PlaytestTimeSnapshot
{
    public PlaytestTimeSnapshot(float unscaled, float updaterSpeed, bool paused)
    {
        Unscaled = unscaled;
        UpdaterSpeed = updaterSpeed;
        Paused = paused;
    }

    public float Unscaled { get; }
    public float UpdaterSpeed { get; }
    public bool Paused { get; }
}
#endif
