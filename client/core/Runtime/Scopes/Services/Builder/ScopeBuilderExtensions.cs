using Cysharp.Threading.Tasks;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Internal;

public static class ScopeBuilderExtensions
{
    extension(IScopeBuilder builder)
    {
        // A scene of a content bundle, loaded as a batch through WhenAll (a concurrent span), its name known after
        // the load. The generator merges in the services of its SceneServicesFactory (Scenes.X).
        [ContainerPrimitive(ContainerPrimitive.SceneServices)]
        public async UniTask FindOrLoadSceneWithServices(ContentScene scene, bool isMain = false)
        {
            using var scope = GameProfiler.Concurrent("Scene");

            var services = await builder.FindOrLoadScene<SceneServicesFactory>(scene, isMain);
            CreateServices(builder, scope, services);
        }

        // A prefab is created synchronously, with all its Awake and OnEnable, right in the middle of Construct:
        // without a span of its own this time dissolves in the registrations.
        [ContainerPrimitive(ContainerPrimitive.Instantiate)]
        public T Instantiate<T>(T prefab) where T : MonoBehaviour
        {
            using var scope = GameProfiler.Scope($"Instantiate: {prefab.name}");

            var instance = Object.Instantiate(prefab);
            instance.name = prefab.name;
            builder.Binder.MoveToModules(instance);

            return instance;
        }

        [ContainerPrimitive(ContainerPrimitive.Instantiate)]
        public GameObject Instantiate(GameObject prefab)
        {
            using var scope = GameProfiler.Scope($"Instantiate: {prefab.name}");

            var instance = Object.Instantiate(prefab);
            instance.name = prefab.name;
            builder.Binder.MoveToModules(instance);

            return instance;
        }

        // An empty object of the scope, for components added from code.
        [ContainerPrimitive(ContainerPrimitive.Instantiate)]
        public GameObject Instantiate(string name)
        {
            // TODO(I17): replace runtime GameObject creation with prefab/pool
#pragma warning disable FWR013
            var instance = new GameObject(name);
#pragma warning restore FWR013
            builder.Binder.MoveToModules(instance);

            return instance;
        }

        [ContainerPrimitive(ContainerPrimitive.Instantiate)]
        public T Instantiate<T>(T prefab, Vector3 position) where T : MonoBehaviour
        {
            using var scope = GameProfiler.Scope($"Instantiate: {prefab.name}");

            var instance = Object.Instantiate(prefab, position, Quaternion.identity);
            instance.name = prefab.name;
            builder.Binder.MoveToModules(instance);

            return instance;
        }
    }

    private static void CreateServices(IScopeBuilder builder, IProfilerScope scope, SceneServicesFactory services)
    {
        scope.SetName($"Scene: {services.gameObject.scene.name}");
        scope.Measure("Services", () => services.Create(builder));
    }
}
