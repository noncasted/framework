#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace Internal.Playtest;

public readonly struct PlaytestDiffMetrics
{
    public PlaytestDiffMetrics(float changedPixelRatio, float rmse, bool sizeMismatch)
    {
        ChangedPixelRatio = changedPixelRatio;
        Rmse = rmse;
        SizeMismatch = sizeMismatch;
    }

    public float ChangedPixelRatio { get; }
    public float Rmse { get; }
    public bool SizeMismatch { get; }
}
#endif
