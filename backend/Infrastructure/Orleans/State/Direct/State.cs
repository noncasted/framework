using Common.Extensions;

namespace Infrastructure.State;

public class State<T> : IGrainStateTransactionParticipant where T : class, IDirectStateValue, new()
{
    public State(IStateStorage stateStorage, IGrainContext context)
    {
        _stateStorage = stateStorage;
        _context = context;
    }

    private readonly IStateStorage _stateStorage;
    private readonly IGrainContext _context;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private T? _value;
    private Guid _currentTransactionId;

    // In-flight transactional load. A reentrant grain can get two parallel calls in one transaction;
    // the second must wait for the first load instead of returning while _value is still null.
    private Task? _transactionLoad;

    public T Value => _value.ThrowIfNull();

    public async Task Read()
    {
        if (TransactionContextProvider.Current == null)
        {
            ThrowIfInTransaction();

            if (_value != null)
                return;

            await _lock.WaitAsync();

            try
            {
                ThrowIfInTransaction();

                if (_value != null)
                    return;

                _value = await _stateStorage.Read<T>(_context.GrainId);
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

        // Drain any in-flight standalone read/write before binding this state to the transaction.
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
                // Registered before mutating _currentTransactionId: if this transaction was taken over,
                // RecordStateChanged rejects it without leaving _currentTransactionId bound to a dead id.
                var handler = (GrainTransactionHandler)_context.GetComponent<IGrainTransactionHandler>().ThrowIfNull();
                handler.RecordStateChanged(transactionId, this);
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

    public Task Write()
    {
        if (TransactionContextProvider.Current == null)
        {
            ThrowIfInTransaction();
            return WriteDirect();
        }

        var transactionId = TransactionContextProvider.Current.Id;

        if (transactionId != _currentTransactionId)
            throw new InvalidOperationException("Concurrent transactions are not supported.");

        var handler = (GrainTransactionHandler)_context.GetComponent<IGrainTransactionHandler>().ThrowIfNull();
        handler.RecordStateChanged(transactionId, this);

        return Task.CompletedTask;
    }

    public IStateValue GetState()
    {
        return _value.ThrowIfNull();
    }

    public void OnTransactionSuccess()
    {
        _currentTransactionId = Guid.Empty;
    }

    public void OnTransactionFailure()
    {
        _value = null;
        _currentTransactionId = Guid.Empty;
    }

    private async Task LoadInTransaction()
    {
        try
        {
            _value = await _stateStorage.Read<T>(_context.GrainId);
        }
        finally
        {
            _transactionLoad = null;
        }
    }

    // Outside a transaction the change is already in memory. The writes go one at a time, each with the value of the
    // moment it starts: two writes of a reentrant grain in flight together could land in the database in the other
    // order and leave an older value there. A failed write drops the value: the next read reloads the database
    // instead of serving a change that is not stored.
    private async Task WriteDirect()
    {
        await _lock.WaitAsync();

        try
        {
            ThrowIfInTransaction();
            await _stateStorage.Write(_context.GrainId, _value.ThrowIfNull());
        }
        catch
        {
            if (_currentTransactionId == Guid.Empty)
                _value = null;

            throw;
        }
        finally
        {
            _lock.Release();
        }
    }

    // A call outside a transaction between the steps of an open one would see its uncommitted changes in memory, and a
    // direct write would store them even if the transaction then rolls back.
    private void ThrowIfInTransaction()
    {
        if (_currentTransactionId != Guid.Empty)
        {
            throw new InvalidOperationException(
                $"[State] {typeof(T).Name} of {_context.GrainId} is used outside a transaction while transaction " +
                $"{_currentTransactionId} holds it.");
        }
    }
}
