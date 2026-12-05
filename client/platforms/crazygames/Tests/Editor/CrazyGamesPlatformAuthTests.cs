using Internal;
using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    // The token of a logged in user is the ticket; a guest of the portal, a domain without accounts, a failure of the SDK
    // and the end of the lifetime give no ticket.
    public class CrazyGamesPlatformAuthTests
    {
        [Test]
        public void LoggedIn_TheTokenIsTheTicket()
        {
            var sdk = new FakeCrazyGamesSdk();
            var credentials = new CrazyGamesPlatformAuth(sdk).GetCredentials(new Lifetime());

            sdk.AnswerToken("jwt");

            var result = credentials.GetAwaiter().GetResult();
            Assert.That(result.Type, Is.EqualTo(PlatformAuthType.CrazyGames));
            Assert.That(result.Ticket, Is.EqualTo("jwt"));
        }

        [TestCase("userNotAuthenticated")]
        [TestCase("unexpectedError")]
        public void TokenError_NoTicket(string code)
        {
            var sdk = new FakeCrazyGamesSdk();
            var credentials = new CrazyGamesPlatformAuth(sdk).GetCredentials(new Lifetime());

            sdk.FailToken(code);

            Assert.That(credentials.GetAwaiter().GetResult().Ticket, Is.Null);
        }

        [Test]
        public void NoAccountsOnTheDomain_NoTicket_TheTokenIsNotAsked()
        {
            var sdk = new FakeCrazyGamesSdk();
            sdk.SetUserAccountAvailable(false);

            var result = new CrazyGamesPlatformAuth(sdk).GetCredentials(new Lifetime()).GetAwaiter().GetResult();

            Assert.That(result.Ticket, Is.Null);
            Assert.That(sdk.TokenRequests, Is.EqualTo(0));
        }

        [Test]
        public void LifetimeEnds_NoTicket()
        {
            var sdk = new FakeCrazyGamesSdk();
            var lifetime = new Lifetime();
            var credentials = new CrazyGamesPlatformAuth(sdk).GetCredentials(lifetime);

            lifetime.Terminate();

            Assert.That(credentials.GetAwaiter().GetResult().Ticket, Is.Null);
        }
    }
}
