using System;
using System.Collections.Generic;

namespace Internal;

// Flat representation of the trace for serialization: JsonUtility cannot handle recursive
// structures, so the tree is stored as a list with parent references.
[Serializable]
public class ProfilerTraceData
{
    public string Name;

    // Timestamp in the file name. The frame dump next to the trace is found by it.
    public string Id;

    public string StartedAt;
    public double DurationMs;
    public int Frames;

    // First and last engine frame the trace took. Absolute.
    public int StartFrame;

    public int EndFrame;

    // Trace bounds by the profiler clock, ns.
    public long StartNs;

    public long EndNs;

    public bool Cold;
    public List<ProfilerSpanData> Spans = new();
}