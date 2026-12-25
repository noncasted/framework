#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;

namespace Internal.Playtest;

// Stateless global UI adapters (e.g. UguiPlaytestAdapter) registered once per domain.
// Scoped adapters can also be registered in any DI container as IPlaytestUiAdapter.
[NoAutoStaticsCleanup]
public static class PlaytestUiAdapters
{
    private static readonly Dictionary<string, IPlaytestUiAdapter> _adapters = new(StringComparer.Ordinal);

    public static void Register(IPlaytestUiAdapter adapter)
    {
        if (adapter == null)
            throw new ArgumentNullException(nameof(adapter));

        if (string.IsNullOrWhiteSpace(adapter.Kind) == true)
            throw new ArgumentException("UI adapter kind must not be empty.", nameof(adapter));

        _adapters[adapter.Kind] = adapter;
    }

    public static void Unregister(string kind)
    {
        if (string.IsNullOrEmpty(kind) == false)
            _adapters.Remove(kind);
    }

    public static void CollectAll(IReadOnlyList<IContainer> scopes, List<IPlaytestUiAdapter> output)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (scopes != null)
        {
            for (var i = 0; i < scopes.Count; i++)
            {
                var scoped = scopes[i].ResolveAll<IPlaytestUiAdapter>();

                for (var j = 0; j < scoped.Count; j++)
                {
                    var adapter = scoped[j];

                    if (adapter != null && seen.Add(adapter.Kind) == true)
                        output.Add(adapter);
                }
            }
        }

        foreach (var adapter in _adapters.Values)
        {
            if (seen.Add(adapter.Kind) == true)
                output.Add(adapter);
        }
    }
}
#endif
