using System;

namespace Internal;

// One registry entry per root. The generated path dispatches through T without a delegate or a MethodInfo.
internal abstract class GeneratedScopeFactory(Type[] constructed, Type[] instances)
{
    public Type[] Constructed { get; } = constructed;
    public Type[] Instances { get; } = instances;

    public abstract IContainer Create(in ScopeBuild request);

    public sealed class Generated<T>(Type[] constructed, Type[] instances)
        : GeneratedScopeFactory(constructed, instances) where T : IGeneratedScope
    {
        public override IContainer Create(in ScopeBuild request) => T.Create(in request);
    }

    // Hand-written factories keep the original delegate API and its duplicate check.
    public sealed class Callback(Func<GeneratedScopeRequest, IContainer> factory, Type[] constructed, Type[] instances)
        : GeneratedScopeFactory(constructed, instances)
    {
        public Func<GeneratedScopeRequest, IContainer> Factory { get; } = factory;

        public override IContainer Create(in ScopeBuild request) => Factory(request.Request);
    }
}
