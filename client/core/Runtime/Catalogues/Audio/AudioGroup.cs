namespace Internal;

public abstract class AudioGroup : AssetGroup<AudioGroupAsset>
{
    protected override void CancelLoad()
    {
        if (Asset != null)
            Asset.ReleaseDecoded();

        base.CancelLoad();
    }
}