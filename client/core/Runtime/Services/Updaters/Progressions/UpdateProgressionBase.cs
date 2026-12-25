using System;

namespace Internal;

public abstract class UpdateProgressionBase : UpdaterWaitBase, IUpdateProgression
{
    public UpdateProgressionBase(IReadOnlyLifetime lifetime, IUpdater updater, float time, Action<float> callback)
        : base(lifetime, updater)
    {
        if (time < 0f || float.IsNaN(time))
            throw new ArgumentOutOfRangeException(nameof(time), time, "The time of a progression is negative");

        _targetTime = time;
        _callback = callback;
    }

    private readonly Action<float> _callback;
    private readonly float _targetTime;

    private float _currentTime;

    public void PassDelta(float delta)
    {
        _currentTime += delta;

        // A progression of zero time is done on its first update: the division would give NaN and never reach 1.
        // A long last frame passes the end of the time: the callback gets exactly 1 there, never more.
        var progress = _targetTime > 0f ? Math.Min(_currentTime / _targetTime, 1f) : 1f;

        // The error ends the wait: repeated each frame it would never reach the end of the time.
        try
        {
            _callback?.Invoke(progress);
        }
        catch (Exception exception)
        {
            Fail(exception);
            return;
        }

        if (progress >= 1f)
            Complete();
    }

    protected override void Register(IReadOnlyLifetime lifetime, IUpdater updater)
    {
        Setup(lifetime, updater);
    }

    protected abstract void Setup(IReadOnlyLifetime lifetime, IUpdater updater);
}
