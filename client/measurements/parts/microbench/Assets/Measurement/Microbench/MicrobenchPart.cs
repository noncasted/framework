using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Internal;
using Shared;
using UnityEngine;

namespace Measurement;

// Benchmarks framework hot paths (ScopeBuild, Updater, EventSource, ViewableProperty,
// Lifetime, NetworkObjectsCollection, WebRtcFraming, QuadMesh) under WebGL IL2CPP.
public sealed class MicrobenchPart : MonoBehaviour, IMeasurementPart
{
    private const string ScopeRootId = "Measurement.Microbench.ScopeBuild";
    private const int DefaultRounds = 11;

    public string Name => "microbench";

    public async UniTask<string> Run(CancellationToken cancellation)
    {
        EnsureScopeRegistered();
        var mesh = new Mesh();
        var quads = new BenchQuadMesh(mesh);
        try
        {
            var cases = new[]
            {
                new MicrobenchCase("ScopeBuild", 16000, DefaultRounds, RunScopeBuild),
                new MicrobenchCase("Updater", 12000, DefaultRounds, RunUpdater),
                new MicrobenchCase("EventSource", 150000, DefaultRounds, RunEventSource),
                new MicrobenchCase("ViewableProperty", 80000, DefaultRounds, RunViewableProperty),
                new MicrobenchCase("Lifetime", 80000, DefaultRounds, RunLifetime),
                new MicrobenchCase("NetworkObjectsCollection", 40000, DefaultRounds, RunNetworkObjects),
                new MicrobenchCase("WebRtcFraming", 5000, DefaultRounds, RunWebRtcFraming),
                new MicrobenchCase("QuadMesh", 250, DefaultRounds, quads.RunBatch)
            };

            var json = await new MicrobenchRunner().Run(cases, cancellation);
            return $"{MicrobenchRunner.JsonMarker} {json}";
        }
        finally
        {
            DestroyImmediate(mesh);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AttachToRun()
    {
        var run = FindFirstObjectByType<MeasurementRun>()
                  ?? throw new InvalidOperationException("MeasurementRun not found in scene.");
        run.AddPart(run.gameObject.AddComponent<MicrobenchPart>());
    }

    private static void EnsureScopeRegistered()
    {
        if (GeneratedScopes.IsRegistered(ScopeRootId))
            return;

        GeneratedScopes.Register<BenchScope>(
            ScopeRootId,
            new[] { typeof(BenchService) },
            new[] { typeof(BenchSeed) },
            new[] { typeof(BenchTarget) });
    }

    private static ulong RunScopeBuild(int iterations)
    {
        var rootLifetime = new Lifetime();
        var seed = new BenchSeed(17);
        var target = new BenchTarget();
        var sum = 0UL;
        for (var i = 0; i < iterations; i++)
        {
            var builder = new ContainerBuilder(ScopeRootId, rootLifetime);
            builder.Add(typeof(BenchService), ServiceLifetime.Singleton).SetParameter(typeof(int), 42 + (i & 7));
            builder.AddInstance(typeof(BenchSeed), seed);
            builder.AddInjection(target);
            var container = ScopeContainer.Create(ScopeRootId, builder);
            sum += (ulong)target.Total;
            container.Dispose();
        }
        rootLifetime.Terminate();
        return sum;
    }

    private static ulong RunUpdater(int iterations)
    {
        var lifetime = new Lifetime();
        var proxy = new UpdaterProxy(null);
        var targets = new BenchUpdatable[64];
        for (var i = 0; i < targets.Length; i++)
        {
            targets[i] = new BenchUpdatable(i + 1);
            proxy.Add(lifetime, targets[i]);
        }
        for (var i = 0; i < iterations; i++)
            proxy.OnUpdate(0.016f);
        var sum = 0UL;
        for (var i = 0; i < targets.Length; i++)
            sum += (ulong)targets[i].Accumulator;
        lifetime.Terminate();
        return sum;
    }

    private static ulong RunEventSource(int iterations)
    {
        var lifetime = new Lifetime();
        var source = new EventSource<int>();
        var sum = 0UL;
        for (var l = 0; l < 8; l++)
        {
            var weight = (ulong)(l + 1);
            source.Advise(lifetime, value => sum += (ulong)(value + 1) * weight);
        }
        for (var i = 0; i < iterations; i++)
            source.Invoke(i);
        lifetime.Terminate();
        return sum;
    }

    private static ulong RunViewableProperty(int iterations)
    {
        var lifetime = new Lifetime();
        var property = new ViewableProperty<int>(0);
        var sum = 0UL;
        for (var l = 0; l < 4; l++)
        {
            var weight = (ulong)(l + 1);
            property.View(lifetime, value => sum += (ulong)value * weight);
        }
        for (var i = 1; i <= iterations; i++)
            property.Set(i);
        lifetime.Terminate();
        return sum;
    }

    private static ulong RunLifetime(int iterations)
    {
        var parent = new Lifetime();
        var count = 0UL;
        Action onTerminate = () => count++;
        for (var i = 0; i < iterations; i++)
        {
            var child = parent.Child();
            child.Listen(onTerminate);
            child.Terminate();
        }
        parent.Terminate();
        return count;
    }

    private static ulong RunNetworkObjects(int iterations)
    {
        var lifetime = new Lifetime();
        var collection = new NetworkObjectsCollection(new BenchDirtyProperties(), Logs.Of<NetworkObjectsCollection>());
        var liveProps = new BenchNetworkProperty[32];
        for (var i = 0; i < 32; i++)
        {
            var prop = new BenchNetworkProperty(0);
            liveProps[i] = prop;
            collection.Add(new BenchNetworkObject(i + 1, prop, lifetime));
            collection.BeginCreation(101 + i);
        }
        var payload = new byte[] { 3, 7, 11, 13 };
        for (var i = 0; i < iterations; i++)
        {
            var slot = i & 31;
            var version = i + 1;
            collection.ApplyUpdate(new SharedSessionObject.PropertyUpdate { ObjectId = slot + 1, PropertyId = 0, Value = payload, Version = version });
            collection.ApplyUpdate(new SharedSessionObject.PropertyUpdate { ObjectId = 101 + slot, PropertyId = i & 7, Value = payload, Version = version });
        }
        var sum = 0UL;
        for (var i = 0; i < liveProps.Length; i++)
            sum += (ulong)liveProps[i].Checksum;
        lifetime.Terminate();
        return sum;
    }

    private static ulong RunWebRtcFraming(int iterations)
    {
        var frame = new byte[4096];
        for (var i = 0; i < frame.Length; i++)
            frame[i] = (byte)((i * 31 + 7) & 0xFF);
        var state = new BenchFrameState(new WebRtcFrameAssembler());
        var sum = 0UL;
        for (var i = 0; i < iterations; i++)
        {
            state.Reset();
            WebRtcFraming.Split(frame, 1024, state, static (part, target) => target.Accept(part));
            var completed = state.Completed;
            if (completed == null || completed.Length != frame.Length)
                throw new InvalidOperationException("WebRtcFraming round trip failed.");
            sum += (ulong)completed.Length + completed[0] + completed[completed.Length - 1];
        }
        return sum;
    }

    private sealed record BenchSeed(int Offset);
    private sealed record BenchService(int Value);

    private sealed class BenchTarget
    {
        public int Total { get; private set; }
        public void Apply(int value) => Total += value;
    }

    private sealed class BenchScope(ILifetime lifetime) : IContainer, IGeneratedScope
    {
        public IContainerDiagnostics Diagnostics => null;
        public IReadOnlyLifetime Lifetime => lifetime;

        public static IContainer Create(in ScopeBuild request)
        {
            var param = request.GetParameter<int>(typeof(BenchService), 0);
            var seed = request.GetInstance<BenchSeed>(0);
            var isReg = request.IsRegistered(typeof(BenchService)) ? 1 : 0;
            var service = new BenchService(param + seed.Offset + isReg);
            foreach (var target in request.GetInjections<BenchTarget>())
                target.Apply(service.Value);
            return new BenchScope(request.Lifetime);
        }

        public void OnDisposed(Action callback) => lifetime.Listen(callback);
        public void Dispose() => lifetime.Terminate();
        public object Resolve(Type type) => throw new NotSupportedException();
        public T Resolve<T>() => throw new NotSupportedException();
        public IReadOnlyList<T> ResolveAll<T>() => Array.Empty<T>();
        public void Inject(object target) => throw new NotSupportedException();

        public bool TryResolve(Type type, out object instance)
        {
            instance = null;
            return false;
        }
    }

    private sealed class BenchUpdatable(int weight) : IUpdatable
    {
        public long Accumulator { get; private set; }
        public void OnUpdate(float delta) => Accumulator += weight + (delta > 0f ? 1 : 0);
    }

    private sealed class BenchDirtyProperties : INetworkDirtyProperties
    {
        public void OnDirty(INetworkObject owner, INetworkProperty property)
        {
        }
    }

    private sealed class BenchNetworkProperty(int id) : INetworkProperty
    {
        public bool IsDirty => false;
        public int Id { get; } = id;
        public int Version { get; private set; }
        public long Checksum { get; private set; }
        public byte[] Collect() => Array.Empty<byte>();
        public void Collect(IBufferWriter<byte> buffer)
        {
        }
        public void OnWriteSent()
        {
        }
        public void Attach(INetworkObject owner, INetworkDirtyProperties sink)
        {
        }
        public void Update(byte[] value, int version)
        {
            Version = version;
            Checksum += version + value[0];
        }
    }

    private sealed class BenchFrameState(WebRtcFrameAssembler assembler)
    {
        public byte[] Completed { get; private set; }

        public void Reset() => Completed = null;

        public void Accept(ReadOnlySpan<byte> part)
        {
            var result = assembler.Add(part);
            if (result != null)
                Completed = result;
        }
    }

    private sealed class BenchNetworkObject(int id, INetworkProperty property, IReadOnlyLifetime lifetime) : INetworkObject
    {
        private readonly Dictionary<int, INetworkProperty> _properties = new() { { property.Id, property } };
        public int Id { get; } = id;
        public IReadOnlyDictionary<int, INetworkProperty> Properties => _properties;
        public INetworkEvents Events => null;
        public IReadOnlyLifetime Lifetime { get; } = lifetime;
    }
}
