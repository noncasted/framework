using System;

namespace Global.Publisher;

// A failed read consumes the one load attempt but must never authorize a replacement write.
public sealed class SaveLoadState(string adapter)
{
    private bool _started;
    private bool _ready;

    public void Begin()
    {
        if (_started)
            throw new InvalidOperationException($"[{adapter}] Loaded twice");

        _started = true;
    }

    public void Complete()
    {
        if (!_started || _ready)
            throw new InvalidOperationException($"[{adapter}] No load in progress");

        _ready = true;
    }

    public void RequireLoaded()
    {
        if (!_ready)
            throw new InvalidOperationException($"[{adapter}] Used before Load completed successfully");
    }
}
