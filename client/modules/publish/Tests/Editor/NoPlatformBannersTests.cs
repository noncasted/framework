using System;
using Internal;
using NUnit.Framework;
using UnityEngine;

namespace Global.Publisher.Tests
{
    // A platform without banners offers none: the game shows no slot, and a call of a banner member there is a bug of
    // the caller.
    public class NoPlatformBannersTests
    {
        [Test]
        public void IsAvailable_False()
        {
            Assert.IsFalse(new NoPlatformBanners().IsAvailable);
        }

        [Test]
        public void FrameWidth_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => _ = new NoPlatformBanners().FrameWidth);
        }

        [Test]
        public void Show_Throws()
        {
            var lifetime = new Lifetime();

            Assert.Throws<InvalidOperationException>(() =>
                new NoPlatformBanners().Show(lifetime, BannerSize.Mobile320x50, new Vector2(0.5f, 0.5f)));

            lifetime.Terminate();
        }
    }
}
