using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Internal.Tests;

public class AssetGroupTests
{
    [Test]
    public void Release_WhileLoading_UnloadsWhenTheLoadCompletes()
    {
        var group = new TestGroup();

        var retain = group.Retain();
        group.Release();

        CollectionAssert.AreEqual(new[] { "load" }, group.Log);

        group.CompleteLoad();

        CollectionAssert.AreEqual(new[] { "load", "loaded", "unload" }, group.Log);
        Assert.IsFalse(group.IsLoaded);
        Assert.AreEqual(UniTaskStatus.Succeeded, retain.Status);
    }

    [Test]
    public void ReleaseAndRetain_WhileLoading_KeepTheSameLoad()
    {
        var group = new TestGroup();

        group.Retain().NoAwait();
        group.Release();
        var retain = group.Retain();

        group.CompleteLoad();

        CollectionAssert.AreEqual(new[] { "load", "loaded" }, group.Log);
        Assert.IsTrue(group.IsLoaded);
        Assert.AreEqual(UniTaskStatus.Succeeded, retain.Status);

        group.Release();

        CollectionAssert.AreEqual(new[] { "load", "loaded", "unload" }, group.Log);
    }

    [Test]
    public void FailedLoad_IsUnloaded_TheNextRetainLoadsAgain()
    {
        var group = new TestGroup();

        var failed = group.Retain();
        group.FailLoad();

        Assert.AreEqual(UniTaskStatus.Faulted, failed.Status);
        Assert.Throws<InvalidOperationException>(() => failed.GetAwaiter().GetResult());
        CollectionAssert.AreEqual(new[] { "load", "unload" }, group.Log);
        Assert.IsFalse(group.IsLoaded);

        // The failed retain is still a retain: its owner releases it.
        group.Release();

        var retry = group.Retain();
        group.CompleteLoad();

        Assert.AreEqual(UniTaskStatus.Succeeded, retry.Status);
        Assert.IsTrue(group.IsLoaded);

        group.Release();

        Assert.IsFalse(group.IsLoaded);
    }

    // The unload of a failed load throws: the awaiters of Retain still get the error of the load.
    [Test]
    public void FailedLoad_UnloadThrows_RetainFails()
    {
        var group = new TestGroup();
        group.FailUnload();
        LogAssert.Expect(LogType.Exception, new Regex("unload failed"));

        var retain = group.Retain();
        group.FailLoad();

        Assert.AreEqual(UniTaskStatus.Faulted, retain.Status, "Retain waits for a load that is over");
        Assert.Throws<InvalidOperationException>(() => retain.GetAwaiter().GetResult());
        group.Release();
    }

    // Released while loading, the unload throws: the awaiters of Retain are not left waiting.
    [Test]
    public void ReleasedWhileLoading_UnloadThrows_RetainCompletes()
    {
        var group = new TestGroup();
        group.FailUnload();
        LogAssert.Expect(LogType.Exception, new Regex("unload failed"));

        var retain = group.Retain();
        group.Release();
        group.CompleteLoad();

        Assert.AreEqual(UniTaskStatus.Succeeded, retain.Status, "Retain waits for a load that is over");
    }

    [Test]
    public void Release_WithoutRetain_Throws()
    {
        var group = new TestGroup();

        Assert.Throws<InvalidOperationException>(() => group.Release());
    }

    [UnityTest]
    public IEnumerator LoadAssetGroup_FailedLoad_ReleasedWithTheScope() => UniTask.ToCoroutine(async () =>
    {
        var group = new TestGroup();
        var builder = new TestScopeBuilder();

        var load = builder.LoadAssetGroup(group, "Test");
        group.FailLoad();

        var isFailed = false;

        try
        {
            await load;
        }
        catch (InvalidOperationException)
        {
            isFailed = true;
        }

        Assert.IsTrue(isFailed);

        await builder.Events.InvokeAfterDispose();

        // Nobody holds the group now: one retain and one release load and unload it.
        group.Log.Clear();
        var retain = group.Retain();
        group.CompleteLoad();
        await retain;
        group.Release();

        CollectionAssert.AreEqual(new[] { "load", "loaded", "unload" }, group.Log);
    });

    [Test]
    public void UnloadAll_WhileLoading_CancelsLoadAndLeavesReplacementUntouched()
    {
        var group = new TestGroup();

        var firstRetain = group.Retain();
        var firstLifetime = group.LastLoadLifetime;
        var firstPending = group.Pending;

        AssetGroup.UnloadAll();

        Assert.IsTrue(firstLifetime.IsTerminated);
        Assert.IsFalse(group.IsLoaded);
        CollectionAssert.AreEqual(new[] { "load", "cancel" }, group.Log);

        var secondRetain = group.Retain();
        group.CompleteLoad();

        Assert.IsTrue(group.IsLoaded);
        Assert.AreEqual(UniTaskStatus.Succeeded, secondRetain.Status);

        // Stale load completing after replacement started must not unload or touch the replacement.
        firstPending.TrySetResult();

        Assert.IsTrue(group.IsLoaded);
        Assert.AreEqual(UniTaskStatus.Succeeded, firstRetain.Status);
        CollectionAssert.AreEqual(new[] { "load", "cancel", "load", "loaded", "loaded" }, group.Log);

        group.Release();
        group.Release();
        Assert.IsFalse(group.IsLoaded);
    }

    [Test]
    public void UnloadAll_WhileLoading_NoReplacement_StaleLoadUnloads()
    {
        var group = new TestGroup();

        var retain = group.Retain();
        AssetGroup.UnloadAll();
        group.CompleteLoad();

        Assert.IsFalse(group.IsLoaded);
        Assert.AreEqual(UniTaskStatus.Succeeded, retain.Status);
        CollectionAssert.AreEqual(new[] { "load", "cancel", "loaded", "unload" }, group.Log);

        group.Release();
    }

    [Test]
    public void EnsureLoaded_LoadImmediatelyThrows_CallsUnloadFailedGroup()
    {
        var group = new TestPreloadedFailGroup();

        Assert.Throws<InvalidOperationException>(() => group.EnsureLoaded());
        Assert.IsFalse(group.IsLoaded);
        CollectionAssert.AreEqual(new[] { "load-now", "unload-failed" }, group.Log);
    }

    [Test]
    public void Release_UnloadThrows_StillClearsIsLoaded()
    {
        var group = new TestGroup();

        group.Retain().NoAwait();
        group.CompleteLoad();
        group.FailUnload();

        Assert.Throws<InvalidOperationException>(() => group.Release());
        Assert.IsFalse(group.IsLoaded);
    }

    [Test]
    public void UnloadAll_OneGroupThrows_StillUnloadsOtherGroups()
    {
        var failing = new TestGroup();
        var healthy = new TestGroup();

        failing.Retain().NoAwait();
        failing.CompleteLoad();
        failing.FailUnload();

        healthy.Retain().NoAwait();
        healthy.CompleteLoad();

        Assert.Throws<InvalidOperationException>(AssetGroup.UnloadAll);
        Assert.IsFalse(failing.IsLoaded);
        Assert.IsFalse(healthy.IsLoaded);
        CollectionAssert.AreEqual(new[] { "load", "loaded", "unload" }, healthy.Log);

        failing.Release();
        healthy.Release();
    }

    internal sealed class TestGroup : AssetGroup
    {
        private UniTaskCompletionSource _pending;
        private bool _failsToUnload;

        public readonly List<string> Log = new();

        public UniTaskCompletionSource Pending => _pending;
        public IReadOnlyLifetime LastLoadLifetime { get; private set; }

        public void FailUnload()
        {
            _failsToUnload = true;
        }

        public void CompleteLoad()
        {
            _pending.TrySetResult();
        }

        public void FailLoad()
        {
            _pending.TrySetException(new InvalidOperationException("The load failed"));
        }

        protected override async UniTask LoadGroup()
        {
            Log.Add("load");
            LastLoadLifetime = LoadLifetime;
            var pending = new UniTaskCompletionSource();
            _pending = pending;
            await pending.Task;
            Log.Add("loaded");
        }

        protected override void CancelLoad()
        {
            Log.Add("cancel");
        }

        protected override void UnloadGroup()
        {
            Log.Add("unload");

            if (_failsToUnload == true)
                throw new InvalidOperationException("unload failed");
        }
    }

    private sealed class TestPreloadedFailGroup : AssetGroup
    {
        public readonly List<string> Log = new();

        public override bool IsPreloaded => true;

        protected override UniTask LoadGroup()
        {
            return UniTask.CompletedTask;
        }

        protected override void LoadImmediately()
        {
            Log.Add("load-now");
            throw new InvalidOperationException("immediate load failed");
        }

        protected override void UnloadGroup()
        {
            Log.Add("unload");
        }

        protected override void UnloadFailedGroup()
        {
            Log.Add("unload-failed");
        }
    }

    private sealed class TestScopeBuilder : IScopeBuilder
    {
        private readonly Lifetime _lifetime = new();

        public IContainerRegistry Registry => throw new NotSupportedException();
        public IEventLoop Events { get; } = new EventLoop();
        public IReadOnlyLifetime Lifetime => _lifetime;
        public ServiceScopeSceneLoader SceneLoader => throw new NotSupportedException();
        public ScopeContent Content => throw new NotSupportedException();
        public IServiceScopeBinder Binder => throw new NotSupportedException();
        public ILifetime ScopeLifetime => _lifetime;
        public bool IsMock => false;
    }
}
