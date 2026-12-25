namespace Global.Publisher;

public class NoPlatformOfflineMode : IPlatformOfflineMode
{
    public bool IsOffline => false;
}
