#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace Internal.Playtest;

public sealed class PlaytestUiNode
{
    public PlaytestUiNode(string id, string adapter, string label, bool enabled)
    {
        Id = id;
        Adapter = adapter;
        Label = label;
        Enabled = enabled;
    }

    public string Id { get; }
    public string Adapter { get; }
    public string Label { get; }
    public bool Enabled { get; }
}
#endif
