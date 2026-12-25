#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;

namespace Internal.Playtest;

public sealed class PlaytestUiSnapshot
{
    public IReadOnlyList<string> Stack { get; init; }
    public IReadOnlyDictionary<string, bool> Constraints { get; init; }
    public IReadOnlyList<PlaytestUiNode> Interactive { get; init; }
}
#endif
