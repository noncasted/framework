using CrazyGames;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    public class CrazyGamesUserTests
    {
        [Test]
        public void Guest_HasNoNameOrAvatar()
        {
            var sdk = new FakeCrazyGamesSdk();
            var user = new CrazyGamesUser(sdk);

            Assert.That(user.GetName().GetAwaiter().GetResult(), Is.Null);
            Assert.That(user.GetAvatarUrl().GetAwaiter().GetResult(), Is.Null);
            Assert.That(sdk.ProfileRequests, Is.EqualTo(1));
        }

        [Test]
        public void PendingNameAndAvatar_ShareOneRequest()
        {
            var sdk = new FakeCrazyGamesSdk();
            sdk.DeferProfile();
            var user = new CrazyGamesUser(sdk);

            Assert.That(sdk.ProfileRequests, Is.Zero);

            var name = user.GetName();
            var avatar = user.GetAvatarUrl();
            Assert.That(sdk.ProfileRequests, Is.EqualTo(1));

            sdk.AnswerProfile(new PortalUser
            {
                username = "Neo",
                profilePictureUrl = "https://example.com/avatar.png"
            });

            Assert.That(name.GetAwaiter().GetResult(), Is.EqualTo("Neo"));
            Assert.That(avatar.GetAwaiter().GetResult(), Is.EqualTo("https://example.com/avatar.png"));
            Assert.That(user.GetName().GetAwaiter().GetResult(), Is.EqualTo("Neo"));
            Assert.That(sdk.ProfileRequests, Is.EqualTo(1));
        }

        [Test]
        public void LoginListener_StopsWithItsLifetime()
        {
            var sdk = new FakeCrazyGamesSdk();
            var user = new CrazyGamesUser(sdk);
            var lifetime = new Lifetime();
            var calls = 0;
            user.ListenLogin(lifetime, () => calls++);

            sdk.LogInWhileRunning("Neo");
            Assert.That(calls, Is.EqualTo(1));

            lifetime.Terminate();
            Assert.That(sdk.AuthListeners, Is.Empty);
            sdk.LogInWhileRunning("Trinity");
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void LoginListener_IsNotAddedToTerminatedLifetime()
        {
            var sdk = new FakeCrazyGamesSdk();
            var user = new CrazyGamesUser(sdk);
            var lifetime = new Lifetime();
            lifetime.Terminate();

            user.ListenLogin(lifetime, () => Assert.Fail("Terminated listener received a login"));

            Assert.That(sdk.AuthListeners, Is.Empty);
        }
    }
}
