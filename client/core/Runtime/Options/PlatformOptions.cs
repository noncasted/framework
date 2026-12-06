using System;
using UnityEngine;

namespace Internal
{
    [Serializable]
    public class PlatformOptions
    {
        [SerializeField] private PlatformType _platform = PlatformType.Website;

        // How long the start waits for the SDK of a platform to initialise (CrazyGames: its script, blocked by an
        // adblocker or the network, never answers). After it the game starts without the platform: no ads, no moments,
        // the saves of the website. The init also preloads the saves of the player, so it is not cut short.
        [SerializeField] [Min(1f)] private float _sdkInitTimeoutSeconds = 8f;

        // The Encryption Key of the CrazyGames leaderboard (Developer Portal, Leaderboard settings: 32 bytes in base64),
        // which encrypts a submitted score; empty - the game has no leaderboard there and submits nothing. Not a secret:
        // a client-side key is in every build by design, the portal checks the bounds and the cooldown of the scores.
        [SerializeField] private string _crazyGamesLeaderboardKey = string.Empty;

        private static Func<bool> _mobileCheck;

        // A build gets Telegram, Steam, WebStress, CrazyGames or Reddit from the define of its profile (web_telegram, steam_*,
        // web_stress, crazygames, reddit), not from this shared asset: the builds would overwrite one field. The serialized
        // Telegram, Steam, CrazyGames or Reddit is for the editor only (a debug run of the platform: the debug API of
        // Telegram, a running Steam client for Steam, the editor mode of the CrazyGames SDK, the editor Devvit API).
        public PlatformType PlatformType
        {
            get
            {
#if PLATFORM_TELEGRAM
                return PlatformType.Telegram;
#elif PLATFORM_STEAM
                return PlatformType.Steam;
#elif PLATFORM_STRESS
                return PlatformType.WebStress;
#elif PLATFORM_CRAZYGAMES
                return PlatformType.CrazyGames;
#elif PLATFORM_REDDIT
                return PlatformType.Reddit;
#else
                if (_platform == PlatformType.Telegram && IsEditor == false)
                    throw new InvalidOperationException(
                        "[Platform] PlatformType.Telegram without the PLATFORM_TELEGRAM define: build with the web_telegram profile");

                if (_platform == PlatformType.Steam && IsEditor == false)
                    throw new InvalidOperationException(
                        "[Platform] PlatformType.Steam without the PLATFORM_STEAM define: build with a steam_* profile");

                if (_platform == PlatformType.WebStress && IsEditor == false)
                    throw new InvalidOperationException(
                        "[Platform] PlatformType.WebStress without the PLATFORM_STRESS define: build with the web_stress profile");

                if (_platform == PlatformType.CrazyGames && IsEditor == false)
                    throw new InvalidOperationException(
                        "[Platform] PlatformType.CrazyGames without the PLATFORM_CRAZYGAMES define: build with the crazygames profile");

                if (_platform == PlatformType.Reddit && IsEditor == false)
                    throw new InvalidOperationException(
                        "[Platform] PlatformType.Reddit without the PLATFORM_REDDIT define: build with the reddit profile");

                return _platform;
#endif
            }
        }

        public TimeSpan SdkInitTimeout => TimeSpan.FromSeconds(_sdkInitTimeoutSeconds);

        public string CrazyGamesLeaderboardKey => _crazyGamesLeaderboardKey;

        // Unity's own check (it misses iPadOS, which reports itself as a Mac); a platform module with a better check of
        // its own calls SetMobileCheck.
        public bool IsMobile => _mobileCheck?.Invoke() ?? Application.isMobilePlatform;

        public static void SetMobileCheck(Func<bool> check)
        {
            _mobileCheck = check;
        }

        public bool IsEditor
        {
            get
            {
#if UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }
    }
}