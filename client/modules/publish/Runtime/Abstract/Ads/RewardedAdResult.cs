namespace Global.Publisher
{
    public enum RewardedAdResult
    {
        // Watched to the end (CrazyGames: adFinished): the only result that gives the reward.
        Granted = 1,

        // The ad was requested but failed or was not filled (CrazyGames: adError unfilled, adCooldown, other).
        Failed = 2,

        // The session shows no ads: the platform has none, ads are disabled or blocked (CrazyGames: adsDisabled, adblock).
        Unavailable = 3
    }
}
