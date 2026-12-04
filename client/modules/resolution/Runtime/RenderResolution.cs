using Internal;

namespace Global.Resolution
{
    // Hands the resolution of the settings (IResolutionSetting) to the platform and every change of it, at once (the
    // settings have read their save when they were built, so the default Auto is never handed before the saved value):
    // the page changes the render pixel ratio of the running engine (read every frame) and keeps the mode for its next
    // start, so the canvas starts at it before the first frame. In the Auto mode on a phone or a tablet the adaptive resolution
    // (AdaptiveResolution) scales that ratio while the mode lasts.
    public class RenderResolution : IScopeSetup
    {
        public RenderResolution(IResolutionSetting setting, IRenderPixelRatio pixelRatio, IAdaptiveResolution adaptive,
            PlatformOptions platform, ILog<RenderResolution> log)
        {
            _setting = setting;
            _pixelRatio = pixelRatio;
            _adaptive = adaptive;
            _platform = platform;
            _log = log;
        }

        private readonly IResolutionSetting _setting;
        private readonly IRenderPixelRatio _pixelRatio;
        private readonly IAdaptiveResolution _adaptive;
        private readonly PlatformOptions _platform;
        private readonly ILog _log;

        public void OnSetup(IReadOnlyLifetime lifetime)
        {
            _setting.Resolution.View(lifetime, Apply);
        }

        private void Apply(IReadOnlyLifetime lifetime, ResolutionMode mode)
        {
            _pixelRatio.Apply(mode);
            _log.Info("{Mode}", mode);

            if (mode == ResolutionMode.Auto && _platform.IsMobile == true)
                _adaptive.Run(lifetime);
        }
    }
}
