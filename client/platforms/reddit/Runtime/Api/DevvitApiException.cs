using System;

namespace Global.Publisher.Reddit
{
    // What the network did to a request of the Devvit server: no answer (status 0: the network, the timeout) or a status
    // that is not 2xx, with the text of the answer (the body of a 409, for one).
    public class DevvitApiException : Exception
    {
        public DevvitApiException(string path, int status, string text) : base(
            $"{path}: {(status == 0 ? "no answer" : $"status {status}")}: {text}")
        {
            Status = status;
            Text = text;
        }

        public int Status { get; }
        public string Text { get; }

        // No answer or a failure of the server: the same request may pass later. Any other status is an answer about the
        // request.
        public bool IsTransient => Status == 0 || Status >= 500;

        // What the status means to the game; None for a status the client never causes (403, 413, ...): a broken contract.
        public DevvitRefusal Refusal => Status switch
        {
            0 => DevvitRefusal.Unavailable,
            400 => DevvitRefusal.BadRequest,
            401 => DevvitRefusal.NoLogin,
            404 => DevvitRefusal.NotFound,
            409 => DevvitRefusal.Conflict,
            422 => DevvitRefusal.Implausible,
            429 => DevvitRefusal.Exhausted,
            >= 500 => DevvitRefusal.Unavailable,
            _ => DevvitRefusal.None
        };
    }
}
