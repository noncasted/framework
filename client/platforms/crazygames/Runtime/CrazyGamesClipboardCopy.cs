namespace Global.Publisher.CrazyGames
{
    // The SDK clipboard bridge works in the portal iframe, where navigator.clipboard may be blocked.
    public class CrazyGamesClipboardCopy : IClipboardCopy
    {
        public CrazyGamesClipboardCopy(ICrazyGamesSdk sdk)
        {
            _sdk = sdk;
        }

        private readonly ICrazyGamesSdk _sdk;

        public void Copy(string text)
        {
            _sdk.CopyToClipboard(text);
        }
    }
}
