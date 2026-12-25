#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Internal.Playtest;

public static class PlaytestDriver
{
    private const string CurrentCameraTypeName = "Global.Cameras.CurrentCamera";

    public static List<IContainer> CollectLiveContainers()
    {
        var containers = new List<IContainer>();
        var roots = ContainerRegistryDebug.Roots;

        for (var i = 0; i < roots.Count; i++)
            CollectContainersRecursive(roots[i], containers);

        return containers;
    }

    public static Updater FindUpdater(IReadOnlyList<IContainer> containers = null)
    {
        containers ??= CollectLiveContainers();

        for (var i = 0; i < containers.Count; i++)
        {
            if (containers[i].TryResolve(typeof(IUpdater), out var resolved) == true && resolved is Updater updater)
                return updater;
        }

        // Playtest driver fallback (editor/development builds only) when no DI container exposes IUpdater.
#pragma warning disable FWR013
        return Object.FindAnyObjectByType<Updater>(FindObjectsInactive.Exclude);
#pragma warning restore FWR013
    }

    public static Camera FindActiveCamera(string cameraName = null, IReadOnlyList<IContainer> containers = null)
    {
        var allCameras = Camera.allCameras;

        if (string.IsNullOrWhiteSpace(cameraName) == false)
        {
            for (var i = 0; i < allCameras.Length; i++)
            {
                if (string.Equals(allCameras[i].name, cameraName, StringComparison.OrdinalIgnoreCase) == true)
                    return allCameras[i];
            }

            return null;
        }

        containers ??= CollectLiveContainers();
        var fromModule = TryFindCurrentCameraFromModule(containers);

        if (fromModule != null)
            return fromModule;

        if (Camera.main != null)
            return Camera.main;

        return allCameras.Length > 0 ? allCameras[0] : null;
    }

    public static bool TryClickUi(string semanticId, out string error)
    {
        if (string.IsNullOrWhiteSpace(semanticId) == true)
        {
            error = "Target UI semanticId is required.";
            return false;
        }

        var containers = CollectLiveContainers();
        var adapters = new List<IPlaytestUiAdapter>();
        PlaytestUiAdapters.CollectAll(containers, adapters);

        if (adapters.Count == 0)
        {
            error = "No IPlaytestUiAdapter is registered.";
            return false;
        }

        string lastError = null;

        for (var i = 0; i < adapters.Count; i++)
        {
            if (adapters[i].TryClick(semanticId, out var adapterError) == true)
            {
                error = null;
                return true;
            }

            if (string.IsNullOrEmpty(adapterError) == false)
                lastError = adapterError;
        }

        error = lastError ?? $"UI element '{semanticId}' was not found by any registered adapter.";
        return false;
    }

    public static async UniTask<object> ExecuteCommandAsync(
        string commandName,
        IReadOnlyDictionary<string, object> args,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(commandName) == true)
            throw new ArgumentException("Command name is required.", nameof(commandName));

        var containers = CollectLiveContainers();

        for (var i = 0; i < containers.Count; i++)
        {
            var commands = containers[i].ResolveAll<IPlaytestCommand>();

            for (var j = 0; j < commands.Count; j++)
            {
                if (string.Equals(commands[j].Name, commandName, StringComparison.OrdinalIgnoreCase) == true)
                    return await commands[j].Execute(args ?? EmptyArgs.Instance, ct);
            }
        }

        throw new InvalidOperationException($"Playtest command '{commandName}' is not registered in any active scope.");
    }

    public static void StepUpdater(Updater updater, int frames, float dt, bool includeFixed)
    {
        if (updater == null)
            throw new InvalidOperationException("No active Updater found in scene or DI containers.");

        if (frames <= 0)
            throw new ArgumentOutOfRangeException(nameof(frames), frames, "Frame count must be positive.");

        for (var i = 0; i < frames; i++)
            updater.StepFrame(dt, includeFixed);
    }

    private static void CollectContainersRecursive(IContainerDiagnostics diagnostics, List<IContainer> output)
    {
        if (diagnostics.Container != null)
            output.Add(diagnostics.Container);

        var children = diagnostics.Children;

        for (var i = 0; i < children.Count; i++)
            CollectContainersRecursive(children[i], output);
    }

    private static Camera TryFindCurrentCameraFromModule(IReadOnlyList<IContainer> containers)
    {
        for (var i = 0; i < containers.Count; i++)
        {
            var diagnostics = containers[i].Diagnostics;

            if (diagnostics == null)
                continue;

            var registrations = diagnostics.Registrations;

            for (var j = 0; j < registrations.Count; j++)
            {
                var impl = registrations[j].ImplementationType;

                if (impl == null || impl.FullName != CurrentCameraTypeName)
                    continue;

                var serviceType = registrations[j].ServiceTypes is { Count: > 0 }
                    ? registrations[j].ServiceTypes[0]
                    : impl;

                if (containers[i].TryResolve(serviceType, out var resolved) == false || resolved == null)
                    continue;

                var currentProp = resolved.GetType().GetProperty("Current", BindingFlags.Public | BindingFlags.Instance);

                if (currentProp?.GetValue(resolved) is Camera cam && cam != null)
                    return cam;
            }
        }

        return null;
    }

    private static class EmptyArgs
    {
        public static readonly IReadOnlyDictionary<string, object> Instance = new Dictionary<string, object>();
    }
}
#endif
