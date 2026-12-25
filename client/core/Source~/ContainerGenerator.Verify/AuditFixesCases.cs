using System;
using System.Collections.Generic;
using System.Linq;
using ContainerGenerator;
using Microsoft.CodeAnalysis;

namespace ContainerGenerator.Verify;

// Verify cases for Group B & D audit fixes: C6, I12, I47-I54, I56-I67.
internal static partial class Program {
    private static void RunAuditFixesCases() {
        Run("C6 closed enum ==/!=, is pattern, and compound bool conditions allowed", TestC6EnumerableConditions);
        Run("C6 System.Flags enum rejected with CINGR005", TestC6FlagsRejected);
        Run("I12 constructor failure disposes already-constructed owned singletons, never holes", () => RunScenario(I12PartialDisposeScenario));
        Run("I47 repeated non-generic installer calls keep distinct parameters and services", () => RunScenario(I47RepeatedInstallerScenario));
        Run("I48 recursive installer cycle reports CINGR004", TestI48InstallerCycle);
        Run("I49 parameterless local function capturing builder is walked inline", () => RunScenario(I49LocalFunctionCaptureScenario));
        Run("I49 recursive local function reports CINGR004", TestI49RecursiveLocalFunction);
        Run("I50 value argument expressions walked without clobbering LastRegistration", () => RunScenario(I50ValueArgumentsScenario));
        Run("I51 switch arm 0-param [Inject] is called in switch factory", () => RunScenario(I51SwitchArmZeroArgInjectScenario));
        Run("I52 conditional switch guards construction and supports absent branch", () => RunScenario(I52ConditionalSwitchScenario));
        Run("I53 local assigned from AsSelf keeps registration; unknown local does not fall back", () => RunScenario(I53LocalAssignmentScenario));
        Run("I54 entity Load named arguments resolve variants; delegate variable reports CINGR017", TestI54EntityNamedAndDelegate);
        Run("I56 ManifestBlobParser throws on bad int, bad arm fields, truncated arms, exhausted services", TestI56ManifestErrors);
        Run("I57 ManifestBlobParser preserves escaped pipes in call fields and checks count", TestI57ManifestEscapedCallField);
        Run("I58 multi-service switch casts field and untyped switch exports arm types", () => RunScenario(I58SwitchMultiServiceAndUntypedScenario));
        Run("I59 RegisterComponent with non-Singleton lifetime reports CINGR001", TestI59RegisterComponentTransient);
        Run("I60 Register<UnityEngine.Object> reports CINGR011", TestI60RegisterUnityObject);
        Run("I61 Inject case escapes C# keyword type name Event", TestI61KeywordInjectEscaped);
        Run("I62 two variant roots in one type get distinct non-colliding classes", TestI62TwoVariantRootsInOneType);
        Run("I63 AddAsToCall does not drop IFoo after IFooBar", () => RunScenario(I63AddAsSubstringScenario));
        Run("I64 TypeAnalyzer selects accessible public ctor over longer internal ctor in referenced assembly", TestI64ForeignInternalCtor);
        Run("I65 EntityAssets resolves inherited IEntityComponent.Register and reports missing walked component", TestI65InheritedEntityComponent);
        Run("I66 bool switch works at runtime; invalid int switch reports CINGR001", TestI66BoolAndInvalidIntSwitch);
        Run("I67 EntityAssets matches Main-Menu.unity to Scenes.MainMenu", TestI67HyphenSceneName);
    }

    private static void TestC6EnumerableConditions() {
        var run = GenerateWithRuntime(C6AllowedConditions);
        RequireNoGeneratorErrors(run);
    }

    private static void TestC6FlagsRejected() {
        var run = GenerateWithRuntime(C6FlagsCondition);
        RequireId(run.Diagnostics, "CINGR005");
    }

    private static void TestI48InstallerCycle() {
        var run = GenerateWithRuntime(I48RecursiveInstaller);
        var error = RequireId(run.Diagnostics, "CINGR004");
        Require(error.GetMessage().IndexOf("AddA", StringComparison.Ordinal) >= 0 &&
                error.GetMessage().IndexOf("AddB", StringComparison.Ordinal) >= 0,
            "CINGR004 must show installer cycle: " + error.GetMessage());
    }

    private static void TestI49RecursiveLocalFunction() {
        var run = GenerateWithRuntime(I49RecursiveLocal);
        RequireId(run.Diagnostics, "CINGR004");
    }

    private static void TestI54EntityNamedAndDelegate() {
        var named = GenerateWithRuntime(I54NamedArgsEntity);
        RequireNoGeneratorErrors(named);
        RequireGeneratedContains(named.Output, "typeof(global::Sample.NamedLocalView)");
        RequireGeneratedContains(named.Output, "typeof(global::Sample.NamedRemoteView)");

        var del = GenerateWithRuntime(I54DelegateVarEntity);
        RequireId(del.Diagnostics, "CINGR017");
    }

    private static void TestI56ManifestErrors() {
        void ExpectInvalid(string name, Action action) {
            try {
                action();
            }
            catch (InvalidOperationException ex) {
                Require(ex.Message.IndexOf("Sample.M", StringComparison.Ordinal) >= 0 &&
                        ex.Message.IndexOf("BrokenAsm", StringComparison.Ordinal) >= 0,
                    name + " exception must name method and assembly: " + ex.Message);
                return;
            }

            throw new InvalidOperationException("Expected InvalidOperationException for " + name);
        }

        ExpectInvalid("bad int", () => {
            var method = new GraphMethod { Id = "Sample.M" };
            ManifestBlobParser.ParseBlob(method, "v2\nparent:\ncalls:abc\nreturn:-1\n", new List<string>(), new List<string>(), "BrokenAsm");
        });

        ExpectInvalid("exhausted services", () => {
            var method = new GraphMethod { Id = "Sample.M" };
            var regLine = "Register|Singleton|ConstructedType|0|2|0||src|f.cs|1|global::A||||";
            ManifestBlobParser.ParseBlob(method, "v2\nparent:\ncalls:\nreturn:-1\n" + regLine, new List<string>(), new List<string> { "global::I1" }, "BrokenAsm");
        });

        ExpectInvalid("truncated arms", () => {
            var method = new GraphMethod { Id = "Sample.M" };
            var regLine = "SwitchFactory|Singleton|SwitchFactory|0|0|2||src|f.cs|1|||||";
            var arm0 = "global::E.A|global::A||";
            ManifestBlobParser.ParseBlob(method, "v2\nparent:\ncalls:\nreturn:-1\n" + regLine + "\n" + arm0, new List<string>(), new List<string>(), "BrokenAsm");
        });

        ExpectInvalid("bad arm fields", () => {
            var method = new GraphMethod { Id = "Sample.M" };
            var regLine = "SwitchFactory|Singleton|SwitchFactory|0|0|1||src|f.cs|1|||||";
            var badArm = "only|two";
            ManifestBlobParser.ParseBlob(method, "v2\nparent:\ncalls:\nreturn:-1\n" + regLine + "\n" + badArm, new List<string>(), new List<string>(), "BrokenAsm");
        });
    }

    private static void TestI57ManifestEscapedCallField() {
        var method = new GraphMethod { Id = "Sample.M" };
        method.Calls.Add("Sample.Callee");
        var blob = "v2\nparent:\ncalls:0\nreturn:-1\ncalltypes:\ncallas:\ncallholes:a \\|\\| b\ncallparams:\n";
        ManifestBlobParser.ParseBlob(method, blob, new List<string>(), new List<string>(), "EscapedAsm");
        Require(method.CallHoles.Count == 1 && method.CallHoles[0] == "a || b",
            "escaped pipe must stay one hole: " + string.Join(" / ", method.CallHoles));

        var mismatch = new GraphMethod { Id = "Sample.M" };
        mismatch.Calls.Add("Sample.Callee");
        var thrown = false;
        try {
            ManifestBlobParser.ParseBlob(mismatch, "v2\nparent:\ncalls:0\nreturn:-1\ncallholes:a|b\n", new List<string>(), new List<string>(), "MismatchAsm");
        }
        catch (InvalidOperationException ex) {
            thrown = ex.Message.IndexOf("Sample.M", StringComparison.Ordinal) >= 0 &&
                     ex.Message.IndexOf("MismatchAsm", StringComparison.Ordinal) >= 0;
        }

        Require(thrown, "mismatched call field count must throw InvalidOperationException");
    }

    private static void TestI59RegisterComponentTransient() {
        var run = GenerateWithRuntime(I59TransientComponent);
        RequireId(run.Diagnostics, "CINGR001");
    }

    private static void TestI60RegisterUnityObject() {
        var run = GenerateWithRuntime(I60UnityObjectRegister);
        var error = RequireId(run.Diagnostics, "CINGR011");
        Require(error.GetMessage().IndexOf("RegisterComponent", StringComparison.Ordinal) >= 0,
            "CINGR011 must point to RegisterComponent/RegisterInstance: " + error.GetMessage());
    }

    private static void TestI61KeywordInjectEscaped() {
        var run = GenerateWithRuntime(I61KeywordEventInject);
        RequireNoGeneratorErrors(run);
        RequireGeneratedContains(run.Output, "@event");
        EmitImage(run.Output, "I61KeywordInject");
    }

    private static void TestI62TwoVariantRootsInOneType() {
        var run = GenerateWithRuntime(I62TwoVariantsInOneType);
        RequireNoGeneratorErrors(run);
        RequireGeneratedContains(run.Output, "class VariantPairBuildALocalContainer");
        RequireGeneratedContains(run.Output, "class VariantPairBuildARemoteContainer");
        RequireGeneratedContains(run.Output, "class VariantPairBuildBLocalContainer");
        RequireGeneratedContains(run.Output, "class VariantPairBuildBRemoteContainer");
        EmitImage(run.Output, "I62TwoVariants");
    }

    private static void TestI64ForeignInternalCtor() {
        var foreign = EmitPe(Compile(I64ForeignLib, "ForeignCtorLib", new[] { RuntimeReference() }, includeStubs: false), "ForeignCtorLib");
        var run = GenerateWithRuntime(I64ConsumerRoot, "ConsumerAsm", foreign);
        RequireNoGeneratorErrors(run);
        EmitImage(run.Output, "I64ForeignCtor");
    }

    private static void TestI65InheritedEntityComponent() {
        var compilation = Compile(I65InheritedEntitySource, extraSource: I65InheritedEntityAssets);
        var document = WalkBound(compilation);
        Require(document.Diagnostics.Count == 0,
            "inherited entity component should bind without diagnostics, got: " +
            string.Join("; ", document.Diagnostics.ConvertAll(d => d.ToDiagnostic().ToString())));
        var root = RequireRoot(document, "Build");
        Require(root.Calls.Exists(c => c.IndexOf("BaseComponent.Register", StringComparison.Ordinal) >= 0),
            "inherited BaseComponent.Register must be called; calls=" + string.Join(",", root.Calls));

        var missingComp = Compile(I65MissingEntityComponentSource, extraSource: I65MissingEntityComponentAssets);
        var missingDoc = WalkBound(missingComp);
        Require(missingDoc.Diagnostics.Exists(d => d.Descriptor.Id == "CINGR001"),
            "missing walked component must emit CINGR001");
    }

    private static void TestI66BoolAndInvalidIntSwitch() {
        RunScenario(I66BoolSwitchScenario);

        var invalid = GenerateWithRuntime(I66InvalidIntSwitch);
        RequireId(invalid.Diagnostics, "CINGR001");
    }

    private static void TestI67HyphenSceneName() {
        var compilation = Compile(I67HyphenSceneSource);
        var document = WalkBound(compilation);
        Require(document.Diagnostics.Count == 0,
            "hyphenated scene name should bind cleanly, got: " +
            string.Join("; ", document.Diagnostics.ConvertAll(d => d.ToDiagnostic().ToString())));
        var root = RequireRoot(document, "Construct");
        Require(root.Calls.Exists(c => c.IndexOf("MenuService.Create", StringComparison.Ordinal) >= 0),
            "Main-Menu.unity must bind MenuService.Create; calls=" + string.Join(",", root.Calls));
    }

    private const string C6AllowedConditions = Usings + @"
namespace Sample {
    public enum Mode { A, B, C }
    public class ServiceA {}
    public class ServiceB {}
    public class View : IScopeEntityView {}
    public class Factory {
        private readonly IEntityScopeLoader _loader;
        private readonly View _view;
        public Factory(IEntityScopeLoader loader, View view) { _loader = loader; _view = view; }
        public void Load(Mode mode, bool left, bool right) {
            _loader.Load(null, null, _view, Build);
            void Build(IEntityBuilder builder) {
                if (mode == Mode.A) builder.Register<ServiceA>(); else builder.Register<ServiceB>();
                if (mode is Mode.A or Mode.B) builder.Register<ServiceA>(); else builder.Register<ServiceB>();
                if (left && !right) builder.Register<ServiceA>(); else builder.Register<ServiceB>();
            }
        }
    }
}";

    private const string C6FlagsCondition = Usings + @"
namespace Sample {
    [Flags]
    public enum Features { None = 0, One = 1, Two = 2 }
    public class ServiceA {}
    public class ServiceB {}
    public class View : IScopeEntityView {}
    public class Factory {
        private readonly IEntityScopeLoader _loader;
        private readonly View _view;
        public Factory(IEntityScopeLoader loader, View view) { _loader = loader; _view = view; }
        public void Load(Features features) {
            _loader.Load(null, null, _view, Build);
            void Build(IEntityBuilder builder) {
                if (features == Features.One) builder.Register<ServiceA>(); else builder.Register<ServiceB>();
            }
        }
    }
}";

    private const string I12PartialDisposeScenario = Usings + @"
namespace Sample {
    public static class Trace { public static readonly List<string> Events = new List<string>(); }
    public class ExternalHole : IDisposable {
        public void Dispose() { Trace.Events.Add(""Hole.Dispose""); }
    }
    public class First : IDisposable {
        public First(ExternalHole hole) {}
        public void Dispose() { Trace.Events.Add(""First.Dispose""); }
    }
    public class Second : IDisposable {
        public Second(First first) {}
        public void Dispose() { Trace.Events.Add(""Second.Dispose""); throw new InvalidOperationException(""dispose boom""); }
    }
    public class Failing {
        public Failing(Second second) { throw new ArgumentException(""ctor boom""); }
    }
    public static class Root {
        public static ExternalHole Hole;
        public static void Construct(IScopeBuilder builder) {
            builder.RegisterInstance(Hole);
            builder.Register<First>();
            builder.Register<Second>();
            builder.Register<Failing>();
        }
    }
    public static class Scenario {
        public static void Run() {
            Trace.Events.Clear();
            Root.Hole = new ExternalHole();
            Exception caught = null;
            try { TestHost.Build(Root.Construct); }
            catch (Exception ex) { caught = ex; }
            Check.True(caught is ArgumentException && caught.Message == ""ctor boom"", ""original ctor exception preserved"");
            Check.Equal(""Second.Dispose,First.Dispose"", string.Join("","", Trace.Events), ""owned singletons disposed in reverse, hole untouched"");
        }
    }
}";

    private const string I47RepeatedInstallerScenario = Usings + @"
namespace Sample {
    public interface IFirst {}
    public interface ISecond {}
    public class Item : IFirst, ISecond {
        public readonly string Tag;
        public Item(string tag) { Tag = tag; }
    }
    public static class Installers {
        public static ServiceRegistration AddItem(this IScopeBuilder builder) {
            return builder.Register<Item>();
        }
    }
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.AddItem().As<IFirst>().WithParameter(""one"");
            builder.AddItem().As<ISecond>().WithParameter(""two"");
        }
    }
    public static class Scenario {
        public static void Run() {
            var scope = TestHost.Build(Root.Construct);
            Check.Equal(""one"", ((Item)scope.Resolve<IFirst>()).Tag, ""first repeated installer call"");
            Check.Equal(""two"", ((Item)scope.Resolve<ISecond>()).Tag, ""second repeated installer call"");
        }
    }
}";

    private const string I48RecursiveInstaller = Usings + @"
namespace Sample {
    public class S {}
    public static class Installers {
        public static void AddA(this IScopeBuilder builder) { builder.Register<S>(); builder.AddB(); }
        public static void AddB(this IScopeBuilder builder) { builder.AddA(); }
    }
    public static class Root {
        public static void Construct(IScopeBuilder builder) { builder.AddA(); }
    }
}";

    private const string I49LocalFunctionCaptureScenario = Usings + @"
namespace Sample {
    public class Captured {}
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            AddCaptured();
            void AddCaptured() { builder.Register<Captured>().AsSelf(); }
        }
    }
    public static class Scenario {
        public static void Run() {
            var scope = TestHost.Build(Root.Construct);
            Check.True(scope.Resolve<Captured>() is Captured, ""captured local function registered service"");
        }
    }
}";

    private const string I49RecursiveLocal = Usings + @"
namespace Sample {
    public class S {}
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            Loop();
            void Loop() { builder.Register<S>(); Loop(); }
        }
    }
}";

    private const string I50ValueArgumentsScenario = Usings + @"
namespace Sample {
    public interface IA {}
    public class Extra {}
    public class Service : IA {
        public readonly string Name;
        public readonly Extra Extra;
        public Service(string name, Extra extra) { Name = name; Extra = extra; }
    }
    public static class Helpers {
        public static string RegisterExtraAndReturnName(IScopeBuilder builder) {
            builder.Register<Extra>();
            return ""hello"";
        }
    }
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.Register<Service>()
                .WithParameter(Helpers.RegisterExtraAndReturnName(builder))
                .As<IA>();
        }
    }
    public static class Scenario {
        public static void Run() {
            var scope = TestHost.Build(Root.Construct);
            var svc = (Service)scope.Resolve<IA>();
            Check.Equal(""hello"", svc.Name, ""parameter preserved"");
            Check.True(svc.Extra != null, ""nested registration inside WithParameter argument was walked"");
        }
    }
}";

    private const string I51SwitchArmZeroArgInjectScenario = Usings + @"
namespace Sample {
    public enum Kind { One, Two }
    public interface ITarget { bool Initialized { get; } }
    public class TargetOne : ITarget {
        public bool Initialized { get; private set; }
        [Inject] public void Init() { Initialized = true; }
    }
    public class TargetTwo : ITarget {
        public bool Initialized => false;
    }
    public static class Root {
        public static Kind Current;
        public static void Construct(IScopeBuilder builder) {
            builder.RegisterInstance(Current);
            var reg = Current switch {
                Kind.One => builder.Register<TargetOne>(),
                Kind.Two => builder.Register<TargetTwo>(),
                _ => throw new ArgumentOutOfRangeException(),
            };
            reg.As<ITarget>();
        }
    }
    public static class Scenario {
        public static void Run() {
            Root.Current = Kind.One;
            var scope = TestHost.Build(Root.Construct);
            Check.True(scope.Resolve<ITarget>().Initialized, ""0-arg [Inject] on switch arm must be called"");
        }
    }
}";

    private const string I52ConditionalSwitchScenario = Usings + @"
namespace Sample {
    public enum Mode { A, B }
    public interface IFeature {}
    public class FeatureA : IFeature {}
    public class FeatureB : IFeature {}
    public class ListConsumer {
        public readonly IReadOnlyList<IFeature> Items;
        public ListConsumer(IReadOnlyList<IFeature> items) { Items = items; }
    }
    public static class Root {
        public static bool Enabled;
        public static Mode Current;
        public static void Construct(IScopeBuilder builder) {
            builder.RegisterInstance(Current);
            if (Enabled) {
                var reg = Current switch {
                    Mode.A => builder.Register<FeatureA>(),
                    Mode.B => builder.Register<FeatureB>(),
                    _ => throw new ArgumentOutOfRangeException(),
                };
                reg.As<IFeature>();
            }
            builder.Register<ListConsumer>();
        }
    }
    public static class Scenario {
        public static void Run() {
            Root.Enabled = false;
            Root.Current = Mode.A;
            var off = TestHost.Build(Root.Construct);
            Check.True(off.TryResolve(typeof(IFeature), out _) == false, ""absent conditional switch does not resolve"");
            Check.True(off.Resolve<ListConsumer>().Items.Count == 0, ""WithoutAbsent strips absent conditional switch"");

            Root.Enabled = true;
            Root.Current = Mode.B;
            var on = TestHost.Build(Root.Construct);
            Check.True(on.Resolve<IFeature>() is FeatureB, ""active conditional switch resolves chosen arm"");
            Check.True(on.Resolve<ListConsumer>().Items.Count == 1, ""active conditional switch enters list"");
        }
    }
}";

    private const string I53LocalAssignmentScenario = Usings + @"
namespace Sample {
    public interface IA {}
    public interface IB {}
    public class A : IA {}
    public class B : IB {}
    public static class Root {
        public static bool ApplyUnknown;
        private static ServiceRegistration External() => default;
        public static void Construct(IScopeBuilder builder) {
            var a = builder.Register<A>().AsSelf();
            a.As<IA>();
            var unknown = External();
            if (ApplyUnknown)
                unknown.As<IB>();
        }
    }
    public static class Scenario {
        public static void Run() {
            var scope = TestHost.Build(Root.Construct);
            Check.True(scope.Resolve<IA>() is A, ""AsSelf local keeps registration"");
            Check.True(scope.TryResolve(typeof(IB), out _) == false, ""unknown local must not attach As to previous registration"");
        }
    }
}";

    private const string I54NamedArgsEntity = Usings + @"
namespace Sample {
    public class NamedLocalView : IScopeEntityView {}
    public class NamedRemoteView : IScopeEntityView {}
    public class S {}
    public class Factory {
        private readonly IEntityScopeLoader _loader;
        public Factory(IEntityScopeLoader loader) { _loader = loader; }
        public void Load(NamedLocalView local, NamedRemoteView remote) {
            _loader.Load(construct: Build, view: local, parent: null, lifetime: null);
            _loader.Load(construct: Build, view: remote, parent: null, lifetime: null);
        }
        private void Build(IEntityBuilder builder) { builder.Register<S>(); }
    }
}";

    private const string I54DelegateVarEntity = Usings + @"
namespace Sample {
    public class View : IScopeEntityView {}
    public class Factory {
        private readonly IEntityScopeLoader _loader;
        public Factory(IEntityScopeLoader loader) { _loader = loader; }
        public void Load(View view, Action<IEntityBuilder> dynamicBuild) {
            _loader.Load(null, null, view, dynamicBuild);
        }
    }
}";

    private const string I58SwitchMultiServiceAndUntypedScenario = Usings + @"
namespace Sample {
    public enum Kind { First, Second }
    public interface IOne {}
    public interface ITwo {}
    public class FirstMulti : IOne, ITwo {}
    public class SecondMulti : IOne, ITwo {}
    public class TwoConsumer {
        public readonly ITwo Two;
        public TwoConsumer(ITwo two) { Two = two; }
    }
    public class Alpha {}
    public class Beta {}
    public static class Root {
        public static Kind Current;
        public static void Construct(IScopeBuilder builder) {
            builder.RegisterInstance(Current);
            var multi = Current switch {
                Kind.First => builder.Register<FirstMulti>(),
                Kind.Second => builder.Register<SecondMulti>(),
                _ => throw new ArgumentOutOfRangeException(),
            };
            multi.As<IOne>().As<ITwo>();
            builder.Register<TwoConsumer>();

            var untyped = Current switch {
                Kind.First => builder.Register<Alpha>(),
                Kind.Second => builder.Register<Beta>(),
                _ => throw new ArgumentOutOfRangeException(),
            };
        }
    }
    public static class Scenario {
        public static void Run() {
            Root.Current = Kind.First;
            var first = TestHost.Build(Root.Construct);
            Check.True(first.Resolve<TwoConsumer>().Two is FirstMulti, ""multi-service switch cast to second interface"");
            Check.True(first.Resolve<Alpha>() is Alpha, ""untyped switch exports chosen arm"");
            Check.True(first.TryResolve(typeof(Beta), out _) == false, ""untyped switch does not export other arm"");

            Root.Current = Kind.Second;
            var second = TestHost.Build(Root.Construct);
            Check.True(second.Resolve<TwoConsumer>().Two is SecondMulti, ""second arm cast to second interface"");
            Check.True(second.Resolve<Beta>() is Beta, ""untyped switch exports second arm"");
            Check.True(second.TryResolve(typeof(Alpha), out _) == false, ""untyped switch does not export first arm"");
        }
    }
}";

    private const string I59TransientComponent = Usings + @"
namespace Sample {
    public class MyComp : UnityEngine.Object {}
    public static class Root {
        public static MyComp Comp;
        public static void Construct(IScopeBuilder builder) {
            builder.RegisterComponent(Comp, ServiceLifetime.Transient);
        }
    }
}";

    private const string I60UnityObjectRegister = Usings + @"
namespace Sample {
    public class MyBehaviour : UnityEngine.Object {}
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.Register<MyBehaviour>();
        }
    }
}";

    private const string I61KeywordEventInject = Usings + @"
namespace Sample {
    public class Event {
        [Inject] public void Setup() {}
    }
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.Injectable<Event>();
        }
    }
}";

    private const string I62TwoVariantsInOneType = Usings + @"
namespace Sample {
    public class LocalAView : IScopeEntityView {}
    public class RemoteAView : IScopeEntityView {}
    public class LocalBView : IScopeEntityView {}
    public class RemoteBView : IScopeEntityView {}
    public class S {}
    public class VariantPair {
        private readonly IEntityScopeLoader _loader;
        public VariantPair(IEntityScopeLoader loader) { _loader = loader; }
        public void LoadA(LocalAView local, RemoteAView remote) {
            _loader.Load(null, null, local, BuildA);
            _loader.Load(null, null, remote, BuildA);
        }
        public void LoadB(LocalBView local, RemoteBView remote) {
            _loader.Load(null, null, local, BuildB);
            _loader.Load(null, null, remote, BuildB);
        }
        private void BuildA(IEntityBuilder builder) { builder.Register<S>(); }
        private void BuildB(IEntityBuilder builder) { builder.Register<S>(); }
    }
}";

    private const string I63AddAsSubstringScenario = Usings + @"
namespace Sample {
    public interface IFooBar {}
    public interface IFoo {}
    public class Impl : IFooBar, IFoo {}
    public static class Installers {
        public static ServiceRegistration AddImpl(this IScopeBuilder builder) => builder.Register<Impl>();
    }
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.AddImpl().As<IFooBar>().As<IFoo>();
        }
    }
    public static class Scenario {
        public static void Run() {
            var scope = TestHost.Build(Root.Construct);
            Check.True(scope.Resolve<IFooBar>() is Impl, ""IFooBar resolved"");
            Check.True(scope.Resolve<IFoo>() is Impl, ""IFoo resolved even after IFooBar"");
        }
    }
}";

    private const string I64ForeignLib = @"
namespace Foreign {
    public class DepA {}
    public class DepB {}
    public class ForeignService {
        public ForeignService(DepA a) {}
        internal ForeignService(DepA a, DepB b) {}
    }
}";

    private const string I64ConsumerRoot = Usings + @"
namespace Sample {
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.Register<Foreign.DepA>();
            builder.Register<Foreign.ForeignService>();
        }
    }
}";

    private const string I65InheritedEntityAssets = @"
[assembly: Internal.ContainerGraphAsset(
    ""Assets/Unit.prefab"",
    ""Sample.UnitView"",
    new string[] { ""Sample.DerivedComponent"" })]
";

    private const string I65InheritedEntitySource = @"
using Internal;
namespace Sample {
    public class ScopeEntityView : IScopeEntityView {}
    public class UnitView : ScopeEntityView {}
    public class CompService {}
    public class BaseComponent : IEntityComponent {
        public void Register(IEntityBuilder builder) { builder.Register<CompService>(); }
    }
    public class DerivedComponent : BaseComponent {}
    public class Factory {
        private readonly IEntityScopeLoader _loader;
        public Factory(IEntityScopeLoader loader) { _loader = loader; }
        public void Load(UnitView view) { _loader.Load(null, null, view, Build); }
        private void Build(IEntityBuilder builder) {}
    }
}";

    private const string I65MissingEntityComponentAssets = @"
[assembly: Internal.ContainerGraphAsset(
    ""Assets/Broken.prefab"",
    ""Sample.BrokenView"",
    new string[] { ""Sample.GhostComponent"" })]
";

    private const string I65MissingEntityComponentSource = @"
using Internal;
namespace Sample {
    public class ScopeEntityView : IScopeEntityView {}
    public class BrokenView : ScopeEntityView {}
    public class Factory {
        private readonly IEntityScopeLoader _loader;
        public Factory(IEntityScopeLoader loader) { _loader = loader; }
        public void Load(BrokenView view) { _loader.Load(null, null, view, Build); }
        private void Build(IEntityBuilder builder) {}
    }
}";

    private const string I66BoolSwitchScenario = Usings + @"
namespace Sample {
    public interface IMode {}
    public class TrueMode : IMode {}
    public class FalseMode : IMode {}
    public static class Root {
        public static bool Flag;
        public static void Construct(IScopeBuilder builder) {
            builder.RegisterInstance(Flag);
            var reg = Flag switch {
                true => builder.Register<TrueMode>(),
                false => builder.Register<FalseMode>(),
            };
            reg.As<IMode>();
        }
    }
    public static class Scenario {
        public static void Run() {
            Root.Flag = true;
            Check.True(TestHost.Build(Root.Construct).Resolve<IMode>() is TrueMode, ""bool switch true arm"");
            Root.Flag = false;
            Check.True(TestHost.Build(Root.Construct).Resolve<IMode>() is FalseMode, ""bool switch false arm"");
        }
    }
}";

    private const string I66InvalidIntSwitch = Usings + @"
namespace Sample {
    public interface IMode {}
    public class ModeA : IMode {}
    public class ModeB : IMode {}
    public static class Root {
        public static int Value;
        public static void Construct(IScopeBuilder builder) {
            builder.RegisterInstance(Value);
            var reg = Value switch {
                1 => builder.Register<ModeA>(),
                _ => builder.Register<ModeB>(),
            };
            reg.As<IMode>();
        }
    }
}";

    private const string I67HyphenSceneSource = @"
using Internal;
[assembly: Internal.ContainerGraphAsset(
    ""Assets/Scenes/Main-Menu.unity"",
    ""Internal.SceneServicesFactory"",
    new string[] { ""Sample.MenuService"" })]
namespace Sample {
    public static class Scenes { public const string MainMenu = ""MainMenu""; }
    public class MenuData {}
    public class MenuService : ISceneService {
        public void Create(IScopeBuilder builder) { builder.Register<MenuData>(); }
    }
    public static class ScopeExt {
        [ContainerPrimitive(ContainerPrimitive.SceneServices)]
        public static void FindOrLoadSceneWithServices(this IScopeBuilder builder, string scene) {}
    }
    public static class Root {
        public static void Construct(IScopeBuilder builder) {
            builder.FindOrLoadSceneWithServices(Scenes.MainMenu);
        }
    }
}";
}
