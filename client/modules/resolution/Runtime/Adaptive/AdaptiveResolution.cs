using Internal;
using UnityEngine;

namespace Global.Resolution
{
    // Feeds AdaptiveResolutionRule with the time of each frame on the updater, hands the scale of each level to the platform
    // and remembers it for the next start (the first start of iOS and iPadOS begins at IosStartLevel); at the end of its lifetime the platform gets the whole ratio back.
    public class AdaptiveResolution : IAdaptiveResolution, IUpdatable
    {
        public AdaptiveResolution(AdaptiveResolutionOptions options, IUpdater updater, IRenderPixelRatio pixelRatio,
            AdaptiveResolutionMemory memory, ILog<AdaptiveResolution> log)
        {
            _options = options;
            _updater = updater;
            _pixelRatio = pixelRatio;
            _memory = memory;
            _log = log;
        }

        private readonly AdaptiveResolutionOptions _options;
        private readonly IUpdater _updater;
        private readonly IRenderPixelRatio _pixelRatio;
        private readonly AdaptiveResolutionMemory _memory;
        private readonly ILog _log;

        private AdaptiveResolutionRule _rule;

        public void Run(IReadOnlyLifetime lifetime)
        {
            var level = _memory.TryGetLevel(out var remembered) == true ? remembered :
                _pixelRatio.IsIos == true ? _options.IosStartLevel : 0;

            _rule = new AdaptiveResolutionRule(_options, level);
            _pixelRatio.Scale(_rule.Scale(_rule.Level), _options.MinRatio);
            _updater.Add(lifetime, this);
            lifetime.Listen(() => _pixelRatio.Scale(1f, _options.MinRatio));
        }

        public void OnUpdate(float delta)
        {
            var limit = Application.targetFrameRate;
            var rate = limit > 0 && limit < _options.MaxRate ? limit : _options.MaxRate;

            if (_rule.Feed(Time.realtimeSinceStartupAsDouble, 1000d / rate) == false)
                return;

            var scale = _rule.Scale(_rule.Level);
            _memory.Remember(_rule.Level);
            _pixelRatio.Scale(scale, _options.MinRatio);
            _log.Info("Adaptive: level {Level}, scale {Scale}", _rule.Level, System.Math.Round(scale, 3));
        }
    }
}
