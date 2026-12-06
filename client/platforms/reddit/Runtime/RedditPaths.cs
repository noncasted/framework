namespace Global.Publisher.Reddit
{
    // The routes of the kit of the Devvit server the platform calls (Devvit~/src/server/platform).
    public static class RedditPaths
    {
        // GET -> RedditUserBody.
        public const string User = "/api/platform/user";

        // GET -> RedditSavesBody ("" for none, 401 logged out); POST RedditSavesBody -> { ok } (413 above the limit).
        public const string Saves = "/api/platform/saves";

        // POST {}: Reddit Journeys App.Ready.
        public const string AppReady = "/api/platform/journeys/app-ready";
    }
}
