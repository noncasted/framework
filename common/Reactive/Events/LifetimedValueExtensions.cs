using System;

namespace Internal;

// The synchronous views of a lifetimed value. The waits are platform extensions: UniTask on the client
// (ReactiveUniTaskExtensions of the core), Task on the backend (ReactiveTaskExtensions of Common).
public static class LifetimedValueExtensions
{
    extension<T>(ILifetimedValue<T> property)
    {
        public void View(IReadOnlyLifetime lifetime, Action listener)
        {
            if (property is LifetimedValue<T> lifetimed)
                lifetimed.AdviseSignal(lifetime, listener);
            else
                property.Advise(lifetime, (_, _) => listener.Invoke());

            listener.Invoke();
        }

        public void View(IReadOnlyLifetime lifetime, Action<T> listener)
        {
            if (property is LifetimedValue<T> lifetimed)
                lifetimed.AdviseValue(lifetime, listener);
            else
                property.Advise(lifetime, (_, value) => listener.Invoke(value));

            listener.Invoke(property.Value);
        }

        public void View(IReadOnlyLifetime lifetime, Action<IReadOnlyLifetime, T> listener)
        {
            // The value lifetime given to the listener is bounded by the subscriber lifetime too: whatever the
            // listener subscribes in it ends with the subscription, not only with the next value.
            property.Advise(lifetime, (valueLifetime, value) => listener.Invoke(valueLifetime.Intersect(lifetime), value));
            listener.Invoke(property.ValueLifetime.Intersect(lifetime), property.Value);
        }
    }

    extension<T>(ILifetimedValue<T> property) where T : class
    {
        public void ViewNotNull(IReadOnlyLifetime lifetime, Action<T> listener)
        {
            if (property is LifetimedValue<T> lifetimed)
            {
                lifetimed.AdviseValue(lifetime, value => {
                    if (value != null)
                        listener.Invoke(value);
                });
            }
            else
            {
                property.Advise(lifetime, (_, value) => {
                    if (value != null)
                        listener.Invoke(value);
                });
            }

            if (property.Value != null)
                listener.Invoke(property.Value);
        }

        public void ViewNotNull(IReadOnlyLifetime lifetime, Action<IReadOnlyLifetime, T> listener)
        {
            property.Advise(lifetime, (valueLifetime, value) => {
                if (value != null)
                    listener.Invoke(valueLifetime.Intersect(lifetime), value);
            });

            if (property.Value != null)
                listener.Invoke(property.ValueLifetime.Intersect(lifetime), property.Value);
        }
    }

    extension(ILifetimedValue<bool> property)
    {
        public void AdviseTrue(IReadOnlyLifetime lifetime, Action listener)
        {
            property.Advise(lifetime, (_, value) => OnChange(value));

            void OnChange(bool value)
            {
                if (value == false)
                    return;

                listener?.Invoke();
            }
        }

        public void AdviseFalse(IReadOnlyLifetime lifetime, Action listener)
        {
            property.Advise(lifetime, (_, value) => OnChange(value));

            void OnChange(bool value)
            {
                if (value == true)
                    return;

                listener?.Invoke();
            }
        }

        public void AdviseTrue(IReadOnlyLifetime lifetime, Action<IReadOnlyLifetime> listener)
        {
            property.Advise(lifetime, OnChange);

            void OnChange(IReadOnlyLifetime valueLifetime, bool value)
            {
                if (value == false)
                    return;

                listener?.Invoke(valueLifetime.Intersect(lifetime));
            }
        }

        public void ViewTrue(IReadOnlyLifetime lifetime, Action<IReadOnlyLifetime> listener)
        {
            ILifetime trueLifetime = null;
            property.View(lifetime, (_, value) => OnChange(value));

            return;

            void OnChange(bool value)
            {
                if (value == false)
                {
                    trueLifetime?.Terminate();
                    return;
                }

                // Notify renews a true value: the lifetime given for the previous one ends first.
                trueLifetime?.Terminate();
                trueLifetime = lifetime.Child();
                listener?.Invoke(trueLifetime);
            }
        }
    }
}
