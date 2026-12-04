#if UNITY_WEBGL && !UNITY_EDITOR
using System.Collections.Generic;
using System.Runtime.InteropServices;
using AOT;
using Cysharp.Threading.Tasks;
using Internal;
#endif

namespace Global.Publisher.Reddit
{
#if UNITY_WEBGL && !UNITY_EDITOR
    // fetch of the page (DevvitApi.jslib): a relative path goes to the Devvit server of the web view. The answer comes in
    // a promise of the page, outside the player loop, so the caller goes on after the next frame starts.
    public class WebDevvitApi : IDevvitApi
    {
        public WebDevvitApi(DevvitApiOptions options)
        {
            _options = options;
        }

        // Generic delegates do not cross into the page.
        private delegate void DoneCallback(int id, int status, string text);

        // The callback must be static for AOT: the requests wait here by their ids.
        private static readonly Dictionary<int, Request> _pending = new();
        private static int _lastId;

        private readonly DevvitApiOptions _options;

        public UniTask<string> Get(IReadOnlyLifetime lifetime, string path)
        {
            return Send(lifetime, "GET", path, null);
        }

        public UniTask<string> Post(IReadOnlyLifetime lifetime, string path, string json)
        {
            return Send(lifetime, "POST", path, json);
        }

        // body null: a request without a body (GET).
        private async UniTask<string> Send(IReadOnlyLifetime lifetime, string method, string path, string body)
        {
            var id = ++_lastId;
            var request = new Request(path);

            _pending.Add(id, request);
            DevvitApiRequest(id, method, path, body, (int)(_options.TimeoutSeconds * 1000f), OnDone);

            // A child, so that a long lifetime does not keep a listener of every request it made.
            var waiting = lifetime.Child();
            waiting.Listen(() => Abort(id));

            try
            {
                return await request.Completion.Task;
            }
            finally
            {
                waiting.Terminate();
                await UniTask.Yield();
            }
        }

        // The end of the lifetime of a request that is still waiting: the fetch is aborted, its late answer finds no one.
        private static void Abort(int id)
        {
            if (_pending.Remove(id, out var request) == false)
                return;

            DevvitApiAbort(id);
            request.Completion.TrySetCanceled();
        }

        [MonoPInvokeCallback(typeof(DoneCallback))]
        private static void OnDone(int id, int status, string text)
        {
            if (_pending.Remove(id, out var request) == false)
                return;

            if (status >= 200 && status < 300)
                request.Completion.TrySetResult(text);
            else
                request.Completion.TrySetException(new DevvitApiException(request.Path, status, text));
        }

        [DllImport("__Internal")]
        private static extern void DevvitApiRequest(int id, string method, string url, string body, int timeoutMs,
            DoneCallback onDone);

        [DllImport("__Internal")]
        private static extern void DevvitApiAbort(int id);

        private class Request
        {
            public Request(string path)
            {
                Path = path;
            }

            public string Path { get; }
            public UniTaskCompletionSource<string> Completion { get; } = new();
        }
    }
#endif
}
