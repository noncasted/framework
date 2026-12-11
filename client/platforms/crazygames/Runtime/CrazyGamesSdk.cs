using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CrazyGames;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.CrazyGames
{
    // The calls of the CrazyGames SDK the services make. The static SDK creates its GameObject with DontDestroyOnLoad,
    // which throws outside Play, and its editor ads end by a coroutine, so the tests drive the services with a fake.
    public interface ICrazyGamesSdk
    {
        // Completes when the SDK has initialised; never, when its script is blocked (CrazyGamesStart waits a timeout).
        UniTask Init();

        AdblockStatus AdblockStatus { get; }

        bool HasData(string key);
        string GetData(string key);
        void SetData(string key, string value);
        void DeleteData(string key);

        void RequestAd(CrazyAdType type, Action started, Action<SdkError> error, Action finished);

        // The overlay banners of the screen, the whole set as the JSON array of SDK.banner.requestOverlayBanners
        // (CrazyGamesBannerRequest); "[]" removes them all.
        void RequestBanners(string bannersJson);

        void GameplayStart();
        void GameplayStop();
        void HappyTime();

        // 0..100: how much of the game the player has completed.
        void ReportGameCompletedPercentage(int percentage);

        // A score of the leaderboard of the game: the score encrypted by the key of the portal (CrazyGamesScoreCipher)
        // and the same score in plain.
        void SubmitScore(string encryptedScore, long score);

        // A login of the user on the platform while the game runs (a logout reloads the page, no call); an editor
        // SDK never calls it.
        void AddAuthListener(Action<PortalUser> listener);
        void RemoveAuthListener(Action<PortalUser> listener);

        // The params of the invite or the join the page was started with (a link of InviteLink, the room data of
        // UpdateRoom); null when it was started otherwise.
        Dictionary<string, string> InviteParams { get; }

        // The page was started by Instant Multiplayer: a new private room at once.
        bool IsInstantMultiplayer { get; }
        bool IsOfflineMode { get; }

        string InviteLink(Dictionary<string, string> parameters);

        // The room of the user for the Join / Invite of the friends drawer: any subset of the fields per call.
        void UpdateRoom(UpdateRoomInput input);
        void LeftRoom();

        // A join while the game runs; with no listener the SDK reloads the page with the invite params.
        void AddJoinRoomListener(Action<Dictionary<string, string>> listener);
        void RemoveJoinRoomListener(Action<Dictionary<string, string>> listener);

        void CopyToClipboard(string text);

        // The current portal profile, null when nobody is logged in.
        UniTask<PortalUser> GetUser();

        // The name of the logged in user, null when nobody is logged in.
        UniTask<string> GetUsername();

        // The portal has accounts here: false on other domains and on partner sites that embed the game.
        bool IsUserAccountAvailable { get; }

        // The token of the logged in user for the backend of the game (a JWT of 1 h signed by the IN_GAME_AUTH key; the
        // SDK caches and refreshes it, so it is asked for every use, never stored); the error userNotAuthenticated for
        // a guest of the portal.
        void GetUserToken(Action<SdkError, string> callback);

        // The login prompt of the portal, only from a click of the player; the user, or the error userCancelled,
        // userAlreadySignedIn, showAuthPromptInProgress.
        void ShowAuthPrompt(Action<SdkError, PortalUser> callback);
    }

    // Stateless: every call goes to the static CrazySDK, the banners to the jslib of the SDK.
    public class CrazyGamesSdk : ICrazyGamesSdk
    {
        private static readonly ILog _log = Logs.Of<CrazyGamesSdk>();

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void RequestBannersSDK(string bannersJson);
#endif

        public AdblockStatus AdblockStatus => CrazySDK.Ad.AdblockStatus;

        public bool HasData(string key) => CrazySDK.Data.HasKey(key);
        public string GetData(string key) => CrazySDK.Data.GetString(key);
        public void SetData(string key, string value) => CrazySDK.Data.SetString(key, value);
        public void DeleteData(string key) => CrazySDK.Data.DeleteKey(key);

        public void RequestAd(CrazyAdType type, Action started, Action<SdkError> error, Action finished)
        {
            CrazySDK.Ad.RequestAd(type, started, error, finished);
        }

        // RequestBannersSDK of the jslib of the SDK fork: the vendor BannerModule that called it needs uGUI and is cut
        // (FORK.md). The editor has no page to draw a banner on: the request is logged.
        public void RequestBanners(string bannersJson)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            RequestBannersSDK(bannersJson);
#else
            _log.Info("Banners requested (no page in the editor): {Banners}", bannersJson);
#endif
        }

        public void GameplayStart() => CrazySDK.Game.GameplayStart();
        public void GameplayStop() => CrazySDK.Game.GameplayStop();
        public void HappyTime() => CrazySDK.Game.HappyTime();

        public void ReportGameCompletedPercentage(int percentage)
        {
            CrazySDK.Game.ReportGameCompletedPercentage(percentage);
        }

        public void SubmitScore(string encryptedScore, long score) => CrazySDK.User.SubmitScore(encryptedScore, score);

        public void AddAuthListener(Action<PortalUser> listener) => CrazySDK.User.AddAuthListener(listener);
        public void RemoveAuthListener(Action<PortalUser> listener) => CrazySDK.User.RemoveAuthListener(listener);

        public Dictionary<string, string> InviteParams => CrazySDK.Game.InviteParams;
        public bool IsInstantMultiplayer => CrazySDK.Game.IsInstantMultiplayer;
        public bool IsOfflineMode => CrazySDK.Game.IsOfflineMode;

        public string InviteLink(Dictionary<string, string> parameters) => CrazySDK.Game.InviteLink(parameters);

        public void UpdateRoom(UpdateRoomInput input) => CrazySDK.Game.UpdateRoom(input);
        public void LeftRoom() => CrazySDK.Game.LeftRoom();

        public void AddJoinRoomListener(Action<Dictionary<string, string>> listener)
        {
            CrazySDK.Game.AddJoinRoomListener(listener);
        }

        public void RemoveJoinRoomListener(Action<Dictionary<string, string>> listener)
        {
            CrazySDK.Game.RemoveJoinRoomListener(listener);
        }

        public void CopyToClipboard(string text) => CrazySDK.Game.CopyToClipboard(text);

        public UniTask<PortalUser> GetUser()
        {
            var completion = new UniTaskCompletionSource<PortalUser>();
            CrazySDK.User.GetUser(user => completion.TrySetResult(user));
            return completion.Task;
        }

        public async UniTask<string> GetUsername()
        {
            var user = await GetUser();
            return user?.username;
        }

        public bool IsUserAccountAvailable => CrazySDK.User.IsUserAccountAvailable;

        public void GetUserToken(Action<SdkError, string> callback)
        {
            CrazySDK.User.GetUserToken(InGameAuthSigningKeyType.InGameAuth, callback);
        }

        public void ShowAuthPrompt(Action<SdkError, PortalUser> callback) => CrazySDK.User.ShowAuthPrompt(callback);

        // The editor calls back in the call, a WebGL page after crazygames-sdk-v3.js has loaded and answered; a script
        // blocked by an adblocker or the network calls back never (the jslib has no onerror). Never from
        // RuntimeInitializeOnLoadMethod (the docs of the SDK).
        public UniTask Init()
        {
            var completion = new UniTaskCompletionSource();
            CrazySDK.Init(() => completion.TrySetResult());
            return completion.Task;
        }
    }
}
