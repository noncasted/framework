using Shared;

namespace Game.Session;

public static class UserExtensions
{
    extension(IUser user)
    {
        public void Send(INetworkContext context)
        {
            user.Connection.Send(context);
        }

        public void Send(INetworkContext context, int requestId)
        {
            user.Connection.Respond(context, requestId);
        }
    }
}
