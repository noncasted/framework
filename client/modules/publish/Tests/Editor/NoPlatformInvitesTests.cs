using System;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.Tests
{
    // A platform without invites offers nothing to invite with: the game shows the code of the lobby by hand, and a
    // call of an invite member there is a bug of the caller.
    public class NoPlatformInvitesTests
    {
        [Test]
        public void Getters_OfferNoInvites()
        {
            var invites = new NoPlatformInvites();

            Assert.AreEqual(InviteKind.None, invites.Invite);
            Assert.IsFalse(invites.IsInstantMultiplayer);
            Assert.IsNull(invites.JoinRequest.Value);
        }

        [Test]
        public void ConsumeJoinRequest_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => new NoPlatformInvites().ConsumeJoinRequest());
        }

        [Test]
        public void ShowInLobby_Throws()
        {
            var lifetime = new Lifetime();
            var isJoinable = new ViewableProperty<bool>(true);

            Assert.Throws<InvalidOperationException>(() =>
                new NoPlatformInvites().ShowInLobby(lifetime, "ABCD", isJoinable));

            lifetime.Terminate();
        }

        [Test]
        public void OpenInviteDialog_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => new NoPlatformInvites().OpenInviteDialog("ABCD"));
        }

        [Test]
        public void MakeInviteLink_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => new NoPlatformInvites().MakeInviteLink("ABCD"));
        }
    }
}
