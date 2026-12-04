# Platforms

`itch` (`await AddItchSaves()`: saves in PlayerPrefs, loaded by `AddSaves` of `publish` while the scope is built), `web` (`AddWebLoadingScreen`, `AddWebSafeArea`,
`WebShell.UseMobileCheck`, which also turns Run In Background off on a mobile page; needs `window.loadingScreen` and, for the shell, `TemplateData/web-shell.js` in the
WebGL template; register only under `#if UNITY_WEBGL && !UNITY_EDITOR`; editor: `Internal.WebGlBuild.Build`,
the batchmode build with the active build profile inside `PlayerBuildSteps.Run`, exit code 1 on any failure; every WebGL
build gets `WebTemplate~/audio-session.js` first in the `<head>` of its `index.html` (`WebAudioSessionInjection`:
`navigator.audioSession.type = 'playback'`, so the silent mode of iOS does not mute the sound; `BuiltPageScripts` of the core
puts such scripts, the startup trace of `telemetry` too), `steam` (`AddSteam(SteamOptions, PlatformOptions)`, the `NoPlatform*` variants of `publish` off Steam: app id, Web API identity
of the backend auth ticket, the connect key of invites; `#if UNITY_STANDALONE`, needs Steamworks.NET), `telegram`
(`AddTelegramAPI(PlatformOptions, TelegramEditorOptions)`: the bridge to `window.telegramShell` of the Telegram WebGL template, a debug one in the editor that signs the init data with `TelegramBotToken` of the local backend settings file the game names in `TelegramEditorOptions`; auth and back button are alternatives the game picks), `crazygames`
(`await AddCrazyGames(PlatformOptions)`: on `PlatformType.CrazyGames` awaits `CrazySDK.Init` of the fork `packages/com.crazygames.sdk` while the scope is built,
then the saves in its Data module (one JSON key, 1 MB at most, a bigger save throws), `CrazyGamesAds` as `IPlatformAds` (the game stands by `IsPlaying`: the SDK
pauses `Time.timeScale`, which the updaters do not follow) and `CrazyGamesMoments` as `IPlatformMoments` (plays -> gameplayStart / gameplayStop, `HappyTime` ->
happytime, `Loaded` sends nothing: the Unity SDK measures the loading up to the first gameplayStart, `ReportCompleted` -> reportGameCompletedPercentage),
`CrazyGamesLeaderboard` as `IPlatformLeaderboard` when `PlatformOptions.CrazyGamesLeaderboardKey` (the Encryption Key of the portal, 32 bytes base64) is set
(the score encrypted by `CrazyGamesScoreCipher`, AES-CTR of the Unity code of the docs, + its plain value -> submitScore; no key -> `NoPlatformLeaderboard`) and `CrazyGamesInvites` as `IPlatformInvites` (`Invite == Link`: the lobby code
travels as the invite param `room`; a start by an invite or a join while running -> `JoinRequest`; params without a non-empty `room` are outside input and are ignored with a warning; `ShowInLobby` -> `updateRoom` with the code as the room id and each
change of `isJoinable`, its end -> `leftRoom`; the latest show wins: the end of a replaced one neither leaves nor updates the room; `IsInstantMultiplayer` from the SDK; the only alternative with `IScopeSetup` of the installer, so the calling scope
has no other such group, C-DI-6); elsewhere the `NoPlatform*` ads, moments, invites and leaderboard, the saves of
the other platform are the game's; the SDK calls go through `ICrazyGamesSdk` (a fake in the tests; also the auth listener of a login while the game runs,
which the game reacts to itself: with the Data module the saves must be read again, neon-dodge reloads the page). Both assemblies compile only for `PLATFORM_CRAZYGAMES` and the
editor, so the call stands under `#if PLATFORM_CRAZYGAMES || UNITY_EDITOR`; the game owns `Resources/CrazyGamesSettings.asset` (without it every call of the SDK
in the editor throws).

`reddit` (`await AddReddit(PlatformOptions)`: a Devvit Web app; on `PlatformType.Reddit` the bridge to the Devvit server of the page `IDevvitApi`, the page
`IRedditPage`, `RedditUser` read once, the saves on the server for a logged in user or the saves of itch for a logged out viewer, Journeys App.Ready on `Loaded`,
the login prompt for a logged out viewer, the guest auth and the `NoPlatform` ads, banners, invites and leaderboard; elsewhere the `NoPlatform` set, the saves
are the game's; `BackendOptions.Url` is `""` under `PLATFORM_REDDIT`, the Devvit server answers the meta same-origin; compiled only for `PLATFORM_REDDIT` and the
editor, so the call stands under `#if PLATFORM_REDDIT || UNITY_EDITOR`; the facts of the platform and the routes of the kit: `reddit/CLAUDE.md`).
