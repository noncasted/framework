using Internal;

namespace Global.Resolution
{
    public static class ResolutionExtensions
    {
        // After the settings of the game, which implement IResolutionSetting: the render resolution (RenderResolution). On
        // WebGL the page takes it through window.renderResolution (WebTemplate~/render-resolution.js, put into the built
        // index.html by RenderResolutionInjection); elsewhere the setting changes nothing.
        // isOwnPage: the build runs in its own index.html. False for a portal that loads Build/*.loader.js into a page of its
        // own (CrazyGames): that page has no render-resolution.js, the engine keeps the pixel ratio of the browser there and
        // the setting changes nothing, only the adaptive scale goes to the engine (PortalRenderPixelRatio).
        // After AddUpdater: the adaptive resolution of the Auto mode on a phone or a tablet runs on the updater; its options
        // are a field of an options asset of the game.
        public static IScopeBuilder AddResolution(this IScopeBuilder builder, bool isOwnPage, AdaptiveResolutionOptions adaptive)
        {
            adaptive.Validate();
#if UNITY_WEBGL && !UNITY_EDITOR
            if (isOwnPage == true)
            {
                builder.Register<WebRenderPixelRatio>()
                       .As<IRenderPixelRatio>();
            }
            else
            {
                builder.Register<PortalRenderPixelRatio>()
                       .As<IRenderPixelRatio>();
            }
#else
            builder.Register<NoRenderPixelRatio>()
                   .As<IRenderPixelRatio>();
#endif

            builder.RegisterInstance(adaptive);
            builder.Register<AdaptiveResolutionMemory>();
            builder.Register<AdaptiveResolution>()
                   .As<IAdaptiveResolution>();

            builder.Register<RenderResolution>()
                   .As<IScopeSetup>();

            return builder;
        }
    }
}
