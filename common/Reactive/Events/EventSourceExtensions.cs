using System;

namespace Internal;

public static class EventSourceExtensions
{
    public static void Advise<T>(
        this IEventSource<T> property,
        IReadOnlyLifetime lifetime,
        Action listener)
    {
        property.Advise(lifetime, _ => listener.Invoke());
    }

    extension<T1, T2>(IEventSource<T1, T2> property)
    {
        public void Advise(IReadOnlyLifetime lifetime, Action listener)
        {
            property.Advise(lifetime, (_, _) => listener.Invoke());
        }

        public void Advise(IReadOnlyLifetime lifetime, Action<T2> listener)
        {
            property.Advise(lifetime, (_, value2) => listener.Invoke(value2));
        }
    }

    public static void Advise<T1, T2, T3>(
        this IEventSource<T1, T2, T3> property,
        IReadOnlyLifetime lifetime,
        Action listener)
    {
        property.Advise(lifetime, (_, _, _) => listener.Invoke());
    }
}