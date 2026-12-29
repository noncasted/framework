using System;
using Cysharp.Threading.Tasks;

namespace Internal;

public interface INetworkSession
{
    INetworkUsersCollection Users { get; }
    IReadOnlyLifetime Lifetime { get; }

    // The ticket (from the meta: LobbyResult.Ticket or IMatchmaking.GetSessionTicket) names the user and the
    // session; it is accepted once, within a minute of its issue.
    UniTask Start(IReadOnlyLifetime lifetime, string serverUrl, string ticket);
}

public class NetworkSession : INetworkSession
{
    public NetworkSession(
        INetworkSessionCallbacks callbacks,
        INetworkUsersCollection users,
        ISessionConnection connection,
        INetworkConnection networkConnection,
        ILog<NetworkSession> log)
    {
        _callbacks = callbacks;
        _connection = connection;
        _networkConnection = networkConnection;
        _log = log;
        Users = users;
    }

    private readonly INetworkSessionCallbacks _callbacks;
    private readonly ISessionConnection _connection;
    private readonly INetworkConnection _networkConnection;
    private readonly ILog _log;

    // As the timeout of a request: the local user follows the response to the authorization.
    private static readonly TimeSpan LocalUserTimeout = TimeSpan.FromSeconds(20);

    private ILifetime _lifetime;

    public INetworkUsersCollection Users { get; }
    public IReadOnlyLifetime Lifetime => _lifetime;

    public async UniTask Start(IReadOnlyLifetime lifetime, string serverUrl, string ticket)
    {
        if (_lifetime is { IsTerminated: false })
            throw new InvalidOperationException("[Network] [Session] Session is already started");

        lifetime.Token.ThrowIfCancellationRequested();
        var attempt = lifetime.Child();
        _lifetime = attempt;

        try
        {
            _log.Info("Starting session connection...");
            await _connection.Connect(attempt, serverUrl, ticket);
            attempt.Token.ThrowIfCancellationRequested();
            _log.Info("Session connection established.");
            _log.Info("Waiting for local user data...");
            await WaitLocalUser(attempt);
            attempt.Token.ThrowIfCancellationRequested();

            _log.Info("Local user data received.");
            _log.Info("Starting session services");
            await _callbacks.InvokeSessionSetupCompleted(attempt);
            attempt.Token.ThrowIfCancellationRequested();
        }
        catch
        {
            if (ReferenceEquals(_lifetime, attempt))
                _lifetime = null;

            attempt.Terminate();
            throw;
        }
    }

    // The server sends the local user right after the authorization. A connection lost before it never brings
    // it, and a server that does not send it is a failed entry, not an endless wait.
    private async UniTask WaitLocalUser(IReadOnlyLifetime attempt)
    {
        await UniTask
              .WaitUntil(() => Users.Local != null || _networkConnection.Writer.IsClosed == true,
                  cancellationToken: attempt.Token)
              .Timeout(LocalUserTimeout, DelayType.Realtime);

        if (Users.Local == null)
            throw new OperationCanceledException("[Network] [Session] The connection is lost before the local user data");
    }
}