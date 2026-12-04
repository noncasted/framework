using System;
using System.Collections.Generic;
using Internal;
using UnityEngine;

namespace Global.Publisher.CrazyGames
{
    // The overlay banners of the CrazyGames SDK (SDK.banner.requestOverlayBanners). The SDK takes the whole set of the
    // banners on the screen at each request: a banner missing from it is removed, a known id is kept as it is, a new id
    // is a new banner. So every show has a new id, and each show and each end requests the set of the shows that live.
    // The SDK scales a banner with the width of the game frame: 922 pixels of a banner across it (crazygames-sdk-v3.js,
    // getScale). The rules of the portal allow at most two banners on a screen: a third at once is a bug of the game.
    public class CrazyGamesBanners : IPlatformBanners
    {
        public CrazyGamesBanners(ICrazyGamesSdk sdk)
        {
            _sdk = sdk;
        }

        public const float ReferenceWidth = 922f;
        public const int MaxShown = 2;

        private readonly ICrazyGamesSdk _sdk;
        private readonly List<CrazyGamesBannerRequest> _shown = new();

        public bool IsAvailable => true;
        public float FrameWidth => ReferenceWidth;

        public void Show(IReadOnlyLifetime lifetime, BannerSize size, Vector2 center)
        {
            if (center.x < 0f || center.x > 1f || center.y < 0f || center.y > 1f)
                throw new ArgumentOutOfRangeException(nameof(center), center, "[CrazyGames] A banner centred outside the frame");

            if (_shown.Count == MaxShown)
                throw new InvalidOperationException($"[CrazyGames] More than {MaxShown} banners at once (the rules of the portal)");

            var banner = new CrazyGamesBannerRequest(Guid.NewGuid().ToString("N"), size, center);

            _shown.Add(banner);
            Request();

            lifetime.Listen(() =>
            {
                _shown.Remove(banner);
                Request();
            });
        }

        private void Request()
        {
            _sdk.RequestBanners(CrazyGamesBannerRequest.ToJson(_shown.ToArray()));
        }
    }
}
