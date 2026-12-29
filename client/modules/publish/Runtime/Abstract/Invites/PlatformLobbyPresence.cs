using System;
using Internal;

namespace Global.Publisher;

// The latest live show owns the platform room. A handover replaces it in place, without a leave in between.
public sealed class PlatformLobbyPresence(Action<string, bool> update, Action leave)
{
    private ILifetime _shown;

    public void Show(IReadOnlyLifetime lifetime, string code, IViewableProperty<bool> joinable)
    {
        if (lifetime.IsTerminated)
            return;

        var previous = _shown;
        var current = lifetime.Child();
        _shown = current;
        previous?.Terminate();

        current.Listen(() =>
        {
            if (_shown != current)
                return;

            _shown = null;
            leave();
        });
        joinable.View(current, value => update(code, value));
    }
}
