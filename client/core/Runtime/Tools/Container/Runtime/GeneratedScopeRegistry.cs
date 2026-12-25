using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;

namespace Internal;

// The factories of the generated classes by root id.
[NoAutoStaticsCleanup]
internal static class GeneratedScopeRegistry
{
    private static readonly Dictionary<string, GeneratedScopeFactory> _factories =
        new Dictionary<string, GeneratedScopeFactory>(StringComparer.Ordinal);

    // Roots split into entity variants by view type: such a root has no class of its own.
    private static readonly Dictionary<string, HashSet<string>> _variantRoots =
        new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

    private static readonly Dictionary<string, string> _variantToRoot =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public static void Register(string rootId, GeneratedScopeFactory factory)
    {
        if (string.IsNullOrEmpty(rootId) == true)
            throw new ArgumentException("Root id is required.", nameof(rootId));

        if (factory is GeneratedScopeFactory.Callback { Factory: null })
            throw new ArgumentNullException(nameof(factory));

        if (factory.Constructed == null)
            throw new ArgumentNullException("constructed");

        if (factory.Instances == null)
            throw new ArgumentNullException("instances");

        if (factory.Injections == null)
            throw new ArgumentNullException("injections");

        if (_factories.TryAdd(rootId, factory) == true)
            return;

        // SubsystemRegistration runs again when entering Play without a domain reload.
        var existing = _factories[rootId];
        if (existing is GeneratedScopeFactory.Callback callback)
        {
            if (factory is GeneratedScopeFactory.Callback next && callback.Factory.Equals(next.Factory))
                return;
        }
        else if (existing.GetType() == factory.GetType())
        {
            return;
        }

        throw new InvalidOperationException("Generated scope '" + rootId + "' is already registered.");
    }

    public static bool IsRegistered(string rootId)
    {
        if (string.IsNullOrEmpty(rootId) == true)
            return false;

        return _factories.ContainsKey(rootId);
    }

    public static bool Unregister(string rootId)
    {
        if (string.IsNullOrEmpty(rootId) == true)
            return false;

        var removed = _factories.Remove(rootId);

        if (_variantToRoot.TryGetValue(rootId, out var ownerRoot) == true)
        {
            _variantToRoot.Remove(rootId);

            if (_variantRoots.TryGetValue(ownerRoot, out var ownerVariants) == true)
            {
                ownerVariants.Remove(rootId);

                if (ownerVariants.Count == 0)
                    _variantRoots.Remove(ownerRoot);
            }
        }

        if (_variantRoots.TryGetValue(rootId, out var variants) == true)
        {
            _variantRoots.Remove(rootId);

            foreach (var variantKey in variants)
            {
                _factories.Remove(variantKey);
                _variantToRoot.Remove(variantKey);
            }

            removed = true;
        }

        return removed;
    }

    public static void RegisterVariant(
        string rootId,
        Type viewType,
        GeneratedScopeFactory factory)
    {
        if (viewType == null)
            throw new ArgumentNullException(nameof(viewType));

        if (string.IsNullOrEmpty(rootId) == true)
            throw new ArgumentException("Root id is required.", nameof(rootId));

        var variantKey = GeneratedScopeIds.VariantKey(rootId, viewType);
        Register(variantKey, factory);

        if (_variantRoots.TryGetValue(rootId, out var variants) == false)
        {
            variants = new HashSet<string>(StringComparer.Ordinal);
            _variantRoots.Add(rootId, variants);
        }

        variants.Add(variantKey);
        _variantToRoot[variantKey] = rootId;
    }

    // The root is built per view type: a view type without its variant class is an error, not the base root.
    public static bool HasVariants(string rootId)
    {
        if (string.IsNullOrEmpty(rootId) == true)
            return false;

        return _variantRoots.ContainsKey(rootId);
    }

    public static bool TryGet(string rootId, out GeneratedScopeFactory factory)
    {
        return _factories.TryGetValue(rootId, out factory);
    }
}
