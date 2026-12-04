namespace Global.Publisher
{
    public enum PlatformAuthType
    {
        // The guest saved between runs (its id and secret): web, itch.
        Guest,

        // The signed Telegram.WebApp.initData: nothing of the guest is sent or saved.
        Telegram,

        // A Steam auth ticket for the Web API and the persona name: nothing of the guest is sent or saved.
        Steam,

        // The token of the user logged in to the CrazyGames portal (a JWT the backend checks by the keys of CrazyGames),
        // sent with the guest of the device, which the backend may bind to the account; no ticket for a guest of the
        // portal.
        CrazyGames
    }
}
