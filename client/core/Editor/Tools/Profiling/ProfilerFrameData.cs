using System;
using System.Collections.Generic;

namespace Internal;

[Serializable]
public class ProfilerFrameData
{
    // Engine frame, same counter as in ProfilerSpanData.StartFrame.
    public int Frame;

    // Frame index inside the profiler: the frame is opened in the Profiler window by it.
    public int ProfilerFrame;

    // Frame start relative to the start of the first captured frame, ms.
    public double StartMs;

    // Frame bounds by the profiler clock, ns: they map the frame onto the trace spans.
    public long StartNs;

    public long EndNs;

    public double DurationMs;
    public long GcAlloc;

    // Frame sample hierarchy, as a flat list with depth - like the trace spans.
    public List<ProfilerSampleData> Samples = new();

    // The frame tree hit the sample limit and was truncated.
    public bool Truncated;
}
