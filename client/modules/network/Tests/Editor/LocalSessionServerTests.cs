using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Game.Session;
using MemoryPack;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Shared;
using UnityEngine;
using UnityEngine.TestTools;

namespace Internal.Tests;

// The offline mode: the client stack (reader, writer) talks to a local session server through a loopback socket
// as to the game gateway - the authorization by the ticket, LocalUpdate, ping, services and their properties,
// refusals as ErrorResponse.
public class LocalSessionServerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [UnityTest]
    public IEnumerator Ticket_Authorized_LocalUpdateFollows() => UniTask.ToCoroutine(async () =>
    {
        using var client = new Client();
        var session = client.Server.Create(SessionType.Match, 1, _ => Array.Empty<IService>());

        var response = await client.Authorize(client.Server.GetTicket(session.Id));

        Assert.AreEqual(SessionAuthStatus.Ok, response.Status);

        var update = await client.WaitOneWay<SharedSessionPlayer.LocalUpdate>();
        Assert.AreEqual(LocalSession.FirstUserIndex, update.Index);
    });

    [UnityTest]
    public IEnumerator UnknownTicket_Refused_SocketClosed() => UniTask.ToCoroutine(async () =>
    {
        using var client = new Client();

        var response = await client.Authorize("offline.unknown");

        Assert.AreEqual(SessionAuthStatus.InvalidTicket, response.Status);
        await client.Closed.Task.Timeout(Timeout);
    });

    [UnityTest]
    public IEnumerator Ping_AnsweredByPong() => UniTask.ToCoroutine(async () =>
    {
        using var client = await Client.Joined();

        client.Writer.WriteOneWay(new SharedSessionLatency.Ping { Id = 7 });

        var pong = await client.WaitOneWay<SharedSessionLatency.Pong>();
        Assert.AreEqual(7, pong.Id);
    });

    [UnityTest]
    public IEnumerator EntityOutOfRange_RefusedWithForbidden() => UniTask.ToCoroutine(async () =>
    {
        using var client = await Client.Joined();

        var request = client.Writer.WriteRequest<SharedSessionEntity.CreateResponse>(new SharedSessionEntity.CreateRequest
        {
            Id = SharedEntityIds.Create(LocalSession.FirstUserIndex + 1, 1),
            Properties = Array.Empty<SharedSessionObject.PropertyUpdate>(),
            Payload = null
        });

        try
        {
            await request.Timeout(Timeout);
            Assert.Fail("The entity out of the range of the user was expected to be refused");
        }
        catch (NetworkRequestException exception)
        {
            Assert.AreEqual(ErrorCode.Forbidden, exception.Code);
        }
    });

    // The guest returns with its ticket before the host has seen its old connection die: the place is its own, so a
    // full session lets it in and the stale connection is dropped.
    [UnityTest]
    public IEnumerator FullSession_ReturnWithStaleConnection_Accepted() => UniTask.ToCoroutine(async () =>
    {
        using var first = new Client();
        var session = first.Server.Create(Guid.NewGuid(), SessionType.Match, 1, _ => Array.Empty<IService>(), TimeSpan.FromSeconds(30));
        var ticket = first.Server.GetTicket(session.Id, Guid.NewGuid(), 0);

        Assert.AreEqual(SessionAuthStatus.Ok, (await first.Authorize(ticket)).Status);

        using var second = new Client(first.Server);
        var response = await second.Authorize(ticket);

        Assert.AreEqual(SessionAuthStatus.Ok, response.Status);
        await second.WaitOneWay<SharedSessionPlayer.LocalUpdate>();
        await first.Closed.Task.Timeout(Timeout);
    });

    [UnityTest]
    public IEnumerator FullSession_AnotherUser_Refused() => UniTask.ToCoroutine(async () =>
    {
        using var first = new Client();
        var session = first.Server.Create(SessionType.Match, 1, _ => Array.Empty<IService>());

        Assert.AreEqual(SessionAuthStatus.Ok, (await first.Authorize(first.Server.GetTicket(session.Id, Guid.NewGuid(), 0))).Status);

        using var second = new Client(first.Server);
        var response = await second.Authorize(first.Server.GetTicket(session.Id, Guid.NewGuid(), 0));

        Assert.AreEqual(SessionAuthStatus.NoReservation, response.Status);
    });

    // A seat that waits for its user in the reconnect window keeps its place, as the admission of the backend.
    [UnityTest]
    public IEnumerator AwaySeat_KeepsItsPlace() => UniTask.ToCoroutine(async () =>
    {
        var serverLifetime = new Lifetime();

        try
        {
            var server = new LocalSessionServer(serverLifetime, "offline://game");
            var session = server.Create(Guid.NewGuid(), SessionType.Match, 2, _ => Array.Empty<IService>(), TimeSpan.FromSeconds(30));

            using var stays = new Client(server);
            Assert.AreEqual(SessionAuthStatus.Ok, (await stays.Authorize(server.GetTicket(session.Id, Guid.NewGuid(), 0))).Status);

            var lost = new Client(server);
            Assert.AreEqual(SessionAuthStatus.Ok, (await lost.Authorize(server.GetTicket(session.Id, Guid.NewGuid(), 0))).Status);
            lost.Dispose();

            await UniTask.WaitUntil(() => session.Core.Users.Count == 1).Timeout(Timeout);

            using var stranger = new Client(server);
            var response = await stranger.Authorize(server.GetTicket(session.Id, Guid.NewGuid(), 0));

            Assert.AreEqual(SessionAuthStatus.NoReservation, response.Status);
        }
        finally
        {
            serverLifetime.Terminate();
        }
    });

    // A request before the authorization fails with the error that says so, not with a NullReferenceException.
    [UnityTest]
    public IEnumerator RequestBeforeAuthorization_FailsWithItsError() => UniTask.ToCoroutine(async () =>
    {
        using var client = new Client();
        client.Server.Create(SessionType.Match, 1, _ => Array.Empty<IService>());
        await client.Connect();

        LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException.*before the session authorization"));

        try
        {
            await client.Writer
                        .WriteRequest<SharedSessionService.GetResponse>(new SharedSessionService.GetRequest
                        {
                            Key = CounterService.ServiceKey,
                            PropertiesIds = Array.Empty<int>()
                        })
                        .Timeout(Timeout);

            Assert.Fail("A request before the authorization was expected to fail");
        }
        catch (NetworkRequestException exception)
        {
            Assert.AreEqual(ErrorCode.Internal, exception.Code);
            StringAssert.Contains("before the session authorization", exception.Message);
        }
    });

    // A service of the session: the client gets its values with the response, its write reaches the service and is
    // not echoed, a write of the service itself is pushed.
    [UnityTest]
    public IEnumerator ServiceProperty_WrittenAndPushed() => UniTask.ToCoroutine(async () =>
    {
        var service = new CounterService();
        using var client = await Client.Joined(service);

        var get = await client.Writer
                              .WriteRequest<SharedSessionService.GetResponse>(new SharedSessionService.GetRequest
                              {
                                  Key = CounterService.ServiceKey,
                                  PropertiesIds = new[] { CounterService.PropertyId }
                              })
                              .Timeout(Timeout);

        Assert.AreEqual(Service.GetId(CounterService.ServiceKey), get.Id);
        Assert.AreEqual(1, get.Properties.Count);

        client.Writer.WriteOneWay(new SharedSessionObject.SetProperties
        {
            Entries = new[]
            {
                new SharedSessionObject.SetProperty
                {
                    ObjectId = get.Id,
                    PropertyId = CounterService.PropertyId,
                    Value = MemoryPackSerializer.Serialize(new LobbyCountdownState { SecondsLeft = 3 })
                }
            }
        });

        var update = await client.WaitOneWay<SharedSessionObject.PropertyUpdate>();
        var value = MemoryPackSerializer.Deserialize<LobbyCountdownState>(update.Value);

        // The service answered the write of 3 with 4; the write itself came back to nobody.
        Assert.AreEqual(4, value.SecondsLeft);
        Assert.AreEqual(1, client.Count<SharedSessionObject.PropertyUpdate>());
    });

    // The last user drops its connection while the reconnect window is active: the session stays alive for the
    // away seat and the user can return with its ticket.
    [UnityTest]
    public IEnumerator LastUser_DisconnectsWithReconnectWindow_ReturnsWithTicket() => UniTask.ToCoroutine(async () =>
    {
        var serverLifetime = new Lifetime();

        try
        {
            var server = new LocalSessionServer(serverLifetime, "offline://game");
            var session = server.Create(Guid.NewGuid(), SessionType.Match, 1, _ => Array.Empty<IService>(), TimeSpan.FromSeconds(30));
            var userId = Guid.NewGuid();
            var ticket = server.GetTicket(session.Id, userId, 0);

            var first = new Client(server);
            Assert.AreEqual(SessionAuthStatus.Ok, (await first.Authorize(ticket)).Status);
            var firstUpdate = await first.WaitOneWay<SharedSessionPlayer.LocalUpdate>();
            first.Dispose();

            await UniTask.WaitUntil(() => session.Core.Users.Count == 0).Timeout(Timeout);

            Assert.IsFalse(session.Lifetime.IsTerminated, "away seat keeps the session alive during the reconnect window");

            using var returned = new Client(server);
            Assert.AreEqual(SessionAuthStatus.Ok, (await returned.Authorize(ticket)).Status);
            var secondUpdate = await returned.WaitOneWay<SharedSessionPlayer.LocalUpdate>();

            Assert.AreEqual(firstUpdate.Index, secondUpdate.Index);
        }
        finally
        {
            serverLifetime.Terminate();
        }
    });

    // Invalid seat indices in tickets are refused before Ok is sent, so the client gets InvalidTicket and no
    // duplicate response follows.
    [UnityTest]
    public IEnumerator ConflictingTicketIndex_RefusedBeforeOk_SocketClosed() => UniTask.ToCoroutine(async () =>
    {
        using var first = new Client();
        var session = first.Server.Create(SessionType.Match, 2, _ => Array.Empty<IService>());
        var firstUser = Guid.NewGuid();
        var secondUser = Guid.NewGuid();

        Assert.AreEqual(SessionAuthStatus.Ok, (await first.Authorize(first.Server.GetTicket(session.Id, firstUser, 1))).Status);

        using var colliding = new Client(first.Server);
        var collidingResponse = await colliding.Authorize(first.Server.GetTicket(session.Id, secondUser, 1));

        Assert.AreEqual(SessionAuthStatus.InvalidTicket, collidingResponse.Status);
        await colliding.Closed.Task.Timeout(Timeout);

        using var negative = new Client(first.Server);
        var negativeResponse = await negative.Authorize(first.Server.GetTicket(session.Id, secondUser, -1));

        Assert.AreEqual(SessionAuthStatus.InvalidTicket, negativeResponse.Status);
        await negative.Closed.Task.Timeout(Timeout);
    });

    // If a request handler already responded before throwing, HandleRequest must not send a second response.
    [Test]
    public void RequestThrowsAfterResponding_SendsOnlyOneResponse()
    {
        var lifetime = new Lifetime();
        var client = new RecordingLocalClient();
        var connection = new ThrowAfterRespondConnection(lifetime, client);

        var requestBytes = MemoryPackSerializer.Serialize<IMessageFromClient>(new RequestMessageFromClient
        {
            RequestId = 7,
            Context = new SharedSessionAuth.Request { Ticket = "test" }
        });

        LogAssert.Expect(LogType.Exception, new Regex("post-response failure"));
        connection.OnReceived(requestBytes);

        Assert.AreEqual(1, client.Sent.Count);

        var message = MemoryPackSerializer.Deserialize<IMessageFromServer>(client.Sent[0]);
        var response = (ResponseMessageFromServer)message;
        Assert.AreEqual(7, response.RequestId);
        Assert.IsInstanceOf<SharedSessionAuth.Response>(response.Context);
        lifetime.Terminate();
    }

    private class RecordingLocalClient : ILocalClient
    {
        public readonly List<byte[]> Sent = new();

        public void Send(byte[] bytes)
        {
            Sent.Add(bytes);
        }

        public void Close(SocketCloseInfo info)
        {
        }
    }

    private class ThrowAfterRespondConnection : LocalServerConnection
    {
        public ThrowAfterRespondConnection(IReadOnlyLifetime lifetime, ILocalClient client) : base(lifetime, client)
        {
        }

        protected override void OnOneWay(INetworkContext context)
        {
        }

        protected override void OnRequest(int requestId, INetworkContext context)
        {
            Respond(requestId, new SharedSessionAuth.Response { Status = SessionAuthStatus.Ok });
            throw new InvalidOperationException("post-response failure");
        }
    }

    private class CounterService : Service
    {
        public CounterService() : base(ServiceKey)
        {
            BindProperty(_counter);
        }

        public const string ServiceKey = "Counter";
        public const int PropertyId = 1;

        private readonly ValueProperty<LobbyCountdownState> _counter = new(PropertyId);

        protected override void OnStarted(IReadOnlyLifetime lifetime)
        {
            _counter.Written.Advise(lifetime, state => _counter.Set(new LobbyCountdownState { SecondsLeft = state.SecondsLeft + 1 }));
        }
    }

    private class Client : IDisposable
    {
        public Client() : this(null)
        {
        }

        // server: a server of another client (two connections to one session), a new one by default.
        public Client(LocalSessionServer server)
        {
            var traffic = new NetworkTraffic();

            Server = server ?? new LocalSessionServer(_lifetime, "offline://game");
            Writer = new ConnectionWriter(traffic);
            _reader = new ConnectionReader(traffic);

            var socket = new LoopbackWebSocket("offline://game", Server, _lifetime);

            _reader.Run(_lifetime, socket);
            Writer.Run(_lifetime, socket);
            _reader.Response.Advise(_lifetime, response => Writer.OnRequestHandled(response.Context, response.RequestId));
            _reader.OneWay.Advise(_lifetime, message => _received.Add(message.Context));
            socket.Closed.Advise(_lifetime, info => Closed.TrySetResult(info));

            _connect = socket.Connect().Preserve();
        }

        private readonly Lifetime _lifetime = new();
        private readonly ConnectionReader _reader;
        private readonly List<INetworkContext> _received = new();
        private readonly UniTask _connect;

        public readonly UniTaskCompletionSource<SocketCloseInfo> Closed = new();

        public LocalSessionServer Server { get; }
        public ConnectionWriter Writer { get; }

        public static async UniTask<Client> Joined(params IService[] services)
        {
            var client = new Client();
            var session = client.Server.Create(SessionType.Match, 1, _ => services);

            await client.Authorize(client.Server.GetTicket(session.Id));
            await client.WaitOneWay<SharedSessionPlayer.LocalUpdate>();

            return client;
        }

        public UniTask Connect()
        {
            return _connect;
        }

        public async UniTask<SharedSessionAuth.Response> Authorize(string ticket)
        {
            await _connect;

            return await Writer
                         .WriteRequest<SharedSessionAuth.Response>(new SharedSessionAuth.Request { Ticket = ticket })
                         .Timeout(Timeout);
        }

        public async UniTask<T> WaitOneWay<T>() where T : class, INetworkContext
        {
            await UniTask.WaitUntil(() => _received.Exists(context => context is T)).Timeout(Timeout);
            return (T)_received.Find(context => context is T);
        }

        public int Count<T>()
        {
            return _received.FindAll(context => context is T).Count;
        }

        public void Dispose()
        {
            _lifetime.Terminate();
        }
    }
}
