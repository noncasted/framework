namespace Global.Resolution
{
    // The platform side of the resolution setting: the page (render-resolution.js) turns the mode into the render pixel ratio
    // of the canvas; the adaptive resolution of the Auto mode scales that ratio (1: as the mode gives it), never under
    // minRatio.
    public interface IRenderPixelRatio
    {
        void Apply(ResolutionMode mode);

        void Scale(float scale, float minRatio);

        // iOS or iPadOS (iPadOS tells itself a Mac: by its touch points): the adaptive resolution starts low there.
        bool IsIos { get; }
    }
}
