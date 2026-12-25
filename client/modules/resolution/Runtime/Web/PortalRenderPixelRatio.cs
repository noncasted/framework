using System.Runtime.InteropServices;
using Internal;

namespace Global.Resolution;

// A portal that loads the build into its own page (CrazyGames) has no render-resolution.js: the mode changes nothing there
// and the engine renders at the pixel ratio of the browser, but Apply still calls PortalRenderResolutionScale(1, 0) so
// ?dpr= is parsed and applied in every mode, and the adaptive scale goes straight to the running engine
// (PortalRenderResolution.jslib: Module.devicePixelRatio, read every frame).
public class PortalRenderPixelRatio : IRenderPixelRatio
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern void PortalRenderResolutionScale(float scale, float minRatio);

    [DllImport("__Internal")]
    private static extern bool RenderResolutionIsIos();
#else
    private static void PortalRenderResolutionScale(float scale, float minRatio) =>
        throw JsLibStub.Missing();

    private static bool RenderResolutionIsIos() =>
        throw JsLibStub.Missing();
#endif

    public void Apply(ResolutionMode mode)
    {
        PortalRenderResolutionScale(1f, 0f);
    }

    public void Scale(float scale, float minRatio)
    {
        PortalRenderResolutionScale(scale, minRatio);
    }

    public bool IsIos => RenderResolutionIsIos();
}
