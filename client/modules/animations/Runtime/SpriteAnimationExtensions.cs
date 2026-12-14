namespace Internal;

public static class SpriteAnimationExtensions
{
    extension(IEntityBuilder builder)
    {
        public void RegisterSpriteForwardAnimation<T>(ForwardAnimationAsset asset)
            where T : ForwardSpriteAnimation
        {
            var data = new SpriteAnimationData(asset.Sprites, asset.Time, asset.Color);

            builder.Register<T>()
                   .As<IScopeSetup>()
                   .WithParameter<ISpriteAnimationData>(data);
        }

        public void RegisterSpriteForwardAnimation<T>(ForwardAnimationData data)
            where T : ForwardSpriteAnimation
        {
            var animationData = new SpriteAnimationData(data.Sprites, data.Time, data.Color);

            builder.Register<T>()
                   .As<IScopeSetup>()
                   .WithParameter<ISpriteAnimationData>(animationData);
        }
    }
}
