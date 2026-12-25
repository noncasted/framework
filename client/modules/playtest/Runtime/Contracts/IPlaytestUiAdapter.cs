#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;

namespace Internal.Playtest;

// Pluggable UI interaction adapter (e.g. uGUI or custom SpriteUI).
public interface IPlaytestUiAdapter
{
    string Kind { get; }
    void CollectInteractive(List<PlaytestUiNode> output);
    bool TryClick(string semanticId, out string error);
}
#endif
