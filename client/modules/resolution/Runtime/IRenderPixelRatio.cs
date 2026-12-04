namespace Global.Resolution
{
    // The platform side of the resolution setting: the page (render-resolution.js) turns the mode into the render pixel ratio
    // of the canvas; the adaptive resolution of the Auto mode scales that ratio (1: as the mode gives it), never under
    // minRatio.
    public interface IRenderPixelRatio
    {
        void Apply(ResolutionMode mode);

        void Scale(float scale, float minRatio);
    }
}
