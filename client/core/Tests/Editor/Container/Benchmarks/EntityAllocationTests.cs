using System;
using NUnit.Framework;

namespace Internal.Tests;

[Category("Container")]
public class EntityAllocationTests
{
    private static readonly Receiver Target = new();

    [Test]
    public void GeneratedEntity_RegistrationAndLifetime()
    {
        using var diagnostics = GeneratedContainerBenchmarkHost.WithoutDiagnostics();
        using var parent = GeneratedScopeHarness.Build(ScopeRuntimeRoots.Empty);
        var loader = new EntityScopeLoader();
        var view = new ScopeTestEntityView();
        Action<IEntityBuilder> installer = Build;
        var id = GeneratedRoots.Register(installer.Method);
        var calls = Target.Calls;
        var targets = new InjectionTargets<Receiver>(new object[] { Target });
        var builders = long.MaxValue;
        var register = long.MaxValue;
        var direct = long.MaxValue;
        var create = long.MaxValue;
        var load = long.MaxValue;
        var terminate = long.MaxValue;

        for (var i = 0; i < 32; i++)
        {
            var lifetime = parent.Lifetime.Child();
            var beforeBuilders = GC.GetAllocatedBytesForCurrentThread();
            var registry = new ContainerBuilder(id, parent, lifetime);
            var builder = new EntityBuilder(registry, view, lifetime, new EventLoop());
            var start = GC.GetAllocatedBytesForCurrentThread();
            installer(builder);
            builder.RegisterInstance(builder.Events);
            var registered = GC.GetAllocatedBytesForCurrentThread();
            var container = ScopeContainer.Create(id, registry);
            var built = GC.GetAllocatedBytesForCurrentThread();
            builders = Math.Min(builders, start - beforeBuilders);
            register = Math.Min(register, registered - start);
            create = Math.Min(create, built - registered);
            container.Dispose();
            lifetime.Terminate();

            // Pay for the very same objects and lifetime link without any registration or factory dispatch.
            lifetime = parent.Lifetime.Child();
            start = GC.GetAllocatedBytesForCurrentThread();
            var reference = new EntityAllocationTestsBuildContainer(
                lifetime.Child(), parent, Target, targets, builder.Events, 42);
            direct = Math.Min(direct, GC.GetAllocatedBytesForCurrentThread() - start);
            reference.Dispose();
            lifetime.Terminate();

            start = GC.GetAllocatedBytesForCurrentThread();
            var result = loader.Load(parent.Lifetime, parent, view, installer).GetAwaiter().GetResult();
            var loaded = GC.GetAllocatedBytesForCurrentThread();
            ((ILifetime)result.Lifetime).Terminate();
            var ended = GC.GetAllocatedBytesForCurrentThread();
            load = Math.Min(load, loaded - start);
            terminate = Math.Min(terminate, ended - loaded);
            Assert.IsTrue(result.Container.Lifetime.IsTerminated);
        }

        TestContext.WriteLine($"Allocated builders + event loop={builders}, registration={register}, " +
                              $"create={create}, direct={direct}, load={load}, terminate={terminate}");
        Assert.AreEqual(0, register, "warmed registration");
        Assert.AreEqual(direct, create, "temporary allocations above the generated constructor and its lifetime");
        Assert.AreEqual(42, Target.Value);
        Assert.AreEqual(32 * 3, Target.Calls - calls);
    }

    [ContainerGraphRoot]
    public static void Build(IEntityBuilder builder)
    {
        builder.Register<ValueService>().WithParameter(42);
        builder.Inject(Target);
    }

    public sealed class ValueService(int value)
    {
        public int Value { get; } = value;
    }

    public sealed class Receiver
    {
        public int Value { get; private set; }
        public int Calls { get; private set; }

        [Inject]
        public void Setup(ValueService service)
        {
            Calls++;
            Value = service.Value;
        }
    }
}
