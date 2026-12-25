using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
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
    }

    private static readonly ConcurrentDictionary<(Type, Type), Action<object, object>> _applyCache = new();

    private readonly IEventStorage _eventStorage;
    private readonly IGrainContext _context;
    private readonly IGrainStatesRegistry _statesRegistry;
    private readonly IStateSerializer _stateSerializer;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly List<object> _pendingEvents = [];

    private TAggregate? _value;
    private Guid _currentTransactionId;

    // In-flight transactional load: a reentrant grain can receive parallel calls in the same transaction.
    private Task? _transactionLoad;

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

        var transactionId = TransactionContextProvider.Current.Id;

        if (_currentTransactionId != Guid.Empty && transactionId != _currentTransactionId)
            throw new InvalidOperationException("Concurrent transactions are not supported.");

        if (_currentTransactionId == transactionId)
        {
            var existingLoad = _transactionLoad;

            if (existingLoad != null)
                await existingLoad;

            return;
        }

        Task load;

        // Drain any in-flight standalone operation before binding this state to the transaction.
        await _lock.WaitAsync();

        try
        {
            if (_currentTransactionId != Guid.Empty && transactionId != _currentTransactionId)
                throw new InvalidOperationException("Concurrent transactions are not supported.");

            if (_currentTransactionId == transactionId)
            {
                load = _transactionLoad ?? Task.CompletedTask;
            }
            else
            {
                if (_pendingEvents.Count > 0)
                {
                    throw new InvalidOperationException(
                        $"[EventState] {StreamId} has {_pendingEvents.Count} uncommitted standalone events when entering transaction {transactionId}.");
                }

                // Register before mutating _currentTransactionId so a taken-over transaction is rejected cleanly.
                RegisterInTransaction(transactionId);
                _currentTransactionId = transactionId;
                load = _transactionLoad = LoadInTransaction();
            }
        }
        finally
        {
            _lock.Release();
        }

        await load;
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

                var delegates = ResolveApplyDelegates(_value.GetType(), events);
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

        if (_currentTransactionId != Guid.Empty && transactionId != _currentTransactionId)
            throw new InvalidOperationException("Concurrent transactions are not supported.");

        // Loaded outside this transaction: join it here, draining standalone ops first.
        if (_currentTransactionId == Guid.Empty)
        {
            await _lock.WaitAsync();

            try
            {
                if (_currentTransactionId != Guid.Empty && transactionId != _currentTransactionId)
                    throw new InvalidOperationException("Concurrent transactions are not supported.");

                if (_currentTransactionId == Guid.Empty)
                {
                    if (_pendingEvents.Count > 0)
                    {
                        throw new InvalidOperationException(
                            $"[EventState] {StreamId} has {_pendingEvents.Count} uncommitted standalone events when entering transaction {transactionId}.");
                    }

                    RegisterInTransaction(transactionId);
                    _currentTransactionId = transactionId;
                }
            }
            finally
            {
                _lock.Release();
            }
        }

        var existingLoad = _transactionLoad;

        if (existingLoad != null)
            await existingLoad;

        if (_value == null)
            throw new InvalidOperationException(
                "[EventState] Append called before Read(). State must be loaded before appending events.");

        var txDelegates = ResolveApplyDelegates(_value.GetType(), events);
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

        if (_currentTransactionId == Guid.Empty)
        {
            if (_pendingEvents.Count == 0)
                return;

            throw new InvalidOperationException("[EventState] Write called before Read in a transaction.");
        }

        if (transactionId != _currentTransactionId)
            throw new InvalidOperationException("Concurrent transactions are not supported.");

        // Payloads are recorded directly in Append; verify ownership here as well.
        var handler = (GrainTransactionHandler)_context.GetComponent<IGrainTransactionHandler>().ThrowIfNull();
        handler.RecordEventStateChanged(transactionId, this);
    }

    public void OnTransactionSuccess()
    {
        _pendingEvents.Clear();
        _currentTransactionId = Guid.Empty;

        // A newly created stream has an empty Id until read back from Marten; invalidate so the next Read loads it.
        if (string.IsNullOrEmpty(_value?.Id))
            _value = null;
    }

    public void OnTransactionFailure()
    {
        _value = null;
        _pendingEvents.Clear();
        _currentTransactionId = Guid.Empty;
    }

    private async Task LoadInTransaction()
    {
        try
        {
            _value = await _eventStorage.Read<TAggregate>(StreamId);
        }
        finally
        {
            _transactionLoad = null;
        }
    }

    // A call outside a transaction between the steps of an open one would see its uncommitted events, and a direct write
    // would store them even if the transaction then rolls back.
    private void ThrowIfInTransaction()
    {
        if (_currentTransactionId != Guid.Empty)
        {
            throw new InvalidOperationException(
                $"[EventState] {StreamId} is used outside a transaction while transaction {_currentTransactionId} holds it.");
        }
    }

    private void RegisterInTransaction(Guid transactionId)
    {
        var handler = (GrainTransactionHandler)_context.GetComponent<IGrainTransactionHandler>().ThrowIfNull();
        handler.RecordEventStateChanged(transactionId, this);
    }

    private static Action<object, object>[] ResolveApplyDelegates(Type aggregateType, object[] events)
    {
        var delegates = new Action<object, object>[events.Length];

        for (var i = 0; i < events.Length; i++)
        {
            var e = events[i] ?? throw new ArgumentNullException(nameof(events), $"Event at index {i} is null.");

            delegates[i] = _applyCache.GetOrAdd((aggregateType, e.GetType()), static key =>
            {
                var (aggType, evtType) = key;

                var applyMethod = aggType
                    .GetMethod("Apply",
                        BindingFlags.Public | BindingFlags.Instance,
                        null,
                        new[] { evtType },
                        null);

                if (applyMethod == null)
                {
                    throw new InvalidOperationException(
                        $"No Apply({evtType.Name}) method found on aggregate {aggType.Name}. " +
                        $"Ensure the aggregate has a public instance method 'void Apply({evtType.Name})'.");
                }

                var aggParam = Expression.Parameter(typeof(object));
                var evtParam = Expression.Parameter(typeof(object));

                var call = Expression.Call(Expression.Convert(aggParam, aggType),
                    applyMethod,
                    Expression.Convert(evtParam, evtType));

                return Expression.Lambda<Action<object, object>>(call, aggParam, evtParam).Compile();
            });
        }

        return delegates;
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
