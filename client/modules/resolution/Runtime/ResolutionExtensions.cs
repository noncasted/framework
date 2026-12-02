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
        // the setting changes nothing.
        public static IScopeBuilder AddResolution(this IScopeBuilder builder, bool isOwnPage)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (isOwnPage == true)
            {
                builder.Register<WebRenderPixelRatio>()
                       .As<IRenderPixelRatio>();
            }
            else
            {
                builder.Register<NoRenderPixelRatio>()
                       .As<IRenderPixelRatio>();
            }
#else
            builder.Register<NoRenderPixelRatio>()
                   .As<IRenderPixelRatio>();
#endif

            builder.Register<RenderResolution>()
                   .As<IScopeSetup>();

            return builder;
        }
    }
}
