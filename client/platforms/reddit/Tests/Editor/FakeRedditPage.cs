using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.Reddit.Tests
{
    // The page of a test: counts the login prompts, confirms every form.
    public class FakeRedditPage : IRedditPage
    {
        public int Logins { get; private set; }

        public void Share(string title, string text, string data)
        {
        }

        public void Login()
        {
            Logins++;
        }

        public void Toast(string text)
        {
        }

        public void OpenUrl(string url)
        {
        }

        public UniTask<bool> Confirm(IReadOnlyLifetime lifetime, string text)
        {
            return UniTask.FromResult(true);
        }
    }
}
