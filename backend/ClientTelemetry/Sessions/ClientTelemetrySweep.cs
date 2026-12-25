using Common.Extensions;
using Infrastructure;
using Internal;
using Microsoft.Extensions.Logging;

namespace Game.ClientTelemetry;

// Runs in every silo; a second visit of a session changes nothing. Nothing else would come to a session a crash left open.
public sealed class ClientTelemetrySweep : ILocalSetupCompleted
{
    public ClientTelemetrySweep(
        ITelemetrySessionCollection sessions,
        ITelemetryStartupCollection startups,
        IOrleans orleans,
        ClientTelemetryStorageOptions options,
        TelemetrySessionClock time,
        ILogger<ClientTelemetrySweep> logger)
    {
        _sessions = sessions;
        _startups = startups;
        _orleans = orleans;
        _options = options;
        _time = time;
        _logger = logger;
    }

    private readonly ITelemetrySessionCollection _sessions;
    private readonly ITelemetryStartupCollection _startups;
    private readonly IOrleans _orleans;
    private readonly ClientTelemetryStorageOptions _options;
    private readonly TelemetrySessionClock _time;
    private readonly ILogger<ClientTelemetrySweep> _logger;

    public Task OnLocalSetupCompleted(IReadOnlyLifetime lifetime)
    {
        Loop(lifetime).NoAwait();
        return Task.CompletedTask;
    }

    public async Task Run()
    {
        var expiredAt = _time.UtcNow - TimeSpan.FromDays(_options.RetentionDays);
        var sessionIds = new HashSet<Guid>();

        foreach (var (id, session) in _sessions.ToArray())
        {
            sessionIds.Add(id);

            if (session.Closed && session.ClosedAt > expiredAt)
                continue;

            await SweepSession(id);
        }

        // Also sweep stored rows that never entered the collection (e.g. a Start that stored its row and failed before Notify).
        foreach (var id in await UnknownStoredKeys<TelemetrySessionState>(sessionIds))
            await SweepSession(id);

        var startupIds = new HashSet<Guid>();

        foreach (var (id, startup) in _startups.ToArray())
        {
            startupIds.Add(id);

            // Non-final startups are swept even when fresh so a host that missed the final update refreshes on the next pass.
            if (startup.Final && startup.UpdatedAt > expiredAt)
                continue;

            await SweepStartup(id);
        }

        foreach (var id in await UnknownStoredKeys<TelemetryStartupState>(startupIds))
            await SweepStartup(id);
    }

    private async Task SweepSession(Guid id)
    {
        // The boundary of one session: the next ones and the next pass go on.
        try
        {
            await _orleans.GetGrain<IClientTelemetrySession>(id).Sweep();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "[ClientTelemetry] The sweep of the session {Session} failed", id);
        }
    }

    private async Task SweepStartup(Guid id)
    {
        // The boundary of one record, as above.
        try
        {
            await _orleans.GetGrain<IClientTelemetryStartup>(id).Sweep();
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "[ClientTelemetry] The sweep of the startup {Startup} failed", id);
        }
    }

    private async Task<List<Guid>> UnknownStoredKeys<TState>(HashSet<Guid> known) where TState : class
    {
        var unknown = new List<Guid>();
        var lifetime = new Lifetime();

        try
        {
            var info = _orleans.StateStorage.Registry.Get<TState>();

            await foreach (var key in _orleans.StateStorage.ReadAllKeys<Guid>(info, lifetime))
            {
                if (known.Contains(key) == false)
                    unknown.Add(key);
            }
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "[ClientTelemetry] Failed to scan stored keys for {State}", typeof(TState).Name);
        }
        finally
        {
            lifetime.Terminate();
        }

        return unknown;
    }

    private async Task Loop(IReadOnlyLifetime lifetime)
    {
        var delay = _options.SweepFirstDelay;

        while (lifetime.IsTerminated == false)
        {
            await Task.Delay(delay, lifetime.Token);
            await Run();
            delay = _options.SweepInterval;
        }
    }
}
