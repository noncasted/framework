using System;
using System.Collections.Generic;
using CrazyGames;
using Cysharp.Threading.Tasks;

namespace Global.Publisher.CrazyGames.Tests
{
    // The SDK of a test: the init ends when the test says so (or never), the Data module is a dictionary, an ad request waits for the test to start, fail or finish it,
    // the game calls are written down in their order.
    public class FakeCrazyGamesSdk : ICrazyGamesSdk
    {
        public const string GameplayStartCall = "GameplayStart";
        public const string GameplayStopCall = "GameplayStop";
        public const string HappyTimeCall = "HappyTime";

        private readonly Dictionary<string, string> _data = new();
        private readonly List<string> _calls = new();
        private readonly UniTaskCompletionSource _init = new();

        private Action _started;
        private Action<SdkError> _error;
        private Action _finished;

        public AdblockStatus AdblockStatus { get; private set; } = AdblockStatus.Missing;
        public IReadOnlyDictionary<string, string> Data => _data;
        public IReadOnlyList<string> Calls => _calls;
        public CrazyAdType? RequestedType { get; private set; }
        public int Requests { get; private set; }

        public UniTask Init() => _init.Task;

        public bool HasData(string key) => _data.ContainsKey(key);
        public string GetData(string key) => _data[key];
        public void SetData(string key, string value) => _data[key] = value;
        public void DeleteData(string key) => _data.Remove(key);

        public void RequestAd(CrazyAdType type, Action started, Action<SdkError> error, Action finished)
        {
            Requests++;
            RequestedType = type;
            _started = started;
            _error = error;
            _finished = finished;
        }

        public void GameplayStart() => _calls.Add(GameplayStartCall);
        public void GameplayStop() => _calls.Add(GameplayStopCall);
        public void HappyTime() => _calls.Add(HappyTimeCall);

        public void CompleteInit() => _init.TrySetResult();

        public void DetectAdblock(AdblockStatus status) => AdblockStatus = status;

        public void StartAd() => _started();

        public void FailAd(string code) => _error(new SdkError(code, "fake"));

        public void FinishAd() => _finished();
    }
}
