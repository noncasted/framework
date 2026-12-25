using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Cysharp.Threading.Tasks;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace Internal;

// Common base of catalogue groups: a retain counter and a guard against accessing an unloaded group.
// Groups live in statics of the generated catalogues and, without a domain reload, survive
// exiting Play mode, while not all scopes are disposed on exit and Release is not always called.
// So groups are reset at the start of every run, otherwise a run would take the data of the previous load.
[NoAutoStaticsCleanup]
public abstract class AssetGroup
{
    protected AssetGroup()
    {
        Instances.Add(this);
    }

    private static readonly List<AssetGroup> Instances = new();

    private int _retainCount;
    private UniTaskCompletionSource _loading;
    private Lifetime _loadLifetime;

    // Run number: the load lifetimes of a previous run belong to a content loader that is gone.
    protected static int Session { get; private set; }

    // Lifetime of the currently active async load: terminated when UnloadAll or Reset cancels an in-flight load.
    protected IReadOnlyLifetime LoadLifetime => _loadLifetime;

    public bool IsLoaded { get; private set; }

    // Nested loaders of static groups are all named Loader, so the name for logs and the profiler
    // is taken from here rather than from GetType().
    public virtual string Name => GetType().Name;

    // A preloaded group has its files real from the start (fetched while AddContent binds the catalogues, or in
    // the data of the player): the first access loads it synchronously, so Retain is optional. There is no reason
    // to unload it.
    public virtual bool IsPreloaded => false;

    // A retain counts from the call, not from the end of the load: its owner releases it also when the load
    // failed or has not finished yet (a scope disposed while its groups are loading).
    public async UniTask Retain()
    {
        _retainCount++;

        if (IsLoaded)
            return;

        // A group may be retained concurrently (startup preload and the menu scope): the second
        // call awaits the same load instead of acquiring a second handle. Preserve does not fit here:
        // it does not allow awaiting an unfinished task twice, while a completion source does.
        var loading = _loading;

        if (loading == null)
        {
            loading = new UniTaskCompletionSource();
            var loadLifetime = new Lifetime();
            _loading = loading;
            _loadLifetime = loadLifetime;
            Load(loading, loadLifetime).NoAwait();
        }

        await loading.Task;
    }

    public void Release()
    {
        if (_retainCount == 0)
            throw new InvalidOperationException($"[{Name}] Release without a Retain");

        _retainCount--;

        if (_retainCount > 0 || IsPreloaded)
            return;

        // A load in progress is not interrupted: it completes and, with nobody retaining the group, unloads what
        // it loaded (unloading now would release a handle that is still loading, the fields are not set yet).
        // After a failed load there is nothing to unload.
        if (IsLoaded == false)
            return;

        try
        {
            UnloadGroup();
        }
        finally
        {
            IsLoaded = false;
            _loading = null;
            _loadLifetime = null;
        }
    }

    public void EnsureLoaded()
    {
        if (IsLoaded)
            return;

        if (IsPreloaded == false)
            throw new InvalidOperationException($"{Name} is not loaded");

        using (GameProfiler.Scope($"Group: {Name}"))
        {
            try
            {
                LoadImmediately();
            }
            catch
            {
                UnloadFailedGroup();
                throw;
            }
        }

        IsLoaded = true;
    }

    protected abstract UniTask LoadGroup();

    protected abstract void UnloadGroup();

    // Releases what a failed LoadGroup or LoadImmediately loaded before the failure (a handle, decoded clips).
    protected virtual void UnloadFailedGroup()
    {
        UnloadGroup();
    }

    // Cancels and releases resources held by an in-flight async load when UnloadAll or Reset runs mid-load.
    protected virtual void CancelLoad()
    {
    }

    // Only preloaded groups support synchronous loading.
    protected virtual void LoadImmediately()
    {
        throw new NotSupportedException($"{Name} is not preloaded and loads only through Retain");
    }

    // The content the groups load from has ended (the root scope is gone, CatalogContent): what they loaded is
    // destroyed with it. The retains stay counted, their owners release them after the lifetime of the root.
    internal static void UnloadAll()
    {
        UnloadInstances(false);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetAll()
    {
        Session++;
        UnloadInstances(true);
    }

    private static void UnloadInstances(bool resetRetainCount)
    {
        List<Exception> errors = null;

        foreach (var group in Instances)
        {
            try
            {
                group.UnloadForReset(resetRetainCount);
            }
            catch (Exception exception)
            {
                (errors ??= new List<Exception>()).Add(exception);
            }
        }

        if (errors == null)
            return;

        if (errors.Count == 1)
            ExceptionDispatchInfo.Capture(errors[0]).Throw();

        throw new AggregateException(errors);
    }

    private void UnloadForReset(bool resetRetainCount)
    {
        try
        {
            var loadLifetime = _loadLifetime;
            _loadLifetime = null;
            loadLifetime?.Terminate();

            if (IsLoaded)
                UnloadGroup();
            else if (_loading != null)
                CancelLoad();
        }
        finally
        {
            if (resetRetainCount)
                _retainCount = 0;

            _loading = null;
            _loadLifetime = null;
            IsLoaded = false;
        }
    }

    private async UniTask Load(UniTaskCompletionSource loading, Lifetime loadLifetime)
    {
        var load = AssetLoads.Begin($"Group: {Name}");

        try
        {
            await LoadGroup();
        }
        catch (Exception exception)
        {
            load.Fail(exception);

            // The next Retain must retry a failed load on a clean group rather than get the same error. An unload
            // that throws does not leave the awaiters of Retain waiting.
            try
            {
                if (_loading == loading)
                {
                    _loading = null;
                    _loadLifetime = null;
                    loadLifetime.Terminate();
                    UnloadFailedGroup();
                }
            }
            finally
            {
                loading.TrySetException(exception);
            }

            return;
        }

        load.Finish();

        // A load that outlived an unload or reset does not mark the group as loaded and never touches a newer load.
        if (_loading != loading)
        {
            try
            {
                if (_loading == null && IsLoaded == false)
                    UnloadGroup();
            }
            finally
            {
                loading.TrySetResult();
            }

            return;
        }

        // Released to zero while it was loading: what it loaded is unloaded at once.
        if (_retainCount == 0 && IsPreloaded == false)
        {
            _loading = null;
            _loadLifetime = null;
            loadLifetime.Terminate();

            try
            {
                UnloadGroup();
            }
            finally
            {
                loading.TrySetResult();
            }

            return;
        }

        _loadLifetime = null;
        IsLoaded = true;
        loading.TrySetResult();
    }
}