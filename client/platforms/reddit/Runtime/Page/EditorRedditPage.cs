using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.Reddit
{
    // The editor has no page of Reddit: a share, a login prompt, a toast and a link are logged, a comment is confirmed at
    // once.
    public class EditorRedditPage : IRedditPage
    {
        public EditorRedditPage(ILog<EditorRedditPage> log)
        {
            _log = log;
        }

        private readonly ILog<EditorRedditPage> _log;

        public void Share(string title, string text, string data)
        {
            _log.Info("Share \"{Title}\": {Text} {Data}", title, text, data);
        }

        public void Login()
        {
            _log.Info("Login prompt");
        }

        public void Toast(string text)
        {
            _log.Info("Toast: {Text}", text);
        }

        public void OpenUrl(string url)
        {
            _log.Info("Open {Url}", url);
        }

        public UniTask<bool> Confirm(IReadOnlyLifetime lifetime, string text)
        {
            _log.Info("Confirm: {Text}", text);
            return UniTask.FromResult(true);
        }
    }
}
