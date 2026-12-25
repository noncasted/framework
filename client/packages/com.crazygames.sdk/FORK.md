# FORK: com.crazygames.sdk 5.39.0

Base: the Unity SDK of CrazyGames 5.39.0 (`CrazySDK.Version`), `https://sdk.crazygames.com/UnityCrazySDK.unitypackage`
(docs: https://docs.crazygames.com/sdk/intro/, the Unity tabs). The package is a `.unitypackage`, not a UPM package:
the fork lays its runtime out as one. No license file comes with it.

Taken, under `Runtime/` with their upstream `.meta` files (the guids of the package, so a `CrazyGamesSettings.asset`
made by the package stays valid): `Assets/CrazySDK/Scripts/{CrazySDK,CrazySettings}.cs`, `Scripts/Modules`,
`Scripts/SiteLock`, `Scripts/Utils`, and `Assets/Plugins/crazySDK.jslib` as `Runtime/Plugins/crazySDK.jslib`.

Not taken: `Demo` (scenes, uGUI), `WebGLTemplates/CrazyGames` (the jslib loads the SDK script itself; CrazyGames
ignores the `index.html` of a Unity upload), `Scripts/Editor/Builder` (its own build window; the games build with
`Internal.WebGlBuild`), `Scripts/Editor/DefineManager` and `CrazyBannerEditor.cs`, `Resources/CrazyBanner.prefab`,
`Resources/CrazyGamesSettings.asset` (the settings are the game's: the sitelock domains; the game puts its own asset in a
`Resources` folder, the SDK reads it only by `Resources.Load("CrazyGamesSettings")`), `CHANGELOG.md`.

The vendor code is kept as it is (its own `GameObject` + `AddComponent` modules, `Time.timeScale` during an ad, the
sitelock in a `RuntimeInitializeOnLoadMethod`): only what does not compile or must not run elsewhere is patched.

## Patches

| File | Why |
|---|---|
| `package.json` | the fork is a UPM package (`file:` reference of the game) |
| `Runtime/CrazyGames.SDK.asmdef` | upstream has no asmdef, the scripts land in `Assembly-CSharp`, which no asmdef can reference. `defineConstraints: ["PLATFORM_CRAZYGAMES \|\| UNITY_EDITOR"]`: the assembly, and with it the sitelock of its `BeforeSceneLoad` hook, is compiled only in the editor and in a CrazyGames player (the `crazygames` build profile of the game); a website or itch player has no `CrazyGames.SDK`. Not auto-referenced |
| `Runtime/Modules/BannerModule.cs`, `Runtime/Utils/CrazyBanner.cs`, `Runtime/CrazySDK.cs` | the uGUI banners cut: `CrazyBanner` needs `UnityEngine.UI` (`com.unity.ugui`), which the games that strip uGUI do not have. `CrazySDK.Banner` and its module are gone; `RequestBannersSDK` of the jslib stays as upstream and is called by the platform package instead (`platforms/crazygames`: `CrazyGamesSdk.RequestBanners`, the JSON of `CrazyGamesBannerRequest`, the set of `CrazyGamesBanners` behind `IPlatformBanners` of `publish`): a game places its banners in its own UI (neon-dodge: `BannerSlot` of SpriteUI, task `crazygames_banner`, 2026-12-04). The convention, read from `crazygames-sdk-v3.js`: the banner is scaled by `frame width / 922`, `anchor` and `pivot` are 0..1 with y up, `position` is in units of a frame 922 wide |
| `Runtime/SiteLock/SiteLock.cs` | the check of the signatures of the allowed domains in `SiteLock.Check` (`Encryption.Verify`: RSA + SHA512 over the built-in public key) is cut. In an optimized IL2CPP wasm of Unity 7000.0.0a10 (the `crazygames` build of neon-dodge, 2026-11-30) every verification returns false: code 2, and `Crash` recurses forever (a loop in the optimized wasm), so the page freezes on any host, `localhost` included; the debug wasm of the same build verifies. A link.xml keeping the crypto types did not change the wasm. The host check stays; `Encryption.cs` and the signature arrays stay as upstream, unused |
| `Runtime/Utils/CrazyAdPreview.cs`, `Runtime/Modules/AdModule.cs` | the editor ad preview (an IMGUI `OnGUI` overlay, made only by `SimulateAdPlayback`, which `WrapSDKAction` calls only in the editor) under `#if UNITY_EDITOR`: compiled into a player it pulled the IMGUI and text modules of the engine into the `crazygames` build of neon-dodge (+361 KB to the website build, 2026-11-30); in a player the unreachable simulation finishes the ad at once |
| `Runtime/Modules/GameModule.cs` (`CopyToClipboard`) | the editor branch of `CopyToClipboard` (`GUIUtility.systemCopyBuffer`) under `#if UNITY_EDITOR`, as the ad preview above: `WrapSDKAction` takes it only in the editor, and the one reference of a player to `GUIUtility` brought the IMGUI and text modules of the engine back into the `crazygames` build of neon-dodge once the game copied its invite link through the SDK (2026-12-04) |
| `Runtime/Modules/GameModule.cs`, `Runtime/Plugins/crazySDK.jslib` | `IsInstantMultiplayer` reads `SDK.game.isInstantMultiplayer` of the HTML5 SDK (new `IsInstantMultiplayerSDK` of the jslib), falling back to the URL param `instantJoin` of the game frame that upstream reads alone: the docs of the SDK name the property as the source, the docs do not say the frame URL carries `instantJoin` (task `crazygames_coop`, 2026-12-02). Goes through `WrapSDKFunc` like `IsOfflineMode`: it needs the initialised SDK, false in the editor. `IsInstantJoin` (obsolete) stays as upstream |
| `Runtime/Plugins/crazySDK.jslib` (`InitSDK`) | Catch rejections and synchronous errors from `window.CrazyGames.SDK.init(initOptions)` and `<script>` load errors instead of leaving an unhandled Promise rejection that triggers Unity's fatal `alert()` during boot (`BootCrash`); reuse an already-loaded `window.CrazyGames.SDK` if present on the page (2026-12-18) |
| `Runtime/Plugins/crazySDK.jslib`, `Runtime/Modules/UserModule.cs` | Handle rejected or throwing SDK calls, clipboard and pointer lock errors, and late auth callbacks (522c0ba4) |
| `Runtime/Modules/UserModule.cs` (`ShowAuthPrompt`) | Return immediately after reporting `showAuthPromptInProgress` when `_authPromptCallback != null` so an in-flight auth prompt callback is not overwritten and `ShowAuthPromptSDK()` is not invoked again |

## How to update

1. Download the new `UnityCrazySDK.unitypackage` into an empty temp folder and extract it with `tar -xzf` (each entry is
   a folder with `pathname`, `asset`, `asset.meta`); run nothing from it.
2. Read its `CHANGELOG.md`. Replace the taken files above (and their `.meta`) with the new ones, add new runtime files
   of `Scripts/{Modules,SiteLock,Utils}`; commit as `[Packages] CrazyGames SDK <version> upstream`.
3. Reapply the patches of the table, one commit each (`git log -- client/packages/com.crazygames.sdk` has them), set
   `version` in `package.json` and the base here.
4. Build the game in the editor and its `crazygames` and `web` targets: no compile error, no `CrazyGames.SDK` in the
   `web` player.
