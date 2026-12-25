using System;
using UnityEditor.Profiling;
using UnityEditorInternal;

namespace Internal;

// Finds the frames of the profiler buffer covered by a trace.
internal static class ProfilerFrameRange
{
    internal delegate bool TryGetFrameBounds(int profilerFrame, out long startNs, out long endNs);

    // Main thread. Loading runs on it, and dumping all threads bloats the file by an order of magnitude.
    public const int MainThreadIndex = 0;

    private static readonly ILog _log = Logs.Of(typeof(ProfilerFrameRange));

    // Profiler frames covered by the trace, and the offset of their numbers to engine frames.
    // Computed by the profiler clock: its frame numbering starts at editor startup and stands still while
    // recording is off, so time binding is exact while frame offsets are only a fallback.
    public static bool TryResolveRange(
        ProfilerTraceData trace,
        ProfilerFrameOffsets offsets,
        out int first,
        out int last,
        out int frameOffset)
    {
        return TryResolveRange(
            trace,
            offsets,
            ProfilerDriver.firstFrameIndex,
            ProfilerDriver.lastFrameIndex,
            TryGetBounds,
            out first,
            out last,
            out frameOffset);
    }

    internal static bool TryResolveRange(
        ProfilerTraceData trace,
        ProfilerFrameOffsets offsets,
        int oldest,
        int newest,
        TryGetFrameBounds getBounds,
        out int first,
        out int last,
        out int frameOffset)
    {
        first = 0;
        last = -1;
        frameOffset = 0;

        if (newest < oldest || newest < 0)
            return false;

        if (trace.StartNs <= 0L || trace.EndNs <= trace.StartNs)
            return TryResolveByFrameCount(trace, offsets, oldest, newest, out first, out last, out frameOffset);

        for (var frame = newest; frame >= oldest; frame--)
        {
            if (getBounds(frame, out var startNs, out var endNs) == false)
                continue;

            // The frame is entirely after the trace: its end has not been reached yet.
            if (startNs > trace.EndNs)
                continue;

            if (endNs < trace.StartNs)
                break;

            if (last < 0)
                last = frame;

            first = frame;

            // The frame in which the trace started is its first engine frame.
            if (startNs <= trace.StartNs)
            {
                frameOffset = trace.StartFrame - frame;
                return true;
            }
        }

        if (last < 0)
            return false;

        // The trace start has already been evicted from the buffer - then anchor by the end.
        frameOffset = trace.EndFrame - last;

        return true;
    }

    // Fallback for traces without the profiler clock: from a build or captured before time started being recorded.
    private static bool TryResolveByFrameCount(
        ProfilerTraceData trace,
        ProfilerFrameOffsets offsets,
        int oldest,
        int newest,
        out int first,
        out int last,
        out int frameOffset)
    {
        first = 0;
        last = -1;
        frameOffset = 0;

        if (offsets.TryGetOffset(out var offset) == false)
            return false;

        first = Math.Max(oldest, trace.StartFrame + offset);
        last = Math.Min(newest, trace.EndFrame + offset);
        frameOffset = -offset;

        return last >= first;
    }

    public static bool TryGetBounds(int profilerFrame, out long startNs, out long endNs)
    {
        startNs = 0L;
        endNs = 0L;

        RawFrameDataView view = null;

        try
        {
            view = ProfilerDriver.GetRawFrameDataView(profilerFrame, MainThreadIndex);

            if (view == null || view.valid == false)
                return false;

            startNs = (long)view.frameStartTimeNs;
            endNs = startNs + (long)view.frameTimeNs;

            return true;
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or InvalidOperationException)
        {
            _log.Debug("Profiler frame {Frame} is unavailable in the ring buffer: {Error}", profilerFrame, exception.Message);
            return false;
        }
        finally
        {
            view?.Dispose();
        }
    }
}
