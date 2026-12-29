using FluentAssertions;
using Framework.Tests.Fixtures;
using Framework.Tests.Grains;
using Infrastructure;
using Infrastructure.State;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Framework.Tests.State;

public class TransactionLoadTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateReadAfterRollback_CannotOverwriteANewOwner(bool eventSourced)
    {
        var handler = new GrainTransactionHandler(Substitute.For<ITransactionConfig>(), NullLogger<GrainTransactionHandler>.Instance);
        var context = Substitute.For<IGrainContext>();
        context.GrainId.Returns(GrainId.Create(GrainType.Create("test"), GrainIdKeyExtensions.CreateGuidKey(Guid.NewGuid())));
        context.GetComponent<IGrainTransactionHandler>().Returns(handler);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registry = TestStates.CreateRegistry();
        var storage = Substitute.For<IStateStorage>();
        storage.Registry.Returns(registry);
        storage.Read<SimpleTestState>(Arg.Any<StateIdentity>()).Returns(
            _ => Delayed(new SimpleTestState()), _ => Task.FromResult(SimpleTestState.Of(2)));
        var events = Substitute.For<IEventStorage>();
        var latest = new EventTestAggregate();
        latest.Apply(new CounterIncremented { Amount = 2 });
        events.Read<EventTestAggregate>(Arg.Any<string>()).Returns(
            _ => Delayed(new EventTestAggregate()), _ => Task.FromResult(latest));
        var direct = new State<SimpleTestState>(storage, context);
        var aggregate = new EventState<EventTestAggregate>(events, context, registry, new JsonTestSerializer());

        try
        {
            await handler.Join(first);
            TransactionContextProvider.SetCurrent(new TransactionContext { Id = first });
            var stale = Load();
            stale.IsCompleted.Should().BeFalse();
            await handler.OnFailure(first);
            await handler.Join(second);
            TransactionContextProvider.SetCurrent(new TransactionContext { Id = second });
            await Load();
            resume.SetResult();
            await FluentActions.Awaiting(() => stale).Should().ThrowAsync<InvalidOperationException>();
            (eventSourced ? aggregate.Value.Counter : direct.Value.Counter).Should().Be(2);
            await handler.OnSuccess(second);
        }
        finally
        {
            resume.TrySetResult();
            TransactionContextProvider.Clear();
        }

        Task Load() => eventSourced ? aggregate.Load() : direct.Read();

        async Task<T> Delayed<T>(T value)
        {
            await resume.Task;
            return value;
        }
    }
}
