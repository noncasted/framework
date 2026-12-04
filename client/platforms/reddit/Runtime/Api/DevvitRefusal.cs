namespace Global.Publisher.Reddit
{
    // What a refused request of the Devvit server means to the game (DevvitApiException.Refusal): an answer about the
    // request, shown by the UI, not an error of the game.
    public enum DevvitRefusal
    {
        None = 0,

        // 400: a value the player typed is not accepted (a nickname).
        BadRequest = 1,

        // 401: a viewer without a Reddit login.
        NoLogin = 2,

        // 404: no such thing on the server.
        NotFound = 3,

        // 409: the state is not the one the request needs (a run already finished, a comment already posted).
        Conflict = 4,

        // 422: an implausible result.
        Implausible = 5,

        // 429: the attempts are over.
        Exhausted = 6,

        // No answer or a failure of the server: the same request may pass later.
        Unavailable = 7
    }
}
