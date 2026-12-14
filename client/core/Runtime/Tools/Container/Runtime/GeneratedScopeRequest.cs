using System;

namespace Internal;

// Compatibility API for hand-written callbacks. Read the builder again on each call so that a saved
// request cannot access buffers after the factory returns.
public readonly struct GeneratedScopeRequest
{
    internal GeneratedScopeRequest(
        string rootId,
        ContainerBuilder builder,
        IContainer parent,
        ILifetime lifetime)
    {
        RootId = rootId ?? string.Empty;
        _builder = builder;
        Parent = parent;
        Lifetime = lifetime ?? throw new ArgumentNullException(nameof(lifetime));
        Name = builder != null ? builder.Name : rootId;
    }

    private readonly ContainerBuilder _builder;

    public string RootId { get; }
    public string Name { get; }
    public IContainer Parent { get; }
    public ILifetime Lifetime { get; }

    internal ScopeBuild Build => _builder != null ? _builder.Read(this) : new ScopeBuild(this, [], [], []);

    public T Get<T>() => Build.Get<T>();
    public T GetInstance<T>(int occurrence) => Build.GetInstance<T>(occurrence);
    public T GetParameter<T>(Type implementation, int occurrence) => Build.GetParameter<T>(implementation, occurrence);
    public T GetFromParent<T>()
    {
        if (Parent == null)
            throw new InvalidOperationException($"No parent scope to take {typeof(T).FullName} from.");

        return (T)Parent.Resolve(typeof(T));
    }

    public bool IsRegistered(Type implementation) => Build.IsRegistered(implementation);
    public bool TryGet(Type type, out object instance) => Build.TryGet(type, out instance);

    // Hand-written factories can keep this snapshot. Generated factories use the stack-only view directly.
    public T[] GetInjections<T>()
    {
        var targets = Build.GetInjections<T>();
        var count = 0;
        foreach (var target in targets)
            count++;

        var snapshot = new T[count];
        var index = 0;
        foreach (var target in targets)
            snapshot[index++] = target;

        return snapshot;
    }
}
