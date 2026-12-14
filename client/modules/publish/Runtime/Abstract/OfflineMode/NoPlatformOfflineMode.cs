namespace Global.Publisher
{
    // Whether the platform runs this session in an offline mode of its own.
    public interface IPlatformOfflineMode
    {
        bool IsOffline { get; }
    }

    public class NoPlatformOfflineMode : IPlatformOfflineMode
    {
        public bool IsOffline => false;
    }
}
