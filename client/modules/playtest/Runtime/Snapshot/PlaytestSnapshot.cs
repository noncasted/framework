#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;

namespace Internal.Playtest;

public sealed class PlaytestSnapshot
{
    public int SchemaVersion { get; init; } = 1;
    public int Frame { get; init; }
    public string Scene { get; init; }
    public PlaytestTimeSnapshot Time { get; init; }
    public IReadOnlyList<PlaytestScopeNode> Scopes { get; init; }
    public PlaytestUiSnapshot Ui { get; init; }
    public IReadOnlyDictionary<string, object> Probes { get; init; }
    public IReadOnlyList<PlaytestCommandInfo> Commands { get; init; }
}
#endif
