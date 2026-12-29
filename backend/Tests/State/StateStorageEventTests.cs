using Internal;
using FluentAssertions;
using Infrastructure.State;
using Marten;
using Framework.Tests.Fixtures;
using Framework.Tests.Grains;
using Xunit;

namespace Framework.Tests.State;

[Collection(nameof(OrleansIntegrationCollection))]
public class StateStorageEventTests
    (OrleansTestClusterFixture fixture) : IntegrationTestBase<OrleansTestClusterFixture>(fixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MixedDelete_UsesCallerTransaction(bool commit)
    {
        var storage = GetSiloService<IStateStorage>();
        var events = GetSiloService<IEventStorage>();
        var id = Guid.NewGuid();
        var direct = Identity<SimpleTestState>();
        var aggregate = Identity<EventTestAggregate>();
        var stream = $"event_test:{id:D}";
        await storage.Write(direct, SimpleTestState.Of(19));
        await events.Append(stream, new CounterIncremented { Amount = 7 });

        var token = TestContext.Current.CancellationToken;
        await using var connection = await Database.DataSource.OpenConnectionAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(token);
        await storage.Delete(new StateDeleteRequest { Identities = [direct, aggregate], Transaction = transaction });
        if (commit)
            await transaction.CommitAsync(token);
        else
            await transaction.RollbackAsync(token);

        (await storage.Read<SimpleTestState>(direct)).Counter.Should().Be(commit ? 0 : 19);
        (await storage.Read<EventTestAggregate>(aggregate)).Counter.Should().Be(commit ? 0 : 7);
        await using var session = GetSiloService<IDocumentStore>().QuerySession();
        (await session.Events.FetchStreamAsync(stream, token: token)).Should().HaveCount(commit ? 0 : 1);

        StateIdentity Identity<T>() where T : IStateValue
        {
            var info = storage.Registry.Get<T>();
            return new StateIdentity { Key = id, Type = info.Name, TableName = info.TableName, Extension = null };
        }
    }

    [Fact]
    public async Task ReadBatch_EventState_ReturnsAggregates()
    {
        var storage = GetSiloService<IStateStorage>();
        var eventStorage = GetSiloService<IEventStorage>();
        var id = Guid.NewGuid();
        var streamId = $"event_test:{id:D}";

        await eventStorage.Append(streamId, new CounterIncremented { Amount = 42 });

        var stateInfo = storage.Registry.Get<EventTestAggregate>();
        var identity = new StateIdentity
        {
            Key = id,
            Type = stateInfo.Name,
            TableName = stateInfo.TableName,
            Extension = null
        };

        var result = await storage.ReadBatch<Guid, EventTestAggregate>([identity]);

        result.Should().ContainKey(id);
        result[id].Counter.Should().Be(42);
    }

    [Fact]
    public async Task Delete_EventState_RemovesStream()
    {
        var storage = GetSiloService<IStateStorage>();
        var eventStorage = GetSiloService<IEventStorage>();
        var store = GetSiloService<IDocumentStore>();
        var id = Guid.NewGuid();
        var streamId = $"event_test:{id:D}";

        await eventStorage.Append(streamId, new CounterIncremented { Amount = 7 });

        var stateInfo = storage.Registry.Get<EventTestAggregate>();
        var identity = new StateIdentity
        {
            Key = id,
            Type = stateInfo.Name,
            TableName = stateInfo.TableName,
            Extension = null
        };

        await storage.Delete(identity);

        var events = await store.QuerySession().Events.FetchStreamAsync(streamId, token: TestContext.Current.CancellationToken);
        events.Should().BeEmpty();
    }

    [Fact]
    public async Task ReadAll_EventState_ReturnsAggregates()
    {
        var storage = GetSiloService<IStateStorage>();
        var eventStorage = GetSiloService<IEventStorage>();
        var id = Guid.NewGuid();
        var streamId = $"event_test:{id:D}";

        await eventStorage.Append(streamId, new CounterIncremented { Amount = 99 });

        var lifetime = new Lifetime();
        var results = new List<(Guid, EventTestAggregate)>();

        await foreach (var item in storage.ReadAll<Guid, EventTestAggregate>(lifetime))
        {
            results.Add(item);
        }

        lifetime.Terminate();

        results.Should().Contain(r => r.Item1 == id && r.Item2.Counter == 99);
    }

    [Fact]
    public async Task Write_EventState_ThrowsNotSupported()
    {
        var storage = GetSiloService<IStateStorage>();
        var stateInfo = storage.Registry.Get<EventTestAggregate>();
        var identity = new StateIdentity
        {
            Key = Guid.NewGuid(),
            Type = stateInfo.Name,
            TableName = stateInfo.TableName,
            Extension = null
        };

        var act = () => storage.Write(new StateWriteRequest
        {
            Records = new Dictionary<StateIdentity, IStateValue>
            {
                { identity, new EventTestAggregate() }
            }
        });

        await act.Should().ThrowAsync<NotSupportedException>();
    }
}
