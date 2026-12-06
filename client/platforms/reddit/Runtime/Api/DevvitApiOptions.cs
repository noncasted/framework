using System;

namespace Global.Publisher.Reddit
{
    // TimeoutSeconds: one request (the Devvit server itself has 30 s for a request).
    public class DevvitApiOptions
    {
        public DevvitApiOptions(float timeoutSeconds)
        {
            if (timeoutSeconds <= 0f)
                throw new ArgumentOutOfRangeException(nameof(timeoutSeconds), timeoutSeconds, "[Devvit] Must be above zero");

            TimeoutSeconds = timeoutSeconds;
        }

        public float TimeoutSeconds { get; }
    }
}
