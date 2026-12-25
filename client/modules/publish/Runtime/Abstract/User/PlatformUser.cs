using System;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher;

public interface IPlatformUser
{
    // The name of the user logged in to the platform; null for a guest or a platform without accounts.
    UniTask<string> GetName(IReadOnlyLifetime lifetime);

    // The platform profile picture URL; null when the user has no platform avatar.
    UniTask<string> GetAvatarUrl(IReadOnlyLifetime lifetime);

    // Observe logins to the platform while the game runs, for as long as the lifetime lasts.
    void ListenLogin(IReadOnlyLifetime lifetime, Action listener);
}

// Default user for a platform without account data.
public class PlatformUser : IPlatformUser
{
    public UniTask<string> GetName(IReadOnlyLifetime lifetime)
    {
        return UniTask.FromResult<string>(null);
    }

    public UniTask<string> GetAvatarUrl(IReadOnlyLifetime lifetime)
    {
        return UniTask.FromResult<string>(null);
    }

    public void ListenLogin(IReadOnlyLifetime lifetime, Action listener)
    {
    }
}
