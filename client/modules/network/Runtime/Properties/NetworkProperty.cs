using System;
using System.Buffers;
using System.Collections.Generic;
using MemoryPack;

namespace Internal;

public interface INetworkProperty
{
    bool IsDirty { get; }
    int Id { get; }
    int Version { get; }

    void Update(byte[] value, int version);
    byte[] Collect();

    // As Collect, the value serialized into the buffer instead of a new array (the sync of every interval).
    // Does not clear IsDirty: OnWriteSent commits the send once the writer accepts the message.
    void Collect(IBufferWriter<byte> buffer);

    // The collected value has gone to the server as a write (SetProperty): clears IsDirty and takes the next
    // server version (the server does not echo the write back to this client). Without it a write of another
    // client that the server applied before this one (an older version) replaced the value here, while the
    // server and the other clients kept this one.
    void OnWriteSent();

    // The object of the property is live in the session (INetworkObjectsCollection.Add): from now on every
    // write is reported to the sink (NetworkPropertiesCollector), a write made before - right here.
    void Attach(INetworkObject owner, INetworkDirtyProperties sink);
}

public interface INetworkProperty<T> : INetworkProperty, IViewableProperty<T> where T : new()
{
    // Publishes the value: marks it for sending and notifies the local listeners. Always a change, also for
    // the current reference (a value mutated in place) or an equal value: the other clients receive every
    // sent value as a new update and notify their listeners, so the writer does the same.
    void Set(T value);
}

public class NetworkProperty<T> : INetworkProperty<T> where T : new()
{
    public NetworkProperty(int id)
    {
        Id = id;
    }

    private readonly LifetimedValue<T> _lifetimedValue = new(new T());

    private bool _isDirty;
    private int _version;
    private INetworkObject _owner;
    private INetworkDirtyProperties _sink;

    public bool IsDirty => _isDirty;
    public int Id { get; }
    public int Version => _version;
    public T Value => _lifetimedValue.Value;
    public IReadOnlyLifetime ValueLifetime => _lifetimedValue.ValueLifetime;

    public void Set(T value)
    {
        // The comparer of T: object.Equals boxed a struct value on every write.
        if (EqualityComparer<T>.Default.Equals(_lifetimedValue.Value, value) == true)
            _lifetimedValue.Notify();
        else
            _lifetimedValue.Set(value);

        MarkDirty();
    }

    public void Advise(IReadOnlyLifetime lifetime, Action<IReadOnlyLifetime, T> handler)
    {
        _lifetimedValue.Advise(lifetime, handler);
    }

    public void Dispose()
    {
        _lifetimedValue.Dispose();
    }

    public void Update(byte[] value, int version)
    {
        // A local write is still pending for the next sync tick: keep the local value and track the remote
        // version so the unsent local write advances past it when sent.
        if (_isDirty == true)
        {
            _version = Math.Max(_version, version);
            return;
        }

        var deserialized = MemoryPackSerializer.Deserialize<T>(value);
        _lifetimedValue.Set(deserialized);
        _version = version;
    }

    public byte[] Collect()
    {
        var serialized = MemoryPackSerializer.Serialize(Value);
        _isDirty = false;
        return serialized;
    }

    public void Collect(IBufferWriter<byte> buffer)
    {
        MemoryPackSerializer.Serialize(buffer, Value);
    }

    public void OnWriteSent()
    {
        _isDirty = false;
        _version++;
    }

    public void Attach(INetworkObject owner, INetworkDirtyProperties sink)
    {
        if (_sink != null)
        {
            throw new InvalidOperationException(
                $"Network property {Id} ({typeof(T).Name}) of object {owner.Id} is already attached to object {_owner.Id}");
        }

        _owner = owner;
        _sink = sink;

        if (_isDirty == true)
            sink.OnDirty(owner, this);
    }

    private void MarkDirty()
    {
        if (_isDirty == true)
            return;

        _isDirty = true;
        _sink?.OnDirty(_owner, this);
    }
}
