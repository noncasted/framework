using System;
using Cysharp.Threading.Tasks;

namespace Internal;

// Common wait lifecycle over an updater: binds a child lifetime, resolves on completion or failure, and cancels
// when the outer lifetime ends first.
public abstract class UpdaterWaitBase
{
    protected UpdaterWaitBase(IReadOnlyLifetime lifetime, IUpdater updater)
    {
        _lifetime = lifetime.Child();
        _updater = updater;
    }

    private readonly IUpdater _updater;
    private readonly ILifetime _lifetime;
    private readonly UniTaskCompletionSource _completion = new();

    public async UniTask Process()
    {
        Register(_lifetime, _updater);
        _lifetime.Listen(Cancel);
        await _completion.Task;
    }

    protected void Complete()
    {
        _completion.TrySetResult();
        _lifetime.Terminate();
    }

    protected void Fail(Exception exception)
    {
        _completion.TrySetException(exception);
        _lifetime.Terminate();
    }

    protected abstract void Register(IReadOnlyLifetime lifetime, IUpdater updater);

    // The lifetime ended before completion: the wait is cancelled. After completion or failure this is ignored.
    private void Cancel()
    {
        _completion.TrySetCanceled();
    }
}
