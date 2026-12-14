using System;
using Object = UnityEngine.Object;

namespace Internal;

// The container generator recognizes these methods by [ContainerPrimitive]; the kind, not the name, tells it
// what the call registers.
public static class BuilderExtensions
{
    extension(IBuilder builder)
    {
        [ContainerPrimitive(ContainerPrimitive.Register)]
        public ServiceRegistration Register<T>(ServiceLifetime lifetime = ServiceLifetime.Singleton)
        {
            return builder.Registry.Add(typeof(T), lifetime).AsSelf();
        }

        [ContainerPrimitive(ContainerPrimitive.RegisterInstance)]
        public ServiceRegistration RegisterInstance<T>(T instance)
        {
            if (instance == null)
                throw new NullReferenceException();

            return builder.Registry.AddInstance(typeof(T), instance);
        }

        [ContainerPrimitive(ContainerPrimitive.RegisterComponent)]
        public ServiceRegistration RegisterComponent<T>(
            T component,
            ServiceLifetime lifetime = ServiceLifetime.Singleton) where T : Object
        {
            if (component == null)
                throw new NullReferenceException($"Missing {typeof(T).Name} component");

            return builder.Registry.AddComponent(typeof(T), component, lifetime).AsSelf();
        }

        [ContainerPrimitive(ContainerPrimitive.Inject)]
        public void Inject<T>(T component)
        {
            if (component == null)
                throw new NullReferenceException("No component provided");

            builder.Registry.AddInjection(component);
        }

        // The scope supports Inject(T) for runtime instances. The Inject branch is written by the generated scope class.
        [ContainerPrimitive(ContainerPrimitive.Injectable)]
        public void Injectable<T>() where T : class
        {
        }
    }

    extension(ServiceRegistration registration)
    {
        [ContainerPrimitive(ContainerPrimitive.As)]
        public ServiceRegistration As<T>()
        {
            return registration.AddServiceType(typeof(T));
        }

        [ContainerPrimitive(ContainerPrimitive.As)]
        public ServiceRegistration As(Type type)
        {
            return registration.AddServiceType(type);
        }

        [ContainerPrimitive(ContainerPrimitive.WithParameter)]
        public ServiceRegistration WithParameter<T>(T parameter)
        {
            return registration.SetParameter(typeof(T), parameter);
        }

        [ContainerPrimitive(ContainerPrimitive.AsSelf)]
        public ServiceRegistration AsSelf()
        {
            return registration.AddServiceType(registration.ImplementationType);
        }

        // Creation without dependents is handled by the generated scope class; there is nothing to mark at runtime.
        [ContainerPrimitive(ContainerPrimitive.AsSelfResolvable)]
        public ServiceRegistration AsSelfResolvable()
        {
            return registration;
        }

        [ContainerPrimitive(ContainerPrimitive.WithScopeLifetime)]
        public ServiceRegistration WithScopeLifetime()
        {
            return registration.SetParameter(typeof(IReadOnlyLifetime), registration.Builder.Lifetime);
        }
    }
}