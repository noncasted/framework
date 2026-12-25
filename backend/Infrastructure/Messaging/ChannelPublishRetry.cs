using Microsoft.Extensions.Logging;

namespace Infrastructure;

// The channel has no sequence for a message that never got in: without a retry the other hosts keep the old
// value until their next reload (a gap of the channel or a restart).
public static class ChannelPublishRetry
{
    private const int Attempts = 5;
    private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(200);

    public static async Task Publish(
        IMessaging messaging,
        IRuntimeChannelId channelId,
        object message,
        ILogger logger,
        string stateName)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await messaging.PublishChannel(channelId, message);
                return;
            }
            catch (Exception e) when (attempt < Attempts)
            {
                logger.LogWarning(e, "[State] Publishing {Type} failed (attempt {Attempt}/{Max}), retrying",
                    stateName, attempt, Attempts);

                await Task.Delay(_retryDelay * attempt);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException(
                    $"{stateName} is saved and applied on this host but not published: the other hosts keep the old value until they reload it.",
                    e);
            }
        }
    }
}
