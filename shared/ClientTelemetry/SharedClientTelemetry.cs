using System;
using MemoryPack;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace Shared;

// The telemetry of a client over its meta socket. A session is a part of the game the game names with its tags (a menu, a
// match); at most one is open on a socket, nothing is sent outside it but the startup trace. Union tags: NetworkContextTags.Telemetry* (the
// project lists them in its union). backend/ClientTelemetry/Contract/CONTRACT.md has the rules.
// The requests are IUnprofiledRequest: the telemetry reports the startup trace and does not write itself into it.
public static partial class SharedClientTelemetry
{
    // Opens a session and closes the one still open on this socket. Answered by SessionStarted.
    [MemoryPackable]
    public partial class SessionStart : IUnprofiledRequest
    {
        public required Device Device { get; init; }
        public string[] Tags { get; init; }

        // The startup trace of this client, as StartupTraceResult gave it on this socket. Guid.Empty: none.
        public Guid StartupId { get; init; }

        // The session of this browser before this one that never closed: the page was killed, reloaded or frozen inside it.
        // Null: none, or the previous one closed.
        public PreviousSession Previous { get; init; }
    }

    // What a client kept of its session that did not close, from its own storage: the server may have got less of it. Time and
    // LastSampleTime are of that session; SinceMs is the time between its last record and the start that reports it, -1 unknown.
    [MemoryPackable]
    public partial class PreviousSession
    {
        public required Guid SessionId { get; init; }
        public string[] Tags { get; init; }
        public long LastSampleTime { get; init; }
        public long SinceMs { get; init; }
        public Mark[] Marks { get; init; }

        // The last samples it took, oldest first, with the main numbers of a frame only: Sample.Values by the slots of SampleNames,
        // NaN no value. Null lists: none (a trace written before them).
        public string[] SampleNames { get; init; }
        public Sample[] Samples { get; init; }
    }

    // Enabled false: nothing is open, the client sends nothing until its next SessionStart. SessionId comes from the server:
    // a client cannot address a session of another one.
    [MemoryPackable]
    public partial class SessionStarted : INetworkContext
    {
        public required bool Enabled { get; init; }
        public Guid SessionId { get; init; }
    }

    // One batch in flight at a time: the next one goes after the answer. Answered by BatchResult.
    [MemoryPackable]
    public partial class Batch : IUnprofiledRequest
    {
        public required Guid SessionId { get; init; }

        // The new names of the session: each takes the next slot of its list, Sample.Values goes by the slots.
        public MetricName[] Names { get; init; }
        public Sample[] Samples { get; init; }
        public Error[] Errors { get; init; }
        public Mark[] Marks { get; init; }
    }

    // Enabled false: this session goes on no more (the flag is off, or it is not the session open on this socket), the
    // client sends nothing until its next SessionStart.
    [MemoryPackable]
    public partial class BatchResult : INetworkContext
    {
        public required bool Enabled { get; init; }
    }

    // The session is over, closed with status ended. Answered by EmptyResponse.
    [MemoryPackable]
    public partial class SessionEnd : IUnprofiledRequest
    {
        public required Guid SessionId { get; init; }
    }

    // The trace of the start of a client: the only message that needs no open session. A snapshot of an open trace, or the
    // final one, which replaces the snapshot of the same StartupId. Guid.Empty asks for a new record. Answered by StartupTraceResult.
    [MemoryPackable]
    public partial class StartupTrace : IUnprofiledRequest
    {
        public Guid StartupId { get; init; }
        public required Device Device { get; init; }
        public required string Name { get; init; }
        public bool Final { get; init; }
        public double DurationMs { get; init; }
        public int Frames { get; init; }
        public StartupSpan[] Spans { get; init; }
    }

    // Enabled false: nothing is written and the client sends no more traces on this socket: the flag is off, StartupId was not
    // given on this socket, or the socket is over its limits. StartupId comes from the server and lives as long as the socket.
    [MemoryPackable]
    public partial class StartupTraceResult : INetworkContext
    {
        public required bool Enabled { get; init; }
        public Guid StartupId { get; init; }
    }

    // ParentIndex: the index of the parent in StartupTrace.Spans, below the index of this span; -1 for a root. Times: milliseconds
    // since the start of the trace. AllocBytes: 0 where the platform does not measure them. File: the name of a file the page loaded
    // before the build started (no host, path or query), null for any other span; TransferBytes: what came over the network, 0
    // unknown; Cached: it came from the cache of the browser.
    [MemoryPackable]
    public partial class StartupSpan
    {
        public required int ParentIndex { get; init; }
        public required string Name { get; init; }
        public double StartMs { get; init; }
        public double DurationMs { get; init; }
        public int Frames { get; init; }
        public bool Unfinished { get; init; }
        public long AllocBytes { get; init; }
        public string File { get; init; }
        public long TransferBytes { get; init; }
        public bool Cached { get; init; }
    }

    // The closed list of what a client tells about its device. 0 or null: unknown.
    [MemoryPackable]
    public partial class Device
    {
        public string Platform { get; init; }
        public string BuildVersion { get; init; }
        public string Browser { get; init; }
        public int BrowserMajor { get; init; }
        public string Os { get; init; }
        public int OsMajor { get; init; }
        public string Gpu { get; init; }
        public int Cores { get; init; }
        public double MemoryClass { get; init; }
        public int ScreenWidth { get; init; }
        public int ScreenHeight { get; init; }
        public double Dpr { get; init; }
    }

    [MemoryPackable]
    public partial class MetricName
    {
        public required string Name { get; init; }
        public string Unit { get; init; }
    }

    // Time: milliseconds since the start of the session, here and in Error and Mark. Values by the slots of the names,
    // NaN: no value in this sample, a shorter array leaves the rest empty. Hidden: the page was in the background.
    [MemoryPackable]
    public partial class Sample
    {
        public required long Time { get; init; }
        public required double[] Values { get; init; }
        public bool Hidden { get; init; }
    }

    public enum ErrorLevel : byte
    {
        Error = 1,
        Exception = 2,

        // A warning of the log of Unity: counted apart from the errors.
        Warning = 3
    }

    // Category: the category of the logger of the framework (the full name of the type) that wrote the error, its template as
    // the message; null for an error of the log of Unity, of a browser or of a task nobody awaited. Last: added after the rest.
    [MemoryPackable]
    public partial class Error
    {
        public required long Time { get; init; }
        public required ErrorLevel Level { get; init; }
        public required string Message { get; init; }
        public string Stack { get; init; }
        public int Repeat { get; init; }
        public string Category { get; init; }
    }

    // Detail: a free text of the code (the key of a loaded asset), scrubbed by the server, null for none. DurationMs: what the
    // mark closes (a load), null for none.
    [MemoryPackable]
    public partial class Mark
    {
        public required long Time { get; init; }
        public required string Name { get; init; }
        public string Detail { get; init; }
        [ZeroPaddedNullableLong]
        public long? DurationMs { get; init; }
    }
}
