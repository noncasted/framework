using Cluster.Deploy;
using Common.Extensions;
using Infrastructure;
using Internal;
using Microsoft.Extensions.Logging;

namespace Cluster.Monitoring.Online;

// Runs on the coordinator, the one host of every deploy, for as long as it holds its deploy. Restores the days of the statistics, applies every change
// of ConnectedUsersLiveData (and the start of every hour, when the same users stay online) to the counter, and
// writes the changed days and the OnlineStatsLiveData at most once per flush delay.
public class OnlineTracker : ICoordinatorSetupCompleted
{
    public OnlineTracker(
        IDeploymentState<ConnectedUsersLiveData> connected,
        IDeploymentState<OnlineStatsLiveData> stats,
        IOnlineDaysStore store,
        IDeployContext deployContext,
        ILogger<OnlineTracker> logger)
        : this(connected, stats, store, deployContext, logger, TimeSpan.FromSeconds(5))
    {
    }

    public OnlineTracker(
        IDeploymentState<ConnectedUsersLiveData> connected,
        IDeploymentState<OnlineStatsLiveData> stats,
        IOnlineDaysStore store,
        IDeployContext deployContext,
        ILogger<OnlineTracker> logger,
        TimeSpan flushDelay)
    {
        _connected = connected;
        _stats = stats;
        _store = store;
        _deployContext = deployContext;
        _logger = logger;
        _flushDelay = flushDelay;
    }

    private static readonly TimeSpan _maxRetryDelay = TimeSpan.FromSeconds(30);

    private readonly TimeSpan _flushDelay;
    private readonly IDeployContext _deployContext;

    private readonly IDeploymentState<ConnectedUsersLiveData> _connected;
    private readonly IDeploymentState<OnlineStatsLiveData> _stats;
    private readonly IOnlineDaysStore _store;
    private readonly ILogger<OnlineTracker> _logger;

    // The View callbacks come from the deliveries of the channel, the hour ticks and the flush from the thread pool.
    private readonly object _lock = new();
    private OnlineCounter _counter = null!;
    private IReadOnlySet<Guid> _online = new HashSet<Guid>();
    private bool _flushScheduled;
    private bool _hasPendingApply;

    public async Task OnCoordinatorSetupCompleted(IReadOnlyLifetime serviceLifetime)
    {
        // The deploy epoch, not the service: a coordinator replaced by the one of a newer deploy leaves its deploy
        // (DeployHealthChecker), and its frozen online must not overwrite the days the new coordinator writes.
        var lifetime = _deployContext.DeployLifetime;
        var now = DateTime.UtcNow;
        var restored = await _store.Read(OnlineCounter.FirstKeptDay(now), OnlineCounter.DayOf(now));
        _counter = new OnlineCounter(restored);

        _connected.View(lifetime, data => {
            var online = data.AllUsers().Select(user => user.UserId).ToHashSet();
            Apply(lifetime, online);
        });

        HourTicks(lifetime).NoAwait();
    }

    private void Apply(IReadOnlyLifetime lifetime, IReadOnlySet<Guid>? online = null)
    {
        lock (_lock)
        {
            if (online != null)
                _online = online;

            _counter.Apply(_online, DateTime.UtcNow);
            _hasPendingApply = true;

            if (_flushScheduled == true)
                return;

            _flushScheduled = true;
        }

        Flush(lifetime).NoAwait();
    }

    private async Task HourTicks(IReadOnlyLifetime lifetime)
    {
        try
        {
            while (lifetime.IsTerminated == false)
            {
                var now = DateTime.UtcNow;
                var next = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc).AddHours(1);
                await Task.Delay(next - now + TimeSpan.FromSeconds(1), lifetime.Token);

                Apply(lifetime);
            }
        }
        catch (OperationCanceledException) when (lifetime.IsTerminated == true)
        {
            _logger.LogDebug("[OnlineTracker] Hour ticks stopped: the deploy epoch has ended");
        }
    }

    // The top of an unawaited task: serializes flushes and retries failed writes with bounded backoff.
    private async Task Flush(IReadOnlyLifetime lifetime)
    {
        var consecutiveFailures = 0;
        var released = false;

        try
        {
            while (lifetime.IsTerminated == false)
            {
                var delay = consecutiveFailures == 0
                    ? _flushDelay
                    : RetryDelay(consecutiveFailures);

                if (delay > TimeSpan.Zero)
                    await Task.Delay(delay, lifetime.Token);

                IReadOnlyList<OnlineDayState> changed;
                OnlineStatsLiveData summary;

                lock (_lock)
                {
                    _hasPendingApply = false;
                    changed = _counter.TakeChanged();
                    summary = _counter.Summary(DateTime.UtcNow);
                }

                try
                {
                    await _store.Write(changed);
                    await _stats.SetValue(summary);
                    consecutiveFailures = 0;
                }
                catch (OperationCanceledException) when (lifetime.IsTerminated == true)
                {
                    throw;
                }
                catch (Exception e)
                {
                    consecutiveFailures++;
                    _logger.LogError(e, "[OnlineTracker] Failed to write the online statistics (attempt {Attempt}), retrying",
                        consecutiveFailures);

                    lock (_lock)
                    {
                        _counter.MarkChanged(changed.Select(day => day.Day));
                        _hasPendingApply = true;
                    }

                    continue;
                }

                lock (_lock)
                {
                    if (_hasPendingApply == false)
                    {
                        _flushScheduled = false;
                        released = true;
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (lifetime.IsTerminated == true)
        {
            _logger.LogDebug("[OnlineTracker] Pending flush dropped: the deploy epoch has ended");
        }
        finally
        {
            // A new flush may have taken over since the idle transition.
            if (released == false)
            {
                lock (_lock)
                    _flushScheduled = false;
            }
        }
    }

    private TimeSpan RetryDelay(int attempt)
    {
        var baseDelay = _flushDelay > TimeSpan.Zero ? _flushDelay : TimeSpan.FromMilliseconds(50);
        var factor = 1 << Math.Min(attempt - 1, 5);
        var delay = TimeSpan.FromTicks(baseDelay.Ticks * factor);
        return delay > _maxRetryDelay ? _maxRetryDelay : delay;
    }
}
