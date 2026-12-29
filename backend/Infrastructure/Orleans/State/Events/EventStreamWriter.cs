using System.Data.Common;
using System.Reflection;
using Common;
using Common.Extensions;
using Marten;
using Marten.Services;
using Npgsql;

namespace Infrastructure.State;

// The changes of the event streams: appends and archives, each in its own session or in the transaction of the caller.
internal class EventStreamWriter
{
    public EventStreamWriter(IDocumentStore store, IStateSerializer stateSerializer)
    {
        _store = store;
        _stateSerializer = stateSerializer;

        var delete = typeof(EventStreamWriter).GetMethod(nameof(DeleteSnapshot), BindingFlags.Static | BindingFlags.NonPublic)!;
        foreach (var mapping in store.Options.AllKnownDocumentTypes())
        {
            var type = mapping.DocumentType;
            foreach (var state in type.GetCustomAttributes<GrainEventStateAttribute>())
                _deleteSnapshot.Add(state.State, delete.MakeGenericMethod(type).CreateDelegate<Action<IDocumentOperations, string>>());
        }
    }

    private readonly Dictionary<string, Action<IDocumentOperations, string>> _deleteSnapshot = new();
    private readonly IDocumentStore _store;
    private readonly IStateSerializer _stateSerializer;

    public async Task Append(string streamId, params object[] events)
    {
        await using var session = _store.LightweightSession();
        session.Events.Append(streamId, events);
        await session.SaveChangesAsync();
    }

    public async Task Write(DbTransaction transaction, IReadOnlyList<GrainEventRecord> records)
    {
        var npgsqlTransaction = (NpgsqlTransaction)transaction;

        await using var session =
            _store.OpenSession(SessionOptions.ForTransaction(npgsqlTransaction, shouldAutoCommit: false));

        foreach (var record in records)
        {
            var events = record.Events
                               .Select(Deserialize)
                               .ToArray();

            if (events.Length != 0)
                session.Events.Append(record.StreamId, events);
        }

        await session.SaveChangesAsync();
    }

    public Task Delete(string streamId) => DeleteBatch([streamId]);

    public Task DeleteBatch(IReadOnlyList<string> streamIds) =>
        Archive(streamIds, () => _store.LightweightSession());

    public Task DeleteBatch(NpgsqlTransaction transaction, IReadOnlyList<string> streamIds) =>
        Archive(streamIds, () => _store.OpenSession(SessionOptions.ForTransaction(transaction, shouldAutoCommit: false)));

    private async Task Archive(IReadOnlyList<string> streamIds, Func<IDocumentSession> openSession)
    {
        foreach (var batch in streamIds.Chunk(1000))
        {
            await using var session = openSession();

            foreach (var streamId in batch)
            {
                session.Events.ArchiveStream(streamId);

                // Marten archives the history but leaves the inline projection visible to snapshot reads.
                var separator = streamId.IndexOf(':');
                if (separator > 0 && _deleteSnapshot.TryGetValue(streamId[..separator], out var delete))
                    delete(session, streamId);
            }

            await session.SaveChangesAsync();
        }
    }

    private static void DeleteSnapshot<T>(IDocumentOperations session, string streamId) where T : class =>
        session.Delete<T>(streamId);

    private object Deserialize(EventPayload payload)
    {
        // As the states: an event type moved to another assembly with its namespace kept is still found.
        var type = MovedTypesBinder.Resolve(payload.Type);

        try
        {
            return _stateSerializer.Deserialize(payload.Json, type) ??
                   throw new InvalidOperationException(
                       $"Event deserialization returned null. Type: {type.Name}, Json: {payload.Json}");
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to deserialize event of type '{type.Name}'. Json: {payload.Json}", ex);
        }
    }
}
