# Platforms

`itch` (`await AddItchSaves()`: saves in PlayerPrefs, loaded by `AddSaves` of `publish` while the scope is built), `web` (`AddWebLoadingScreen`, `AddWebSafeArea`,
`WebShell.UseMobileCheck`, which also turns Run In Background off on a mobile page; needs `window.loadingScreen` and, for the shell, `TemplateData/web-shell.js` in the
WebGL template; register only under `#if UNITY_WEBGL && !UNITY_EDITOR`; editor: `Internal.WebGlBuild.Build`,
the batchmode build with the active build profile inside `PlayerBuildSteps.Run`, exit code 1 on any failure; every WebGL
build gets `WebTemplate~/audio-session.js` first in the `<head>` of its `index.html` (`WebAudioSessionInjection`:
`navigator.audioSession.type = 'playback'`, so the silent mode of iOS does not mute the sound; `BuiltPageScripts` of the core
puts such scripts, the startup trace of `telemetry` too), `steam` (`AddSteam(SteamOptions, PlatformOptions)`, the `NoPlatform*` variants of `publish` off Steam: app id, Web API identity
of the backend auth ticket, the connect key of invites; `#if UNITY_STANDALONE`, needs Steamworks.NET), `telegram`
(`AddTelegramAPI(PlatformOptions, TelegramEditorOptions)`: the bridge to `window.telegramShell` of the Telegram WebGL template, a debug one in the editor that signs the init data with `TelegramBotToken` of the local backend settings file the game names in `TelegramEditorOptions`; auth and back button are alternatives the game picks).

Steam removes the connect key when a lobby closes, becomes unavailable or gives way to a closed lobby.
The web loading screen stops checking page visibility after a show timeout.
Reddit GET saves returns a JSON object with a string field named `json`. An empty string represents no progress.
A missing or non-string field fails loading and never triggers remote cleanup.

`crazygames` (`await AddCrazyGames(PlatformOptions)`, under `#if PLATFORM_CRAZYGAMES || UNITY_EDITOR`): awaits SDK startup on
`PlatformType.CrazyGames`, loads the Data Module, and registers the platform implementations for ads, moments, banners,
invites, leaderboard, auth, login, name/avatar, offline mode and clipboard. A timeout selects PlayerPrefs saves and neutral
services for the entire session, with the game's default clipboard. Other platforms own their saves. Register the default
clipboard before the installer so a successful CrazyGames startup can replace it. The invite listener is the installer's
one conditional `IScopeSetup` group (C-DI-6). The package also provides the editor-only `CrazyGamesBrotli` utility and a
browser SDK fixture. Keep the project's `Resources/CrazyGamesSettings.asset`, build profile and deployment settings in the
game. See the [package setup, runtime contracts and Preview checks](../../client/platforms/crazygames/CLAUDE.md).

`reddit` (`await AddReddit(PlatformOptions)`: a Devvit Web app; on `PlatformType.Reddit` the bridge to the Devvit server of the page `IDevvitApi`, the page
`IRedditPage`, `RedditUser` read once, the saves on the server for a logged in user or the saves of itch for a logged out viewer, Journeys App.Ready on `Loaded`,
the login prompt for a logged out viewer, the guest auth and the `NoPlatform` ads, banners, invites and leaderboard; elsewhere the `NoPlatform` set, the saves
are the game's; `BackendOptions.Url` is `""` under `PLATFORM_REDDIT`, the Devvit server answers the meta same-origin; compiled only for `PLATFORM_REDDIT` and the
editor, so the call stands under `#if PLATFORM_REDDIT || UNITY_EDITOR`; the facts of the platform and the routes of the kit: `reddit/CLAUDE.md`).
