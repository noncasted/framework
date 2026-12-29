using System.Net;
using System.Text.Json;
using FluentAssertions;
using Framework.Tests.Fixtures;
using Game.ClientTelemetry;
using Infrastructure;
using Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shared;
using Xunit;

namespace Framework.Tests.ClientTelemetry;

[Collection(nameof(ClientTelemetryCollection))]
public class ClientTelemetryCohortEndpointTests : ClientTelemetryEndpointTest
{
    public ClientTelemetryCohortEndpointTests(ClientTelemetryClusterFixture cluster) : base(cluster)
    {
    }

    [Fact]
    public async Task Cohorts_IncludeMatchingInputsBeyondThePageLimit()
    {
        var reader = Substitute.For<IClientTelemetryReader>();
        var host = await StartHost(configure: builder => builder.Services.AddSingleton(reader));
        var first = TelemetryConsoleSamples.SessionOf() with { Device = new TelemetryDevice { BuildVersion = "latest" } };
        var old = new TelemetryDevice { BuildVersion = "older" };
        var startup = TelemetryConsoleSamples.Startup(first.Device, first.StartedAt, 1500, true);
        var sessions = Enumerable.Repeat(first, 5000).Append(first with { Device = old });
        var startups = Enumerable.Repeat(startup, 5000).Append(startup with { Device = old });
        reader.GetSessions(Arg.Any<TelemetrySessionFilter>()).Returns(call => sessions.Take(call.Arg<TelemetrySessionFilter>().Limit).ToArray());
        reader.GetStartups(Arg.Any<int>()).Returns(call => startups.Take(call.Arg<int>()).ToArray());

        var digest = await Get(host, "/cohorts?builds=older&limit=1");
        var group = digest.GetProperty("groups").EnumerateArray().Single();
        group.GetProperty("sessionCount").GetInt32().Should().Be(1);
        group.GetProperty("startupCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task Cohorts_WithoutToken_Answers401()
    {
        var host = await StartHost();

        var response = await host.Http.GetAsync($"{ClientTelemetryRoutes.Prefix}{ClientTelemetryRoutes.Cohorts}", Cancel);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/cohorts?limit=0")]
    [InlineData("/cohorts?limit=5001")]
    [InlineData("/cohorts?sinceHours=0")]
    [InlineData("/cohorts?sinceHours=-5")]
    [InlineData("/cohorts?sinceHours=8761")]
    [InlineData("/cohorts?tier=tablet")]
    [InlineData("/cohorts?builds=")]
    [InlineData("/cohorts?builds=1.0,,2.0")]
    public async Task Cohorts_BadQuery_Answers400(string path)
    {
        var host = await StartHost();

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{ClientTelemetryRoutes.Prefix}{path}");
        request.Headers.Authorization = new("Bearer", TestToken);

        (await host.Http.SendAsync(request, Cancel)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Cohorts_AggregatesSessionsAndStartups_AndRespectsFilters()
    {
        EnableFlag(true);
        var host = await StartHost(configure: builder => builder.Services.AddSingleton(new TelemetrySessionClock(Cluster.Clock)));

        var buildA = $"cohort-a-{Guid.NewGuid():N}"[..16];
        var buildB = $"cohort-b-{Guid.NewGuid():N}"[..16];

        var lowDevice = new TelemetryDevice
        {
            Platform = "web",
            BuildVersion = buildA,
            Os = "Android",
            MemoryClass = 2,
            Gpu = "Adreno 610"
        };
        var desktopDevice = new TelemetryDevice
        {
            Platform = "web",
            BuildVersion = buildB,
            Os = "Windows",
            MemoryClass = 16,
            Gpu = "NVIDIA RTX"
        };

        var sessionA = Guid.NewGuid();
        await StartAndClose(sessionA, lowDevice,
            names: ["frame.dt.p95", "frame.spikes", "web.wasm.heap"],
            units: ["ms", "count", "bytes"],
            samples: [(1000, [24.0, 0.0, 100d * 1024 * 1024]), (61_000, [36.0, 1.0, 102d * 1024 * 1024])],
            errors: [TelemetryWire.Error(5000, SharedClientTelemetry.ErrorLevel.Error, "Cohort boom", "", 1)]);

        var connection = new ClientTelemetryConnections(Switch, Cluster.Orleans, NullLogger<ClientTelemetryConnection>.Instance).Of(TestLifetime.Child());
        await connection.AcceptStartup(new SharedClientTelemetry.StartupTrace
        {
            Device = new SharedClientTelemetry.Device { Platform = "web", BuildVersion = buildA, Os = "Android", MemoryClass = 2, Gpu = "Adreno 610" },
            Name = "Boot",
            Final = true,
            DurationMs = 4200,
            Frames = 20,
            Spans = [new SharedClientTelemetry.StartupSpan { ParentIndex = -1, Name = "Page", DurationMs = 4200 }]
        }, default);

        Cluster.Clock.Advance(TimeSpan.FromHours(10));

        var sessionB = Guid.NewGuid();
        await StartAndClose(sessionB, desktopDevice,
            names: ["frame.dt.p95", "web.wasm.heap"],
            units: ["ms", "bytes"],
            samples: [(1000, [11.0, 80d * 1024 * 1024]), (61_000, [13.0, 80d * 1024 * 1024])],
            errors: []);

        await TestWait.Until(() => Cluster.Collection.TryGetValue(sessionA, out var a) && a.Closed
                                   && Cluster.Collection.TryGetValue(sessionB, out var b) && b.Closed);

        var both = await Get(host, $"/cohorts?builds={buildA},{buildB}");
        both.GetProperty("builds").EnumerateArray().Select(item => item.GetString()).Should().Equal(buildA, buildB);

        var groups = both.GetProperty("groups").EnumerateArray().ToArray();
        groups.Should().HaveCount(2);

        var cohortA = groups[0];
        cohortA.GetProperty("buildVersion").GetString().Should().Be(buildA);
        cohortA.GetProperty("deviceTier").GetString().Should().Be("low-mobile");
        cohortA.GetProperty("sessionCount").GetInt32().Should().Be(1);
        cohortA.GetProperty("startupCount").GetInt32().Should().Be(1);
        cohortA.GetProperty("bootP50Ms").GetDouble().Should().Be(4200);
        cohortA.GetProperty("bootP95Ms").GetDouble().Should().Be(4200);
        cohortA.GetProperty("frameP95Ms").GetDouble().Should().Be(36.0);
        cohortA.GetProperty("freezeRate").GetDouble().Should().Be(1.0);
        cohortA.GetProperty("peakHeapMb").GetDouble().Should().BeApproximately(102.0, 1e-3);
        cohortA.GetProperty("heapGrowthMbPerMin").GetDouble().Should().BeApproximately(2.0 * 60_000d / 61_000d, 1e-3);
        cohortA.GetProperty("errorRate").GetDouble().Should().Be(1.0);
        cohortA.GetProperty("sampleGpuModels").EnumerateArray().Select(item => item.GetString()).Should().Equal("Adreno 610");

        var recentOnly = await Get(host, $"/cohorts?builds={buildA},{buildB}&sinceHours=2");
        recentOnly.GetProperty("sinceHours").GetInt32().Should().Be(2);
        recentOnly.GetProperty("builds").EnumerateArray().Select(item => item.GetString()).Should().Equal(buildB);
        recentOnly.GetProperty("groups").EnumerateArray().Single().GetProperty("deviceTier").GetString().Should().Be("desktop");

        var desktopOnly = await Get(host, $"/cohorts?builds={buildA},{buildB}&tier=desktop");
        desktopOnly.GetProperty("groups").EnumerateArray().Single().GetProperty("buildVersion").GetString().Should().Be(buildB);
    }

    private async Task StartAndClose(
        Guid sessionId,
        TelemetryDevice device,
        string[] names,
        string[] units,
        (long Time, double?[] Values)[] samples,
        SharedClientTelemetry.Error[] errors)
    {
        var grain = Cluster.Orleans.GetGrain<IClientTelemetrySession>(sessionId);
        await grain.Start(device, new TelemetrySessionTags([], 0), null, null);

        var batch = new SharedClientTelemetry.Batch
        {
            SessionId = sessionId,
            Names = names.Select((name, index) => new SharedClientTelemetry.MetricName { Name = name, Unit = units[index] }).ToArray(),
            Samples = samples.Select(sample => new SharedClientTelemetry.Sample
            {
                Time = sample.Time,
                Values = sample.Values.Select(value => value ?? double.NaN).ToArray()
            }).ToArray(),
            Errors = errors
        };

        var parsed = TelemetryBatchParser.Parse(batch);
        await grain.Accept(parsed);
        await grain.Close(TelemetrySessionStatus.Ended);
    }
}
