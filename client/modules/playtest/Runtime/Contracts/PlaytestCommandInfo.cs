#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace Internal.Playtest;

public sealed class PlaytestCommandInfo
{
    public PlaytestCommandInfo(string name, string description)
    {
        Name = name;
        Description = description;
    }

    public string Name { get; }
    public string Description { get; }
}
#endif
