using Common.Extensions;

namespace Infrastructure.State;

public class State<T> : IGrainStateTransactionParticipant where T : class, IDirectStateValue, new()
{
    public State(IStateStorage stateStorage, IGrainContext context)
    {
        _stateStorage = stateStorage;
        _context = context;
        _transaction = new StateTransaction<T>(_lock, RegisterInTransaction,
            () => _stateStorage.Read<T>(_context.GrainId), value => _value = value);
    }

    private readonly IStateStorage _stateStorage;
    private readonly IGrainContext _context;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private readonly StateTransaction<T> _transaction;
    private T? _value;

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

        await _transaction.Enter(TransactionContextProvider.Current.Id);
    }

    public Task Write()
    {
        if (TransactionContextProvider.Current == null)
        {
            ThrowIfInTransaction();
            return WriteDirect();
        }

        var transactionId = TransactionContextProvider.Current.Id;

        if (transactionId != _transaction.Id)
            throw new InvalidOperationException("Concurrent transactions are not supported.");

        RegisterInTransaction(transactionId);

        return Task.CompletedTask;
    }

    public IStateValue GetState()
    {
        return _value.ThrowIfNull();
    }

    public void OnTransactionSuccess()
    {
        _transaction.End();
    }

    public void OnTransactionFailure()
    {
        _value = null;
        _transaction.End();
    }

    private void RegisterInTransaction(Guid transactionId)
    {
        var handler = (GrainTransactionHandler)_context.GetComponent<IGrainTransactionHandler>().ThrowIfNull();
        handler.RecordStateChanged(transactionId, this);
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
            if (_transaction.Id == Guid.Empty)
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
        if (_transaction.Id != Guid.Empty)
        {
            throw new InvalidOperationException(
                $"[State] {typeof(T).Name} of {_context.GrainId} is used outside a transaction while transaction " +
                $"{_transaction.Id} holds it.");
        }
    }
}
