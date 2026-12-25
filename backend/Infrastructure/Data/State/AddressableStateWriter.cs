using Infrastructure.State;

namespace Infrastructure;

public interface IAddressableStateWriter : IGrainWithStringKey
{
    Task<AddressableStateValue> Write(string tableName, string stateName, string serializedValue);
}

// Non-reentrant per-state writer grain: serializes AddressableState writes across hosts so UpdateDate grows strictly
// from the stored row and a slower write cannot overwrite a newer value in PostgreSQL.
public class AddressableStateWriter : Grain, IAddressableStateWriter
{
    public AddressableStateWriter(IOrleans orleans)
    {
        _orleans = orleans;
    }

    private readonly IOrleans _orleans;

    public async Task<AddressableStateValue> Write(string tableName, string stateName, string serializedValue)
    {
        var identity = new StateIdentity
        {
            Key = stateName,
            Type = stateName,
            TableName = tableName,
            Extension = null
        };

        var stored = await _orleans.StateStorage.Read<AddressableStateValue>(identity);
        var now = DateTime.UtcNow;

        var next = new AddressableStateValue
        {
            IsInitialized = true,
            UpdateDate = now > stored.UpdateDate ? now : stored.UpdateDate.AddTicks(1),
            Value = serializedValue
        };

        await _orleans.StateStorage.Write(identity, next);
        return next;
    }
}
