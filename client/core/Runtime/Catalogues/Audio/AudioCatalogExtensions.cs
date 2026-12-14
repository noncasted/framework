using Cysharp.Threading.Tasks;

namespace Internal;

public static class AudioCatalogExtensions
{
    extension(IScopeBuilder builder)
    {
        public IScopeBuilder RequestAudioGroup(AudioGroup group)
        {
            return builder.RequestAssetGroup(group, "Audio");
        }

        public UniTask LoadAudioGroup(AudioGroup group)
        {
            return builder.LoadAssetGroup(group, "Audio");
        }
    }
}
