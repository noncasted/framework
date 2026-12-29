# Client telemetry (backend)

`backend/ClientTelemetry`, on by default and toggled on the Features page of the console. The game calls
`AddClientTelemetrySessions` on the silo, `AddClientTelemetry` on the meta gateway and `AddClientTelemetryReader` on the console (the
panel appears from it, no other registration), maps `MapClientTelemetryRead().RequireConsoleToken()` and keeps the commands of its
meta socket over `IClientTelemetryConnections.Of(session.Lifetime)`: `Start`, `Accept`, `End`, `AcceptStartup`; the id of the user
stays in the game. A client without the meta socket posts JSON: the game maps `MapClientTelemetryHttpIntake()` on its own group with its
authorization (`/start`, `/batch`, `/end`, `/startup`, `/crash`; a link id of the client is its socket, ended by `ClientTelemetryHttpOptions.IdleAfter`,
60 s, below `LostAfter`). A session holds the previous one its client did not close (`previous`, found back by `sessions?previousId=`);
warnings are counted apart from the errors (`warningCount`). The test host runs without a game: `--token <value>` (required), `--seed`, `--console <folder>` (`theme.css` and
`app.css` of a console of a game: its pages on this host), `--no-telemetry` (the console of a game without the telemetry).
`AddConsoleAspireDashboardTraces` or `AddConsoleVictoriaTraces` on the console (optional, [BACKEND_CONSOLE.md](BACKEND_CONSOLE.md) § Backend traces)
reads the `BackendTraceId` of a startup and draws it on the startup page; without it the page shows the id.

What the client sends: [CLIENT_TELEMETRY.md](CLIENT_TELEMETRY.md). The host and the end to end tests of the transport:
[BACKEND_CLIENT_TELEMETRY_TEST_HOST.md](BACKEND_CLIENT_TELEMETRY_TEST_HOST.md).

## Cohorts

`GET /api/client-telemetry/cohorts` aggregates stored sessions and startup traces in memory by `(buildVersion, deviceTier)` so
production digests can compare builds without pulling raw sessions over the wire. Filters run over all retained
records. The limit caps the resulting groups even when more than 5,000 records contribute.

- **Query parameters** (400 on invalid values):
  - `builds`: optional comma-separated list of exact build versions (`?builds=1.2.0,1.3.0`; empty entries are rejected).
  - `tier`: optional device tier filter (`low-mobile`, `mid-mobile`, `high-mobile`, `desktop`, `unknown`).
  - `sinceHours`: optional lookback window in hours (`1`..`8760`), filtering sessions by `startedAt` and startups by `receivedAt`.
  - `limit`: optional maximum number of cohort groups (`1`..`5000`, default `100`).
- **Device tiers**: desktop OS/platform (`Windows`, `macOS`, `Linux`, `ChromeOS`, `steam`) -> `desktop`; mobile OS/platform (`Android`, `iOS`, `iPadOS`) classified by `memoryClass` (`<= 2` GB `low-mobile`, `<= 4` GB `mid-mobile`, `> 4` GB `high-mobile`), or by `cores` (`<= 4` / `<= 6` / `> 6`) when `memoryClass` is absent, defaulting to `mid-mobile`; unrecognized devices -> `unknown`.
- **Response JSON** (camelCase):

```json
{
  "generatedUtc": "2026-12-25T10:00:00Z",
  "sinceHours": 24,
  "builds": ["1.2.0", "1.3.0"],
  "groups": [
    {
      "buildVersion": "1.3.0",
      "deviceTier": "low-mobile",
      "sessionCount": 12,
      "startupCount": 10,
      "bootP50Ms": 4200,
      "bootP95Ms": 6800,
      "frameP95Ms": 28.5,
      "freezeRate": 0.083,
      "peakHeapMb": 148.0,
      "heapGrowthMbPerMin": 1.25,
      "errorRate": 0.167,
      "sampleGpuModels": ["Adreno (TM) 610", "Mali-G57"]
    }
  ]
}
```

Percentiles use nearest rank; boot percentiles use only `final` startup traces; `frameP95Ms`, `freezeRate`, `peakHeapMb`, `heapGrowthMbPerMin`, and `errorRate` are computed over closed sessions with a digest (`null` when absent).
