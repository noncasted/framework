# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

### 1. Check ASP.NET Core validation on .NET 10 hosts

Who: games with a .NET 10 backend.

Search: `git grep -nE 'dotnet/aspnet:|RuntimeFrameworkVersion|Microsoft.Extensions.Validation' -- '*Dockerfile*' '*.csproj' '*.props'`

Do: the console now pins `Microsoft.Extensions.Validation` 10.0.16. Remove duplicate package pins from the game.
Check `dotnet --list-runtimes` in framework-dependent hosts and update ASP.NET Core 10.0.0–10.0.15 to 10.0.16
or a later patch. Rebuild self-contained hosts with a patched runtime and redeploy affected hosts.
See [Microsoft's advisory](https://github.com/advisories/GHSA-rqwp-67g9-2w53).

### 2. Check incoming message handlers

Games with a custom backend WebSocket gateway should run `git grep -nE 'IConnectionReader|[.](Requests|OneWay)[.]Advise' -- 'backend/*.cs'`.
Before `Connection.Run`, subscribe to each message kind the client sends. An unhandled kind now closes the connection with a protocol error. A request-only gateway can keep its single handler if clients only send requests.

### 3. Check lobby match factories

Games with lobby hosting should run `git grep -nE 'ILobbyMatches|new LobbyMatch\b' -- 'backend/*.cs'`.
Return a non-empty `LobbyMatch.SessionId` from `ILobbyMatches.Create`, including in test doubles. An empty id fails the start and resets the countdown.

### 4. Send each match metrics query key once

Callers of the HTTP API should run `git grep -nE '/api/match-metrics|groupBy='`.
Send one value per key. Replace `groupBy=user&groupBy=source` with `groupBy=user,source`. A repeated key returns HTTP 400.

### 5. Initialize playtest tool parameters at construction

Editor code that constructs playtest parameters should run `git grep -nE 'Playtest(Act|Capture|Snapshot|Time)Tool' -- 'client/*.cs'`.
Move post-construction assignments into object initializers, for example `new PlaytestTimeTool.Parameters { action = "step", frames = 1 }`. MCP and CLI arguments stay the same.

### 6. Await platform saves and check custom Reddit responses

Games using save adapters directly or serving their own Reddit saves should run `git grep -nE 'new (CrazyGamesSaves|ItchSaves|RedditSaves)|RedditPaths.Saves|/api/saves' -- '*.cs' '*.ts' '*.js'`.
Await `Load()` once before `Get` or `Save`. Discard a failed adapter. The standard `await builder.AddSaves(...)` handles loading. Return a JSON object with the single string field `json` from GET saves. Send `{"json":""}` for no progress.
