using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    public class CrazyGamesPlatformServicesTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void OfflineMode_UsesTheSdk(bool isOffline)
        {
            var sdk = new FakeCrazyGamesSdk();
            sdk.SetOfflineMode(isOffline);
            var offlineMode = new CrazyGamesOfflineMode(sdk);

            Assert.That(offlineMode.IsOffline, Is.EqualTo(isOffline));
        }

        [Test]
        public void ClipboardCopy_PassesTextToTheSdk()
        {
            var sdk = new FakeCrazyGamesSdk();
            var clipboard = new CrazyGamesClipboardCopy(sdk);

            clipboard.Copy("https://example.com/invite");

            Assert.That(sdk.Clipboard, Is.EqualTo(new[] { "https://example.com/invite" }));
        }
    }
}
