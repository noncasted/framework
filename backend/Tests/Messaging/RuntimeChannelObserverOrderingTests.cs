using FluentAssertions;
using Infrastructure;
using Xunit;

namespace Framework.Tests.Messaging;

public class RuntimeChannelObserverOrderingTests
{
    [Fact]
    public async Task EndBuffering_DoesNotLetLiveSendOvertakeBufferedMessages()
    {
        var epoch = Guid.NewGuid();
        var delivered = new List<long>();
        var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var observer = new RuntimeChannelObserver(async payload =>
        {
            var seq = (long)payload;

            if (seq == 1)
            {
                firstEntered.TrySetResult();
                await releaseFirst.Task;
            }

            lock (delivered)
                delivered.Add(seq);
        });

        var firstSend = observer.Send(new SequencedMessage { Epoch = epoch, Sequence = 1, Payload = 1L });
        await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        observer.BeginBuffering();
        await observer.Send(new SequencedMessage { Epoch = epoch, Sequence = 2, Payload = 2L });

        // EndBuffering waits for _deliveryGate (held by seq 1); seq 3 arrives while seq 1 is still running.
        var endBuffering = observer.EndBuffering();
        await Task.Delay(20, TestContext.Current.CancellationToken);
        var liveSend = observer.Send(new SequencedMessage { Epoch = epoch, Sequence = 3, Payload = 3L });

        releaseFirst.TrySetResult();
        await Task.WhenAll(firstSend, endBuffering, liveSend);

        delivered.Should().Equal(1L, 2L, 3L);
        observer.LastSeenSequence.Should().Be(3);
    }

    [Fact]
    public async Task ResetLastSeen_InFlightSendFromPreviousEpoch_DoesNotOverwriteNewEpochSequence()
    {
        var oldEpoch = Guid.NewGuid();
        var newEpoch = Guid.NewGuid();
        var oldEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delivered = new List<string>();

        var observer = new RuntimeChannelObserver(async payload =>
        {
            var text = (string)payload;

            if (text == "old-50")
            {
                oldEntered.TrySetResult();
                await releaseOld.Task;
            }

            lock (delivered)
                delivered.Add(text);
        });

        var oldSend = observer.Send(new SequencedMessage { Epoch = oldEpoch, Sequence = 50, Payload = "old-50" });
        await oldEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        observer.ResetLastSeen(newEpoch, 0);
        releaseOld.TrySetResult();
        await oldSend;

        observer.LastSeenEpoch.Should().Be(newEpoch);
        observer.LastSeenSequence.Should().Be(0);

        await observer.Send(new SequencedMessage { Epoch = newEpoch, Sequence = 1, Payload = "new-1" });
        delivered.Should().Contain("new-1");
        observer.LastSeenSequence.Should().Be(1);
    }

    [Fact]
    public async Task Send_WhileBufferingExceedsLimit_DropsBufferAndThrows()
    {
        var epoch = Guid.NewGuid();
        var observer = new RuntimeChannelObserver(_ => Task.CompletedTask, () => 2);
        observer.BeginBuffering();

        await observer.Send(new SequencedMessage { Epoch = epoch, Sequence = 1, Payload = 1 });
        await observer.Send(new SequencedMessage { Epoch = epoch, Sequence = 2, Payload = 2 });

        var overflow = () => observer.Send(new SequencedMessage { Epoch = epoch, Sequence = 3, Payload = 3 });
        await overflow.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task WaitIdle_WhenHandlerHung_ThrowsTimeout()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var observer = new RuntimeChannelObserver(async _ =>
        {
            entered.TrySetResult();
            await release.Task;
        });

        var hung = observer.Send(new SequencedMessage { Epoch = Guid.NewGuid(), Sequence = 1, Payload = "hung" });

        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            var wait = () => observer.WaitIdle(TimeSpan.FromMilliseconds(50));
            await wait.Should().ThrowAsync<TimeoutException>();
        }
        finally
        {
            release.TrySetResult();
            await hung;
        }
    }
}
