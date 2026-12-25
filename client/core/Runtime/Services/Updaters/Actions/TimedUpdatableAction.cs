using System;

namespace Internal;

// Time-based updater wait (RunDelay and RunUpdateAction with duration): accumulates delta first, invokes callback
// while time > 0, and completes on the exact tick that reaches time, matching UpdateProgressionBase.
internal sealed class TimedUpdatableAction : UpdaterWaitBase, IUpdatable
{
    public TimedUpdatableAction(IReadOnlyLifetime lifetime, IUpdater updater, float time, Action<float> callback)
        : base(lifetime, updater)
    {
        if (time < 0f || float.IsNaN(time))
            throw new ArgumentOutOfRangeException(nameof(time), time, "The time of an update action is negative");

        _time = time;
        _callback = callback;
    }

    private readonly float _time;
    private readonly Action<float> _callback;

    private float _passed;

    public void OnUpdate(float delta)
    {
        _passed += delta;

        // The error ends the wait: repeated each frame it would never reach the end of the time.
        try
        {
            if (_time > 0f)
                _callback?.Invoke(delta);
        }
        catch (Exception exception)
        {
            Fail(exception);
            return;
        }

        if (_passed >= _time)
            Complete();
    }

    protected override void Register(IReadOnlyLifetime lifetime, IUpdater updater)
    {
        updater.Add(lifetime, this);
    }
}
