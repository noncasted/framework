using System;
using System.Collections.Generic;

namespace Internal;

public class LifetimedValue<T> : ILifetimedValue<T>
{
    // The value exists from the start, also for the default of a value type: Set skips an equal value, so going
    // through it here would leave no value for (false), (0) and the like.
    public LifetimedValue(T value)
    {
        _value = value;
    }

    public LifetimedValue() : this(default)
    {
    }

    private readonly ValueEventSource _eventSource = new();

    private T _value;

    // The lifetime of the current value, made when it is first needed (ValueLifetime, a listener of a change): a
    // value changed every frame that nobody listens to and nobody asks the lifetime of allocates nothing.
    private Lifetime _lifetime;
    private int _version;

    public T Value => _value;
    public IReadOnlyLifetime ValueLifetime => _lifetime ??= new Lifetime();

    public void Advise(IReadOnlyLifetime lifetime, Action<IReadOnlyLifetime, T> handler)
    {
        _eventSource.Advise(lifetime, handler);
    }

    internal void AdviseValue(IReadOnlyLifetime lifetime, Action<T> handler)
    {
        _eventSource.AdviseValue(lifetime, handler);
    }

    internal void AdviseSignal(IReadOnlyLifetime lifetime, Action handler)
    {
        _eventSource.AdviseSignal(lifetime, handler);
    }

    // An equal value is not a change: no notification, the value lifetime stays. Null again is equal too.
    public void Set(T value)
    {
        if (EqualityComparer<T>.Default.Equals(_value, value) == true)
            return;

        _value = value;

        Notify();
    }

    // The value changed in place (a mutable one, a collection inside it): the value lifetime is renewed and the
    // listeners get the current value, as after Set.
    public void Notify()
    {
        _lifetime?.Terminate();
        _lifetime = null;
        _version++;

        if (_eventSource.ListenersCount == 0)
            return;

        _eventSource.Invoke(this, _version, _value);
    }

    // The listeners get the current value and its lifetime once more, nothing is renewed: for the ones already
    // advised (a late one catches up through View).
    public void InvokeAdvices()
    {
        _eventSource.Invoke(this, _version, _value);
    }

    // The lifetime of the value ends and stays: ValueLifetime reads as ended after it.
    public void Dispose()
    {
        ((Lifetime)ValueLifetime).Terminate();
        _version++;
        _eventSource.Dispose();
    }

    // A handler may set a new value during the pass: the nested pass delivers it to everyone, and the outer one
    // stops instead of delivering the superseded value (with its ended lifetime) to the handlers after it.
    // Value-only and signal-only listeners share the same ordered list and never force ValueLifetime allocation.
    private sealed class ValueEventSource
    {
        private readonly ModifiableList<Subscription> _listeners = new();

        public int ListenersCount => _listeners.Count;

        public void Advise(IReadOnlyLifetime lifetime, Action<IReadOnlyLifetime, T> handler)
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));

            Add(lifetime, new Subscription(_listeners, handler, null, null));
        }

        public void AdviseValue(IReadOnlyLifetime lifetime, Action<T> handler)
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));

            Add(lifetime, new Subscription(_listeners, null, handler, null));
        }

        public void AdviseSignal(IReadOnlyLifetime lifetime, Action handler)
        {
            if (handler == null)
                throw new ArgumentNullException(nameof(handler));

            Add(lifetime, new Subscription(_listeners, null, null, handler));
        }

        public void Dispose()
        {
            _listeners.Clear();
        }

        public void Invoke(LifetimedValue<T> owner, int version, T value)
        {
            if (_listeners.Count == 0)
                return;

            List<Exception> exceptions = null;
            IReadOnlyLifetime valueLifetime = null;

            foreach (var listener in _listeners)
            {
                if (owner._version != version)
                    break;

                if (listener.IsRemoved == true)
                    continue;

                try
                {
                    if (listener.ValueHandler != null)
                        listener.ValueHandler.Invoke(value);
                    else if (listener.SignalHandler != null)
                        listener.SignalHandler.Invoke();
                    else
                        listener.LifetimedHandler.Invoke(valueLifetime ??= owner.ValueLifetime, value);
                }
                catch (Exception exception)
                {
                    (exceptions ??= new List<Exception>()).Add(exception);
                }
            }

            if (exceptions != null)
                ReactiveExceptions.Report(exceptions);
        }

        private void Add(IReadOnlyLifetime lifetime, Subscription subscription)
        {
            _listeners.Add(subscription);
            lifetime.Listen(subscription.Remove);
        }

        private sealed class Subscription
        {
            public Subscription(
                ModifiableList<Subscription> owner,
                Action<IReadOnlyLifetime, T> lifetimedHandler,
                Action<T> valueHandler,
                Action signalHandler)
            {
                _owner = owner;
                LifetimedHandler = lifetimedHandler;
                ValueHandler = valueHandler;
                SignalHandler = signalHandler;
            }

            private readonly ModifiableList<Subscription> _owner;

            public readonly Action<IReadOnlyLifetime, T> LifetimedHandler;
            public readonly Action<T> ValueHandler;
            public readonly Action SignalHandler;

            public bool IsRemoved { get; private set; }

            public void Remove()
            {
                IsRemoved = true;
                _owner.Remove(this);
            }
        }
    }
}
