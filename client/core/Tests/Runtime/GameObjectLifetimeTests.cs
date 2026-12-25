using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Internal.Tests;

// The lifetime of an object follows the Unity messages of its component, so it is tested in play mode.
public class GameObjectLifetimeTests
{
    [UnityTest]
    public IEnumerator HiddenBeforeStart_LifetimeIsLive_EndsWhenTheShownObjectIsHidden()
    {
        var gameObject = new GameObject("Hidden");
        gameObject.SetActive(false);
        var behaviour = gameObject.AddComponent<TestBehaviour>();

        var lifetime = behaviour.GetObjectLifetime();

        Assert.IsFalse(lifetime.IsTerminated);

        gameObject.SetActive(true);
        yield return null;

        Assert.IsFalse(lifetime.IsTerminated);
        Assert.AreSame(lifetime, behaviour.GetObjectLifetime());

        gameObject.SetActive(false);

        Assert.IsTrue(lifetime.IsTerminated);

        Object.Destroy(gameObject);
    }

    // Unity sends no message to an object that has never been active: the lifetime still ends with it.
    [UnityTest]
    public IEnumerator NeverShown_Destroyed_LifetimeEnds()
    {
        var gameObject = new GameObject("Hidden");
        gameObject.SetActive(false);
        var lifetime = gameObject.AddComponent<TestBehaviour>().GetObjectLifetime();

        Object.Destroy(gameObject);
        yield return null;
        yield return null;
        yield return null;

        Assert.IsTrue(lifetime.IsTerminated, "the subscriptions of a screen never shown outlive it");
    }

    [UnityTest]
    public IEnumerator Active_Disabled_LifetimeEnds()
    {
        var gameObject = new GameObject("Active");
        var behaviour = gameObject.AddComponent<TestBehaviour>();
        yield return null;

        var lifetime = behaviour.GetObjectLifetime();
        gameObject.SetActive(false);

        Assert.IsTrue(lifetime.IsTerminated);

        Object.Destroy(gameObject);
    }

    [UnityTest]
    public IEnumerator StartedThenHidden_DestroyedWhileHidden_LifetimeEnds()
    {
        var gameObject = new GameObject("Started");
        var behaviour = gameObject.AddComponent<TestBehaviour>();
        var shown = behaviour.GetObjectLifetime();
        yield return null;

        gameObject.SetActive(false);

        Assert.IsTrue(shown.IsTerminated);

        var lifetime = behaviour.GetObjectLifetime();

        Assert.IsFalse(lifetime.IsTerminated);

        Object.Destroy(gameObject);
        yield return null;

        Assert.IsTrue(lifetime.IsTerminated);
    }

    [UnityTest]
    public IEnumerator HiddenBeforeStart_ShownThenDestroyed_LifetimeEnds()
    {
        var gameObject = new GameObject("Hidden");
        gameObject.SetActive(false);
        var behaviour = gameObject.AddComponent<TestBehaviour>();

        var lifetime = behaviour.GetObjectLifetime();

        gameObject.SetActive(true);
        Object.Destroy(gameObject);
        yield return null;

        Assert.IsTrue(lifetime.IsTerminated);
    }

    [UnityTest]
    public IEnumerator Destroyed_GetObjectLifetimeInDestroyListener_ReturnsTerminatedLifetime()
    {
        var gameObject = new GameObject("Destroyed");
        var behaviour = gameObject.AddComponent<TestBehaviour>();
        yield return null;

        var lifetime = behaviour.GetObjectLifetime();
        IReadOnlyLifetime requestedDuringDestroy = null;
        lifetime.Listen(() => requestedDuringDestroy = behaviour.GetObjectLifetime());

        Object.Destroy(gameObject);
        yield return null;

        Assert.IsTrue(lifetime.IsTerminated);
        Assert.IsNotNull(requestedDuringDestroy);
        Assert.IsTrue(requestedDuringDestroy.IsTerminated);
    }

    [UnityTest]
    public IEnumerator ForceTerminate_GetObjectLifetimeInListener_KeepsNewLifetime()
    {
        var gameObject = new GameObject("Force");
        var behaviour = gameObject.AddComponent<TestBehaviour>();
        yield return null;

        var first = behaviour.GetObjectLifetime();
        var component = gameObject.GetComponent<GameObjectLifetime>();
        IReadOnlyLifetime reentered = null;
        first.Listen(() => reentered = component.GetValidLifetime());

        component.ForceTerminate();

        Assert.IsTrue(first.IsTerminated);
        Assert.IsNotNull(reentered);
        Assert.IsFalse(reentered.IsTerminated);
        Assert.AreSame(reentered, component.GetValidLifetime());

        Object.Destroy(gameObject);
    }
}
