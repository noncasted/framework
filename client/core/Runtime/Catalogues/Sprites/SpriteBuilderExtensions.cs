using Cysharp.Threading.Tasks;

namespace Internal;

public static class SpriteBuilderExtensions
{
    extension(IScopeBuilder builder)
    {
        public IScopeBuilder RequestSpriteGroup(SpriteGroup group)
        {
            return builder.RequestAssetGroup(group, "Sprites");
        }

        public UniTask LoadSpriteGroup(SpriteGroup group)
        {
            return builder.LoadAssetGroup(group, "Sprites");
        }
    }
}