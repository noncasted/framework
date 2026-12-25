using System;
using CrazyGames;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.CrazyGames;

// The profile is read once per scope, shared by the username and avatar lookups. A live login is reported
// separately so the game can reload the scope and read the account's data.
public class CrazyGamesUser : IPlatformUser
{
    public CrazyGamesUser(ICrazyGamesSdk sdk)
    {
        _sdk = sdk;
        _profile = UniTask.Lazy(sdk.GetUser);
    }

    private readonly ICrazyGamesSdk _sdk;
    private readonly AsyncLazy<PortalUser> _profile;

    public async UniTask<string> GetName(IReadOnlyLifetime lifetime)
    {
        var profile = await _profile.Task.AttachExternalCancellation(lifetime.Token);
        return profile?.username;
    }

    public async UniTask<string> GetAvatarUrl(IReadOnlyLifetime lifetime)
    {
        var profile = await _profile.Task.AttachExternalCancellation(lifetime.Token);
        return profile?.profilePictureUrl;
    }

    public void ListenLogin(IReadOnlyLifetime lifetime, Action listener)
    {
        if (lifetime.IsTerminated == true)
            return;

        Action<PortalUser> onAuth = _ => listener();

        _sdk.AddAuthListener(onAuth);
        lifetime.Listen(() => _sdk.RemoveAuthListener(onAuth));
    }
}
