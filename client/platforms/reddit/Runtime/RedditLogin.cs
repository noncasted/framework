using System;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.Reddit
{
    // The login of Reddit offered to a logged out viewer of the feed. The prompt of the page (showLoginPrompt) reloads
    // the web view after a login, so the game starts again as the user; the prompt itself tells nothing back.
    public class RedditLogin : IPlatformLogin
    {
        public RedditLogin(RedditUser user, IRedditPage page)
        {
            _user = user;
            _page = page;
        }

        private readonly RedditUser _user;
        private readonly IRedditPage _page;

        public UniTask<bool> IsOffered(IReadOnlyLifetime lifetime)
        {
            return UniTask.FromResult(_user.IsLoggedIn == false);
        }

        // false: a login reloads the page, this session never sees it.
        public UniTask<bool> Prompt(IReadOnlyLifetime lifetime)
        {
            if (_user.IsLoggedIn == true)
                throw new InvalidOperationException("[RedditLogin] The login is prompted to a logged in user");

            _page.Login();
            return UniTask.FromResult(false);
        }
    }
}
