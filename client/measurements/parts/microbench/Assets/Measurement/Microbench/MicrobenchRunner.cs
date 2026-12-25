using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace Measurement;

// Runs microbenchmark cases after warmup, verifies deterministic per-round checksums,
// folds them into a grand checksum, and emits a single structured JSON line.
public sealed class MicrobenchRunner
{
    public const string JsonMarker = "[MICROBENCH_JSON]";

    private const ulong FnvOffsetBasis = 14695981039346656037UL;
    private const ulong FnvPrime = 1099511628211UL;

    public async UniTask<string> Run(IReadOnlyList<MicrobenchCase> cases, CancellationToken cancellation)
    {
        if (cases == null || cases.Count == 0)
            throw new ArgumentException("At least one microbenchmark case is required.", nameof(cases));

        var results = new CaseResult[cases.Count];
        var grandChecksum = FnvOffsetBasis;

        for (var i = 0; i < cases.Count; i++)
        {
            await UniTask.Yield(cancellation);
            var result = RunCase(cases[i]);
            results[i] = result;
            grandChecksum = unchecked((grandChecksum ^ result.Checksum) * FnvPrime);
        }

        var json = FormatJson(grandChecksum, results);
        UnityEngine.Debug.Log($"{JsonMarker} {json}");
        return json;
    }

    private static CaseResult RunCase(MicrobenchCase benchCase)
    {
        var warmupIterations = Math.Max(1, benchCase.BatchIterations / 4);
        _ = benchCase.Body(warmupIterations);

        var rounds = benchCase.Rounds;
        var nsPerOp = new double[rounds];
        var allocPerOp = new double[rounds];
        var heapDeltaPerOp = new double[rounds];
        var ticksToNs = 1_000_000_000.0 / Stopwatch.Frequency;
        var expectedChecksum = 0UL;

        for (var r = 0; r < rounds; r++)
        {
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var heapBefore = GC.GetTotalMemory(false);
            var started = Stopwatch.GetTimestamp();

            var checksum = benchCase.Body(benchCase.BatchIterations);

            var elapsedTicks = Stopwatch.GetTimestamp() - started;
            var allocAfter = GC.GetAllocatedBytesForCurrentThread();
            var heapAfter = GC.GetTotalMemory(false);

            if (r == 0)
            {
                expectedChecksum = checksum;
            }
            else if (checksum != expectedChecksum)
            {
                throw new InvalidOperationException(
                    $"Non-deterministic microbenchmark '{benchCase.Name}': round 0 checksum {expectedChecksum}, round {r} checksum {checksum}.");
            }

            nsPerOp[r] = elapsedTicks * ticksToNs / benchCase.BatchIterations;
            allocPerOp[r] = (double)(allocAfter - allocBefore) / benchCase.BatchIterations;
            heapDeltaPerOp[r] = (double)(heapAfter - heapBefore) / benchCase.BatchIterations;
        }

        Array.Sort(nsPerOp);
        Array.Sort(allocPerOp);
        Array.Sort(heapDeltaPerOp);

        var mid = rounds / 2;
        return new CaseResult(
            benchCase.Name,
            benchCase.BatchIterations,
            rounds,
            nsPerOp[mid],
            nsPerOp[0],
            nsPerOp[rounds - 1],
            allocPerOp[mid],
            heapDeltaPerOp[mid],
            expectedChecksum);
    }

    private static string FormatJson(ulong grandChecksum, CaseResult[] results)
    {
        var culture = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(1024);
        sb.Append("{\"grandChecksum\":\"").Append(grandChecksum.ToString(culture)).Append("\",\"cases\":[");

        for (var i = 0; i < results.Length; i++)
        {
            if (i > 0)
                sb.Append(',');

            var r = results[i];
            sb.Append("{\"name\":\"").Append(r.Name)
              .Append("\",\"iterations\":").Append(r.Iterations.ToString(culture))
              .Append(",\"rounds\":").Append(r.Rounds.ToString(culture))
              .Append(",\"medianNs\":").Append(r.MedianNs.ToString("F2", culture))
              .Append(",\"minNs\":").Append(r.MinNs.ToString("F2", culture))
              .Append(",\"maxNs\":").Append(r.MaxNs.ToString("F2", culture))
              .Append(",\"allocBytesPerOp\":").Append(r.AllocBytesPerOp.ToString("F2", culture))
              .Append(",\"heapDeltaPerOp\":").Append(r.HeapDeltaPerOp.ToString("F2", culture))
              .Append(",\"checksum\":\"").Append(r.Checksum.ToString(culture))
              .Append("\"}");
        }

        sb.Append("]}");
        return sb.ToString();
    }

    private readonly struct CaseResult
    {
        public CaseResult(
            string name,
            int iterations,
            int rounds,
            double medianNs,
            double minNs,
            double maxNs,
            double allocBytesPerOp,
            double heapDeltaPerOp,
            ulong checksum)
        {
            Name = name;
            Iterations = iterations;
            Rounds = rounds;
            MedianNs = medianNs;
            MinNs = minNs;
            MaxNs = maxNs;
            AllocBytesPerOp = allocBytesPerOp;
            HeapDeltaPerOp = heapDeltaPerOp;
            Checksum = checksum;
        }

        public string Name { get; }
        public int Iterations { get; }
        public int Rounds { get; }
        public double MedianNs { get; }
        public double MinNs { get; }
        public double MaxNs { get; }
        public double AllocBytesPerOp { get; }
        public double HeapDeltaPerOp { get; }
        public ulong Checksum { get; }
    }
}
