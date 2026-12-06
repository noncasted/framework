using System.Text;
using UnityEngine;

namespace Global.Publisher.Reddit
{
    // The /api/platform/* routes of the kit of the Devvit server (Devvit~/src/server/platform) in memory, for the editor
    // and the tests: the user, the saves (401 for a logged out viewer, 413 above RedditSaves.LimitBytes), app-ready.
    // name null: a logged out viewer.
    public static class EditorPlatformRoutes
    {
        public static void Add(EditorDevvitApi api, string name)
        {
            var isLoggedIn = name != null;
            var stored = string.Empty;

            api.Route("GET", RedditPaths.User, _ => JsonUtility.ToJson(new RedditUserBody
            {
                loggedIn = isLoggedIn,
                name = name ?? string.Empty
            }));

            api.Route("GET", RedditPaths.Saves, _ =>
            {
                ThrowIfLoggedOut(isLoggedIn, RedditPaths.Saves);
                return JsonUtility.ToJson(new RedditSavesBody { json = stored });
            });

            api.Route("POST", RedditPaths.Saves, body =>
            {
                ThrowIfLoggedOut(isLoggedIn, RedditPaths.Saves);

                var json = JsonUtility.FromJson<RedditSavesBody>(body).json;

                if (Encoding.UTF8.GetByteCount(json) > RedditSaves.LimitBytes)
                    throw EditorDevvitApi.Refusal(RedditPaths.Saves, 413, "save too large");

                stored = json;
                return "{\"ok\":true}";
            });

            api.Route("POST", RedditPaths.AppReady, _ => "{}");
        }

        private static void ThrowIfLoggedOut(bool isLoggedIn, string path)
        {
            if (isLoggedIn == false)
                throw EditorDevvitApi.Refusal(path, 401, "login required");
        }
    }
}
