namespace Game.ClientTelemetry;

// Aggregated production metrics for one (BuildVersion, DeviceTier) cohort. Nullable metric fields mean no digested sessions or final
// startups reported that signal in the window.
public sealed record TelemetryCohortGroup
{
    public required string BuildVersion { get; init; }
    public required string DeviceTier { get; init; }
    public required int SessionCount { get; init; }
    public required int StartupCount { get; init; }
    public double? BootP50Ms { get; init; }
    public double? BootP95Ms { get; init; }
    public double? FrameP95Ms { get; init; }
    public double? FreezeRate { get; init; }
    public double? PeakHeapMb { get; init; }
    public double? HeapGrowthMbPerMin { get; init; }
    public double? ErrorRate { get; init; }
    public IReadOnlyList<string> SampleGpuModels { get; init; } = [];
}
