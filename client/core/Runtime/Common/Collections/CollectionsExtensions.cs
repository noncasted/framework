using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;

namespace Internal;

public static class CollectionsExtensions
{
    public static void Shuffle<T>(this IList<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = UnityEngine.Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    extension<T>(IReadOnlyList<T> collection)
    {
        public T Random()
        {
            // An empty list has no element to pick: default would pass for a picked one.
            if (collection.Count == 0)
                throw new InvalidOperationException("Random of an empty list");

            return collection[UnityEngine.Random.Range(0, collection.Count)];
        }

        public UniTask InvokeAwaited(Func<T, UniTask> invoker)
        {
            var count = collection.Count;
            var tasks = new UniTask[count];

            for (var i = 0; i < count; i++)
                tasks[i] = invoker.Invoke(collection[i]);

            return UniTask.WhenAll(tasks);
        }

        public void Invoke(Action<T> invoker)
        {
            var count = collection.Count;

            for (var i = 0; i < count; i++)
                invoker.Invoke(collection[i]);
        }

        public int IndexOf(T item)
        {
            var comparer = EqualityComparer<T>.Default;

            for (var i = 0; i < collection.Count; i++)
            {
                if (comparer.Equals(collection[i], item))
                    return i;
            }

            return -1;
        }
    }

    public static void Sort<T, TKey>(this List<T> source, Func<T, TKey> comparator)
    {
        var sorted = source.OrderBy(comparator).ToList();
        source.Clear();
        source.AddRange(sorted);
    }
}