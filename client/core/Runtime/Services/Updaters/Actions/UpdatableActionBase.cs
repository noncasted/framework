using System;

namespace Internal;

public abstract class UpdatableActionBase : UpdaterWaitBase, IUpdatableAction
{
    protected UpdatableActionBase(
        IReadOnlyLifetime lifetime,
        IUpdater updater,
        Action<float> callback,
        Func<bool> predicate) : base(lifetime, updater)
    {
        _callback = callback;
        _predicate = predicate;
    }

    private readonly Action<float> _callback;
    private readonly Func<bool> _predicate;

    protected void PassDelta(float delta)
    {
        // The error ends the wait: repeated each frame it would never reach the end of the predicate.
        try
        {
            if (_predicate.Invoke() == false)
            {
                Complete();
                return;
            }

            _callback?.Invoke(delta);
        }
        catch (Exception exception)
        {
            Fail(exception);
        }
    }

    protected override void Register(IReadOnlyLifetime lifetime, IUpdater updater)
    {
        ListenUpdate(lifetime, updater);
    }

    protected abstract void ListenUpdate(IReadOnlyLifetime lifetime, IUpdater updater);
}