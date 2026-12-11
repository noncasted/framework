using System;
using System.Collections.Generic;
using CrazyGames;
using Cysharp.Threading.Tasks;

namespace Global.Publisher.CrazyGames.Tests
{
    // The SDK of a test: the init ends when the test says so (or never), the Data module is a dictionary, an ad request waits for the test to start, fail or finish it,
    // the game and room calls are written down in their order, the launch params, the joins and the user are set by the test,
    // the scores and the auth listeners are kept.
    public class FakeCrazyGamesSdk : ICrazyGamesSdk
    {
        public const string GameplayStartCall = "GameplayStart";
        public const string GameplayStopCall = "GameplayStop";
        public const string HappyTimeCall = "HappyTime";
        public const string LeftRoomCall = "LeftRoom";
        public const string CompletedCall = "Completed";
        public const string LinkBase = "https://www.crazygames.com/game/fake";

        private readonly Dictionary<string, string> _data = new();
        private readonly List<string> _calls = new();
        private readonly UniTaskCompletionSource _init = new();
        private readonly List<UpdateRoomInput> _roomUpdates = new();
        private readonly List<Action<Dictionary<string, string>>> _joinRoomListeners = new();
        private readonly List<Dictionary<string, string>> _inviteLinks = new();
        private readonly List<string> _clipboard = new();
        private readonly List<Action<PortalUser>> _authListeners = new();
        private readonly List<(string Encrypted, long Score)> _scores = new();
        private readonly List<string> _bannerRequests = new();

        private readonly List<Action<SdkError, string>> _tokenRequests = new();
        private readonly List<Action<SdkError, PortalUser>> _authPrompts = new();

        private Action _started;
        private Action<SdkError> _error;
        private Action _finished;
        private UniTaskCompletionSource<PortalUser> _profile;

        public AdblockStatus AdblockStatus { get; private set; } = AdblockStatus.Missing;
        public IReadOnlyDictionary<string, string> Data => _data;
        public IReadOnlyList<string> Calls => _calls;
        public CrazyAdType? RequestedType { get; private set; }
        public int Requests { get; private set; }
        public Dictionary<string, string> InviteParams { get; private set; }
        public bool IsInstantMultiplayer { get; private set; }
        public bool IsOfflineMode { get; private set; }
        public string Username { get; private set; }
        public int ProfileRequests { get; private set; }
        public IReadOnlyList<UpdateRoomInput> RoomUpdates => _roomUpdates;
        public IReadOnlyList<Action<Dictionary<string, string>>> JoinRoomListeners => _joinRoomListeners;
        public IReadOnlyList<Dictionary<string, string>> InviteLinks => _inviteLinks;
        public IReadOnlyList<string> Clipboard => _clipboard;
        public IReadOnlyList<Action<PortalUser>> AuthListeners => _authListeners;
        public IReadOnlyList<(string Encrypted, long Score)> Scores => _scores;
        public bool IsUserAccountAvailable { get; private set; } = true;
        public int TokenRequests => _tokenRequests.Count;
        public int AuthPrompts => _authPrompts.Count;

        // The JSON of each RequestBanners, in order.
        public IReadOnlyList<string> BannerRequests => _bannerRequests;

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

        public void RequestBanners(string bannersJson) => _bannerRequests.Add(bannersJson);

        public void GameplayStart() => _calls.Add(GameplayStartCall);
        public void GameplayStop() => _calls.Add(GameplayStopCall);
        public void HappyTime() => _calls.Add(HappyTimeCall);
        public void ReportGameCompletedPercentage(int percentage) => _calls.Add($"{CompletedCall} {percentage}");

        public void SubmitScore(string encryptedScore, long score) => _scores.Add((encryptedScore, score));

        public void AddAuthListener(Action<PortalUser> listener) => _authListeners.Add(listener);

        public void RemoveAuthListener(Action<PortalUser> listener)
        {
            if (_authListeners.Remove(listener) == false)
                throw new InvalidOperationException("[FakeCrazyGamesSdk] An auth listener that was not added is removed");
        }

        // The link is the base with the params as a query, like the editor answer of the SDK.
        public string InviteLink(Dictionary<string, string> parameters)
        {
            _inviteLinks.Add(parameters);

            var query = new List<string>();

            foreach (var (key, value) in parameters)
                query.Add($"{key}={value}");

            return LinkBase + "?" + string.Join("&", query);
        }

        // Like the SDK: a joinable room without its invite params is rejected.
        public void UpdateRoom(UpdateRoomInput input)
        {
            if (input.IsJoinable == true && input.InviteParams == null)
                throw new InvalidOperationException("[FakeCrazyGamesSdk] inviteParams must be provided if isJoinable is true");

            _roomUpdates.Add(input);
        }

        public void LeftRoom() => _calls.Add(LeftRoomCall);

        public void AddJoinRoomListener(Action<Dictionary<string, string>> listener) => _joinRoomListeners.Add(listener);

        public void RemoveJoinRoomListener(Action<Dictionary<string, string>> listener)
        {
            if (_joinRoomListeners.Remove(listener) == false)
                throw new InvalidOperationException("[FakeCrazyGamesSdk] A join room listener that was not added is removed");
        }

        public void CopyToClipboard(string text) => _clipboard.Add(text);

        public UniTask<PortalUser> GetUser()
        {
            ProfileRequests++;

            if (_profile != null)
                return _profile.Task;

            var user = Username == null ? null : new PortalUser { username = Username };
            return UniTask.FromResult(user);
        }

        public UniTask<string> GetUsername() => UniTask.FromResult(Username);

        public void DeferProfile() => _profile = new UniTaskCompletionSource<PortalUser>();

        public void AnswerProfile(PortalUser user) => _profile.TrySetResult(user);

        // The token and the prompt wait for the test: AnswerToken / FailToken, AnswerAuthPrompt / FailAuthPrompt.
        public void GetUserToken(Action<SdkError, string> callback) => _tokenRequests.Add(callback);
        public void ShowAuthPrompt(Action<SdkError, PortalUser> callback) => _authPrompts.Add(callback);

        public void SetUserAccountAvailable(bool isAvailable) => IsUserAccountAvailable = isAvailable;

        public void AnswerToken(string token) => TakeTokenRequest()(null, token);
        public void FailToken(string code) => TakeTokenRequest()(new SdkError(code, "fake"), null);

        public void AnswerAuthPrompt(string username)
        {
            Username = username;
            TakeAuthPrompt()(null, new PortalUser { username = username });
        }

        public void FailAuthPrompt(string code) => TakeAuthPrompt()(new SdkError(code, "fake"), null);

        public void StartByInvite(Dictionary<string, string> inviteParams) => InviteParams = inviteParams;

        public void StartInstantMultiplayer() => IsInstantMultiplayer = true;

        public void SetOfflineMode(bool isOffline) => IsOfflineMode = isOffline;

        public void LogIn(string username) => Username = username;

        // A login on the platform while the game runs: the user is set, the auth listeners are called.
        public void LogInWhileRunning(string username)
        {
            Username = username;

            foreach (var listener in _authListeners.ToArray())
                listener(new PortalUser { username = username });
        }

        // A friend joins from the platform while the game runs.
        public void JoinRoom(Dictionary<string, string> inviteParams)
        {
            foreach (var listener in _joinRoomListeners.ToArray())
                listener(inviteParams);
        }

        public void CompleteInit() => _init.TrySetResult();

        public void DetectAdblock(AdblockStatus status) => AdblockStatus = status;

        public void StartAd() => _started();

        public void FailAd(string code) => _error(new SdkError(code, "fake"));

        public void FinishAd() => _finished();

        private Action<SdkError, string> TakeTokenRequest()
        {
            var request = _tokenRequests[0];
            _tokenRequests.RemoveAt(0);
            return request;
        }

        private Action<SdkError, PortalUser> TakeAuthPrompt()
        {
            var prompt = _authPrompts[0];
            _authPrompts.RemoveAt(0);
            return prompt;
        }
    }
}
