#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;

namespace Internal.Playtest;

public sealed class PlaytestScopeNode
{
    public string Name { get; init; }
    public int ChildrenCount { get; init; }
    public IReadOnlyList<PlaytestStateMachineNode> StateMachines { get; init; }
    public IReadOnlyList<PlaytestScopeNode> Children { get; init; }
}
#endif
