using Cysharp.Threading.Tasks;

namespace Internal;

// Where the scope gets the scene for its objects from.
public interface IScopeServiceSceneLoader
{
    // Scope name in the profiler trace and in the container.
    string Name { get; }

    UniTask<IServiceScopeBinder> Load(ServiceScopeSceneLoader loader);
}