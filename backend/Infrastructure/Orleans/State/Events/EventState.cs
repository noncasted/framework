using Common.Extensions;

namespace Infrastructure.State;

public class EventState<TAggregate> : IGrainEventTransactionParticipant
    where TAggregate : class, IEventStateValue, new()
{
    public EventState(
        IEventStorage eventStorage,
        IGrainContext context,
        IGrainStatesRegistry statesRegistry,
        IStateSerializer stateSerializer)
    {
        _eventStorage = eventStorage;
        _context = context;
        _statesRegistry = statesRegistry;
        _stateSerializer = stateSerializer;
        _transaction = new StateTransaction<TAggregate>(_lock, RegisterInTransaction,
            () => _eventStorage.Read<TAggregate>(StreamId), value => _value = value);
    }

    private readonly IEventStorage _eventStorage;
    private readonly IGrainContext _context;
    private readonly IGrainStatesRegistry _statesRegistry;
    private readonly IStateSerializer _stateSerializer;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly List<object> _pendingEvents = [];

    private readonly StateTransaction<TAggregate> _transaction;
    private TAggregate? _value;

    public string StreamId => EventStreamKeys.BuildStreamId(_statesRegistry.Get<TAggregate>(), _context.GrainId);

    public TAggregate Value => _value.ThrowIfNull();

    public async Task<TAggregate> Read()
    {
        await Load();
        return _value.ThrowIfNull();
    }

    public async Task Load()
    {
        if (TransactionContextProvider.Current == null)
        {
            ThrowIfInTransaction();
            await _lock.WaitAsync();

            try
            {
                ThrowIfInTransaction();

                // The pending events are applied to the value already: they stay until Write stores them.
                if (_value != null)
                    return;

                _value = await _eventStorage.Read<TAggregate>(StreamId);
                _pendingEvents.Clear();
            }
            finally
            {
                _lock.Release();
            }

            return;
        }

        await _transaction.Enter(TransactionContextProvider.Current.Id);
    }

    public async Task Append(params object[] events)
    {
        if (_value == null)
            throw new InvalidOperationException(
                "[EventState] Append called before Read(). State must be loaded before appending events.");

        if (events.Length == 0)
            return;

        if (TransactionContextProvider.Current == null)
        {
            ThrowIfInTransaction();
            await _lock.WaitAsync();

            try
            {
                ThrowIfInTransaction();

                if (_value == null)
                    throw new InvalidOperationException(
                        "[EventState] Append called before Read(). State must be loaded before appending events.");

                var delegates = EventApplyDelegates.Resolve(_value.GetType(), events);
                ApplyResolved(delegates, events, clearPendingOnFailure: true);
                _pendingEvents.AddRange(events);
            }
            finally
            {
                _lock.Release();
            }

            return;
        }

        var transactionId = TransactionContextProvider.Current.Id;

        // A standalone read already loaded the value. Join without rereading, or await a concurrent transactional load.
        await _transaction.Enter(transactionId, load: false);

        if (_value == null)
            throw new InvalidOperationException(
                "[EventState] Append called before Read(). State must be loaded before appending events.");

        var txDelegates = EventApplyDelegates.Resolve(_value.GetType(), events);
        var payloads = events
            .Select(e => new EventPayload
            {
                Type = e.GetType().AssemblyQualifiedName!,
                Json = _stateSerializer.Serialize(e)
            })
            .ToList();

        // Validate transaction ownership before mutating in-memory aggregate so a taken-over transaction fails cleanly.
        var handler = (GrainTransactionHandler)_context.GetComponent<IGrainTransactionHandler>().ThrowIfNull();
        handler.RecordEventStateChanged(transactionId, this);
        ApplyResolved(txDelegates, events, clearPendingOnFailure: false);
        handler.RecordEventStateChanged(transactionId, this, payloads);
    }

    public async Task Write()
    {
        if (TransactionContextProvider.Current == null)
        {
            if (_pendingEvents.Count == 0)
                return;

            ThrowIfInTransaction();
            await _lock.WaitAsync();

            try
            {
                ThrowIfInTransaction();

                if (_pendingEvents.Count == 0)
                    return;

                var streamId = StreamId;
                await _eventStorage.Append(streamId, _pendingEvents.ToArray());
                _pendingEvents.Clear();

                // A newly created stream started as new TAggregate() with empty Id; reload snapshot so Id is populated.
                if (string.IsNullOrEmpty(_value?.Id))
                    _value = await _eventStorage.Read<TAggregate>(streamId);
            }
            finally
            {
                _lock.Release();
            }

            return;
        }

        var transactionId = TransactionContextProvider.Current.Id;

        if (_transaction.Id == Guid.Empty)
        {
            if (_pendingEvents.Count == 0)
                return;

            throw new InvalidOperationException("[EventState] Write called before Read in a transaction.");
        }

        if (transactionId != _transaction.Id)
            throw new InvalidOperationException("Concurrent transactions are not supported.");

        // Payloads are recorded directly in Append; verify ownership here as well.
        var handler = (GrainTransactionHandler)_context.GetComponent<IGrainTransactionHandler>().ThrowIfNull();
        handler.RecordEventStateChanged(transactionId, this);
    }

    public void OnTransactionSuccess()
    {
        _pendingEvents.Clear();
        _transaction.End();

        // A newly created stream has an empty Id until read back from Marten; invalidate so the next Read loads it.
        if (string.IsNullOrEmpty(_value?.Id))
            _value = null;
    }

    public void OnTransactionFailure()
    {
        _value = null;
        _pendingEvents.Clear();
        _transaction.End();
    }

    // A call outside a transaction between the steps of an open one would see its uncommitted events, and a direct write
    // would store them even if the transaction then rolls back.
    private void ThrowIfInTransaction()
    {
        if (_transaction.Id != Guid.Empty)
        {
            throw new InvalidOperationException(
                $"[EventState] {StreamId} is used outside a transaction while transaction {_transaction.Id} holds it.");
        }
    }

    private void RegisterInTransaction(Guid transactionId)
    {
        if (_pendingEvents.Count > 0)
        {
            throw new InvalidOperationException(
                $"[EventState] {StreamId} has {_pendingEvents.Count} uncommitted standalone events when entering transaction {transactionId}.");
        }

        var handler = (GrainTransactionHandler)_context.GetComponent<IGrainTransactionHandler>().ThrowIfNull();
        handler.RecordEventStateChanged(transactionId, this);
    }

    private void ApplyResolved(Action<object, object>[] delegates, object[] events, bool clearPendingOnFailure)
    {
        try
        {
            for (var i = 0; i < events.Length; i++)
                delegates[i](_value!, events[i]);
        }
        catch
        {
            // An exception mid-Apply leaves _value partially mutated: drop it so it is never served or persisted.
            _value = null;

            if (clearPendingOnFailure)
                _pendingEvents.Clear();

            throw;
        }
    }
}
