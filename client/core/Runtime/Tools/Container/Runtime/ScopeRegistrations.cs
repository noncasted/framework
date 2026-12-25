using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Internal;

// Mutable storage inside ContainerBuilder. Each buffer is rented on its first write.
internal struct ScopeRegistrations
{
    // Every registration by its index, in the order the installer wrote them: the implementation type
    // (installer if/switch branches are looked up by it) and the ready instance with its declared type.
    private List<ContainerEntry> _entries;

    // WithParameter parameters by the index of their registration.
    private List<ContainerHole> _holes;
    private List<object> _injections;

    public int AddEntry(ContainerEntry entry)
    {
        _entries ??= ContainerRegistrationPool.TakeEntries();
        _entries.Add(entry);
        return _entries.Count - 1;
    }

    public void AddInjection(object target)
    {
        _injections ??= ContainerRegistrationPool.TakeInjections();
        _injections.Add(target);
    }

    public void SetParameter(int index, Type type, object value)
    {
        // A repeated WithParameter of the same type on the same registration replaces the value.
        if (_holes != null)
        {
            var holes = CollectionsMarshal.AsSpan(_holes);

            for (var i = 0; i < holes.Length; i++)
            {
                ref var hole = ref holes[i];
                if (hole.Index == index && hole.Type == type)
                {
                    hole.Release();
                    hole = new ContainerHole(index, type, value);
                    return;
                }
            }
        }
        else
        {
            _holes = ContainerRegistrationPool.TakeHoles();
        }

        _holes.Add(new ContainerHole(index, type, value));
    }

    public void ReturnToPool()
    {
        if (_entries != null)
        {
            ContainerRegistrationPool.Return(_entries);
            _entries = null;
        }

        if (_holes != null)
        {
            foreach (ref readonly var hole in CollectionsMarshal.AsSpan(_holes))
                hole.Release();

            ContainerRegistrationPool.Return(_holes);
            _holes = null;
        }

        if (_injections != null)
        {
            ContainerRegistrationPool.Return(_injections);
            _injections = null;
        }
    }

    public readonly Type GetImplementation(int index)
    {
        return _entries[index].Implementation;
    }

    public readonly ScopeBuild Read(GeneratedScopeRequest request)
    {
        return new ScopeBuild(request, CollectionsMarshal.AsSpan(_entries), CollectionsMarshal.AsSpan(_holes),
            CollectionsMarshal.AsSpan(_injections));
    }

    public readonly void VerifyCovered(string rootId, Type[] constructed, Type[] instances, Type[] injections)
    {
        ContainerCoverage.Verify(
            rootId,
            CollectionsMarshal.AsSpan(_entries),
            CollectionsMarshal.AsSpan(_injections),
            constructed,
            instances,
            injections);
    }
}
