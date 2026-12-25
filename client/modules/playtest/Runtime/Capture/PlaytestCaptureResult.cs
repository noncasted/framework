#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace Internal.Playtest;

public sealed class PlaytestCaptureResult
{
    public string Path { get; init; }
    public string Camera { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public bool HasDiff { get; init; }
    public bool Changed { get; init; }
    public float ChangedPixelRatio { get; init; }
    public float Rmse { get; init; }
    public string DiffPath { get; init; }
}
#endif
