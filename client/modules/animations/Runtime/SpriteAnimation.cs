using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Internal;

public class SpriteAnimation : IAnimation, IUpdatable, IScopeSetup
{
    public SpriteAnimation(
        IUpdater updater,
        ISpriteAnimationRenderer renderer,
        float defaultTime,
        Color color,
        IFrameProvider frameProvider)
    {
        _updater = updater;
        _renderer = renderer;
        _defaultTime = defaultTime;
        _color = color;
        _void = new SpriteAnimationVoidUpdatable(renderer, frameProvider);
        _stop = ManualStop;
    }

    private readonly IUpdater _updater;
    private readonly ISpriteAnimationRenderer _renderer;
    private readonly float _defaultTime;
    private readonly Color _color;
    private readonly SpriteAnimationVoidUpdatable _void;
    private readonly Action _stop;

    private SpriteAnimationLoopUpdatable _loop;
    private SpriteAnimationAsyncUpdatable _async;

    private IUpdatableSpriteAnimation _current;
    private IReadOnlyLifetime _lifetime;

    public bool IsPlaying => _current != null;
    public IUpdatableSpriteAnimation Current => _current;

    public void OnSetup(IReadOnlyLifetime lifetime)
    {
        _updater.Add(lifetime, this);
    }

    public void Play(IReadOnlyLifetime lifetime, float time = 0)
    {
        if (!Prepare(ref time))
            return;

        _void.Start(time);
        _current = _void;
        Follow(lifetime);
    }

    public async UniTask PlayAwaited(IReadOnlyLifetime lifetime, float time = 0)
    {
        if (!Prepare(ref time))
            throw new OperationCanceledException();

        _async ??= new SpriteAnimationAsyncUpdatable(_void);

        var process = _async.Process(time);
        _current = _async;
        Follow(lifetime);

        await process;
        ManualStop();
    }

    public void PlayLooped(IReadOnlyLifetime lifetime, float time = 0)
    {
        if (!Prepare(ref time))
            return;

        _loop ??= new SpriteAnimationLoopUpdatable(_void);
        _loop.Start(time);
        _current = _loop;
        Follow(lifetime);
    }

    public void ManualStop()
    {
        var current = _current;
        _current = null;
        _lifetime?.RemoveListener(_stop);
        _lifetime = null;
        current?.Dispose();
    }

    public void OnUpdate(float delta)
    {
        if (_current == null)
            return;

        if (_current.Update(delta))
            ManualStop();
    }

    private bool Prepare(ref float time)
    {
        ManualStop();

        // Cancellation can synchronously start a newer play. It owns the listener and the frame provider now.
        if (_current != null)
            return false;

        _renderer.SetColor(_color);
        if (time == 0f)
            time = _defaultTime;

        return true;
    }

    // The current play ends with its lifetime; the lifetime of an older play has no say any more.
    private void Follow(IReadOnlyLifetime lifetime)
    {
        _lifetime = lifetime;
        lifetime.Listen(_stop);
    }
}