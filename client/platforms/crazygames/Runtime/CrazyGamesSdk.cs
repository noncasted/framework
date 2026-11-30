using System;
using CrazyGames;
using Cysharp.Threading.Tasks;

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

        void GameplayStart();
        void GameplayStop();
        void HappyTime();
    }

    // Stateless: every call goes to the static CrazySDK.
    public class CrazyGamesSdk : ICrazyGamesSdk
    {
        public AdblockStatus AdblockStatus => CrazySDK.Ad.AdblockStatus;

        public bool HasData(string key) => CrazySDK.Data.HasKey(key);
        public string GetData(string key) => CrazySDK.Data.GetString(key);
        public void SetData(string key, string value) => CrazySDK.Data.SetString(key, value);
        public void DeleteData(string key) => CrazySDK.Data.DeleteKey(key);

        public void RequestAd(CrazyAdType type, Action started, Action<SdkError> error, Action finished)
        {
            CrazySDK.Ad.RequestAd(type, started, error, finished);
        }

        public void GameplayStart() => CrazySDK.Game.GameplayStart();
        public void GameplayStop() => CrazySDK.Game.GameplayStop();
        public void HappyTime() => CrazySDK.Game.HappyTime();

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
