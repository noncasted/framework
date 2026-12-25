using System.Collections.Generic;
using Internal;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;

namespace Global.Telemetry;

// Asks the profiler for its list first: a recorder of a counter that does not exist may still look valid.
public class ProfilerTelemetryStatSource : ITelemetryStatSource
{
    private readonly HashSet<(string Category, string Name)> _available = new();
    private bool _isLoaded;

    public bool TryOpen(IReadOnlyLifetime lifetime, string category, string name, out ITelemetryStat stat)
    {
        stat = null;
        EnsureLoaded();

        if (_available.Contains((category, name)) == false)
            return false;

        var recorder = ProfilerRecorder.StartNew(new ProfilerCategory(category), name, 1);

        if (recorder.Valid == false)
            return false;

        var opened = new ProfilerTelemetryStat(recorder);
        lifetime.Listen(opened.Close);
        stat = opened;

        return true;
    }

    private void EnsureLoaded()
    {
        if (_isLoaded)
            return;

        _isLoaded = true;
        var handles = new List<ProfilerRecorderHandle>();
        ProfilerRecorderHandle.GetAvailable(handles);

        foreach (var handle in handles)
        {
            var description = ProfilerRecorderHandle.GetDescription(handle);
            _available.Add((description.Category.Name, description.Name));
        }
    }
}
