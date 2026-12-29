using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;

namespace Infrastructure.State;

internal static class EventApplyDelegates
{
    private static readonly ConcurrentDictionary<(Type, Type), Action<object, object>> _applyCache = new();

    public static Action<object, object>[] Resolve(Type aggregateType, object[] events)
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
}
