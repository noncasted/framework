using Internal;
using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    // The login is offered to a guest of the portal on a domain with accounts; the prompt is true for a login.
    public class CrazyGamesLoginTests
    {
        [Test]
        public void IsOffered_GuestOfThePortal()
        {
            var sdk = new FakeCrazyGamesSdk();

            Assert.That(new CrazyGamesLogin(sdk).IsOffered(new Lifetime()).GetAwaiter().GetResult(), Is.True);
        }

        [Test]
        public void IsOffered_LoggedIn_False()
        {
            var sdk = new FakeCrazyGamesSdk();
            sdk.LogIn("Neo");

            Assert.That(new CrazyGamesLogin(sdk).IsOffered(new Lifetime()).GetAwaiter().GetResult(), Is.False);
        }

        [Test]
        public void IsOffered_NoAccountsOnTheDomain_False()
        {
            var sdk = new FakeCrazyGamesSdk();
            sdk.SetUserAccountAvailable(false);

            Assert.That(new CrazyGamesLogin(sdk).IsOffered(new Lifetime()).GetAwaiter().GetResult(), Is.False);
        }

        [Test]
        public void Prompt_LoggedIn_True()
        {
            var sdk = new FakeCrazyGamesSdk();
            var prompt = new CrazyGamesLogin(sdk).Prompt(new Lifetime());

            sdk.AnswerAuthPrompt("Neo");

            Assert.That(prompt.GetAwaiter().GetResult(), Is.True);
        }

        [TestCase("userAlreadySignedIn", true)]
        [TestCase("userCancelled", false)]
        [TestCase("showAuthPromptInProgress", false)]
        public void Prompt_Error(string code, bool expected)
        {
            var sdk = new FakeCrazyGamesSdk();
            var prompt = new CrazyGamesLogin(sdk).Prompt(new Lifetime());

            sdk.FailAuthPrompt(code);

            Assert.That(prompt.GetAwaiter().GetResult(), Is.EqualTo(expected));
        }

        [Test]
        public void Prompt_LifetimeEnds_False()
        {
            var sdk = new FakeCrazyGamesSdk();
            var lifetime = new Lifetime();
            var prompt = new CrazyGamesLogin(sdk).Prompt(lifetime);

            lifetime.Terminate();

            Assert.That(prompt.GetAwaiter().GetResult(), Is.False);
            Assert.That(sdk.AuthPrompts, Is.EqualTo(1));
        }
    }
}
