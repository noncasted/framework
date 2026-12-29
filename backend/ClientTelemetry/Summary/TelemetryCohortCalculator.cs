namespace Game.ClientTelemetry;

// Aggregates stored sessions and startup traces into (BuildVersion, DeviceTier) cohorts using nearest-rank percentiles.
public static class TelemetryCohortCalculator
{
    public const string LowMobileTier = "low-mobile";
    public const string MidMobileTier = "mid-mobile";
    public const string HighMobileTier = "high-mobile";
    public const string DesktopTier = "desktop";
    public const string UnknownTier = "unknown";

    private const string _unknownBuild = "unknown";
    private const double _bytesPerMb = 1024d * 1024d;
    private const double _msPerMinute = 60_000d;
    private const double _freezeThresholdMs = 250d;
    private const int _maxSampleGpuModels = 5;

    private static readonly HashSet<string> _knownTiers = new(StringComparer.Ordinal)
    {
        LowMobileTier, MidMobileTier, HighMobileTier, DesktopTier, UnknownTier
    };

    private static readonly string[] _heapMetricNames =
    [
        "web.wasm.heap", "memory.allocated", "memory.reserved", "memory.mono.used", "memory.mono.heap", "memory.heap"
    ];

    public static bool IsKnownTier(string tier) => _knownTiers.Contains(tier);

    public static string ClassifyTier(TelemetryDevice device)
    {
        if (ContainsAny(device.Os, "windows", "mac", "linux", "chromeos", "cros", "steamos")
            || ContainsAny(device.Platform, "windows", "mac", "osx", "linux", "chromeos", "cros", "desktop", "steam"))
            return DesktopTier;

        if (ContainsAny(device.Os, "android", "ios", "ipados")
            || ContainsAny(device.Platform, "android", "ios", "ipados", "mobile"))
            return ClassifyMobile(device);

        return UnknownTier;
    }

    public static TelemetryCohortDigest Calculate(
        IReadOnlyList<TelemetrySessionInfo> sessions,
        IReadOnlyList<TelemetryStartupInfo> startups,
        DateTime nowUtc,
        IReadOnlyCollection<string>? builds = null,
        string? tier = null,
        int? sinceHours = null,
        int? limit = null)
    {
        if (sinceHours is <= 0)
            throw new ArgumentOutOfRangeException(nameof(sinceHours), "sinceHours must be positive");

        if (limit is <= 0)
            throw new ArgumentOutOfRangeException(nameof(limit), "limit must be positive");

        if (tier != null && !IsKnownTier(tier))
            throw new ArgumentException($"Unknown device tier '{tier}'", nameof(tier));

        DateTime? cutoff = sinceHours.HasValue ? nowUtc - TimeSpan.FromHours(sinceHours.Value) : null;
        HashSet<string>? buildFilter = builds is { Count: > 0 } ? new HashSet<string>(builds, StringComparer.Ordinal) : null;
        var buckets = new Dictionary<(string Build, string Tier), (List<TelemetrySessionInfo> Sessions, List<TelemetryStartupInfo> Startups)>();

        foreach (var session in sessions)
        {
            if (cutoff.HasValue && session.StartedAt < cutoff.Value)
                continue;

            var key = KeyOf(session.Device);

            if (Matches(key, buildFilter, tier))
                GetOrCreate(buckets, key).Sessions.Add(session);
        }

        foreach (var startup in startups)
        {
            if (cutoff.HasValue && startup.ReceivedAt < cutoff.Value)
                continue;

            var key = KeyOf(startup.Device);

            if (Matches(key, buildFilter, tier))
                GetOrCreate(buckets, key).Startups.Add(startup);
        }

        IEnumerable<(string Build, string Tier)> orderedKeys = buckets.Keys
            .OrderBy(key => key.Build, StringComparer.Ordinal)
            .ThenBy(key => key.Tier, StringComparer.Ordinal);

        if (limit.HasValue)
            orderedKeys = orderedKeys.Take(limit.Value);

        var groups = orderedKeys
            .Select(key => BuildGroup(key.Build, key.Tier, buckets[key].Sessions, buckets[key].Startups))
            .ToArray();

        var distinctBuilds = groups
            .Select(group => group.BuildVersion)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(build => build, StringComparer.Ordinal)
            .ToArray();

        return new TelemetryCohortDigest
        {
            GeneratedUtc = nowUtc,
            SinceHours = sinceHours,
            Builds = distinctBuilds,
            Groups = groups
        };
    }

    private static TelemetryCohortGroup BuildGroup(
        string buildVersion,
        string deviceTier,
        List<TelemetrySessionInfo> sessions,
        List<TelemetryStartupInfo> startups)
    {
        // Only final startup traces contribute to boot latency percentiles; open snapshots are counted in StartupCount only.
        var bootDurations = startups
            .Where(startup => startup.Final && double.IsFinite(startup.DurationMs) && startup.DurationMs >= 0)
            .Select(startup => startup.DurationMs)
            .Order()
            .ToArray();

        var digested = sessions.Where(session => session.Digest != null).ToArray();
        var frameP95Values = new List<double>();
        var heapPeakMbValues = new List<double>();
        var heapGrowthRates = new List<double>();
        var frozenSessions = 0;
        var errorSessions = 0;

        foreach (var session in digested)
        {
            var digest = session.Digest!;
            var metrics = digest.Summary.Metrics;

            if (FindFrameMetric(metrics) is { } frame && double.IsFinite(frame.P95))
                frameP95Values.Add(frame.P95);

            if (HasFreeze(metrics))
                frozenSessions++;

            if (digest.ErrorCount > 0)
                errorSessions++;

            if (FindHeapMetric(metrics) is { } heap)
            {
                if (double.IsFinite(heap.Max) && heap.Max >= 0)
                    heapPeakMbValues.Add(heap.Max / _bytesPerMb);

                if (heap.Growth is { } growth && double.IsFinite(growth) && digest.DurationMs > 0)
                {
                    var rate = (growth / _bytesPerMb) / (digest.DurationMs / _msPerMinute);

                    if (double.IsFinite(rate))
                        heapGrowthRates.Add(rate);
                }
            }
        }

        frameP95Values.Sort();
        heapGrowthRates.Sort();

        return new TelemetryCohortGroup
        {
            BuildVersion = buildVersion,
            DeviceTier = deviceTier,
            SessionCount = sessions.Count,
            StartupCount = startups.Count,
            BootP50Ms = bootDurations.Length > 0 ? Percentile(bootDurations, 0.5) : null,
            BootP95Ms = bootDurations.Length > 0 ? Percentile(bootDurations, 0.95) : null,
            FrameP95Ms = frameP95Values.Count > 0 ? Percentile(frameP95Values, 0.95) : null,
            FreezeRate = digested.Length > 0 ? (double)frozenSessions / digested.Length : null,
            PeakHeapMb = heapPeakMbValues.Count > 0 ? heapPeakMbValues.Max() : null,
            HeapGrowthMbPerMin = heapGrowthRates.Count > 0 ? Percentile(heapGrowthRates, 0.5) : null,
            ErrorRate = digested.Length > 0 ? (double)errorSessions / digested.Length : null,
            SampleGpuModels = TopGpuModels(sessions, startups)
        };
    }

    private static TelemetryMetricSummary? FindFrameMetric(IReadOnlyList<TelemetryMetricSummary> metrics)
    {
        return metrics.FirstOrDefault(metric => metric.Name == "frame.dt.p95")
               ?? metrics.FirstOrDefault(metric => metric.Name == "frame.dt");
    }

    private static TelemetryMetricSummary? FindHeapMetric(IReadOnlyList<TelemetryMetricSummary> metrics)
    {
        foreach (var candidate in _heapMetricNames)
        {
            var found = metrics.FirstOrDefault(metric => metric.Name == candidate);

            if (found != null)
                return found;
        }

        return null;
    }

    private static bool HasFreeze(IReadOnlyList<TelemetryMetricSummary> metrics)
    {
        return metrics.Any(metric =>
            (metric.Name == "frame.spikes" && metric.Max > 0)
            || (metric.Name == "frame.dt.max" && metric.Max >= _freezeThresholdMs));
    }

    private static IReadOnlyList<string> TopGpuModels(List<TelemetrySessionInfo> sessions, List<TelemetryStartupInfo> startups)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var gpu in sessions.Select(s => s.Device.Gpu).Concat(startups.Select(s => s.Device.Gpu)))
        {
            if (!string.IsNullOrWhiteSpace(gpu))
                counts[gpu] = counts.TryGetValue(gpu, out var current) ? current + 1 : 1;
        }

        return counts
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Take(_maxSampleGpuModels)
            .Select(pair => pair.Key)
            .ToArray();
    }

    private static (string Build, string Tier) KeyOf(TelemetryDevice device)
    {
        var build = string.IsNullOrWhiteSpace(device.BuildVersion) ? _unknownBuild : device.BuildVersion;
        return (build, ClassifyTier(device));
    }

    private static bool Matches((string Build, string Tier) key, HashSet<string>? builds, string? tier)
    {
        return (builds == null || builds.Contains(key.Build)) && (tier == null || key.Tier == tier);
    }

    private static (List<TelemetrySessionInfo> Sessions, List<TelemetryStartupInfo> Startups) GetOrCreate(
        Dictionary<(string Build, string Tier), (List<TelemetrySessionInfo> Sessions, List<TelemetryStartupInfo> Startups)> buckets,
        (string Build, string Tier) key)
    {
        if (!buckets.TryGetValue(key, out var bucket))
        {
            bucket = ([], []);
            buckets[key] = bucket;
        }

        return bucket;
    }

    private static string ClassifyMobile(TelemetryDevice device)
    {
        if (device.MemoryClass is { } memoryGb)
            return memoryGb <= 2d ? LowMobileTier : memoryGb <= 4d ? MidMobileTier : HighMobileTier;

        if (device.Cores is { } cores)
            return cores <= 4 ? LowMobileTier : cores <= 6 ? MidMobileTier : HighMobileTier;

        return MidMobileTier;
    }

    private static bool ContainsAny(string? text, params string[] tokens)
    {
        return !string.IsNullOrWhiteSpace(text) && tokens.Any(token => text.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    private static double Percentile(IReadOnlyList<double> sorted, double share)
    {
        return sorted[(int)Math.Ceiling(share * sorted.Count) - 1];
    }
}
