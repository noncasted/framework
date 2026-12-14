using Cysharp.Threading.Tasks;

namespace Internal;

public static class EnvAssetCatalogExtensions
{
    extension(IScopeBuilder builder)
    {
        public IScopeBuilder RequestEnvAssetGroup(EnvAssetGroup group)
        {
            return builder.RequestAssetGroup(group, "Assets");
        }

        public UniTask LoadEnvAssetGroup(EnvAssetGroup group)
        {
            return builder.LoadAssetGroup(group, "Assets");
        }
    }
}
