#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace Internal.Playtest;

public sealed class PlaytestStateMachineNode
{
    public PlaytestStateMachineNode(string owner, string type, string current)
    {
        Owner = owner;
        Type = type;
        Current = current;
    }

    public string Owner { get; }
    public string Type { get; }
    public string Current { get; }
}
#endif
