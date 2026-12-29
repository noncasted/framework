using Internal;
using NUnit.Framework;

namespace Global.Publisher.Tests;

public class PlatformLobbyPresenceTests
{
    [Test]
    public void JoinableAfterShow_OwnerEnds_ClearsPresence()
    {
        var owner = new Lifetime();
        var joinable = new ViewableProperty<bool>(false);
        string connect = null;
        var presence = new PlatformLobbyPresence((code, open) => connect = open ? code : null, () => connect = null);

        try
        {
            presence.Show(owner, "A", joinable);
            joinable.Set(true);
            Assert.AreEqual("A", connect);
        }
        finally
        {
            owner.Terminate();
        }

        Assert.IsNull(connect);
    }

    [Test]
    public void ClosedReplacement_ClearsOldPresenceAndIgnoresOldUpdates()
    {
        var owner = new Lifetime();
        var first = owner.Child();
        var joinable = new ViewableProperty<bool>(true);
        var leaves = 0;
        string connect = null;
        var presence = new PlatformLobbyPresence((code, open) => connect = open ? code : null, () => leaves++);

        try
        {
            presence.Show(first, "A", joinable);
            presence.Show(owner, "B", new ViewableProperty<bool>(false));
            Assert.IsNull(connect);
            joinable.Set(false);
            joinable.Set(true);
            first.Terminate();
            Assert.IsNull(connect);
            Assert.AreEqual(0, leaves);
        }
        finally
        {
            owner.Terminate();
        }

        Assert.AreEqual(1, leaves);
    }
}
