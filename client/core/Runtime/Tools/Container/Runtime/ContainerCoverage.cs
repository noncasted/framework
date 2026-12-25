using System;

namespace Internal;

// Every runtime registration must have a slot in the generated class: one the generator did not see
// (a call through an interface or a virtual method, a stale asset map) would otherwise be dropped silently,
// and the registrations or instances of a loop would all go into one slot.
internal static class ContainerCoverage
{
    public static void Verify(
        string rootId,
        ReadOnlySpan<ContainerEntry> entries,
        ReadOnlySpan<object> runtimeInjections,
        Type[] constructed,
        Type[] instances,
        Type[] injections)
    {
        for (var i = 0; i < entries.Length; i++)
        {
            ref readonly var entry = ref entries[i];

            if (entry.InstanceType == null)
            {
                var registeredConstructed = 0;

                for (var j = 0; j < entries.Length; j++)
                {
                    if (entries[j].InstanceType == null && entries[j].Implementation == entry.Implementation)
                        registeredConstructed++;
                }

                var constructedSlots = 0;

                for (var j = 0; j < constructed.Length; j++)
                {
                    if (constructed[j] == entry.Implementation)
                        constructedSlots++;
                }

                if (constructedSlots == 0)
                {
                    throw new InvalidOperationException(
                        $"Scope '{rootId}': {entry.Implementation.FullName} is registered at runtime, but the " +
                        "generated class does not know it. It was registered through code the generator does not " +
                        "follow (a call through an interface or a virtual method, reflection), or the asset map " +
                        "of the project is stale.");
                }

                if (registeredConstructed > constructedSlots)
                {
                    throw new InvalidOperationException(
                        $"Scope '{rootId}': {entry.Implementation.FullName} is registered {registeredConstructed} " +
                        $"time(s), the generated class has {constructedSlots} slot(s) for it. A registration in a " +
                        "loop, a repeated installer call or code the generator does not follow: one slot keeps " +
                        "one registration.");
                }

                continue;
            }

            var registered = 0;

            for (var j = 0; j < entries.Length; j++)
            {
                if (entries[j].InstanceType == entry.InstanceType)
                    registered++;
            }

            var slots = 0;

            for (var j = 0; j < instances.Length; j++)
            {
                if (instances[j] == entry.InstanceType)
                    slots++;
            }

            if (registered > slots)
            {
                throw new InvalidOperationException(
                    $"Scope '{rootId}': {entry.InstanceType.FullName} is registered as an instance {registered} " +
                    $"time(s), the generated class has {slots} slot(s) for it. A registration in a loop, a repeated " +
                    "installer call, identical scene services or code the generator does not follow: one slot " +
                    "keeps one instance (builder.Inject takes every instance of a type).");
            }
        }

        for (var i = 0; i < runtimeInjections.Length; i++)
        {
            var target = runtimeInjections[i];
            var matched = false;

            for (var j = 0; j < injections.Length; j++)
            {
                if (injections[j].IsInstanceOfType(target))
                {
                    matched = true;
                    break;
                }
            }

            if (matched == false)
            {
                throw new InvalidOperationException(
                    $"Scope '{rootId}': {target.GetType().FullName} is injected at runtime, but the generated " +
                    "class has no Inject slot for it. It was registered through code the generator does not follow " +
                    "(a call through an interface or a virtual method, reflection), or the asset map of the " +
                    "project is stale.");
            }
        }
    }
}
