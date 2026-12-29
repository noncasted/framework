namespace Internal;

// Loading stage profiler. One per trace: created at the start of the measured
// process, hands out root scopes and on Finish puts the result
// into ProfilerTraceStorage, where the waterfall window reads it.
public interface IProfiler
{
    string Name { get; }

    // Time since profiler start, ms. A single timeline for all scopes of the trace.
    double ElapsedMs { get; }

    // Frames since the trace start.
    int ElapsedFrames { get; }

    // Creates a root scope. It must be started manually - IProfilerScope.Start.
    IProfilerScope CreateScope(string name);

    // Stops the trace, closes unclosed scopes and saves the result.
    void Finish();
}