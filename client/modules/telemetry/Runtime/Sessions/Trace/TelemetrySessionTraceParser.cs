using System;
using UnityEngine;

namespace Global.Telemetry;

// Reads a stored TelemetrySessionTraceData back into a TelemetryPreviousSession. A text of another version or a broken one
// is dropped with one line.
internal static class TelemetrySessionTraceParser
{
    private const long NoDuration = -1;

    public static TelemetryPreviousSession Parse(string text, long nowMilliseconds, ITelemetryTraceStore store)
    {
        TelemetrySessionTraceData data;

        try
        {
            data = JsonUtility.FromJson<TelemetrySessionTraceData>(text);
        }
        catch (ArgumentException)
        {
            data = null;
        }

        if (data == null || Guid.TryParse(data.id, out var id) == false)
        {
            store.Clear();
            TelemetrySelfLog.Line("The trace of the previous session is not readable: dropped");
            return null;
        }

        var count = Math.Min(data.markTimes?.Length ?? 0, data.markNames?.Length ?? 0);
        var marks = new TelemetryBatchMark[count];

        for (var i = 0; i < count; i++)
            marks[i] = new TelemetryBatchMark(data.markTimes[i], data.markNames[i], DetailAt(data, i), DurationAt(data, i));

        var since = nowMilliseconds - data.writtenAt;
        var (sampleNames, samples) = SamplesOf(data);

        return new TelemetryPreviousSession(id, data.tags ?? Array.Empty<string>(), data.lastSample, since >= 0 ? since : -1, marks, sampleNames, samples);
    }

    // A trace written before the samples, or one with arrays that do not agree, has none.
    private static (string[] Names, TelemetryBatchSample[] Samples) SamplesOf(TelemetrySessionTraceData data)
    {
        var names = data.sampleNames;
        var count = data.sampleTimes?.Length ?? 0;

        if (names == null || names.Length == 0 || count == 0 || data.sampleHidden?.Length != count || data.sampleValues?.Length != count * names.Length)
            return (Array.Empty<string>(), Array.Empty<TelemetryBatchSample>());

        var samples = new TelemetryBatchSample[count];

        for (var i = 0; i < count; i++)
        {
            var values = new double[names.Length];

            for (var j = 0; j < names.Length; j++)
            {
                var value = data.sampleValues[i * names.Length + j];
                values[j] = value >= 0d ? value : double.NaN;
            }

            samples[i] = new TelemetryBatchSample(data.sampleTimes[i], values, data.sampleHidden[i]);
        }

        return (names, samples);
    }

    // A trace written before the marks had a detail has neither array.
    private static string DetailAt(TelemetrySessionTraceData data, int index)
    {
        var detail = data.markDetails != null && index < data.markDetails.Length ? data.markDetails[index] : null;

        return string.IsNullOrEmpty(detail) ? null : detail;
    }

    private static long? DurationAt(TelemetrySessionTraceData data, int index)
    {
        var duration = data.markDurations != null && index < data.markDurations.Length ? data.markDurations[index] : NoDuration;

        return duration >= 0 ? duration : (long?)null;
    }
}
