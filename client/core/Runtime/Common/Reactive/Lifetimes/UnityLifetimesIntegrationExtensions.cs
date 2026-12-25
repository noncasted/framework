using System;
using UnityEngine.Events;

namespace Internal;

public static class UnityLifetimesIntegrationExtensions
{
    extension<T>(UnityEvent<T> source)
    {
        public ILifetimedValue<T> ToLifetimedValue(T baseValue, IReadOnlyLifetime lifetime)
        {
            var lifetimedValue = new LifetimedValue<T>(baseValue);

            source.AddListener(Listener);
            lifetime.Listen(() =>
            {
                source.RemoveListener(Listener);
                lifetimedValue.Dispose();
            });

            return lifetimedValue;

            void Listener(T value)
            {
                lifetimedValue.Set(value);
            }
        }

        public IViewableDelegate<T> ToViewableDelegate(IReadOnlyLifetime lifetime)
        {
            var viewableDelegate = new ViewableDelegate<T>();

            source.AddListener(Listener);
            lifetime.Listen(() => source.RemoveListener(Listener));

            return viewableDelegate;

            void Listener(T value)
            {
                viewableDelegate.Invoke(value);
            }
        }

        public void Advise(IReadOnlyLifetime lifetime, Action<T> action)
        {
            source.ToViewableDelegate(lifetime).Advise(lifetime, action);
        }

        public void Listen(IReadOnlyLifetime lifetime, UnityAction<T> listener)
        {
            source.AddListener(listener);

            lifetime.Listen(() => source.RemoveListener(listener));
        }

        public void Listen(IReadOnlyLifetime lifetime, UnityAction listener)
        {
            source.AddListener(Listener);

            lifetime.Listen(() => source.RemoveListener(Listener));

            void Listener(T value)
            {
                listener.Invoke();
            }
        }
    }
}