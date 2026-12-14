using Cysharp.Threading.Tasks;

namespace Internal;

public static class PrefabCatalogExtensions
{
    extension(IScopeBuilder builder)
    {
        public IScopeBuilder RequestPrefabGroup(PrefabGroup group)
        {
            return builder.RequestAssetGroup(group, "Prefabs");
        }

        public UniTask LoadPrefabGroup(PrefabGroup group)
        {
            return builder.LoadAssetGroup(group, "Prefabs");
        }
    }
}