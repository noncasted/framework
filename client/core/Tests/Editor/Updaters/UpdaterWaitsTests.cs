using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace Internal.Tests;

// The waits over the time of an updater: they count its deltas and end with cancellation when the lifetime ends.
public class UpdaterWaitsTests
{
    [Test]
    public void RunDelay_EndsAfterTheTimeOfTheUpdater()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();

        var wait = updater.RunDelay(lifetime, 0.25f);

        updater.Tick(0.1f);
        updater.Tick(0.1f);

        Assert.AreEqual(UniTaskStatus.Pending, wait.Status);

        updater.Tick(0.1f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        Assert.AreEqual(0, updater.UpdateCount);

        lifetime.Terminate();
    }

    [Test]
    public void RunDelay_LifetimeEnds_IsCanceled()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();

        var wait = updater.RunDelay(lifetime, 1f);
        lifetime.Terminate();

        Assert.AreEqual(UniTaskStatus.Canceled, wait.Status);
    }

    [Test]
    public void RunUpdateAction_LifetimeEnds_IsCanceled()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();

        var wait = updater.RunUpdateAction(lifetime, _ => { });
        lifetime.Terminate();

        Assert.AreEqual(UniTaskStatus.Canceled, wait.Status);
    }

    [Test]
    public void RunUpdateActionForTime_CountsTheDeltasOfTheUpdater()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var deltas = new List<float>();

        var wait = updater.RunUpdateAction(lifetime, 0.25f, deltas.Add);

        // A paused updater does not move the time of the action.
        updater.Pause();
        updater.Tick(1f);
        updater.Continue();

        Assert.AreEqual(UniTaskStatus.Pending, wait.Status);

        updater.Tick(0.1f);
        updater.Tick(0.1f);

        Assert.AreEqual(UniTaskStatus.Pending, wait.Status);

        updater.Tick(0.1f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        Assert.AreEqual(0, updater.UpdateCount);
        Assert.AreEqual(4, deltas.Count);

        lifetime.Terminate();
    }

    [Test]
    public void RunDelay_SingleLargeFrame_CompletesOnFirstTick()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();

        var wait = updater.RunDelay(lifetime, 0.25f);
        updater.Tick(1f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        Assert.AreEqual(0, updater.UpdateCount);

        lifetime.Terminate();
    }

    [Test]
    public void RunUpdateActionForTime_SingleLargeFrame_InvokesOnceAndCompletes()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var deltas = new List<float>();

        var wait = updater.RunUpdateAction(lifetime, 0.25f, deltas.Add);
        updater.Tick(1f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        Assert.AreEqual(0, updater.UpdateCount);
        CollectionAssert.AreEqual(new[] { 1f }, deltas);

        lifetime.Terminate();
    }

    [Test]
    public void RunDelay_ZeroTime_CompletesOnFirstTick()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();

        var wait = updater.RunDelay(lifetime, 0f);
        updater.Tick(0.1f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        Assert.AreEqual(0, updater.UpdateCount);

        lifetime.Terminate();
    }

    [Test]
    public void RunUpdateActionForTime_ZeroTime_CompletesWithoutInvokingCallback()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var deltas = new List<float>();

        var wait = updater.RunUpdateAction(lifetime, 0f, deltas.Add);
        updater.Tick(0.1f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        Assert.AreEqual(0, updater.UpdateCount);
        CollectionAssert.IsEmpty(deltas);

        lifetime.Terminate();
    }

    [TestCase(-0.1f)]
    [TestCase(float.NaN)]
    public void TimedWaits_NegativeOrNaNTime_Throw(float invalidTime)
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var curve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        var target = new GameObject("Shake");

        try
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => updater.RunDelay(lifetime, invalidTime));
            Assert.Throws<ArgumentOutOfRangeException>(() => updater.RunUpdateAction(lifetime, invalidTime, _ => { }));
            Assert.Throws<ArgumentOutOfRangeException>(() => updater.Tween(lifetime, invalidTime, EaseType.Linear, _ => { }));
            Assert.Throws<ArgumentOutOfRangeException>(() => updater.Tween(lifetime, invalidTime, curve, _ => { }));
            Assert.Throws<ArgumentOutOfRangeException>(() => updater.ShakePosition(lifetime, target.transform, invalidTime, Vector3.one, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => updater.CreateProgression(lifetime, invalidTime, _ => { }));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new Curve(invalidTime, curve));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CurveInstance(new InvalidCurveDefinition(invalidTime, curve)));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(target);
            lifetime.Terminate();
        }
    }

    [Test]
    public void RunPostUpdate_CallsBackEveryPostUpdateUntilTheLifetimeEnds()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var deltas = new List<float>();

        updater.RunPostUpdate(lifetime, deltas.Add);

        updater.TickPost(0.1f);
        updater.TickPost(0.2f);
        lifetime.Terminate();
        updater.TickPost(0.3f);

        CollectionAssert.AreEqual(new[] { 0.1f, 0.2f }, deltas);
    }

    [Test]
    public void RunPostUpdate_Frame_AllocatesNothing()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var calls = 0;

        updater.RunPostUpdate(lifetime, _ => calls++);

        FrameAllocations.AssertNone("a PostUpdate of RunPostUpdate", 1000, () => updater.TickPost(0.02f));
        Assert.AreEqual(1000 + FrameAllocations.DefaultWarmup, calls);

        lifetime.Terminate();
    }

    [Test]
    public void Progression_LifetimeEnds_IsCanceled()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();

        var wait = updater.Progression(lifetime, 1f, _ => { });
        lifetime.Terminate();

        Assert.AreEqual(UniTaskStatus.Canceled, wait.Status);
    }

    // A long last frame passes the end of the time: the callback still gets exactly 1, not more.
    [Test]
    public void Progression_LongLastFrame_EndsWithOne()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var progress = new List<float>();

        var wait = updater.Progression(lifetime, 1f, progress.Add);

        updater.Tick(0.5f);
        updater.Tick(0.9f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        CollectionAssert.AreEqual(new[] { 0.5f, 1f }, progress);

        lifetime.Terminate();
    }

    [Test]
    public void Progression_ZeroTime_CompletesWithFullProgress()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var progress = new List<float>();

        var wait = updater.Progression(lifetime, 0f, progress.Add);

        updater.Pause();
        updater.Tick(0.1f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        CollectionAssert.AreEqual(new[] { 1f }, progress);

        lifetime.Terminate();
    }

    [Test]
    public void CurveProgression_ZeroTime_CompletesWithTheEndOfTheCurve()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();
        var values = new List<float>();

        var wait = updater.CurveProgression(lifetime, AnimationCurve.Linear(0f, 0f, 1f, 2f), 0f, values.Add);

        updater.Pause();
        updater.Tick(0.1f);

        Assert.AreEqual(UniTaskStatus.Succeeded, wait.Status);
        CollectionAssert.AreEqual(new[] { 2f }, values);

        lifetime.Terminate();
    }

    [Test]
    public void Tween_LifetimeEnds_IsCanceled()
    {
        var lifetime = new Lifetime();
        var updater = new ManualUpdater();

        var wait = updater.Tween(lifetime, 1f, EaseType.Linear, _ => { });
        lifetime.Terminate();

        Assert.AreEqual(UniTaskStatus.Canceled, wait.Status);
    }

    [Test]
    public void CurveInstance_ZeroTime_IsFinishedAtOnce()
    {
        var curve = new Curve(0f, AnimationCurve.Linear(0f, 0f, 1f, 2f));
        var instance = curve.CreateInstance();

        var value = instance.StepForward(0f);

        Assert.AreEqual(2f, value);
        Assert.AreEqual(1f, instance.Progress);
        Assert.IsTrue(instance.IsFinished);

        // Back on a curve without length is its start.
        Assert.AreEqual(0f, instance.StepBack(0f));
        Assert.AreEqual(0f, instance.Progress);
    }

    private sealed class InvalidCurveDefinition : ICurveDefinition
    {
        public InvalidCurveDefinition(float time, AnimationCurve animation)
        {
            Time = time;
            Animation = animation;
        }

        public float Time { get; }
        public AnimationCurve Animation { get; }

        public CurveInstance CreateInstance()
        {
            return new CurveInstance(this);
        }
    }
}
