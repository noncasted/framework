using Common.Extensions;
using Microsoft.Extensions.Logging;

namespace Infrastructure;

// Shared resubscribe / cleanup lifecycle for transport listeners (queues, channels, pipes):
// serializes transport binds and unbinds through _bindOrder so a stale resubscribe cannot bind
// an observer after cleanup removed it.
public abstract class ResubscribingListener : IResubscribingListener
{
    protected ResubscribingListener(
        AdaptiveInterval interval,
        ILogger logger,
        SemaphoreSlim? bindOrder = null)
    {
        Logger = logger;
        _bindOrder = bindOrder ?? new SemaphoreSlim(1, 1);
        _failures = new ResubscribeFailures(interval, LogResubscribeFailure);
    }

    private readonly ResubscribeFailures _failures;
    private readonly SemaphoreSlim _bindOrder;

    private int _cleanupStarted;

    public ILogger Logger { get; }

    public AdaptiveInterval Interval => _failures.Interval;

    public async Task Resubscribe()
    {
        await _bindOrder.WaitAsync();

        try
        {
            if (Volatile.Read(ref _cleanupStarted) == 1)
                return;

            await BindTransport();
        }
        finally
        {
            _bindOrder.Release();
        }
    }

    public void RecordSuccess()
    {
        _failures.RecordSuccess();
    }

    public void RecordFailure(Exception e)
    {
        _failures.RecordFailure(e);
    }

    public void Cleanup()
    {
        if (Interlocked.Exchange(ref _cleanupStarted, 1) == 1)
            return;

        CleanupTransport().NoAwait();
    }

    protected abstract Task BindTransport();
    protected abstract Task UnbindTransport();
    protected abstract void DeleteObserverReference();
    protected abstract void LogResubscribeFailure(Exception e, int attempt);
    protected abstract void LogUnbindFailure(Exception e);
    protected abstract void LogDeleteReferenceFailure(Exception e);

    protected virtual void BeforeCleanupTransport()
    {
    }

    private async Task CleanupTransport()
    {
        BeforeCleanupTransport();

        await _bindOrder.WaitAsync();

        try
        {
            await UnbindTransport();
        }
        catch (Exception e)
        {
            LogUnbindFailure(e);
        }
        finally
        {
            _bindOrder.Release();
        }

        try
        {
            DeleteObserverReference();
        }
        catch (Exception e)
        {
            LogDeleteReferenceFailure(e);
        }
    }
}
