namespace Game.ClientTelemetry;

// POST <group>/crash: atomic standalone crash report (start + single error batch + end in one keepalive request).
public sealed class HttpTelemetryCrash
{
    public Guid LinkId { get; init; }
    public HttpTelemetryDevice? Device { get; init; }
    public string[]? Tags { get; init; }
    public HttpTelemetryError[]? Errors { get; init; }
}
