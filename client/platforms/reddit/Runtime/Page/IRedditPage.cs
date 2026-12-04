using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.Reddit
{
    // The effects of the page of Reddit around the game (@devvit/web/client): the share sheet, the login prompt, a toast,
    // the form that confirms a comment posted for the player, a link out. The page in a WebGL player, a log in the editor
    // (EditorRedditPage).
    public interface IRedditPage
    {
        // showShareSheet: the title and the text of the post of the share; data (JSON, up to 1024 bytes) comes back to
        // the game that opens it. Nothing to wait for: a failure is logged by the page.
        void Share(string title, string text, string data);

        // showLoginPrompt for a logged out viewer; a login reloads the web view.
        void Login();

        // showToast: a short text over the page. Nothing to wait for: a failure is logged by the page.
        void Toast(string text);

        // navigateTo: a Reddit url (a post, a subreddit, a user) or an allowed external one.
        void OpenUrl(string url);

        // showForm with the text of a comment: true when the player accepts to post it in his name.
        UniTask<bool> Confirm(IReadOnlyLifetime lifetime, string text);
    }
}
