using System;
using System.Collections.Generic;

namespace Internal;

// Unity profiler samples for the frames covered by the trace. Stored as a separate file
// next to the trace: the trace itself is a dozen kilobytes, while the frame dump is heavy, and
// there is no point dragging it into every scope - a scope stores only its frame numbers.
[Serializable]
public class ProfilerFramesData
{
    public string TraceName;
    public string TraceId;

    // Range of engine frames that capture was attempted for.
    public int FirstFrame;

    public int LastFrame;

    // Captured frames are sorted by number, but gaps are possible.
    public List<ProfilerFrameData> Frames = new();

    // Frames that were no longer in the profiler ring buffer.
    public int MissedFrames;

    // How many milliseconds of the trace did not get into the dump at the start and at the end.
    public double HeadGapMs;

    public double TailGapMs;

    // Without deep profiling the tree has only engine markers, no script methods.
    public bool DeepProfiling;

    public string ThreadName;

    // Cutoff threshold in ms: anything shorter did not get into the dump.
    public double MinSampleMs;

    public string Warning;
}