using System;
using System.Collections.Generic;
using UnityEngine;

namespace Global.Telemetry;

// The trace of the open session outside the page: its id, tags, last marks and the main numbers of its last samples, renewed at every sample and mark and
// removed at its close. A page killed, reloaded or frozen for good inside a session leaves it, and the next start of this device
// reports it (SessionStart.Previous): the server sees a lost socket, this says what the client did last. The id is the random guid
// of the server and goes as a field, never through the scrubbing of a text. Main thread only.
public class TelemetrySessionTrace
{
    public TelemetrySessionTrace(ITelemetryTraceStore store, ITelemetryWallClock wallClock, TelemetryNameTable names)
    {
        _store = store;
        _wallClock = wallClock;
        _names = names;
    }

    private const double NoValue = -1d;
    private const long NoDuration = -1;

    private readonly ITelemetryTraceStore _store;
    private readonly ITelemetryWallClock _wallClock;
    private readonly TelemetryNameTable _names;
    private readonly long[] _markTimes = new long[MaxMarks];
    private readonly string[] _markNames = new string[MaxMarks];
    private readonly string[] _markDetails = new string[MaxMarks];
    private readonly long[] _markDurations = new long[MaxMarks];
    private readonly long[] _sampleTimes = new long[MaxSamples];
    private readonly bool[] _sampleHidden = new bool[MaxSamples];
    private readonly double[] _sampleValues = new double[MaxSamples * SampleNames.Length];
    private readonly TelemetrySessionTraceData _data = new();

    private Guid _id;
    private bool _isOpen;
    private int _marks;
    private int _nextMark;
    private int _samples;
    private int _nextSample;
    private int _batchDepth;
    private bool _isDirty;

    public const int MaxMarks = 8;
    public const int MaxSamples = 5;

    // What a frame did: its longest one, the main thread, the phases where the scripts and the rendering go, the frames of the
    // browser, the draw calls, the compilations of shaders. Every one is a time or a count.
    public static readonly string[] SampleNames =
    {
        "frame.dt.max",
        "frame.cpu.main",
        "frame.phase.update",
        "frame.phase.postlate",
        "web.raf.dt.max",
        "render.draw_calls",
        "web.gl.shader_compile_ms"
    };

    // What a session that did not close left, or null. Read, not taken: the trace of the session that reports it replaces it.
    public TelemetryPreviousSession ReadPrevious()
    {
        var text = _store.Read();

        if (string.IsNullOrEmpty(text) || _isOpen)
            return null;

        return TelemetrySessionTraceParser.Parse(text, _wallClock.NowMilliseconds, _store);
    }

    public void Open(Guid id, IReadOnlyList<string> tags, TelemetryBuffer buffer = null)
    {
        _id = id;
        _isOpen = true;
        _marks = 0;
        _nextMark = 0;
        _samples = 0;
        _nextSample = 0;
        _isDirty = false;
        _data.id = id.ToString();
        _data.tags = ToArray(tags);
        _data.lastSample = -1;

        if (buffer != null)
            SeedFrom(buffer);

        Write();
    }

    // Defers storage writes until the matching EndBatch so a sample that flushes many marks writes the trace once.
    public void BeginBatch()
    {
        _batchDepth++;
    }

    public void EndBatch()
    {
        if (_batchDepth == 0)
            throw new InvalidOperationException("[Telemetry] EndBatch without BeginBatch");

        _batchDepth--;

        if (_batchDepth == 0 && _isDirty && _isOpen)
        {
            _isDirty = false;
            Write();
        }
    }

    // The values of a sample by the slots of the names of the session, kept until the next write.
    public void Took(long time, double[] values, bool isHidden)
    {
        if (_isOpen == false)
            return;

        _sampleTimes[_nextSample] = time;
        _sampleHidden[_nextSample] = isHidden;

        for (var i = 0; i < SampleNames.Length; i++)
        {
            var value = _names.TryFind(SampleNames[i], out var slot) ? values[slot] : double.NaN;
            _sampleValues[_nextSample * SampleNames.Length + i] = double.IsFinite(value) && value >= 0d ? value : NoValue;
        }

        _nextSample = (_nextSample + 1) % MaxSamples;
        _samples = Math.Min(_samples + 1, MaxSamples);
    }

    public void Sampled(long time)
    {
        if (_isOpen == false)
            return;

        _data.lastSample = time;
        FlushOrDefer();
    }

    // A detail and a duration as the buffer took them: the detail cut, null for none.
    public void Marked(long time, string name, string detail, long? durationMs)
    {
        if (_isOpen == false)
            return;

        RecordMark(time, name, detail, durationMs);
        FlushOrDefer();
    }

    // The server has the trace of the previous session from a start whose session was over before the answer: no trace of
    // its own replaces it, so it goes, or the next start reports the same session again. Sessions start one after another,
    // so no trace is open here.
    public void Forget()
    {
        if (_isOpen)
            throw new InvalidOperationException("[Telemetry] A trace is open: it has replaced the previous one already");

        _store.Clear();
    }

    // The session closed on the client: nothing to report.
    public void Close(Guid id)
    {
        if (_isOpen == false || id != _id)
            return;

        _isOpen = false;
        _isDirty = false;
        Array.Clear(_markNames, 0, MaxMarks);
        Array.Clear(_markDetails, 0, MaxMarks);

        if (_data.markNames != null)
            Array.Clear(_data.markNames, 0, _data.markNames.Length);

        if (_data.markDetails != null)
            Array.Clear(_data.markDetails, 0, _data.markDetails.Length);

        _store.Clear();
    }

    private void SeedFrom(TelemetryBuffer buffer)
    {
        var marks = buffer.Marks;
        var markCount = Math.Min(marks.Count, MaxMarks);
        var markStart = marks.Count - markCount;

        for (var i = 0; i < markCount; i++)
        {
            var mark = marks.At(markStart + i);
            RecordMark(mark.Time, mark.Name, mark.Detail, mark.DurationMs);
        }

        var samples = buffer.Samples;
        var sampleCount = Math.Min(samples.Count, MaxSamples);
        var sampleStart = samples.Count - sampleCount;

        for (var i = 0; i < sampleCount; i++)
            RecordSample(samples.At(sampleStart + i));

        if (sampleCount > 0)
            _data.lastSample = samples.At(samples.Count - 1).Time;
    }

    private void RecordMark(long time, string name, string detail, long? durationMs)
    {
        _markTimes[_nextMark] = time;
        _markNames[_nextMark] = name;
        _markDetails[_nextMark] = detail;
        _markDurations[_nextMark] = durationMs ?? NoDuration;
        _nextMark = (_nextMark + 1) % MaxMarks;
        _marks = Math.Min(_marks + 1, MaxMarks);
    }

    private void RecordSample(TelemetrySampleRecord sample)
    {
        _sampleTimes[_nextSample] = sample.Time;
        _sampleHidden[_nextSample] = sample.IsHidden;

        for (var i = 0; i < SampleNames.Length; i++)
        {
            var value = _names.TryFind(SampleNames[i], out var slot) && slot < sample.Count
                ? sample.ValueAt(slot)
                : double.NaN;
            _sampleValues[_nextSample * SampleNames.Length + i] = double.IsFinite(value) && value >= 0d ? value : NoValue;
        }

        _nextSample = (_nextSample + 1) % MaxSamples;
        _samples = Math.Min(_samples + 1, MaxSamples);
    }

    private void FlushOrDefer()
    {
        if (_batchDepth > 0)
        {
            _isDirty = true;
            return;
        }

        Write();
    }

    private void Write()
    {
        var first = _marks < MaxMarks ? 0 : _nextMark;

        if (_data.markTimes == null || _data.markTimes.Length != _marks)
        {
            _data.markTimes = new long[_marks];
            _data.markNames = new string[_marks];
            _data.markDetails = new string[_marks];
            _data.markDurations = new long[_marks];
        }

        for (var i = 0; i < _marks; i++)
        {
            var slot = (first + i) % MaxMarks;

            _data.markTimes[i] = _markTimes[slot];
            _data.markNames[i] = _markNames[slot];
            _data.markDetails[i] = _markDetails[slot] ?? string.Empty;
            _data.markDurations[i] = _markDurations[slot];
        }

        WriteSamples();
        _data.writtenAt = _wallClock.NowMilliseconds;
        _store.Write(JsonUtility.ToJson(_data));
    }

    private void WriteSamples()
    {
        var first = _samples < MaxSamples ? 0 : _nextSample;

        _data.sampleNames = SampleNames;

        if (_data.sampleTimes == null || _data.sampleTimes.Length != _samples)
        {
            _data.sampleTimes = new long[_samples];
            _data.sampleHidden = new bool[_samples];
            _data.sampleValues = new double[_samples * SampleNames.Length];
        }

        for (var i = 0; i < _samples; i++)
        {
            var slot = (first + i) % MaxSamples;

            _data.sampleTimes[i] = _sampleTimes[slot];
            _data.sampleHidden[i] = _sampleHidden[slot];
            Array.Copy(_sampleValues, slot * SampleNames.Length, _data.sampleValues, i * SampleNames.Length, SampleNames.Length);
        }
    }

    private static string[] ToArray(IReadOnlyList<string> tags)
    {
        var array = new string[tags.Count];

        for (var i = 0; i < tags.Count; i++)
            array[i] = tags[i];

        return array;
    }
}
