using System.Collections.Generic;
using NUnit.Framework;

namespace Internal.EditorTests;

public class ProfilerFrameCaptureTests
{
    // A trace without the profiler clock, in Edit Mode: there is no offset to find its frames by.
    [Test]
    public void TraceWithoutClock_ReportsThatTheProfilerDidNotRecord()
    {
        var trace = new ProfilerTraceData { Name = "Run", Id = "2026", StartFrame = 5, EndFrame = 9 };

        var frames = ProfilerFrameCapture.Capture(trace);

        Assert.AreEqual("Run", frames.TraceName);
        Assert.AreEqual("2026", frames.TraceId);
        Assert.AreEqual(5, frames.FirstFrame);
        Assert.AreEqual(9, frames.LastFrame);
        Assert.AreEqual("Main Thread", frames.ThreadName);
        Assert.AreEqual(0.1d, frames.MinSampleMs);
        Assert.IsEmpty(frames.Frames);
        Assert.AreEqual("Профайлер не писал кадры этого запуска: включи запись в окне Profiler.", frames.Warning);
    }

    [Test]
    public void TryResolveRange_PreTraceFramesOnly_ReturnsFalse()
    {
        var trace = new ProfilerTraceData { StartFrame = 10, EndFrame = 12, StartNs = 1000L, EndNs = 2000L };
        var bounds = new Dictionary<int, (long startNs, long endNs)>
        {
            [0] = (100L, 400L),
            [1] = (400L, 800L)
        };

        var resolved = ProfilerFrameRange.TryResolveRange(
            trace,
            new ProfilerFrameOffsets(),
            0,
            1,
            Lookup(bounds),
            out _,
            out _,
            out _);

        Assert.IsFalse(resolved);
    }

    [Test]
    public void TryResolveRange_PostTraceFramesOnly_ReturnsFalse()
    {
        var trace = new ProfilerTraceData { StartFrame = 10, EndFrame = 12, StartNs = 1000L, EndNs = 2000L };
        var bounds = new Dictionary<int, (long startNs, long endNs)>
        {
            [0] = (2100L, 2500L),
            [1] = (2500L, 2900L)
        };

        var resolved = ProfilerFrameRange.TryResolveRange(
            trace,
            new ProfilerFrameOffsets(),
            0,
            1,
            Lookup(bounds),
            out _,
            out _,
            out _);

        Assert.IsFalse(resolved);
    }

    [Test]
    public void TryResolveRange_NegativeNewestFrame_ReturnsFalse()
    {
        var trace = new ProfilerTraceData { StartFrame = 10, EndFrame = 12, StartNs = 1000L, EndNs = 2000L };

        var resolved = ProfilerFrameRange.TryResolveRange(
            trace,
            new ProfilerFrameOffsets(),
            -1,
            -1,
            Lookup(new Dictionary<int, (long, long)>()),
            out _,
            out _,
            out _);

        Assert.IsFalse(resolved);
    }

    [Test]
    public void TryResolveRange_PartialOverlapTailEvictedHead_AnchorsByEnd()
    {
        var trace = new ProfilerTraceData { StartFrame = 10, EndFrame = 13, StartNs = 1000L, EndNs = 2000L };
        var bounds = new Dictionary<int, (long startNs, long endNs)>
        {
            [5] = (1400L, 1700L),
            [6] = (1700L, 2100L),
            [7] = (2100L, 2500L)
        };

        var resolved = ProfilerFrameRange.TryResolveRange(
            trace,
            new ProfilerFrameOffsets(),
            5,
            7,
            Lookup(bounds),
            out var first,
            out var last,
            out var offset);

        Assert.IsTrue(resolved);
        Assert.AreEqual(5, first);
        Assert.AreEqual(6, last);
        Assert.AreEqual(trace.EndFrame - 6, offset);
    }

    [Test]
    public void TryResolveRange_PartialOverlapHeadOnly_AnchorsByStart()
    {
        var trace = new ProfilerTraceData { StartFrame = 10, EndFrame = 13, StartNs = 1000L, EndNs = 2000L };
        var bounds = new Dictionary<int, (long startNs, long endNs)>
        {
            [1] = (600L, 900L),
            [2] = (900L, 1200L),
            [3] = (1200L, 1500L)
        };

        var resolved = ProfilerFrameRange.TryResolveRange(
            trace,
            new ProfilerFrameOffsets(),
            1,
            3,
            Lookup(bounds),
            out var first,
            out var last,
            out var offset);

        Assert.IsTrue(resolved);
        Assert.AreEqual(2, first);
        Assert.AreEqual(3, last);
        Assert.AreEqual(trace.StartFrame - 2, offset);
    }

    private static ProfilerFrameRange.TryGetFrameBounds Lookup(Dictionary<int, (long startNs, long endNs)> bounds)
    {
        return (int frame, out long startNs, out long endNs) =>
        {
            if (bounds.TryGetValue(frame, out var value))
            {
                startNs = value.startNs;
                endNs = value.endNs;
                return true;
            }

            startNs = 0L;
            endNs = 0L;
            return false;
        };
    }
}
