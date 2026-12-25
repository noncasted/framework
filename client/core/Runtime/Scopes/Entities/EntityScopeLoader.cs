using System;
using System.Reflection;
using Cysharp.Threading.Tasks;

namespace Internal;

public interface IEntityScopeLoader
{
    UniTask<IEntityScopeResult> Load(
        IReadOnlyLifetime parentLifetime,
        IContainer parent,
        IScopeEntityView view,
        Func<IEntityBuilder, UniTask> construct);

    UniTask<IEntityScopeResult> Load(
        IReadOnlyLifetime parentLifetime,
        IContainer parent,
        IScopeEntityView view,
        Action<IEntityBuilder> construct);
}

public class EntityScopeLoader : IEntityScopeLoader
{
    public UniTask<IEntityScopeResult> Load(
        IReadOnlyLifetime parentLifetime,
        IContainer parent,
        IScopeEntityView view,
        Func<IEntityBuilder, UniTask> construct)
    {
        return LoadCore(parentLifetime, parent, view, construct.Method, construct, null);
    }

    public UniTask<IEntityScopeResult> Load(
        IReadOnlyLifetime parentLifetime,
        IContainer parent,
        IScopeEntityView view,
        Action<IEntityBuilder> construct)
    {
        return LoadCore(parentLifetime, parent, view, construct.Method, null, construct);
    }

    private async UniTask<IEntityScopeResult> LoadCore(
        IReadOnlyLifetime parentLifetime,
        IContainer parent,
        IScopeEntityView view,
        MethodInfo root,
        Func<IEntityBuilder, UniTask> asyncConstruct,
        Action<IEntityBuilder> syncConstruct)
    {
        using var stage = OpenSpan(view);

        var builder = CreateBuilder(parentLifetime, parent, view, out var teardown);

        try
        {
            if (asyncConstruct != null)
                await asyncConstruct.Invoke(builder);
            else
                syncConstruct.Invoke(builder);

            // The lifetime ended before or during construct: the build events would retain the assets of an entity
            // that is already torn down.
            builder.ScopeLifetime.Token.ThrowIfCancellationRequested();
            await builder.Events.InvokeBeforeBuild();

            view.CreateViews(builder);

            return await CreateContainer(builder, view, root, teardown);
        }
        catch (Exception exception)
        {
            await teardown.Fail(exception, builder.ScopeLifetime);
            throw;
        }
    }

    // The phases of an entity go under its span, not flat into the stage. The name is built only under the profiler:
    // it is a string per entity.
    private static IProfilerScope OpenSpan(IScopeEntityView view)
    {
        return GameProfiler.IsRunning == true
            ? GameProfiler.Scope($"Entity: {view.GetType().Name}")
            : NullProfilerScope.Instance;
    }

    // The end of the scope lifetime tears the entity down: the listeners of the setup, the container, then the asset
    // groups. A load that fails ends the lifetime and is torn down the same way.
    private EntityBuilder CreateBuilder(
        IReadOnlyLifetime parentLifetime,
        IContainer parent,
        IScopeEntityView view,
        out EntityTeardown teardown)
    {
        var lifetime = parentLifetime.Child();
        var containerBuilder = new ContainerBuilder(view.GetType().Name, parent, lifetime);
        var builder = new EntityBuilder(containerBuilder, view, lifetime, new EventLoop());

        teardown = new EntityTeardown(builder.Events);
        lifetime.Listen(teardown.Run);

        return builder;
    }

    // The scope class is selected by the root and the concrete view type: a variant has its own type.
    private async UniTask<IEntityScopeResult> CreateContainer(
        EntityBuilder builder,
        IScopeEntityView view,
        MethodInfo root,
        EntityTeardown teardown)
    {
        // The lifetime ended while construct or the build events waited: its teardown has run already, and nothing
        // would dispose a container built now.
        builder.ScopeLifetime.Token.ThrowIfCancellationRequested();

        builder.RegisterInstance(builder.Events);

        var container = ScopeContainer.CreateEntity(
            GeneratedScopes.RootId(root),
            view.GetType(),
            builder.ContainerBuilder);

        teardown.SetContainer(container);

        // An entity root without WithParameter(ScopeLifetime) terminates the lifetime of the container. Component
        // setup is subscribed to the scope lifetime, and without this back link entity updates
        // outlived its view until the end of the session.
        container.Lifetime.Listen(builder.ScopeLifetime.Terminate);

        view.Bind(container);

        if (view is ScopeEntityView entityView)
            entityView.BindLifetime(builder.ScopeLifetime);

        builder.Events.Bind(container);

        // The services are set up on a child of the scope lifetime: the teardown ends it first, so what they listen
        // to runs while the container and the asset groups of the entity are alive, as in a service scope (the
        // teardown is the first listener of the scope lifetime). A teardown that comes during the setup waits for
        // it: the setup does not resolve from a disposed container.
        var setupLifetime = builder.ScopeLifetime.Child();
        teardown.BeginSetup(setupLifetime);

        try
        {
            await builder.Events.RunSetup(setupLifetime);
        }
        finally
        {
            teardown.EndSetup();
        }

        builder.ScopeLifetime.Token.ThrowIfCancellationRequested();
        teardown.MarkLoaded();

        return new EntityScopeResult(container, builder.ScopeLifetime);
    }

    private sealed class EntityTeardown
    {
        public EntityTeardown(IEventLoop events)
        {
            _events = events;
        }

        private readonly IEventLoop _events;

        private IContainer _container;
        private UniTaskCompletionSource _containerDisposed;

        // The end of the setup, completed or failed, and the lifetime the services were set up on.
        private UniTaskCompletionSource _setup;
        private ILifetime _setupLifetime;
        private UniTaskCompletionSource _over;
        private bool _loaded;

        public void SetContainer(IContainer container)
        {
            _container = container;

            if (container is IGeneratedScope generated)
            {
                _containerDisposed = new UniTaskCompletionSource();
                generated.OnDisposed(() => _containerDisposed.TrySetResult());
            }
        }

        public void BeginSetup(ILifetime setupLifetime)
        {
            _setup = new UniTaskCompletionSource();
            _setupLifetime = setupLifetime;
        }

        public void EndSetup()
        {
            _setup.TrySetResult();
        }

        public void MarkLoaded()
        {
            _loaded = true;
        }

        public void Run()
        {
            _over = new UniTaskCompletionSource();
            Process().NoAwait();
        }

        // A failed load ends the lifetime. When it had ended before, its teardown has released only what was
        // retained by then: the load may have retained more after it (an async construct, the build events).
        public async UniTask Fail(Exception failure, ILifetime lifetime)
        {
            var teardown = new ScopeTeardown();
            teardown.Step(lifetime.Terminate);

            var over = _over;

            if (over != null)
                await teardown.StepAwaited(() => over.Task);

            await teardown.StepAwaited(_events.InvokeAfterDispose);
            teardown.ThrowWithLoadFailure(failure);
        }

        // A failing step does not stop the teardown; the errors go to Fail during load or to the UniTask
        // unobserved exception handler once loaded.
        private async UniTaskVoid Process()
        {
            var teardown = new ScopeTeardown();

            if (_setup != null)
            {
                await _setup.Task;
                teardown.Step(_setupLifetime.Terminate);
            }

            if (_container != null)
            {
                teardown.Step(_container.Dispose);

                if (_containerDisposed != null)
                    await _containerDisposed.Task;
            }

            await teardown.StepAwaited(_events.InvokeAfterDispose);

            try
            {
                teardown.ThrowErrors();
            }
            catch (Exception exception)
            {
                if (_loaded == false)
                {
                    _over.TrySetException(exception);
                    return;
                }

                _over.TrySetResult();
                throw;
            }

            _over.TrySetResult();
        }
    }
}