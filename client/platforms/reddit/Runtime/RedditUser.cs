using System;
using Cysharp.Threading.Tasks;
using Internal;
using UnityEngine;

namespace Global.Publisher.Reddit
{
    // The Reddit user of the web view, read once while the scope is built (GET /api/platform/user). A viewer of the feed
    // may be logged out: no name, no saves on the server, the login may be offered.
    public class RedditUser
    {
        public RedditUser(bool isLoggedIn, string name)
        {
            if (isLoggedIn == true && string.IsNullOrEmpty(name) == true)
                throw new ArgumentException("[RedditUser] A logged in user without a name", nameof(name));

            IsLoggedIn = isLoggedIn;
            Name = isLoggedIn == true ? name : null;
        }

        private static readonly ILog _log = Logs.Of<RedditUser>();

        public static RedditUser LoggedOut { get; } = new(false, null);

        public bool IsLoggedIn { get; }

        // The Reddit name (without u/); null when logged out.
        public string Name { get; }

        // No answer or a refusal of the server: the session runs as a logged out viewer (the saves of the page, the
        // login offered), the server is not asked again.
        public static async UniTask<RedditUser> Read(IDevvitApi api, IReadOnlyLifetime lifetime)
        {
            string answer;

            try
            {
                answer = await api.Get(lifetime, RedditPaths.User);
            }
            catch (DevvitApiException exception)
            {
                _log.Warning("The Reddit user is not known, the session is logged out: {Message}", exception.Message);
                return LoggedOut;
            }

            return Parse(answer);
        }

        // An answer of another shape is a broken contract of the server: it throws.
        public static RedditUser Parse(string json)
        {
            if (string.IsNullOrEmpty(json) == true)
                throw new InvalidOperationException($"[RedditUser] {RedditPaths.User} answered nothing");

            var body = JsonUtility.FromJson<RedditUserBody>(json);

            if (body == null)
                throw new InvalidOperationException($"[RedditUser] {RedditPaths.User} answered not a user: {json}");

            return new RedditUser(body.loggedIn, body.name);
        }
    }
}
