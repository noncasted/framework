using Internal;

namespace Infrastructure.Execution;

// One execution loop owns the slots. Configuration changes wake a waiter just as a completed task does.
internal sealed class TaskExecutionSlots
{
    public TaskExecutionSlots(ITaskBalancerConfig config, IReadOnlyLifetime lifetime)
    {
        _config = config;
        config.Advise(lifetime, _ =>
        {
            lock (_gate)
                SignalSlotLocked();
        });
    }

    private readonly ITaskBalancerConfig _config;
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _slotAvailable = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _activeCount;
    private bool _draining;

    public Task Drain(out int remaining)
    {
        lock (_gate)
        {
            _draining = true;
            remaining = _activeCount;
            return remaining > 0 ? _drained.Task : Task.CompletedTask;
        }
    }

    public async Task Acquire(CancellationToken token)
    {
        while (true)
        {
            Task wait;

            lock (_gate)
            {
                var limit = Math.Max(1, _config.Value.ConcurrentTasks);

                if (_activeCount < limit)
                {
                    _activeCount++;
                    return;
                }

                wait = _slotAvailable.Task;
            }

            await wait.WaitAsync(token);
        }
    }

    public void Release()
    {
        lock (_gate)
        {
            _activeCount--;
            SignalSlotLocked();

            if (_activeCount == 0 && _draining)
                _drained.TrySetResult();
        }
    }

    private void SignalSlotLocked()
    {
        var previous = _slotAvailable;
        _slotAvailable = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }

    public int GetFreeSlots()
    {
        lock (_gate)
            return Math.Max(0, Math.Max(1, _config.Value.ConcurrentTasks) - _activeCount);
    }
}
