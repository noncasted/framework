using System;

namespace Internal;

[Serializable]
public class ProfilerSpanData
{
    public int Id;
    public int ParentId;
    public int Depth;
    public string Name;
    public double StartMs;
    public double DurationMs;
    public int Frames;

    // Engine frames the span took.
    public int StartFrame;

    public int EndFrame;

    // Span bounds by the profiler clock, ns: samples of its frames are fetched by them.
    public long StartNs;

    public long EndNs;

    public bool Unfinished;

    // Managed memory the main thread allocated during the span, bytes.
    public long AllocBytes;

    public double EndMs => StartMs + DurationMs;
}
