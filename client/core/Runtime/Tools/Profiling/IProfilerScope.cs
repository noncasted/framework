using System;
using System.Collections.Generic;

namespace Internal;

// A span on the trace timeline. Dispose is equivalent to Stop - handy for using.
public interface IProfilerScope : IDisposable
{
    string Name { get; }
    bool IsRunning { get; }

    // Span start since profiler start, ms. -1 until the scope has started.
    double StartMs { get; }

    // Span duration, ms. For a running scope - the time since its start.
    double DurationMs { get; }

    // How many frames the span took. Async loading is almost always bound
    // by frames rather than CPU, and this number shows it right away.
    int Frames { get; }

    IReadOnlyList<IProfilerScope> Children { get; }

    IProfilerScope Child(string name);

    // Renames the span: the name of the loaded scene or asset is known only
    // after loading has finished, while the scope is needed before it starts.
    void SetName(string name);

    void Start();
    void Stop();
}
