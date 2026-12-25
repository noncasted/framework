#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Internal.Playtest;

public static class PlaytestSnapshotCollector
{
    private const string UiStateMachineTypeName = "Global.UI.UIStateMachine";
    private const string InputConstraintsStorageTypeName = "Global.UI.InputConstraintsStorage";

    public static PlaytestSnapshot Collect(
        bool includeScopes = true,
        bool includeStates = true,
        bool includeUi = true,
        bool includeProbes = true,
        bool includeCommands = true,
        int maxDepth = 4)
    {
        var allContainers = new List<IContainer>();
        var rootNodes = new List<PlaytestScopeNode>();

        var roots = ContainerRegistryDebug.Roots;

        for (var i = 0; i < roots.Count; i++)
        {
            var node = WalkScope(roots[i], 0, maxDepth, includeStates, allContainers);

            if (includeScopes == true)
                rootNodes.Add(node);
        }

        var updater = PlaytestDriver.FindUpdater(allContainers);
        var timeSnapshot = new PlaytestTimeSnapshot(
            Time.unscaledTime,
            updater != null ? updater.Speed.Value : 1f,
            updater != null && updater.IsPaused);

        PlaytestUiSnapshot uiSnapshot = null;

        if (includeUi == true)
            uiSnapshot = CollectUi(allContainers);

        Dictionary<string, object> probes = null;

        if (includeProbes == true)
            probes = CollectProbes(allContainers);

        List<PlaytestCommandInfo> commands = null;

        if (includeCommands == true)
            commands = CollectCommands(allContainers);

        return new PlaytestSnapshot
        {
            SchemaVersion = 1,
            Frame = Time.frameCount,
            Scene = SceneManager.GetActiveScene().name,
            Time = timeSnapshot,
            Scopes = includeScopes == true ? rootNodes : null,
            Ui = uiSnapshot,
            Probes = probes,
            Commands = commands
        };
    }

    private static PlaytestScopeNode WalkScope(
        IContainerDiagnostics diagnostics,
        int depth,
        int maxDepth,
        bool includeStates,
        List<IContainer> allContainers)
    {
        var container = diagnostics.Container;

        if (container != null)
            allContainers.Add(container);

        List<PlaytestStateMachineNode> machines = null;

        if (includeStates == true && container != null)
        {
            var resolved = container.ResolveAll<IStateMachine>();

            if (resolved.Count > 0)
            {
                machines = new List<PlaytestStateMachineNode>(resolved.Count);

                for (var i = 0; i < resolved.Count; i++)
                {
                    var machine = resolved[i];
                    var currentName = machine.Current?.Definition?.Name ?? "none";
                    machines.Add(new PlaytestStateMachineNode(diagnostics.Name, machine.GetType().Name, currentName));
                }
            }
        }

        List<PlaytestScopeNode> children = null;
        var diagChildren = diagnostics.Children;

        if (diagChildren.Count > 0)
        {
            if (depth < maxDepth)
                children = new List<PlaytestScopeNode>(diagChildren.Count);

            for (var i = 0; i < diagChildren.Count; i++)
            {
                var childNode = WalkScope(diagChildren[i], depth + 1, maxDepth, includeStates, allContainers);

                if (children != null)
                    children.Add(childNode);
            }
        }

        return new PlaytestScopeNode
        {
            Name = diagnostics.Name,
            ChildrenCount = diagChildren.Count,
            StateMachines = machines,
            Children = children
        };
    }

    private static PlaytestUiSnapshot CollectUi(List<IContainer> containers)
    {
        var stack = new List<string>();
        var constraints = new Dictionary<string, bool>(StringComparer.Ordinal);

        CollectOptionalUiModuleState(containers, stack, constraints);

        var adapters = new List<IPlaytestUiAdapter>();
        PlaytestUiAdapters.CollectAll(containers, adapters);

        var interactive = new List<PlaytestUiNode>();

        for (var i = 0; i < adapters.Count; i++)
            adapters[i].CollectInteractive(interactive);

        return new PlaytestUiSnapshot
        {
            Stack = stack,
            Constraints = constraints,
            Interactive = interactive
        };
    }

    // Optional Global.UI module introspection without adding a hard assembly dependency on Internal.UI.
    private static void CollectOptionalUiModuleState(
        List<IContainer> containers,
        List<string> stack,
        Dictionary<string, bool> constraints)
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

                if (impl == null)
                    continue;

                if (stack.Count == 0 && impl.FullName == UiStateMachineTypeName)
                {
                    if (TryResolveRegistration(containers[i], registrations[j], out var instance) == true)
                        ReadUiStack(instance, stack);
                }
                else if (constraints.Count == 0 && impl.FullName == InputConstraintsStorageTypeName)
                {
                    if (TryResolveRegistration(containers[i], registrations[j], out var instance) == true)
                        ReadUiConstraints(instance, constraints);
                }
            }
        }
    }

    private static bool TryResolveRegistration(IContainer container, RegistrationInfo info, out object instance)
    {
        if (info.ServiceTypes != null && info.ServiceTypes.Count > 0)
        {
            if (container.TryResolve(info.ServiceTypes[0], out instance) == true && instance != null)
                return true;
        }

        return container.TryResolve(info.ImplementationType, out instance) && instance != null;
    }

    private static void ReadUiStack(object uiStateMachine, List<string> output)
    {
        var method = uiStateMachine.GetType().GetMethod(
            "GetStackSnapshot",
            BindingFlags.Public | BindingFlags.Instance);

        if (method == null)
            return;

        if (method.Invoke(uiStateMachine, null) is not IEnumerable states)
            return;

        foreach (var state in states)
        {
            if (state != null)
                output.Add(state.GetType().Name);
        }
    }

    private static void ReadUiConstraints(object storage, Dictionary<string, bool> output)
    {
        var property = storage.GetType().GetProperty(
            "ActiveConstraints",
            BindingFlags.Public | BindingFlags.Instance);

        if (property?.GetValue(storage) is not IDictionary entries)
            return;

        foreach (DictionaryEntry entry in entries)
        {
            var key = entry.Key?.ToString();
            var count = entry.Value is int intCount ? intCount : 0;

            if (string.IsNullOrEmpty(key) == false)
                output[key] = count == 0;
        }
    }

    private static Dictionary<string, object> CollectProbes(List<IContainer> containers)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);

        for (var i = 0; i < containers.Count; i++)
        {
            var probes = containers[i].ResolveAll<IPlaytestProbe>();

            for (var j = 0; j < probes.Count; j++)
            {
                var probe = probes[j];

                if (probe == null || string.IsNullOrEmpty(probe.Key) == true)
                    continue;

                result[probe.Key] = probe.Capture();
            }
        }

        return result;
    }

    private static List<PlaytestCommandInfo> CollectCommands(List<IContainer> containers)
    {
        var result = new List<PlaytestCommandInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < containers.Count; i++)
        {
            var commands = containers[i].ResolveAll<IPlaytestCommand>();

            for (var j = 0; j < commands.Count; j++)
            {
                var command = commands[j];

                if (command == null || string.IsNullOrEmpty(command.Name) == true)
                    continue;

                if (seen.Add(command.Name) == true)
                    result.Add(new PlaytestCommandInfo(command.Name, command.Description ?? string.Empty));
            }
        }

        return result;
    }
}
#endif
