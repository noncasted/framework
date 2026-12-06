using System;

namespace Global.Publisher.Reddit
{
    // The answer of GET /api/platform/user. The names are those of the JSON of the server.
    [Serializable]
    public class RedditUserBody
    {
        public bool loggedIn;
        public string name;
    }
}
