using System;

namespace Internal;

// The synchronous part of a build. Take each span once, after the last installer and before MarkBuilt.
// No generated field, closure or asynchronous continuation can retain the pooled buffers.
public readonly ref struct ScopeBuild
{
    internal ScopeBuild(
        GeneratedScopeRequest request,
        ReadOnlySpan<ContainerEntry> entries,
        ReadOnlySpan<ContainerHole> holes,
        ReadOnlySpan<object> injections)
    {
        Request = request;
        _entries = entries;
        _holes = holes;
        _injections = injections;
    }

    private readonly ReadOnlySpan<ContainerEntry> _entries;
    private readonly ReadOnlySpan<ContainerHole> _holes;
    private readonly ReadOnlySpan<object> _injections;

    internal GeneratedScopeRequest Request { get; }
    public IContainer Parent => Request.Parent;
    public ILifetime Lifetime => Request.Lifetime;

    public InjectionTargets<T> GetInjections<T>() => new(_injections);

    public T GetFromParent<T>() => Request.GetFromParent<T>();

    public T Get<T>()
    {
        if (TryGet(typeof(T), out var instance) == false)
            throw new InvalidOperationException($"No hole or instance for type {typeof(T).FullName}.");

        return (T)instance;
    }

    public bool IsRegistered(Type implementation)
    {
        ArgumentNullException.ThrowIfNull(implementation);

        for (var i = 0; i < _entries.Length; i++)
        {
            ref readonly var entry = ref _entries[i];
            if (entry.Implementation == implementation)
                return true;
        }

        return false;
    }

    // The instance of the occurrence-th RegisterInstance / RegisterComponent with this declared type: the
    // generated class has a slot per such call and takes the instances in the order the installer wrote them.
    public T GetInstance<T>(int occurrence)
    {
        var serviceType = typeof(T);
        var seen = 0;

        for (var i = 0; i < _entries.Length; i++)
        {
            ref readonly var entry = ref _entries[i];
            if (entry.InstanceType != serviceType)
                continue;

            if (seen == occurrence)
                return (T)entry.Instance;

            seen++;
        }

        throw new InvalidOperationException(
            $"Scope '{Request.Name}' has {seen} instance(s) of {serviceType.FullName}, the generated class expects at least " +
            $"{occurrence + 1}: a registration of it did not run (an if without else around RegisterInstance).");
    }

    // The WithParameter value for a parameter of this type on the occurrence-th registration of the implementation.
    public T GetParameter<T>(Type implementation, int occurrence)
    {
        ArgumentNullException.ThrowIfNull(implementation);
        var type = typeof(T);
        var seen = 0;

        for (var i = 0; i < _entries.Length; i++)
        {
            ref readonly var entry = ref _entries[i];
            if (entry.InstanceType != null || entry.Implementation != implementation)
                continue;

            if (seen++ != occurrence)
                continue;

            for (var h = 0; h < _holes.Length; h++)
            {
                ref readonly var hole = ref _holes[h];
                if (hole.Index == i && hole.Type == type)
                    return hole.Read<T>();
            }

            // A value the parameter can hold: the generator has checked that there is one such (CINGR014).
            for (var h = 0; h < _holes.Length; h++)
            {
                ref readonly var hole = ref _holes[h];
                if (hole.Index == i && type.IsAssignableFrom(hole.Type) == true)
                    return hole.Read<T>();
            }

            if (Parent != null && Parent.TryResolve(type, out var resolved))
                return (T)resolved;

            throw new InvalidOperationException(
                $"No parameter {type.FullName} for {implementation.FullName}: neither WithParameter nor the parent scope gives it.");
        }

        throw new InvalidOperationException(
            $"Scope '{Request.Name}' has {seen} registration(s) of {implementation.FullName}, the generated class expects " +
            $"at least {occurrence + 1}.");
    }

    public bool TryGet(Type type, out object instance)
    {
        ArgumentNullException.ThrowIfNull(type);

        // By type only, the last registration wins; within it, the ready instance wins, then the parameter.
        // What a generated slot owns is taken by its registration (GetInstance, GetParameter): this lookup is
        // left to the switch arm parameters and the builder.Inject slots.
        for (var i = _entries.Length - 1; i >= 0; i--)
        {
            ref readonly var entry = ref _entries[i];
            if (entry.InstanceType != null && type.IsInstanceOfType(entry.Instance) == true)
            {
                instance = entry.Instance;
                return true;
            }

            for (var h = _holes.Length - 1; h >= 0; h--)
            {
                ref readonly var hole = ref _holes[h];
                if (hole.Index == i && hole.Type == type)
                {
                    instance = hole.Value;
                    return true;
                }
            }
        }

        // builder.Inject(x): the generated class receives the instance as a hole and calls Construct itself.
        for (var i = _injections.Length - 1; i >= 0; i--)
        {
            var injection = _injections[i];
            if (type.IsInstanceOfType(injection) == true)
            {
                instance = injection;
                return true;
            }
        }

        if (Parent != null)
            return Parent.TryResolve(type, out instance);

        instance = null;
        return false;
    }
}
