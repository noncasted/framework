using System;
using Cysharp.Threading.Tasks;
using Internal;
using UnityEngine;

namespace Global.Telemetry;

// The telemetry as JSON requests over HTTP (TelemetryHttpMessages). The boundary of the failures of the network: a request that
// gets no answer becomes Failed here, with a warning, and the link is replaced: the server may have taken the request or not,
// so the old link counts as a lost socket (its session closes as lost when the server stops hearing it). After LinkIdleSeconds
// without a successful request, the link rotates too so we never reuse a link the server has already expired. Nothing is queued
// or repeated; the timeout is the one of ITelemetryHttp.
public class TelemetryHttpTransport : ITelemetryTransport
{
    public TelemetryHttpTransport(
        ITelemetryHttp http,
        TelemetryHttpOptions options,
        ITelemetryTicks ticks,
        ILog<TelemetryHttpTransport> log)
    {
        _http = http;
        _ticks = ticks;
        _log = log;
        _linkIdleMs = options.LinkIdleSeconds * 1000d;
    }

    private readonly ITelemetryHttp _http;
    private readonly ITelemetryTicks _ticks;
    private readonly ILog _log;
    private readonly double _linkIdleMs;

    private TelemetryHttpLink _link = new();
    private double _lastActivityMs;
    private bool _hasActivity;

    public object Link => ActiveLink();

    public async UniTask<TelemetrySessionAnswer> Start(TelemetrySessionStart start)
    {
        var link = ActiveLink();
        var answer = await Request<TelemetryHttpSessionStarted>("/start", TelemetryHttpMessages.ToSessionStart(link.Id, start));

        if (answer == null)
            return TelemetrySessionAnswer.Refused(TelemetrySendOutcome.Failed);

        return answer.enabled
            ? TelemetrySessionAnswer.Accepted(Guid.Parse(answer.sessionId))
            : TelemetrySessionAnswer.Refused(TelemetrySendOutcome.Disabled);
    }

    public async UniTask<TelemetrySendOutcome> Send(Guid sessionId, TelemetryBatch batch)
    {
        var link = ActiveLink();
        var answer = await Request<TelemetryHttpBatchResult>("/batch", TelemetryHttpMessages.ToBatch(link.Id, sessionId, batch));

        if (answer == null)
            return TelemetrySendOutcome.Failed;

        return answer.enabled ? TelemetrySendOutcome.Accepted : TelemetrySendOutcome.Disabled;
    }

    // A failure here has nobody to tell: the link is replaced, the server closes the session of the old one.
    public async UniTask End(Guid sessionId)
    {
        var link = ActiveLink();
        var (ok, body) = await Post("/end", TelemetryHttpMessages.ToSessionEnd(link.Id, sessionId));

        if (ok == false)
            return;

        if (TelemetryHttpJsonValidator.IsEmptyObject(body) == false)
            throw new FormatException($"[Telemetry] /end returned unexpected body: '{body}'");
    }

    public async UniTask<TelemetryStartupAnswer> SendStartup(TelemetryStartupTrace trace)
    {
        var link = ActiveLink();
        var answer = await Request<TelemetryHttpStartupResult>("/startup", TelemetryHttpMessages.ToStartupTrace(link.Id, trace));

        if (answer == null)
            return new TelemetryStartupAnswer(TelemetrySendOutcome.Failed, Guid.Empty);

        return answer.enabled
            ? new TelemetryStartupAnswer(TelemetrySendOutcome.Accepted, Guid.Parse(answer.startupId))
            : new TelemetryStartupAnswer(TelemetrySendOutcome.Disabled, Guid.Empty);
    }

    private TelemetryHttpLink ActiveLink()
    {
        if (_hasActivity && _ticks.NowMs - _lastActivityMs >= _linkIdleMs)
            RotateLink();

        return _link;
    }

    private void RotateLink()
    {
        _link = new TelemetryHttpLink();
        _hasActivity = false;
    }

    private async UniTask<(bool Ok, string Body)> Post(string path, object message)
    {
        var sentAt = _ticks.NowMs;

        try
        {
            var body = await _http.Post(path, JsonUtility.ToJson(message));
            _lastActivityMs = sentAt;
            _hasActivity = true;
            return (true, body);
        }
        catch (TelemetryHttpException exception)
        {
            _log.Warning("{Path} failed: {Message}", path, exception.Message);
            RotateLink();
            return (false, null);
        }
    }

    // Null: no answer. An answer that is not the JSON of the contract is a bug and goes up to the session, which writes its line.
    private async UniTask<T> Request<T>(string path, object message) where T : class
    {
        var (ok, body) = await Post(path, message);

        if (ok == false)
            return null;

        if (string.IsNullOrWhiteSpace(body))
            throw new FormatException($"[Telemetry] {path} returned an empty response");

        if (TelemetryHttpJsonValidator.HasBooleanEnabled(body) == false)
            throw new FormatException($"[Telemetry] {path} response is missing boolean 'enabled': '{body}'");

        T parsed;

        try
        {
            parsed = JsonUtility.FromJson<T>(body);
        }
        catch (ArgumentException exception)
        {
            throw new FormatException($"[Telemetry] {path} returned invalid JSON", exception);
        }

        if (parsed == null)
            throw new FormatException($"[Telemetry] {path} returned null JSON");

        return parsed;
    }
}
