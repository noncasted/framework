namespace Global.Resolution
{
    // Outside a WebGL player the screen keeps its resolution: the setting and the adaptive scale change nothing there.
    public class NoRenderPixelRatio : IRenderPixelRatio
    {
        public void Apply(ResolutionMode mode)
        {
        }

        public void Scale(float scale, float minRatio)
        {
        }

        public bool IsIos => false;
    }
}
