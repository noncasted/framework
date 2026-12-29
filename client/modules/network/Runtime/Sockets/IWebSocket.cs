using System;
using Cysharp.Threading.Tasks;

namespace Internal;

// Threading contract: Received and Closed are invoked on the main
// thread, and Connect and Send return control on the main thread.
// Nothing higher in the stack (reader, writer, commands) has to think about threads.
public interface IWebSocket
{
    IViewableDelegate<byte[]> Received { get; }

    // The connection was lost not on our initiative: the server closed it, the network failed, a socket
    // error. Invoked once with the close code and a reason for the log. Not invoked when the lifetime
    // is terminated locally.
    IViewableDelegate<SocketCloseInfo> Closed { get; }

    UniTask Connect();
    // The bytes are the caller's again when the returned task completes (the writer sends from a buffer it
    // reuses): a socket that keeps them longer copies them.
    UniTask Send(ArraySegment<byte> bytes);

    // The connection is found lost by this client (NetworkConnectionWatchdog: the server is silent): reported
    // through Closed as a loss (1006 with the reason), and the socket is broken off without a
    // leave, so the server sees a loss too. Nothing is invoked if the loss is already reported.
    void Drop(string reason);
}