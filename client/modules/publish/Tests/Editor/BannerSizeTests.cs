using NUnit.Framework;
using UnityEngine;

namespace Global.Publisher.Tests
{
    // The standard sizes in pixels of a banner and by the names the platforms give them ("728x90").
    public class BannerSizeTests
    {
        [TestCase(BannerSize.Leaderboard728x90, 728, 90, "728x90")]
        [TestCase(BannerSize.Medium300x250, 300, 250, "300x250")]
        [TestCase(BannerSize.Mobile320x50, 320, 50, "320x50")]
        [TestCase(BannerSize.Main468x60, 468, 60, "468x60")]
        [TestCase(BannerSize.LargeMobile320x100, 320, 100, "320x100")]
        public void Size_PixelsAndName(BannerSize size, int width, int height, string name)
        {
            Assert.AreEqual(new Vector2Int(width, height), size.Pixels());
            Assert.AreEqual(name, size.Name());
        }
    }
}
