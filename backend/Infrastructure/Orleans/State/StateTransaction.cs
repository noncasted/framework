namespace Infrastructure.State;

// Orleans serializes synchronous turns. A rollback can run while a load awaits storage, so every continuation
// checks that it still owns the state before publishing a value. Calls of one owner share the same load.
internal sealed class StateTransaction<T>
{
    public StateTransaction(SemaphoreSlim standalone, Action<Guid> register, Func<Task<T>> read, Action<T> apply)
    {
        _standalone = standalone;
        _register = register;
        _read = read;
        _apply = apply;
    }

    private readonly SemaphoreSlim _standalone;
    private readonly Action<Guid> _register;
    private readonly Func<Task<T>> _read;
    private readonly Action<T> _apply;
    private Task _load = Task.CompletedTask;

    public Guid Id { get; private set; }

    public async Task Enter(Guid id, bool load = true)
    {
        if (Id == Guid.Empty)
        {
            await _standalone.WaitAsync();
            try
            {
                if (Id == Guid.Empty)
                {
                    // Register first. A handler that has already rolled back rejects this call without binding the state.
                    _register(id);
                    Id = id;
                    _load = load ? Load(id) : Task.CompletedTask;
                }
            }
            finally
            {
                _standalone.Release();
            }
        }

        RequireOwner(id);
        await _load;
        RequireOwner(id);
    }

    public void End()
    {
        Id = Guid.Empty;
        _load = Task.CompletedTask;
    }

    private async Task Load(Guid id)
    {
        var value = await _read();
        RequireOwner(id);
        _apply(value);
    }

    private void RequireOwner(Guid id)
    {
        if (Id != id)
            throw new InvalidOperationException("Concurrent transactions are not supported.");
    }
}
