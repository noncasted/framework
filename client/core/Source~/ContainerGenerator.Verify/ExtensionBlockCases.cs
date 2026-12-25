using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ContainerGenerator.Verify;

internal static partial class Program {
    private static void RunExtensionBlockCases() {
        Run("C#14 extension block installers on IBuilder/IScopeBuilder/IEntityBuilder", () => RunScenario(ExtBlockBuilders));
        Run("C#14 extension block called via direct static syntax", () => RunScenario(ExtBlockStaticCall));
        Run("C#14 extension block primitives on IBuilder and ServiceRegistration", () => RunScenario(ExtBlockPrimitives));
        Run("C#14 generic method inside extension(IBuilder)", () => RunScenario(ExtBlockGenericMethod));
        Run("C#14 generic extension<T> block with type substitution", () => RunScenario(ExtBlockGenericReceiver));
        Run("C#14 overloaded installers inside extension block", () => RunScenario(ExtBlockOverloads));
        Run("C#14 harvest keeps private sibling extension block method", () => RunScenario(ExtBlockHarvestPrivate));
        Run("C#14 cross-assembly manifest harvest and replay for extension blocks", TestExtBlockCrossAssembly);
        Run("C#14 root inside extension block uses enclosing static class", () => RunScenario(ExtBlockRoot));
        Run("C#14 generic extension block root reports CINGR016", TestExtBlockGenericRootCingr016);
        Run("C#14 forwarding overload to generic overload in extension block", () => RunScenario(ExtBlockForwardingGenericOverload));
        Run("C#14 extension(IEntityBuilder) installer called from entity root", () => RunScenario(ExtBlockEntityInstaller));
        Run("C#14 entity root inside extension(IEntityBuilder)", () => RunScenario(ExtBlockEntityRoot));
        Run("C#14 generic method and generic extension<T> on IEntityBuilder", () => RunScenario(ExtBlockEntityGeneric));
        Run("C#14 cross-assembly extension(IEntityBuilder) manifest harvest and replay", TestExtBlockEntityCrossAssembly);
    }

    private static void TestExtBlockCrossAssembly() {
        var shared = EmitStubs("ExtBlockStubs");
        var libCompilation = Compile(ExtBlockLibSource, "ExtLib", extra: new[] { shared }, includeStubs: false);
        var libRun = RunDriver((CSharpCompilation)libCompilation);
        Require(libRun.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error) == false,
            "lib diagnostics: " + string.Join("; ", libRun.Diagnostics));

        var libRef = EmitAssembly(libRun.Output, "", "ExtLib");
        var appCompilation = Compile(ExtBlockAppSource, "ExtApp", extra: new[] { shared, libRef }, includeStubs: false);
        var appRun = RunDriver((CSharpCompilation)appCompilation);
        Require(appRun.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error) == false,
            "app diagnostics: " + string.Join("; ", appRun.Diagnostics));

        var emitted = appRun.Generated.FirstOrDefault(s => s.IndexOf("AppRootConstructContainer", StringComparison.Ordinal) >= 0);
        Require(emitted != null, "AppRootConstructContainer was not emitted");
        Require(emitted!.IndexOf("LibServiceA", StringComparison.Ordinal) >= 0, "LibServiceA missing from emitted container");
        Require(emitted.IndexOf("LibServiceB", StringComparison.Ordinal) >= 0, "LibServiceB missing from emitted container");
        Require(emitted.IndexOf("AppPayload", StringComparison.Ordinal) >= 0, "generic AppPayload missing from emitted container");
    }

    private static void TestExtBlockEntityCrossAssembly() {
        var shared = EmitStubs("ExtBlockEntityStubs");
        var libCompilation = Compile(ExtBlockEntityLibSource, "ExtEntityLib", extra: new[] { shared }, includeStubs: false);
        var libRun = RunDriver((CSharpCompilation)libCompilation);
        Require(libRun.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error) == false,
            "entity lib diagnostics: " + string.Join("; ", libRun.Diagnostics));

        var libRef = EmitAssembly(libRun.Output, "", "ExtEntityLib");
        var appCompilation = Compile(ExtBlockEntityAppSource, "ExtEntityApp", extra: new[] { shared, libRef }, includeStubs: false);
        var appRun = RunDriver((CSharpCompilation)appCompilation);
        Require(appRun.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error) == false,
            "entity app diagnostics: " + string.Join("; ", appRun.Diagnostics));
        RequireNoId(appRun.Diagnostics, "CINGR002");
        RequireNoId(appRun.Diagnostics, "CINGR003");

        var emitted = appRun.Generated.FirstOrDefault(s => s.IndexOf("EntityAppRootBuildContainer", StringComparison.Ordinal) >= 0);
        Require(emitted != null, "EntityAppRootBuildContainer was not emitted");
        Require(emitted!.IndexOf("LibEntityA", StringComparison.Ordinal) >= 0, "LibEntityA missing from emitted entity container");
        Require(emitted.IndexOf("LibEntityB", StringComparison.Ordinal) >= 0, "LibEntityB missing from emitted entity container");
        Require(emitted.IndexOf("AppEntityPayload", StringComparison.Ordinal) >= 0, "generic AppEntityPayload missing from emitted entity container");
        Require(emitted.IndexOf("AppEntityConsumer", StringComparison.Ordinal) >= 0, "AppEntityConsumer missing from emitted entity container");
    }

    private static void TestExtBlockGenericRootCingr016() {
        var run = GenerateWithRuntime(ExtBlockGenericRoot);
        RequireId(run.Diagnostics, "CINGR016");
    }

    private static (Compilation Output, System.Collections.Immutable.ImmutableArray<Diagnostic> Diagnostics, System.Collections.Generic.List<string> Generated) RunDriver(CSharpCompilation compilation) {
        var driver = CSharpGeneratorDriver.Create(new ContainerGraphGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        var generated = output.SyntaxTrees
            .Skip(compilation.SyntaxTrees.Length)
            .Select(t => t.ToString())
            .ToList();
        return (output, diagnostics, generated);
    }

    private const string ExtBlockBuilders = Usings + @"
namespace Sample {
    public class ServiceA { public ServiceA() { Trace.Add(""A""); } }
    public class ServiceB { public ServiceB(ServiceA a) { Trace.Add(""B""); } }
    public class ServiceC { public ServiceC(ServiceB b) { Trace.Add(""C""); } }

    public static class FeatureExtensions {
        extension(IBuilder builder) {
            public void AddA() {
                builder.Register<ServiceA>();
            }
        }
        extension(IScopeBuilder builder) {
            public void AddB() {
                builder.AddA();
                builder.Register<ServiceB>();
            }
            public void AddC() {
                builder.Register<ServiceC>();
            }
        }
    }

    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.AddB();
            builder.AddC();
        }
    }

    public static class Scenario {
        public static void Run() {
            TestHost.Build(Root.Construct);
            Check.Equal(""A,B,C"", Trace.Text, ""extension block installers construct in dependency order"");
        }
    }
}";

    private const string ExtBlockStaticCall = Usings + @"
namespace Sample {
    public class ServiceA { public ServiceA() { Trace.Add(""A""); } }
    public class ServiceB { public ServiceB(ServiceA a) { Trace.Add(""B""); } }

    public static class FeatureExtensions {
        extension(IScopeBuilder builder) {
            public void AddA() { builder.Register<ServiceA>(); }
            public void AddB() { builder.Register<ServiceB>(); }
        }
    }

    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            FeatureExtensions.AddA(builder);
            builder.AddB();
        }
    }

    public static class Scenario {
        public static void Run() {
            TestHost.Build(Root.Construct);
            Check.Equal(""A,B"", Trace.Text, ""static and extension syntax both resolve to the same installer"");
        }
    }
}";

    private const string ExtBlockPrimitives = Usings + @"
namespace Sample {
    public interface IFoo {}
    public class Foo : IFoo { public Foo() { Trace.Add(""Foo""); } }
    public class Consumer { public Consumer(IFoo foo) { Trace.Add(""Consumer""); } }

    public static class CustomBuilderPrimitives {
        extension(IBuilder builder) {
            [ContainerPrimitive(ContainerPrimitive.Register)]
            public ServiceRegistration Bind<T>(ServiceLifetime lifetime = ServiceLifetime.Singleton) {
                return builder.Register<T>(lifetime);
            }
        }
        extension(ServiceRegistration registration) {
            [ContainerPrimitive(ContainerPrimitive.As)]
            public ServiceRegistration Expose<T>() {
                return registration.As<T>();
            }
        }
    }

    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.Bind<Foo>().Expose<IFoo>();
            builder.Bind<Consumer>();
        }
    }

    public static class Scenario {
        public static void Run() {
            TestHost.Build(Root.Construct);
            Check.Equal(""Foo,Consumer"", Trace.Text, ""primitives in extension blocks are recognized"");
        }
    }
}";

    private const string ExtBlockGenericMethod = Usings + @"
namespace Sample {
    public class First { public First() { Trace.Add(""First""); } }
    public class Second { public Second() { Trace.Add(""Second""); } }

    public static class GenericFeatureExtensions {
        extension(IScopeBuilder builder) {
            public void AddItem<T>() where T : class {
                builder.Register<T>();
            }
        }
    }

    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.AddItem<First>();
            GenericFeatureExtensions.AddItem<Second>(builder);
        }
    }

    public static class Scenario {
        public static void Run() {
            TestHost.Build(Root.Construct);
            Check.Equal(""First,Second"", Trace.Text, ""generic methods in extension blocks substitute T"");
        }
    }
}";

    private const string ExtBlockGenericReceiver = Usings + @"
namespace Sample {
    public interface ITypedBuilder<T> : IBuilder {}
    public class TypedBuilder<T> : ITypedBuilder<T> {
        private readonly IBuilder _inner;
        public TypedBuilder(IBuilder inner) { _inner = inner; }
        public IContainerRegistry Registry => _inner.Registry;
        public IEventLoop Events => _inner.Events;
        public IReadOnlyLifetime Lifetime => _inner.Lifetime;
    }
    public class ItemA { public ItemA() { Trace.Add(""ItemA""); } }
    public class ItemB { public ItemB() { Trace.Add(""ItemB""); } }

    public static class TypedBuilderExtensions {
        extension<T>(ITypedBuilder<T> builder) where T : class {
            public void AddOwned() {
                builder.Register<T>();
            }
        }
    }

    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            ITypedBuilder<ItemA> a = new TypedBuilder<ItemA>(builder);
            a.AddOwned();
            ITypedBuilder<ItemB> b = new TypedBuilder<ItemB>(builder);
            TypedBuilderExtensions.AddOwned(b);
        }
    }

    public static class Scenario {
        public static void Run() {
            TestHost.Build(Root.Construct);
            Check.Equal(""ItemA,ItemB"", Trace.Text, ""generic extension<T> receiver substitutes T for both call styles"");
        }
    }
}";

    private const string ExtBlockOverloads = Usings + @"
namespace Sample {
    public class One { public One() { Trace.Add(""One""); } }
    public class Two { public Two() { Trace.Add(""Two""); } }

    public static class OverloadExtensions {
        extension(IScopeBuilder builder) {
            public void AddPart() { builder.Register<One>(); }
            public void AddPart(int count) { builder.Register<Two>(); }
        }
    }

    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.AddPart();
            builder.AddPart(2);
        }
    }

    public static class Scenario {
        public static void Run() {
            TestHost.Build(Root.Construct);
            Check.Equal(""One,Two"", Trace.Text, ""overloaded extension block installers keep distinct graph methods"");
        }
    }
}";

    private const string ExtBlockHarvestPrivate = Usings + "namespace Sample {" + V1Classes + @"
    public static class Installer {
        extension(IScopeBuilder builder) {
            public void AddFeature() {
                Locals();
                builder.Configure();

                void Locals() {
                    builder.Register<A>();
                    builder.Register<B>();
                    builder.Register<C>();
                }
            }

            private void Configure() { builder.Register<D>(); }
        }
    }
    public static class Root {
        public static void Construct(IScopeBuilder builder) { builder.AddFeature(); }
    }
    public static class Scenario {
        public static void Run() {
            TestHost.Build(Root.Construct);
            Check.Equal(""A,B,C,D"", Trace.Text, ""private sibling extension block method is rewritten in harvest"");
        }
    }
}";

    private const string ExtBlockLibSource = @"
using Internal;
namespace Lib {
    public class LibServiceA {}
    public class LibServiceB {}
    public static class LibExtensions {
        extension(IScopeBuilder builder) {
            public void AddLib() {
                Locals();
                builder.AddSecond();

                void Locals() {
                    builder.Register<LibServiceA>();
                }
            }

            private void AddSecond() {
                builder.Register<LibServiceB>();
            }

            public void AddGeneric<T>() {
                builder.Register<T>();
            }
        }
    }
}";

    private const string ExtBlockAppSource = @"
using Internal;
using Lib;
namespace App {
    public class AppPayload {}
    public static class AppRoot {
        public static void Construct(IScopeBuilder builder) {
            builder.AddLib();
            builder.AddGeneric<AppPayload>();
        }
    }
}";

    private const string ExtBlockRoot = Usings + @"
namespace Sample {
    public class ServiceA { public ServiceA() { Trace.Add(""A""); } }

    public static class ExtRootHost {
        extension(IScopeBuilder builder) {
            public void Construct() {
                builder.Register<ServiceA>();
            }
        }
    }

    public static class Scenario {
        public static void Run() {
            TestHost.Build(ExtRootHost.Construct);
            Check.Equal(""A"", Trace.Text, ""root inside extension block emits container under enclosing static class"");
        }
    }
}";

    private const string ExtBlockGenericRoot = Usings + @"
namespace Sample {
    public interface ITypedScope<T> : IScopeBuilder {}
    public class ServiceA {}
    public static class BadRoot {
        extension<T>(ITypedScope<T> builder) {
            [ContainerGraphRoot]
            public void Construct() {
                builder.Register<ServiceA>();
            }
        }
    }
}";

    private const string ExtBlockForwardingGenericOverload = Usings + @"
namespace Sample {
    public class LobbyService { public LobbyService() { Trace.Add(""Lobby""); } }
    public static class LobbiesExt {
        extension(IScopeBuilder builder) {
            public IScopeBuilder AddLobbyService() {
                return builder.AddLobbyService<LobbyService>();
            }
            public IScopeBuilder AddLobbyService<TService>() where TService : LobbyService {
                builder.Register<TService>().AsSelf();
                return builder;
            }
        }
    }
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.AddLobbyService();
        }
    }
    public static class Scenario {
        public static void Run() {
            TestHost.Build(Root.Construct);
            Check.Equal(""Lobby"", Trace.Text, ""forwarding overload to generic overload in extension block"");
        }
    }
}";

    private const string EntityHostHelper = @"
    internal static class EntityTestHost {
        public static IContainer Build(Action<IEntityBuilder> build) {
            var root = GeneratedScopes.RootId(build.Method);
            var containerBuilder = new ContainerBuilder(""EntityTest"");
            var entityBuilder = new TestBuilder(containerBuilder);
            entityBuilder.RegisterInstance<IEventLoop>(entityBuilder.Events);
            build(entityBuilder);
            var create = typeof(GeneratedScopes).GetMethod(""Create"", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            return (IContainer)create.Invoke(null, new object[] { root, containerBuilder });
        }
    }";

    private const string ExtBlockEntityInstaller = Usings + @"
namespace Sample {
    public class EntityCore { public EntityCore() { Trace.Add(""Core""); } }
    public class EntityPart { public EntityPart(EntityCore core) { Trace.Add(""Part""); } }
    public class EntityHelper { public EntityHelper(EntityPart part) { Trace.Add(""Helper""); } }
    public class EntityExtra { public EntityExtra(EntityHelper helper) { Trace.Add(""Extra""); } }

    public static class EntityExtensions {
        extension(IBuilder builder) {
            public void AddCore() {
                builder.Register<EntityCore>();
            }
        }
        extension(IEntityBuilder builder) {
            public void AddEntityFeature() {
                Locals();
                builder.AddHelper();

                void Locals() {
                    builder.AddCore();
                    builder.Register<EntityPart>();
                }
            }

            private void AddHelper() {
                builder.Register<EntityHelper>();
            }

            public void AddExtra() {
                builder.Register<EntityExtra>();
            }
        }
    }

    public static class EntityRoot {
        public static void Build(IEntityBuilder builder) {
            builder.AddEntityFeature();
            EntityExtensions.AddExtra(builder);
        }
    }

    public static class Scenario {
        public static void Run() {
            using var container = EntityTestHost.Build(EntityRoot.Build);
            Check.Equal(""Core,Part,Helper,Extra"", Trace.Text, ""extension(IEntityBuilder) installers construct in dependency order"");
        }
    }" + EntityHostHelper + @"
}";

    private const string ExtBlockEntityRoot = Usings + @"
namespace Sample {
    public class EntityService { public EntityService() { Trace.Add(""EntitySvc""); } }
    public class EntityConsumer { public EntityConsumer(EntityService svc) { Trace.Add(""EntityCons""); } }

    public static class EntityExtRootHost {
        extension(IEntityBuilder builder) {
            public void AddEntityService() {
                builder.Register<EntityService>();
            }

            public void Build() {
                builder.AddEntityService();
                builder.Register<EntityConsumer>();
            }
        }
    }

    public static class Scenario {
        public static void Run() {
            using var container = EntityTestHost.Build(EntityExtRootHost.Build);
            Check.Equal(""EntitySvc,EntityCons"", Trace.Text, ""entity root inside extension(IEntityBuilder) emits container under enclosing static class"");
        }
    }" + EntityHostHelper + @"
}";

    private const string ExtBlockEntityGeneric = Usings + @"
namespace Sample {
    public interface ITypedEntityBuilder<T> : IEntityBuilder {}
    public class TypedEntityBuilder<T> : ITypedEntityBuilder<T> {
        private readonly IEntityBuilder _inner;
        public TypedEntityBuilder(IEntityBuilder inner) { _inner = inner; }
        public IContainerRegistry Registry => _inner.Registry;
        public IEventLoop Events => _inner.Events;
        public IReadOnlyLifetime Lifetime => _inner.Lifetime;
        public ILifetime ScopeLifetime => _inner.ScopeLifetime;
    }
    public class FirstEntity { public FirstEntity() { Trace.Add(""First""); } }
    public class SecondEntity { public SecondEntity() { Trace.Add(""Second""); } }
    public class OwnedEntityA { public OwnedEntityA(FirstEntity f) { Trace.Add(""OwnedA""); } }
    public class OwnedEntityB { public OwnedEntityB(SecondEntity s) { Trace.Add(""OwnedB""); } }

    public static class GenericEntityExtensions {
        extension(IEntityBuilder builder) {
            public void AddEntityItem<T>() where T : class {
                builder.Register<T>();
            }
        }
        extension<T>(ITypedEntityBuilder<T> builder) where T : class {
            public void AddOwnedEntity() {
                builder.Register<T>();
            }
        }
    }

    public static class EntityRoot {
        public static void Build(IEntityBuilder builder) {
            builder.AddEntityItem<FirstEntity>();
            GenericEntityExtensions.AddEntityItem<SecondEntity>(builder);
            ITypedEntityBuilder<OwnedEntityA> a = new TypedEntityBuilder<OwnedEntityA>(builder);
            a.AddOwnedEntity();
            ITypedEntityBuilder<OwnedEntityB> b = new TypedEntityBuilder<OwnedEntityB>(builder);
            GenericEntityExtensions.AddOwnedEntity(b);
        }
    }

    public static class Scenario {
        public static void Run() {
            using var container = EntityTestHost.Build(EntityRoot.Build);
            Check.Equal(""First,Second,OwnedA,OwnedB"", Trace.Text, ""generic method and generic extension<T> on IEntityBuilder substitute T"");
        }
    }" + EntityHostHelper + @"
}";

    private const string ExtBlockEntityLibSource = @"
using Internal;
namespace EntityLib {
    public class LibEntityA {}
    public class LibEntityB {}
    public static class LibEntityExtensions {
        extension(IEntityBuilder builder) {
            public void AddLibEntity() {
                Locals();
                builder.AddLibEntitySecond();

                void Locals() {
                    builder.Register<LibEntityA>();
                }
            }

            private void AddLibEntitySecond() {
                builder.Register<LibEntityB>();
            }

            public void AddLibEntityGeneric<T>() {
                builder.Register<T>();
            }
        }
    }
}";

    private const string ExtBlockEntityAppSource = @"
using Internal;
using EntityLib;
namespace EntityApp {
    public class AppEntityPayload {}
    public class AppEntityConsumer {
        public AppEntityConsumer(LibEntityA a, LibEntityB b, AppEntityPayload payload) {}
    }
    public static class EntityAppRoot {
        public static void Build(IEntityBuilder builder) {
            builder.AddLibEntity();
            builder.AddLibEntityGeneric<AppEntityPayload>();
            builder.Register<AppEntityConsumer>();
        }
    }
}";
}
