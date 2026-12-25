using Internal;

namespace Global.Resolution;

// Outside a WebGL player the render pixel ratio is not scaled, so adaptive resolution does nothing.
public class NoAdaptiveResolution : IAdaptiveResolution
{
    public void Run(IReadOnlyLifetime lifetime)
    {
    }
}
