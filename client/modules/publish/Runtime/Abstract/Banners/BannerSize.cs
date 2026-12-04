namespace Global.Publisher
{
    // The standard sizes of a banner of a platform, in pixels of a banner (CrazyGames: the static sizes of its in-game
    // banners). Serialized in prefabs: the values never change, a new size takes the next one.
    public enum BannerSize
    {
        Leaderboard728x90 = 0,
        Medium300x250 = 1,
        Mobile320x50 = 2,
        Main468x60 = 3,
        LargeMobile320x100 = 4
    }
}
