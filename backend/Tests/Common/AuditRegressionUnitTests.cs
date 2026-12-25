using FluentAssertions;
using Game.ClientTelemetry;
using Game.MatchMetrics;
using Game.Session;
using Internal;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shared;
using Xunit;

namespace Framework.Tests.Common;

public class AuditRegressionUnitTests
{
    [Fact]
    public async Task SharedViewableProperty_WaitTrue_CompletesOnConcurrentSet()
    {
        var lifetime = new Lifetime();

        try
        {
            for (var i = 0; i < 200; i++)
            {
                var prop = new SharedViewableProperty<bool>(false);
                var setter = Task.Run(() => prop.Set(true), TestContext.Current.CancellationToken);
                var wait = prop.WaitTrue(lifetime);

                await Task.WhenAll(setter, wait).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
        }
        finally
        {
            lifetime.Terminate();
        }
    }

    [Fact]
    public void SessionAdmission_GetPendingUsers_IncludesAwaySeats()
    {
        var now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var admission = new SessionAdmission(new SessionCreateOptions
        {
            Type = SessionType.Lobby,
            ExpectedUsers = 1,
            MaxUsers = 4,
            IsPrivate = true,
            ReconnectWindow = TimeSpan.FromSeconds(30)
        });

        var awayUser = Guid.NewGuid();
        var reservedUser = Guid.NewGuid();

        admission.Reserve(awayUser, 4, now).Should().Be(SessionReservation.Reserved);
        admission.TryAccept(awayUser, now, allowsReturn: true).Should().BeTrue();
        admission.OnUserJoined(awayUser);
        admission.OnUserAway(awayUser, now);
        admission.OnUserLeft(awayUser, now).Should().BeFalse();

        admission.Reserve(reservedUser, 4, now).Should().Be(SessionReservation.Reserved);

        var pending = admission.GetPendingUsers(now);
        pending.Should().Contain(awayUser);
        pending.Should().Contain(reservedUser);
    }

    [Fact]
    public void TelemetryBatchParser_OverlongInvalidMarkName_DropsMarkOnly()
    {
        var batch = new SharedClientTelemetry.Batch
        {
            SessionId = Guid.NewGuid(),
            Names = [new SharedClientTelemetry.MetricName { Name = "fps", Unit = "ms" }],
            Samples = [new SharedClientTelemetry.Sample { Time = 100, Values = [16.6] }],
            Marks = [new SharedClientTelemetry.Mark { Time = 100, Name = new string('a', 100_000) }]
        };

        var parsed = TelemetryBatchParser.Parse(batch);

        parsed.Rejection.Should().BeNull();
        parsed.Samples.Should().ContainSingle();
        parsed.Marks.Should().BeEmpty();
    }

    [Fact]
    public void TelemetryPreviousSamplesParser_InfinityInDroppedSlot_NotDoubleCounted()
    {
        var (_, rejected) = TelemetryPreviousSamplesParser.Parse(
            ["Bad Name", "fps"],
            [new SharedClientTelemetry.Sample { Time = 10, Values = [double.PositiveInfinity, 60] }]);

        // Only the bad name itself counts; the infinity in its dropped slot is not counted again.
        rejected.Should().Be(1);
    }

    [Fact]
    public void TelemetryStartupParser_NameGrownPastLimitByScrubber_IncrementsCutNames()
    {
        // 127 '1' characters stay <= 128 before scrubbing, then expand when scrubbed into a longer token or string.
        var input = string.Join(" ", Enumerable.Repeat("1", 40)); // 79 chars; each "1" -> "<n>" (3 chars) = 159 chars > 128
        input.Length.Should().BeLessThanOrEqualTo(ClientTelemetryLimits.MaxStartupNameLength);

        var trace = TelemetryStartupParser.Parse(new SharedClientTelemetry.StartupTrace
        {
            Device = new SharedClientTelemetry.Device(),
            Name = "boot",
            DurationMs = 10,
            Frames = 1,
            Spans = [new SharedClientTelemetry.StartupSpan { ParentIndex = -1, Name = input, StartMs = 0, DurationMs = 5 }]
        });

        trace.CutNames.Should().Be(1);
        trace.Spans.Should().ContainSingle();
        trace.Spans[0].Name.Length.Should().Be(ClientTelemetryLimits.MaxStartupNameLength);
    }

    [Fact]
    public void TelemetrySummaryCalculator_OutOfOrderSamples_ComputesMaxDurationAndTimeOrderedGrowth()
    {
        var options = new ClientTelemetryStorageOptions();
        var buffer = TelemetrySessionBuffer.Empty(options, 0);
        buffer.Apply(new TelemetryBatch
        {
            Names = [new TelemetryMetricName(0, "mem", "bytes")],
            NameSlots = 1,
            Samples =
            [
                new TelemetrySample(200, [500d], false),
                new TelemetrySample(100, [100d], false)
            ]
        }, DateTime.UtcNow);

        var digest = TelemetrySummaryCalculator.Digest(buffer);

        digest.DurationMs.Should().Be(200);
        digest.Summary.Metrics.Should().ContainSingle().Which.Growth.Should().Be(400d);
    }

    [Fact]
    public void MatchMetricsBatchParser_NullArrayElements_ThrowsRejected()
    {
        var empty = new Dictionary<int, SharedMatchMetrics.MatchSeriesKind>();

        var nullSeries = () => MatchMetricsBatchParser.Parse(new SharedMatchMetrics.Batch
        {
            StreamId = Guid.NewGuid(),
            Seq = 1,
            Series = [null!]
        }, empty);

        var nullChunk = () => MatchMetricsBatchParser.Parse(new SharedMatchMetrics.Batch
        {
            StreamId = Guid.NewGuid(),
            Seq = 1,
            Chunks = [null!]
        }, empty);

        var nullEvent = () => MatchMetricsBatchParser.Parse(new SharedMatchMetrics.Batch
        {
            StreamId = Guid.NewGuid(),
            Seq = 1,
            Events = [null!]
        }, empty);

        var nullField = () => MatchMetricsBatchParser.Parse(new SharedMatchMetrics.Batch
        {
            StreamId = Guid.NewGuid(),
            Seq = 1,
            Events = [new SharedMatchMetrics.MatchEvent { Name = "e", Time = 0, AgeMs = 0, Fields = [null!] }]
        }, empty);

        nullSeries.Should().Throw<MatchMetricsRejectedException>();
        nullChunk.Should().Throw<MatchMetricsRejectedException>();
        nullEvent.Should().Throw<MatchMetricsRejectedException>();
        nullField.Should().Throw<MatchMetricsRejectedException>();
    }

    [Fact]
    public async Task MatchMetricsReader_InvalidStepOrAxis_ThrowsQueryException()
    {
        var reader = new MatchMetricsReader(Substitute.For<global::Common.Extensions.IDbSource>());

        var badStep = () => reader.GetPoints(Guid.NewGuid(), new MatchMetricPointsQuery
        {
            Step = (MatchMetricStep)0,
            Axis = MatchMetricAxis.Run
        });

        var badAxis = () => reader.GetPoints(Guid.NewGuid(), new MatchMetricPointsQuery
        {
            Step = MatchMetricStep.Second,
            Axis = (MatchMetricAxis)99
        });

        await badStep.Should().ThrowAsync<MatchMetricsQueryException>();
        await badAxis.Should().ThrowAsync<MatchMetricsQueryException>();
    }
}
