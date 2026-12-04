using System;

namespace Global.Publisher.Reddit
{
    // The body of GET / POST /api/platform/saves: the whole saves of the player as one JSON text, "" for none. The name is
    // that of the JSON of the server.
    [Serializable]
    public class RedditSavesBody
    {
        public string json;
    }
}
