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
    // The functions of the page (RedditPage.jslib -> globalThis.devvitShare / devvitLogin / devvitToast / devvitOpenUrl /
    // devvitConfirmComment of the kit, Devvit~/src/client/bridge.ts). The answer of the form comes in a promise of the
    // page, outside the player loop, so the caller goes on after the next frame starts.
    public class WebRedditPage : IRedditPage
    {
        // Generic delegates do not cross into the page.
        private delegate void ConfirmedCallback(int id, int accepted);

        // The callback must be static for AOT: the asks wait here by their ids.
        private static readonly Dictionary<int, UniTaskCompletionSource<bool>> _pending = new();
        private static int _lastId;

        public void Share(string title, string text, string data)
        {
            RedditPageShare(title, text, data);
        }

        public void Login()
        {
            RedditPageLogin();
        }

        public void Toast(string text)
        {
            RedditPageToast(text);
        }

        public void OpenUrl(string url)
        {
            RedditPageOpenUrl(url);
        }

        // The form of Reddit cannot be closed from the game: the end of the lifetime only drops the late answer.
        public async UniTask<bool> Confirm(IReadOnlyLifetime lifetime, string text)
        {
            var id = ++_lastId;
            var completion = new UniTaskCompletionSource<bool>();

            _pending.Add(id, completion);
            RedditPageConfirm(id, text, OnConfirmed);

            var waiting = lifetime.Child();
            waiting.Listen(() => Drop(id));

            try
            {
                return await completion.Task;
            }
            finally
            {
                waiting.Terminate();
                await UniTask.Yield();
            }
        }

        private static void Drop(int id)
        {
            if (_pending.Remove(id, out var completion) == true)
                completion.TrySetCanceled();
        }

        [MonoPInvokeCallback(typeof(ConfirmedCallback))]
        private static void OnConfirmed(int id, int accepted)
        {
            if (_pending.Remove(id, out var completion) == true)
                completion.TrySetResult(accepted != 0);
        }

        [DllImport("__Internal")]
        private static extern void RedditPageShare(string title, string text, string data);

        [DllImport("__Internal")]
        private static extern void RedditPageLogin();

        [DllImport("__Internal")]
        private static extern void RedditPageToast(string text);

        [DllImport("__Internal")]
        private static extern void RedditPageOpenUrl(string url);

        [DllImport("__Internal")]
        private static extern void RedditPageConfirm(int id, string text, ConfirmedCallback onConfirmed);
    }
#endif
}
