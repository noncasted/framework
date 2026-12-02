namespace Global.Resolution
{
    // Outside a WebGL player, or in the page of a portal without render-resolution.js (AddResolution), the screen keeps
    // its resolution: the setting changes nothing there.
    public class NoRenderPixelRatio : IRenderPixelRatio
    {
        public void Apply(ResolutionMode mode)
        {
        }
    }
}
