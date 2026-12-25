using System;

namespace Global.Telemetry;

// Built by the game in its scope. BaseUrl: the prefix of /start, /batch, /end, /startup, a path of the server of the page on
// the web; outside the web an absolute url (a relative one fails every request there). TimeoutSeconds: one request.
// LinkIdleSeconds: below the server's IdleAfter (60 s), after which the link rotates to a new one.
public class TelemetryHttpOptions
{
    public TelemetryHttpOptions(string baseUrl = "/api/telemetry", float timeoutSeconds = 10f, float linkIdleSeconds = 50f)
    {
        if (string.IsNullOrEmpty(baseUrl) || baseUrl.EndsWith("/"))
            throw new ArgumentException("[Telemetry] The base url must be set, without a trailing slash", nameof(baseUrl));

        var timeoutMilliseconds = timeoutSeconds * 1000d;

        if (float.IsFinite(timeoutSeconds) == false || timeoutMilliseconds < 1d || timeoutMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(timeoutSeconds), timeoutSeconds, "[Telemetry] Must be finite and between 1 ms and int.MaxValue ms");

        if (float.IsFinite(linkIdleSeconds) == false || linkIdleSeconds <= 0f)
            throw new ArgumentOutOfRangeException(nameof(linkIdleSeconds), linkIdleSeconds, "[Telemetry] Must be finite and above zero");

        BaseUrl = baseUrl;
        TimeoutSeconds = timeoutSeconds;
        TimeoutMilliseconds = (int)timeoutMilliseconds;
        LinkIdleSeconds = linkIdleSeconds;
    }

    public string BaseUrl { get; }
    public float TimeoutSeconds { get; }
    public int TimeoutMilliseconds { get; }
    public float LinkIdleSeconds { get; }
}
