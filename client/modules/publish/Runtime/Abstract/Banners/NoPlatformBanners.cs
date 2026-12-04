using System;
using Internal;
using UnityEngine;

namespace Global.Publisher
{
    public class NoPlatformBanners : IPlatformBanners
    {
        public bool IsAvailable => false;

        public float FrameWidth =>
            throw new InvalidOperationException("[Publisher] The frame of a banner is read on a platform without banners");

        public void Show(IReadOnlyLifetime lifetime, BannerSize size, Vector2 center)
        {
            throw new InvalidOperationException("[Publisher] A banner is shown on a platform without banners");
        }
    }
}
