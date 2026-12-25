using FluentAssertions;
using Game.ClientTelemetry;
using Xunit;

namespace Framework.Tests.ClientTelemetry;

public class TelemetryCohortCalculatorTests
{
    private const double _mb = 1024d * 1024d;
    private static readonly DateTime _now = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("web", "Android", 4, 2.0, "low-mobile")]
    [InlineData("web", "Android", 8, 4.0, "mid-mobile")]
    [InlineData("web", "Android", 8, 8.0, "high-mobile")]
    [InlineData("web", "iOS", 4, null, "low-mobile")]
    [InlineData("web", "iOS", 6, null, "mid-mobile")]
    [InlineData("web", "iOS", 8, null, "high-mobile")]
    [InlineData("web", "iOS", null, null, "mid-mobile")]
    [InlineData("web", "Windows", 8, 16.0, "desktop")]
    [InlineData("web", "macOS", 10, 16.0, "desktop")]
    [InlineData("steam", null, 8, 16.0, "desktop")]
    [InlineData("web", null, null, null, "unknown")]
    public void ClassifyTier_MapsDeviceMetadataDeterministically(
        string? platform,
        string? os,
        int? cores,
        double? memoryClass,
        string expected)
    {
        var device = new TelemetryDevice
        {
            Platform = platform,
            Os = os,
            Cores = cores,
            MemoryClass = memoryClass
        };

        TelemetryCohortCalculator.ClassifyTier(device).Should().Be(expected);
    }

    [Fact]
    public void Calculate_AggregatesSessionsAndStartupsByBuildAndTier()
    {
        var lowAndroid = new TelemetryDevice
        {
            Platform = "web",
            BuildVersion = "1.1.0",
            Os = "Android",
            MemoryClass = 2,
            Gpu = "Adreno 610"
        };
        var lowAndroidMali = lowAndroid with { Gpu = "Mali-G57" };
        var desktop = new TelemetryDevice
        {
            Platform = "web",
            BuildVersion = "1.2.0",
            Os = "Windows",
            MemoryClass = 16,
            Gpu = "NVIDIA RTX"
        };

        var sessions = new[]
        {
            Session(lowAndroid, _now.AddHours(-1), durationMs: 120_000, errorCount: 1, metrics:
            [
                Metric("frame.dt.p95", "ms", p95: 25.0),
                Metric("frame.spikes", "count", max: 2.0),
                Metric("web.wasm.heap", "bytes", max: 120 * _mb, growth: 6 * _mb)
            ]),
            Session(lowAndroid, _now.AddHours(-2), durationMs: 60_000, errorCount: 0, warningCount: 4, metrics:
            [
                Metric("frame.dt.p95", "ms", p95: 40.0),
                Metric("frame.spikes", "count", max: 0.0),
                Metric("web.wasm.heap", "bytes", max: 150 * _mb, growth: 1 * _mb)
            ]),
            Session(lowAndroidMali, _now.AddHours(-1), durationMs: 60_000, errorCount: 0, metrics:
            [
                Metric("frame.dt", "ms", p95: 20.0),
                Metric("frame.dt.max", "ms", max: 300.0),
                Metric("memory.allocated", "bytes", max: 100 * _mb, growth: 2 * _mb)
            ]),
            Session(desktop, _now.AddHours(-1), durationMs: 60_000, errorCount: 0, metrics:
            [
                Metric("frame.dt.p95", "ms", p95: 12.0),
                Metric("web.wasm.heap", "bytes", max: 200 * _mb, growth: 0)
            ])
        };

        var startups = new[]
        {
            Startup(lowAndroid, _now.AddHours(-1), durationMs: 3000, final: true),
            Startup(lowAndroid, _now.AddHours(-2), durationMs: 5000, final: true),
            Startup(lowAndroid, _now.AddHours(-2), durationMs: 9000, final: true),
            Startup(lowAndroid, _now.AddHours(-1), durationMs: 500, final: false),
            Startup(desktop, _now.AddHours(-1), durationMs: 1500, final: true)
        };

        var digest = TelemetryCohortCalculator.Calculate(sessions, startups, _now);

        digest.GeneratedUtc.Should().Be(_now);
        digest.SinceHours.Should().BeNull();
        digest.Builds.Should().Equal("1.1.0", "1.2.0");
        digest.Groups.Should().HaveCount(2);

        var mobile = digest.Groups[0];
        mobile.BuildVersion.Should().Be("1.1.0");
        mobile.DeviceTier.Should().Be("low-mobile");
        mobile.SessionCount.Should().Be(3);
        mobile.StartupCount.Should().Be(4);
        mobile.BootP50Ms.Should().Be(5000);
        mobile.BootP95Ms.Should().Be(9000);
        mobile.FrameP95Ms.Should().Be(40.0);
        mobile.FreezeRate.Should().BeApproximately(2d / 3d, 1e-6);
        mobile.PeakHeapMb.Should().BeApproximately(150.0, 1e-6);
        mobile.HeapGrowthMbPerMin.Should().BeApproximately(2.0, 1e-6);
        mobile.ErrorRate.Should().BeApproximately(1d / 3d, 1e-6);
        mobile.SampleGpuModels.Should().Equal("Adreno 610", "Mali-G57");

        var pc = digest.Groups[1];
        pc.BuildVersion.Should().Be("1.2.0");
        pc.DeviceTier.Should().Be("desktop");
        pc.SessionCount.Should().Be(1);
        pc.StartupCount.Should().Be(1);
        pc.BootP50Ms.Should().Be(1500);
        pc.BootP95Ms.Should().Be(1500);
        pc.FrameP95Ms.Should().Be(12.0);
        pc.FreezeRate.Should().Be(0);
        pc.PeakHeapMb.Should().BeApproximately(200.0, 1e-6);
        pc.HeapGrowthMbPerMin.Should().Be(0);
        pc.ErrorRate.Should().Be(0);
        pc.SampleGpuModels.Should().Equal("NVIDIA RTX");
    }

    [Fact]
    public void Calculate_FiltersByBuildsTierSinceHoursAndLimit()
    {
        var b1 = new TelemetryDevice { BuildVersion = "1.0.0", Os = "Android", MemoryClass = 2 };
        var b2 = new TelemetryDevice { BuildVersion = "2.0.0", Os = "Android", MemoryClass = 2 };
        var b2Desktop = new TelemetryDevice { BuildVersion = "2.0.0", Os = "Windows" };

        var sessions = new[]
        {
            Session(b1, _now.AddHours(-48), 60_000, 0, []),
            Session(b2, _now.AddHours(-2), 60_000, 0, []),
            Session(b2Desktop, _now.AddHours(-1), 60_000, 0, [])
        };

        var recent = TelemetryCohortCalculator.Calculate(sessions, [], _now, sinceHours: 24);
        recent.SinceHours.Should().Be(24);
        recent.Builds.Should().Equal("2.0.0");
        recent.Groups.Should().HaveCount(2);

        var filtered = TelemetryCohortCalculator.Calculate(sessions, [], _now, builds: ["2.0.0"], tier: "low-mobile", sinceHours: 24);
        filtered.Groups.Should().ContainSingle();
        filtered.Groups[0].DeviceTier.Should().Be("low-mobile");

        var limited = TelemetryCohortCalculator.Calculate(sessions, [], _now, limit: 1);
        limited.Groups.Should().HaveCount(1);
        limited.Groups[0].BuildVersion.Should().Be("1.0.0");
    }

    [Fact]
    public void Calculate_LiveSessionsAndSnapshotsLeaveUnavailableMetricsNull()
    {
        var unknown = new TelemetryDevice();
        var liveSession = new TelemetrySessionInfo
        {
            Id = Guid.NewGuid(),
            Status = TelemetrySessionStatus.Live,
            Device = unknown,
            StartedAt = _now.AddMinutes(-5),
            LastSampleAt = null,
            LastSeq = 0,
            Names = [],
            NameSlots = 0,
            Digest = null
        };
        var snapshot = Startup(unknown, _now.AddMinutes(-5), durationMs: 1200, final: false);

        var digest = TelemetryCohortCalculator.Calculate([liveSession], [snapshot], _now);

        var group = digest.Groups.Single();
        group.BuildVersion.Should().Be("unknown");
        group.DeviceTier.Should().Be("unknown");
        group.SessionCount.Should().Be(1);
        group.StartupCount.Should().Be(1);
        group.BootP50Ms.Should().BeNull();
        group.BootP95Ms.Should().BeNull();
        group.FrameP95Ms.Should().BeNull();
        group.FreezeRate.Should().BeNull();
        group.PeakHeapMb.Should().BeNull();
        group.HeapGrowthMbPerMin.Should().BeNull();
        group.ErrorRate.Should().BeNull();
        group.SampleGpuModels.Should().BeEmpty();
    }

    [Fact]
    public void Calculate_CapsSampleGpuModelsAtFiveByFrequency()
    {
        var gpus = new[] { "GPU-A", "GPU-B", "GPU-C", "GPU-D", "GPU-E", "GPU-F" };
        var sessions = new List<TelemetrySessionInfo>();

        for (var index = 0; index < gpus.Length; index++)
        {
            var count = index + 1;
            for (var copy = 0; copy < count; copy++)
                sessions.Add(Session(new TelemetryDevice { BuildVersion = "1.0", Os = "Windows", Gpu = gpus[index] }, _now, 1000, 0, []));
        }

        var group = TelemetryCohortCalculator.Calculate(sessions, [], _now).Groups.Single();

        group.SampleGpuModels.Should().Equal("GPU-F", "GPU-E", "GPU-D", "GPU-C", "GPU-B");
    }

    [Fact]
    public void Calculate_InvalidArgumentsThrowFast()
    {
        var badSince = () => TelemetryCohortCalculator.Calculate([], [], _now, sinceHours: 0);
        var badLimit = () => TelemetryCohortCalculator.Calculate([], [], _now, limit: 0);
        var badTier = () => TelemetryCohortCalculator.Calculate([], [], _now, tier: "console");

        badSince.Should().Throw<ArgumentOutOfRangeException>();
        badLimit.Should().Throw<ArgumentOutOfRangeException>();
        badTier.Should().Throw<ArgumentException>();
    }

    private static TelemetrySessionInfo Session(
        TelemetryDevice device,
        DateTime startedAt,
        long durationMs,
        long errorCount,
        IReadOnlyList<TelemetryMetricSummary> metrics,
        long warningCount = 0)
    {
        return new TelemetrySessionInfo
        {
            Id = Guid.NewGuid(),
            Status = TelemetrySessionStatus.Ended,
            Device = device,
            StartedAt = startedAt,
            LastSampleAt = startedAt.AddMilliseconds(durationMs),
            LastSeq = 1,
            Names = [],
            NameSlots = 0,
            ClosedAt = startedAt.AddMilliseconds(durationMs),
            Digest = new TelemetrySessionDigest(
                durationMs,
                errorCount > 0 ? 1 : 0,
                errorCount,
                0,
                0,
                0,
                0,
                0,
                new TelemetrySessionSummary(10, 0, metrics),
                new TelemetrySessionErrorGroups([], 0, 0),
                warningCount)
        };
    }

    private static TelemetryStartupInfo Startup(TelemetryDevice device, DateTime receivedAt, double durationMs, bool final)
    {
        return new TelemetryStartupInfo
        {
            Id = Guid.NewGuid(),
            Device = device,
            Name = "Boot",
            Final = final,
            ReceivedAt = receivedAt,
            UpdatedAt = receivedAt,
            DurationMs = durationMs,
            Frames = 10,
            SpanCount = 3,
            Depth = 2,
            UnfinishedSpans = final ? 0 : 1,
            DroppedSpans = 0,
            RejectedSpans = 0,
            CutNames = 0,
            BackendTraceId = null
        };
    }

    private static TelemetryMetricSummary Metric(string name, string unit, double p95 = 0, double max = 0, double? growth = null)
    {
        return new TelemetryMetricSummary(name, unit, 10, p95, p95, p95, 0, max, growth);
    }
}
