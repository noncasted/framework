using FluentAssertions;
using MemoryPack;
using Shared;
using Xunit;

namespace Framework.Tests.Protocol;

// Explicit round-trip coverage for modernized required/init messages across envelopes, errors, and nested payloads,
// including absent optional values (null / default) and explicit zero values.
public class MessageRoundTripTests
{
    [Fact]
    public void ClientAndServerEnvelopes_RoundTrip_IncludingZeroRequestId()
    {
        var ping = new SharedSessionLatency.Ping { Id = 0 };
        var pong = new SharedSessionLatency.Pong { Id = 0 };

        var clientRequest = RoundTrip<IMessageFromClient>(new RequestMessageFromClient { RequestId = 0, Context = ping });
        clientRequest.Should().BeOfType<RequestMessageFromClient>().Which.RequestId.Should().Be(0);
        ((RequestMessageFromClient)clientRequest).Context.Should().BeOfType<SharedSessionLatency.Ping>().Which.Id.Should().Be(0);

        var serverRequest = RoundTrip<IMessageFromServer>(new RequestMessageFromServer { RequestId = 0, Context = ping });
        serverRequest.Should().BeOfType<RequestMessageFromServer>().Which.RequestId.Should().Be(0);

        var clientResponse = RoundTrip<IMessageFromClient>(new ResponseMessageFromClient { RequestId = 0, Context = pong });
        clientResponse.Should().BeOfType<ResponseMessageFromClient>().Which.RequestId.Should().Be(0);

        var serverResponse = RoundTrip<IMessageFromServer>(new ResponseMessageFromServer { RequestId = 0, Context = pong });
        serverResponse.Should().BeOfType<ResponseMessageFromServer>().Which.RequestId.Should().Be(0);

        var clientOneWay = RoundTrip<IMessageFromClient>(new OneWayMessageFromClient { Context = ping });
        clientOneWay.Should().BeOfType<OneWayMessageFromClient>().Which.Context.Should().BeOfType<SharedSessionLatency.Ping>();

        var serverOneWay = RoundTrip<IMessageFromServer>(new OneWayMessageFromServer { Context = pong });
        serverOneWay.Should().BeOfType<OneWayMessageFromServer>().Which.Context.Should().BeOfType<SharedSessionLatency.Pong>();
    }

    [Fact]
    public void ErrorAndEmptyResponses_RoundTrip_PreservingAbsenceSemantics()
    {
        var ok = RoundTrip<INetworkContext>(EmptyResponse.Ok).Should().BeOfType<EmptyResponse>().Subject;
        ok.HasError.Should().BeFalse();
        ok.Message.Should().BeNull();

        var failed = RoundTrip<INetworkContext>(EmptyResponse.Failed).Should().BeOfType<EmptyResponse>().Subject;
        failed.HasError.Should().BeTrue();
        failed.Message.Should().BeNull();

        var failedWithReason = RoundTrip<INetworkContext>(EmptyResponse.Fail("denied")).Should().BeOfType<EmptyResponse>().Subject;
        failedWithReason.HasError.Should().BeTrue();
        failedWithReason.Message.Should().Be("denied");

        var error = RoundTrip<INetworkContext>(new ErrorResponse { Code = Shared.ErrorCode.Forbidden, Message = "blocked" })
            .Should().BeOfType<ErrorResponse>().Subject;
        error.Code.Should().Be(Shared.ErrorCode.Forbidden);
        error.Message.Should().Be("blocked");
    }

    [Fact]
    public void SessionRequestsAndLobbies_RoundTrip_WithAbsentOptionalAndZeroValues()
    {
        var refused = RoundTrip<INetworkContext>(new SharedSessionRequests.Result { Status = SharedSessionRequests.EntryStatus.NotFound })
            .Should().BeOfType<SharedSessionRequests.Result>().Subject;
        refused.Status.Should().Be(SharedSessionRequests.EntryStatus.NotFound);
        refused.ServerUrl.Should().BeEmpty();
        refused.SessionId.Should().Be(Guid.Empty);
        refused.Code.Should().BeEmpty();
        refused.Ticket.Should().BeEmpty();
        refused.IsLobby.Should().BeFalse();

        var search = RoundTrip<INetworkContext>(new SharedSessionRequests.Search())
            .Should().BeOfType<SharedSessionRequests.Search>().Subject;
        search.Queue.Should().Be(0);

        var emptyList = RoundTrip<INetworkContext>(new SharedLobbies.List())
            .Should().BeOfType<SharedLobbies.List>().Subject;
        emptyList.Entries.Should().BeEmpty();

        var lobbyState = RoundTrip(new LobbyState());
        lobbyState.Code.Should().BeEmpty();
        lobbyState.OwnerIndex.Should().Be(0);
        lobbyState.IsRunning.Should().BeFalse();
        lobbyState.IsRunOver.Should().BeFalse();
    }

    [Fact]
    public void TelemetryNestedPayloads_RoundTrip_WithAbsentOptionalsAndZeroValues()
    {
        var start = new SharedClientTelemetry.SessionStart
        {
            Device = new SharedClientTelemetry.Device(),
            Previous = new SharedClientTelemetry.PreviousSession
            {
                SessionId = Guid.Empty,
                Marks =
                [
                    new SharedClientTelemetry.Mark { Time = 0, Name = "zero.duration", DurationMs = 0 },
                    new SharedClientTelemetry.Mark { Time = 10, Name = "absent.duration" }
                ]
            }
        };

        var copy = RoundTrip<INetworkContext>(start).Should().BeOfType<SharedClientTelemetry.SessionStart>().Subject;
        copy.Tags.Should().BeNull();
        copy.StartupId.Should().Be(Guid.Empty);
        copy.Device.Platform.Should().BeNull();
        copy.Device.Cores.Should().Be(0);
        copy.Previous.Should().NotBeNull();
        copy.Previous.SessionId.Should().Be(Guid.Empty);
        copy.Previous.SampleNames.Should().BeNull();
        copy.Previous.Samples.Should().BeNull();
        copy.Previous.Marks[0].Detail.Should().BeNull();
        copy.Previous.Marks[0].DurationMs.Should().Be(0);
        copy.Previous.Marks[1].DurationMs.Should().BeNull();
    }

    [Fact]
    public void MatchMetricsAndSessionNestedPayloads_RoundTrip_WithAbsentOptionalsAndZeroValues()
    {
        var batch = new SharedMatchMetrics.Batch
        {
            StreamId = Guid.Empty,
            Seq = 0,
            Series = [new SharedMatchMetrics.MatchSeriesDecl { Slot = 0, Name = "s", Kind = SharedMatchMetrics.MatchSeriesKind.Counter }],
            Chunks = [new SharedMatchMetrics.MatchChunk { Slot = 0, Start = 0, AgeMs = 0, Values = [0f] }],
            Events =
            [
                new SharedMatchMetrics.MatchEvent
                {
                    Name = "ev",
                    Time = 0f,
                    AgeMs = 0,
                    Fields =
                    [
                        new SharedMatchMetrics.MatchEventField { Key = "num", Number = 0 },
                        new SharedMatchMetrics.MatchEventField { Key = "txt", Text = "ok" }
                    ]
                }
            ]
        };

        var batchCopy = RoundTrip<INetworkContext>(batch).Should().BeOfType<SharedMatchMetrics.Batch>().Subject;
        batchCopy.Seq.Should().Be(0);
        batchCopy.Series[0].TagKeys.Should().BeNull();
        batchCopy.Series[0].TagValues.Should().BeNull();
        batchCopy.Events[0].Fields[0].Number.Should().Be(0);
        batchCopy.Events[0].Fields[0].Text.Should().BeNull();
        batchCopy.Events[0].Fields[1].Text.Should().Be("ok");

        var entityRequest = new SharedSessionEntity.CreateRequest
        {
            Id = 0,
            Properties = [new SharedSessionObject.PropertyUpdate { PropertyId = 0, Value = [] }],
            Payload = new TestEntityPayload { Kind = 0 }
        };

        var entityCopy = RoundTrip<INetworkContext>(entityRequest).Should().BeOfType<SharedSessionEntity.CreateRequest>().Subject;
        entityCopy.Id.Should().Be(0);
        entityCopy.Properties.Should().ContainSingle();
        entityCopy.Properties[0].ObjectId.Should().Be(0);
        entityCopy.Properties[0].Version.Should().Be(0);
        entityCopy.Payload.Should().BeOfType<TestEntityPayload>().Which.Kind.Should().Be(0);
    }

    private static T RoundTrip<T>(T value)
    {
        var bytes = MemoryPackSerializer.Serialize(value);
        return MemoryPackSerializer.Deserialize<T>(bytes)!;
    }
}
