using System;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.Reddit.Tests
{
    // The login is offered only to a logged out viewer; the prompt opens the login of the page and tells nothing back
    // (a login reloads the page).
    public class RedditLoginTests
    {
        [Test]
        public void IsOffered_LoggedOut()
        {
            var login = new RedditLogin(RedditUser.LoggedOut, new FakeRedditPage());

            Assert.IsTrue(login.IsOffered(new Lifetime()).GetAwaiter().GetResult());
        }

        [Test]
        public void IsOffered_LoggedIn_False()
        {
            var login = new RedditLogin(new RedditUser(true, "neo"), new FakeRedditPage());

            Assert.IsFalse(login.IsOffered(new Lifetime()).GetAwaiter().GetResult());
        }

        [Test]
        public void Prompt_OpensTheLoginOfThePage()
        {
            var page = new FakeRedditPage();
            var login = new RedditLogin(RedditUser.LoggedOut, page);

            var isLoggedIn = login.Prompt(new Lifetime()).GetAwaiter().GetResult();

            Assert.IsFalse(isLoggedIn);
            Assert.AreEqual(1, page.Logins);
        }

        [Test]
        public void Prompt_LoggedIn_Throws()
        {
            var login = new RedditLogin(new RedditUser(true, "neo"), new FakeRedditPage());

            Assert.Catch<InvalidOperationException>(() => login.Prompt(new Lifetime()));
        }
    }
}
