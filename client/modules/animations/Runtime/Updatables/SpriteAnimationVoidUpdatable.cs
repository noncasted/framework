using System;

namespace Internal;

public class SpriteAnimationVoidUpdatable : IUpdatableSpriteAnimation
{
    public SpriteAnimationVoidUpdatable(ISpriteAnimationRenderer renderer, IFrameProvider frameProvider)
    {
        _renderer = renderer;
        _frameProvider = frameProvider;
    }

    private readonly ISpriteAnimationRenderer _renderer;
    private readonly IFrameProvider _frameProvider;

    private double _duration;
    private double _timer;
    private int _frameCount;

    // The first frame is drawn at once: drawn by the first Update, the previous sprite stayed for a frame.
    public void Start(float time)
    {
        if (float.IsFinite(time) == false || time <= 0f)
            throw new ArgumentOutOfRangeException(nameof(time), time, "[Animations] Duration must be finite and positive");

        var count = _frameProvider.FrameCount;

        if (count <= 0)
            throw new InvalidOperationException("[Animations] The sprite animation has no frames");

        var frameTime = time / count;

        if (frameTime <= 0f)
            throw new ArgumentOutOfRangeException(nameof(time), time, "[Animations] Duration per frame underflowed to zero");

        _duration = time;
        _frameCount = count;
        _timer = 0;

        _renderer.SetSprite(_frameProvider.GetFrame(0));
    }

    // The frame time remainder carries over, and a long delta skips several frames: the animation
    // lasts its own time at any frame rate. Durations such as reload rely on this.
    public bool Update(float deltaTime)
    {
        return Advance(deltaTime, false);
    }

    // The same, and the end of the round wraps to the first frame with the time left over.
    public void UpdateLooped(float deltaTime)
    {
        Advance(deltaTime, true);
    }

    public void Dispose()
    {
    }

    private bool Advance(float deltaTime, bool isLooped)
    {
        _timer += deltaTime;

        if (_timer >= _duration)
        {
            if (!isLooped)
            {
                _renderer.SetSprite(_frameProvider.GetFrame(_frameCount - 1));
                return true;
            }

            // Repeated subtraction can stop making progress when a frame is shorter than the timer's precision.
            _timer %= _duration;
        }

        var index = (int)(_timer * _frameCount / _duration);
        _renderer.SetSprite(_frameProvider.GetFrame(Math.Clamp(index, 0, _frameCount - 1)));
        return false;
    }
}
