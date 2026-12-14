using System;
using MemoryPack;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace Shared;

// The game data of a match over the meta socket of a client (module match-metrics): series of numbers in buckets of
// one second of the clock of the run and rare events. A stream is one writer in one match: the server knows the user
// from the socket, the client names the match and its writer. Union tags: NetworkContextTags.MatchMetrics* (the
// project lists them in its union). One batch in flight per stream; a batch not answered goes again with the same Seq
// after a new Open of the same writer.
public static partial class SharedMatchMetrics
{
    // Opens the stream of (match, user of the socket, writer) or finds it again after a reconnect. Answered by Opened.
    [MemoryPackable]
    public partial class Open : IUnprofiledRequest
    {
        public required Guid MatchId { get; init; }

        // Of the client, one per scope of a run: a run entered again is a new stream of the same user.
        public required Guid WriterId { get; init; }
        public required MatchStreamKind Kind { get; init; }
    }

    // StreamId and LastSeq are valid with Ok only. LastSeq: the last batch the server has, 0 none; the client sends from
    // LastSeq + 1.
    [MemoryPackable]
    public partial class Opened : INetworkContext
    {
        public required MatchMetricsStatus Status { get; init; }
        public Guid StreamId { get; init; }
        public int LastSeq { get; init; }
    }

    // Seq grows by 1 from 1 in a stream. Series: the series first used in this batch, each in its slot; a chunk names its
    // series by the slot. Answered by BatchResult.
    [MemoryPackable]
    public partial class Batch : IUnprofiledRequest
    {
        public required Guid StreamId { get; init; }
        public required int Seq { get; init; }
        public MatchSeriesDecl[] Series { get; init; }
        public MatchChunk[] Chunks { get; init; }
        public MatchEvent[] Events { get; init; }
    }

    // Ok and Duplicate: the batch is stored (Duplicate - by an earlier copy), the client sends the next one. Rejected: the
    // batch breaks the rules (a gap in Seq, the limits). Closed: the match takes no more data, the client stops.
    [MemoryPackable]
    public partial class BatchResult : INetworkContext
    {
        public required MatchMetricsStatus Status { get; init; }
    }

    // Tags: up to 4 pairs, Keys[i] = Values[i].
    [MemoryPackable]
    public partial class MatchSeriesDecl
    {
        public required int Slot { get; init; }
        public required string Name { get; init; }
        public required MatchSeriesKind Kind { get; init; }
        public string[] TagKeys { get; init; }
        public string[] TagValues { get; init; }
    }

    // The values of one series in the buckets Start, Start + 1, ...: a counter - the sum of a bucket, a gauge - the last
    // value of a bucket, NaN unchanged. AgeMs: the real time since the first bucket began, at the send; the server puts the
    // chunk at its receive time minus AgeMs, so the real time of a chunk runs with the buckets (a chunk ends where the
    // clock of the run stops or jumps).
    [MemoryPackable]
    public partial class MatchChunk
    {
        public required int Slot { get; init; }
        public required int Start { get; init; }
        public required long AgeMs { get; init; }
        public required float[] Values { get; init; }
    }

    // Time: seconds of the clock of the run; AgeMs as in MatchChunk.
    [MemoryPackable]
    public partial class MatchEvent
    {
        public required string Name { get; init; }
        public required float Time { get; init; }
        public required long AgeMs { get; init; }
        public MatchEventField[] Fields { get; init; }
    }

    // A number or a short text (Text null: a number).
    [MemoryPackable]
    public partial class MatchEventField
    {
        public required string Key { get; init; }
        public double Number { get; init; }
        public string Text { get; init; }
    }

    public enum MatchStreamKind : byte
    {
        Client = 0,
        Server = 1
    }

    public enum MatchSeriesKind : byte
    {
        Counter = 0,
        Gauge = 1
    }

    // NotInMatch: the user is not a player of the match (Open only).
    public enum MatchMetricsStatus : byte
    {
        Ok = 0,
        Duplicate = 1,
        Rejected = 2,
        Closed = 3,
        NotInMatch = 4
    }
}
