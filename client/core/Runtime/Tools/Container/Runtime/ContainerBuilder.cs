using System;

namespace Internal;

// Collects registrations and scope holes. Only the generated class (GeneratedScopes) builds the container.
public sealed class ContainerBuilder : IContainerRegistry
{
    public ContainerBuilder(string name = "Root", IReadOnlyLifetime hostLifetime = null)
    {
        Name = name;
        ScopeLifetime = hostLifetime;
    }

    // scopeLifetime is the loader's scope lifetime: the container lives as its child.
    public ContainerBuilder(string name, IContainer parent, IReadOnlyLifetime scopeLifetime)
    {
        if (parent == null)
            throw new ArgumentNullException(nameof(parent));

        Name = name;
        Parent = parent;
        ScopeLifetime = scopeLifetime ?? parent.Lifetime;
    }

    private ScopeRegistrations _registrations;
    private bool _built;
    private bool _building;

    public string Name { get; }

    internal IContainer Parent { get; }

    // The Lifetime the installer sees through IBuilder.Lifetime.
    internal IReadOnlyLifetime ScopeLifetime { get; }

    // The IBuilder that writes into this ContainerBuilder. Registrations hand it to chain extensions
    // (WithScopeLifetime).
    internal IBuilder Builder { get; private set; }

    // The generator reads lifetime from the call; the generated class already knows it, the runtime does not store it.
    public ServiceRegistration Add(Type implementation, ServiceLifetime lifetime)
    {
        ContainerThread.Assert();
        ThrowIfNotWritable();

        if (implementation == null)
            throw new ArgumentNullException(nameof(implementation));

        return AddEntry(new ContainerEntry(implementation, null, null));
    }

    public ServiceRegistration AddInstance(Type serviceType, object instance)
    {
        ContainerThread.Assert();
        ThrowIfNotWritable();

        if (serviceType == null)
            throw new ArgumentNullException(nameof(serviceType));

        if (instance == null)
            throw new ArgumentNullException(nameof(instance));

        return AddEntry(new ContainerEntry(instance.GetType(), serviceType, instance));
    }

    public ServiceRegistration AddComponent(
        Type serviceType,
        UnityEngine.Object component,
        ServiceLifetime lifetime)
    {
        ContainerThread.Assert();
        ThrowIfNotWritable();

        if (serviceType == null)
            throw new ArgumentNullException(nameof(serviceType));

        if (component == null)
            throw new ArgumentNullException(nameof(component));

        if (lifetime == ServiceLifetime.Transient)
            throw new ArgumentException($"Component '{serviceType.FullName}' cannot use Transient lifetime.", nameof(lifetime));

        return AddEntry(new ContainerEntry(component.GetType(), serviceType, component));
    }

    // Calls the builder constructor. One ContainerBuilder - one IBuilder.
    internal void AttachBuilder(IBuilder builder)
    {
        if (builder == null)
            throw new ArgumentNullException(nameof(builder));

        if (Builder != null && Builder != builder)
            throw new InvalidOperationException(
                $"Container builder '{Name}' is already attached to another builder.");

        Builder = builder;
    }

    public void AddInjection(object target)
    {
        ContainerThread.Assert();
        ThrowIfNotWritable();

        if (target == null)
            throw new ArgumentNullException(nameof(target));

        _registrations.AddInjection(target);
    }

    internal ILifetime CreateLifetime()
    {
        return ScopeLifetime != null ? ScopeLifetime.Child() : new Lifetime();
    }

    // A constructor or [Inject] method may call back into user code. The buffer must stay unchanged
    // while the factory borrows it, even when that code starts a nested build.
    internal IContainer Construct(GeneratedScopeFactory factory, in ScopeBuild request)
    {
        _building = true;
        try
        {
            return factory.Create(in request);
        }
        finally
        {
            _building = false;
        }
    }

    internal void MarkBuilt()
    {
        _built = true;
        _registrations.ReturnToPool();
    }

    internal Type GetImplementation(int index)
    {
        ThrowIfBuilt();
        return _registrations.GetImplementation(index);
    }

    internal void SetParameter(int index, Type type, object value)
    {
        ContainerThread.Assert();
        ThrowIfNotWritable();

        if (type == null)
            throw new ArgumentNullException(nameof(type));

        _registrations.SetParameter(index, type, value);
    }

    internal void SetParameter<T>(int index, T value)
    {
        ContainerThread.Assert();
        ThrowIfNotWritable();

        _registrations.SetParameter(index, typeof(T), typeof(T).IsValueType ? ValueParameter.Slot<T>.Take(value) : value);
    }

    internal ScopeBuild Read(GeneratedScopeRequest request)
    {
        ThrowIfBuilt();
        return _registrations.Read(request);
    }

    internal void VerifyCovered(string rootId, Type[] constructed, Type[] instances, Type[] injections)
    {
        ThrowIfNotWritable();
        _registrations.VerifyCovered(rootId, constructed, instances, injections);
    }

    internal void ThrowIfNotWritable()
    {
        ThrowIfBuilt();
        if (_building)
            throw new InvalidOperationException("Cannot change registrations during container construction.");
    }

    private void ThrowIfBuilt()
    {
        if (_built == true)
            throw new InvalidOperationException("Cannot register after the container is created.");
    }

    private ServiceRegistration AddEntry(ContainerEntry entry)
    {
        return new ServiceRegistration(this, _registrations.AddEntry(entry));
    }
}
