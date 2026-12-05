using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher
{
    // The login to the account of the platform the game may offer to a guest of the platform (CrazyGames: the button
    // "Log in with CrazyGames" of the settings); NoPlatformLogin where the platform has no accounts. What the login
    // changes reaches the game by the platform itself (CrazyGames reloads the page through the auth listener of the game).
    public interface IPlatformLogin
    {
        // The platform has accounts here and the user is not logged in: the login may be offered.
        UniTask<bool> IsOffered(IReadOnlyLifetime lifetime);

        // The login prompt of the platform, only from a click of the player and only when offered; true when the user
        // has logged in, false when the prompt was closed or failed.
        UniTask<bool> Prompt(IReadOnlyLifetime lifetime);
    }
}
