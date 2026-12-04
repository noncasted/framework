using Internal;

namespace Global.Resolution
{
    // The adaptive resolution of the Auto mode on a phone or a tablet (AdaptiveResolution): runs for a lifetime, the whole ratio
    // comes back at its end.
    public interface IAdaptiveResolution
    {
        void Run(IReadOnlyLifetime lifetime);
    }
}
