using System.Collections.Concurrent;

namespace Framework.Tests.Grains;

// Holds a call of a test grain until the test releases it. The cluster of the tests lives in this process, so the
// grain finds the gate by its id.
public sealed class TestGate : IDisposable
{
    private static readonly ConcurrentDictionary<Guid, TestGate> _gates = new();
    private static readonly TimeSpan _defaultTimeout = TimeSpan.FromSeconds(15);

    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Guid Id { get; } = Guid.NewGuid();
    public Task Entered => _entered.Task;

    public static TestGate Create()
    {
        var gate = new TestGate();
        _gates[gate.Id] = gate;
        return gate;
    }

    public static Task EnterAndWait(Guid id)
    {
        var gate = _gates[id];
        gate._entered.TrySetResult();
        return gate._released.Task;
    }

    public Task WaitEntered(TimeSpan? timeout = null, CancellationToken cancellation = default)
    {
        return _entered.Task.WaitAsync(timeout ?? _defaultTimeout, cancellation);
    }

    public void Release()
    {
        _released.TrySetResult();
        _gates.TryRemove(Id, out _);
    }

    public void Dispose()
    {
        Release();
    }
}
