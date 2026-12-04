using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Internal;
using NUnit.Framework;
using UnityEngine;

namespace Global.Publisher.CrazyGames.Tests
{
    // The overlay banners: a show requests the whole set with a new banner centred at its point (the anchor, the pivot
    // in the middle, no position), the end of the show requests the set without it, an empty set clears; at most two
    // at once.
    public class CrazyGamesBannersTests
    {
        private static readonly Regex Banner = new(
            "^\\{\"id\":\"(?<id>[0-9a-f]{32})\",\"size\":\"(?<size>[0-9]+x[0-9]+)\"," +
            "\"position\":\\{\"x\":0\\.0,\"y\":0\\.0\\}," +
            "\"anchor\":\\{\"x\":(?<x>[0-9.]+),\"y\":(?<y>[0-9.]+)\\}," +
            "\"pivot\":\\{\"x\":0\\.5,\"y\":0\\.5\\}\\}$");

        private FakeCrazyGamesSdk _sdk;
        private CrazyGamesBanners _banners;
        private Lifetime _scope;

        [SetUp]
        public void SetUp()
        {
            _sdk = new FakeCrazyGamesSdk();
            _banners = new CrazyGamesBanners(_sdk);
            _scope = new Lifetime();
        }

        [TearDown]
        public void TearDown()
        {
            _scope.Terminate();
        }

        [Test]
        public void Getters_OfferBannersOverAFrameOf922()
        {
            Assert.IsTrue(_banners.IsAvailable);
            Assert.AreEqual(922f, _banners.FrameWidth);
        }

        [Test]
        public void Show_RequestsTheBannerAtItsCentre()
        {
            _banners.Show(_scope.Child(), BannerSize.Mobile320x50, new Vector2(0.5f, 0.25f));

            Assert.AreEqual(1, _sdk.BannerRequests.Count);
            var banners = Items(_sdk.BannerRequests[0]);
            Assert.AreEqual(1, banners.Length);

            var match = Banner.Match(banners[0]);
            Assert.IsTrue(match.Success, banners[0]);
            Assert.AreEqual("320x50", match.Groups["size"].Value);
            Assert.AreEqual(0.5f, float.Parse(match.Groups["x"].Value, CultureInfo.InvariantCulture));
            Assert.AreEqual(0.25f, float.Parse(match.Groups["y"].Value, CultureInfo.InvariantCulture));
        }

        [Test]
        public void End_RequestsTheSetWithoutTheBanner()
        {
            var first = _scope.Child();
            var second = _scope.Child();

            _banners.Show(first, BannerSize.Mobile320x50, new Vector2(0.5f, 0.1f));
            _banners.Show(second, BannerSize.Medium300x250, new Vector2(0.8f, 0.5f));
            var secondId = Id(Items(_sdk.BannerRequests[1])[1]);

            first.Terminate();

            Assert.AreEqual(3, _sdk.BannerRequests.Count);
            var left = Items(_sdk.BannerRequests[2]);
            Assert.AreEqual(1, left.Length);
            Assert.AreEqual(secondId, Id(left[0]), "the banner that lives keeps its id: the SDK keeps it as it is");

            second.Terminate();

            Assert.AreEqual("[]", _sdk.BannerRequests[3]);
        }

        [Test]
        public void ShowAgain_IsANewBanner()
        {
            var first = _scope.Child();
            _banners.Show(first, BannerSize.Mobile320x50, new Vector2(0.5f, 0.1f));
            first.Terminate();

            _banners.Show(_scope.Child(), BannerSize.Mobile320x50, new Vector2(0.5f, 0.2f));

            Assert.AreNotEqual(Id(Items(_sdk.BannerRequests[0])[0]), Id(Items(_sdk.BannerRequests[2])[0]));
        }

        [Test]
        public void ThirdAtOnce_Throws()
        {
            _banners.Show(_scope.Child(), BannerSize.Mobile320x50, new Vector2(0.5f, 0.1f));
            _banners.Show(_scope.Child(), BannerSize.Mobile320x50, new Vector2(0.5f, 0.9f));

            Assert.Throws<InvalidOperationException>(() =>
                _banners.Show(_scope.Child(), BannerSize.Mobile320x50, new Vector2(0.5f, 0.5f)));
            Assert.AreEqual(2, _sdk.BannerRequests.Count);
        }

        [Test]
        public void CentreOutsideTheFrame_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _banners.Show(_scope.Child(), BannerSize.Mobile320x50, new Vector2(0.5f, 1.2f)));
            Assert.AreEqual(0, _sdk.BannerRequests.Count);
        }

        // The objects of the JSON array (they hold no nested arrays).
        private static string[] Items(string json)
        {
            Assert.IsTrue(json.StartsWith("[") && json.EndsWith("]"), json);
            return Regex.Split(json.Substring(1, json.Length - 2), "(?<=\\}\\}),(?=\\{)");
        }

        private static string Id(string banner)
        {
            return Banner.Match(banner).Groups["id"].Value;
        }
    }
}
