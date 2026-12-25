using System;

namespace Internal;

// One registry entry per root. The generated path dispatches through T without a delegate or a MethodInfo.
internal abstract class GeneratedScopeFactory(Type[] constructed, Type[] instances, Type[] injections)
{
    public Type[] Constructed { get; } = constructed;
    public Type[] Instances { get; } = instances;
    public Type[] Injections { get; } = injections;

    public abstract IContainer Create(in ScopeBuild request);

    public sealed class Generated<T>(Type[] constructed, Type[] instances, Type[] injections)
        : GeneratedScopeFactory(constructed, instances, injections) where T : IGeneratedScope
    {
        public override IContainer Create(in ScopeBuild request) => T.Create(in request);
    }

    // Hand-written factories keep the original delegate API and its duplicate check.
    public sealed class Callback(
        Func<GeneratedScopeRequest, IContainer> factory,
        Type[] constructed,
        Type[] instances,
        Type[] injections)
        : GeneratedScopeFactory(constructed, instances, injections)
    {
        public Func<GeneratedScopeRequest, IContainer> Factory { get; } = factory;

        public override IContainer Create(in ScopeBuild request) => Factory(request.Request);
    }
}
