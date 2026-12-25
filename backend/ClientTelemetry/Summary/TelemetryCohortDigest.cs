namespace Game.ClientTelemetry;

// Server-side cohort digest returned by GET /api/client-telemetry/cohorts.
public sealed record TelemetryCohortDigest
{
    public required DateTime GeneratedUtc { get; init; }
    public int? SinceHours { get; init; }
    public required IReadOnlyList<string> Builds { get; init; }
    public required IReadOnlyList<TelemetryCohortGroup> Groups { get; init; }
}
