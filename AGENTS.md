# Framework

Shared base of the game projects (mines-leader, peace-data-reborn, pixel-swarm, ...): common reactive primitives,
client core, modules, platforms, forked Unity packages, shared protocol and backend infrastructure.

Every project consumes this repository as a git submodule at `<project>/tools/framework`:
- Unity: `client/Packages/manifest.json` -> `"file:../../tools/framework/client/..."`
- backend: `ProjectReference` -> `../tools/framework/backend/...` (relative to the csproj)
- shared, common: `ProjectReference` / UPM `file:` -> `tools/framework/shared`, `tools/framework/common`

## Layout

```
common/                 reactive primitives of both sides: lifetimes, event sources, viewable properties and collections
                        (assembly Framework.Common, namespace Internal, no Unity); Tests~/ holds its xunit tests
shared/                 protocol and types used by both the Unity client and the backend: Protocol/, Session/, Lobbies/,
                        Matchmaking/, ClientTelemetry/
client/
  core/                 DI container (+ ContainerGenerator), scopes, content bundles, catalogues, the Unity side of the reactive
                        primitives (GameObjectLifetime, UniTask waits, Lifetime Graph), editor tools
  flow/                 base of game loop, loaders and mocks (concrete mocks and the startup scene stay in the project)
  modules/              optional modules: publish, network, browser, audio, animations, cameras, inputs, backend, ui,
                        localization, settings, lobbies, telemetry, ...
  platforms/            platform implementations of modules/publish: web, website, itch, telegram, steam
  packages/             forks of third-party packages (render pipelines, uGUI, web stripping tool, UniTask, MemoryPack,
                        unity-mcp), see FORK.md in each; no Addressables since 0.8
  measurements/         the size of the WebGL build per Unity version and stripping variant: README.md, RESULTS.md, ANALYSIS.md
  project/              Unity project for browsing and compiling the framework without a game. It loads the framework
                        and forks as local packages. Open client/project in Unity, then client/project/Rider/framework-all.slnx
                        in Rider for the backend and Unity together. Library and generated solutions and projects stay local.
                        To generate from the repository root, run .claude/skills/control/control unity -- "$UNITY"
                        -batchmode -projectPath client/project
                        -executeMethod Internal.Editor.FrameworkSolution.Generate -quit
backend/
  Common/ Infrastructure/ Cluster/ Console/
  Session/              real-time game sessions (assembly Framework.Session, namespace Game.Session)
  Hosting/              the sessions of a game server and the requests of the meta to it: sessions collection, lobby
                        sessions and codes, lobby service, session requester (assembly Framework.Hosting, namespaces
                        Game.Hosting.Collection below Game.Lobbies below Game.Hosting)
  ClientTelemetry/      telemetry of the clients: sessions and startup traces over the meta socket, storage, read API (namespace
                        Game.ClientTelemetry; rules in Contract/CONTRACT.md; the panel is in Console/Infrastructure/ClientTelemetry)
  ClientTelemetry.TestHost/  the same without a game: Kestrel, a silo, its own PostgreSQL container
  MatchMetrics/         what a game writes about a match: storage, read API (MATCH_METRICS.md; rules in Contract/CONTRACT.md)
  measurements/         the memory of the backends on the Coolify hosts and in local Release runs: README.md, RESULTS.md,
                        the read-only snapshot, the local run of a game, the tables
deploy/                 registry.json: where each project is deployed; observability/: the logs and traces stack of the VPS
.claude/docs/           docs of the patterns shared by the games (INDEX.md: principles, keyword table)
.claude/skills/         skills shared by the games, linked from `.claude/skills` of each project
.agents/               links to the shared docs and skills
tools/scripts/          scripts shared by the projects; deploy/: `prod`, the deploy registry and the production logs and traces
                        over ssh (skill backend-logs); web-bench/: the headless stand and the devices of the web client
                        (skill device-lab; thermal/ the heat of a device and its cooldown); webgl-cut/: symbol-aware profile-guided
                        WASM cutting, lossless global-metadata.dat repacking and parallel browser verification (skill webgl-cut);
                        lightbox/: the media viewer and picker for desktop and terminal agents, `lightbox-show` and `lightbox-pick`
                        (skill visualize), linked into ~/.local/bin by its install.sh; merge-check/: the work of Claude Code
                        sessions not in main of any repository, its skill and hooks (global, installed by its install.sh)
releases/               releases: X.Y.Z.md with the steps a game takes to update, unreleased.md, README.md (format, versions)
Directory.Packages.props  package versions of the dotnet projects; the `Directory.Packages.props` of a project imports it
```

## Rules

1. **No project code here.** Nothing in the framework references a game assembly, a game namespace, game assets or
   game paths. A project plugs in through interfaces, registration extensions and settings assets. Generated
   content (catalogues, `ContainerGraph.AssetMap.cs`, local storage keys, options assets) is written into the project.
2. **Modules are optional.** `core` knows nothing about modules; a module depends on `core` (and on other modules only
   when unavoidable). A project includes only the modules it lists in its manifest.
3. **Forks keep their history readable.** Each forked package starts with a pristine upstream commit; every local
   change is a separate commit with the reason, and `FORK.md` lists the patches. To update a fork: commit the new
   pristine version, then reapply the patch commits.
4. **Built artifacts next to their sources.** Code built outside Unity (ContainerGenerator, trimmed MemoryPack, native
   editor plugins) keeps its sources in `Source~/` of the package that ships the result; the build script writes into
   that package; the result is committed together with its `.meta`.
5. **Keep `.meta` files.** Assemblies reference each other by asmdef GUID; plugin importer settings (`RoslynAnalyzer`
   label, disabled platforms) live in `.meta`. Never regenerate them when moving files.
6. **Comments in English.** Prose with the user in Russian.
7. **Fail fast.** No silent fallbacks, no defensive null checks; unexpected state throws; `catch` only at a boundary that reacts.
8. **A change here affects every project.** After a change, build at least the project you are working in; mention in
   the commit message when a change is breaking (`BREAKING:`). A change a game must act on adds its step to
   `releases/unreleased.md` in the same commit (who, a search command, the change).

## Extension points

What a game registers, implements and may rely on is documented in [.agents/docs/INDEX.md](.agents/docs/INDEX.md#contracts-by-area).
Before working in an area, read the contracts listed for the paths you touch, including when working from a game
whose framework is at `tools/framework`. Update the contract in the same commit as the code. In folders imported by
Unity, commit a `.meta` alongside each new Markdown file.

## Docs

At the start of framework work, read `.agents/docs/INDEX.md` and `.agents/docs/ARCHITECTURE_PRINCIPLES.md`.
Use the index to find documents by keyword. In a game, the shared index and principles are also available under
`tools/framework/.claude/docs/`. Keep shared patterns here and game-specific rules in the game.

Show user-facing images only in Lightbox, including screenshots and final previews. Never embed them in chat.
Use `lightbox-show --from "source" file.png` for one informational preview. For alternatives, comparison or approval,
always run `lightbox-pick --title "Выбор" --from "source" "A=a.png:idea" "B=b.png:idea"` with individual files.
Stay in the same turn until JSON arrives. In Codex poll the same session with `write_stdin`, in Antigravity follow
the command with `command_status`. Resume an interrupted wait with `lightbox-pick --wait TICKET`. Read both
`selected` and `note`, run `lightbox-pick --ack TICKET` when prompted, then act on the answer. Cancellation is no
approval. Follow the Lightbox steps in `.agents/skills/visualize/SKILL.md` even without an explicit skill request.

## Tests

`tools/scripts/test-all.sh` runs the whole suite on the current tree, uncommitted edits included: `dotnet build
framework.slnx`, then backend, common, `ContainerGenerator.Verify`, `analyzers-verify` and `inspect-tests`; next to them `control`, `telemetry`, `deploy`, `measurements`, `merge-check`, `thermal`, `perf-gate`, `webgl-cut`, `wasm-cut`, `webgl-cut-js`, `devvit` and `reddit-pack` (python/node tests of these skills and tools), Unity EditMode (`client/project`, needs
its `Library`) and PlayMode (second copy in `.build/test-all/playmode`, kept between runs). It prints a table stage / time /
tests / result, the failed tests and the logs (`.build/test-all/logs`); any failure gives a non-zero code. It leaves
`Analyzers/ContainerGenerator.dll` alone: after a change of the generator the Unity stages use the committed dll until a
Release build replaces it. The expected numbers: backend 1986, common 100, Verify 228, analyzers-verify 138, inspect-tests 17, control 33, telemetry 94, deploy 44, measurements 25, merge-check 17, thermal 15, perf-gate 63, webgl-cut 35, wasm-cut 14, webgl-cut-js 10, devvit 60, reddit-pack 10, EditMode 1792 (47 skipped), PlayMode 160 (24 of them skipped, the end to end tests of the telemetry without their host);
the script does not check them, a smaller number is a lost test.

`tools/scripts/test-telemetry-transport.sh` runs those 24 against a real backend: it starts `ClientTelemetry.TestHost` (needs Docker) and takes
`client/project`, so no other editor may have it open.
The host alone, its sockets and flags: [BACKEND_CLIENT_TELEMETRY_TEST_HOST.md](.agents/docs/BACKEND_CLIENT_TELEMETRY_TEST_HOST.md).

One suite by hand: `.build/bin/Tests/Debug/net10.0/Framework.Tests` (backend),
`.build/bin/Framework.Common.Tests/Debug/net10.0/Framework.Common.Tests` (common): xunit v3 on the Microsoft Testing
Platform, run the executable, `dotnet test` refuses on the .NET 10 SDK. The projects keep their own tests of the framework
code until they move here.

## Working from a project

The submodule is a normal git repository: commit and push inside `tools/framework`, then commit the new submodule
pointer in the project. Other projects update through the `update-framework` skill: it moves the pointer to a release and
carries out the steps of `releases/<version>.md`. A release is cut by the `release-framework` skill.
