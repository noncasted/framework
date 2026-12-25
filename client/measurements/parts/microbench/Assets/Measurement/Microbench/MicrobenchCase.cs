using System;

namespace Measurement;

// Immutable definition of one framework hot-path microbenchmark case.
// Body executes BatchIterations operations and returns a deterministic checksum.
public readonly struct MicrobenchCase
{
    public MicrobenchCase(string name, int batchIterations, int rounds, Func<int, ulong> body)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Benchmark case name is required.", nameof(name));

        if (batchIterations <= 0)
            throw new ArgumentOutOfRangeException(nameof(batchIterations), batchIterations, "Batch iterations must be positive.");

        if (rounds <= 0)
            throw new ArgumentOutOfRangeException(nameof(rounds), rounds, "Rounds must be positive.");

        Name = name;
        BatchIterations = batchIterations;
        Rounds = rounds;
        Body = body ?? throw new ArgumentNullException(nameof(body));
    }

    public string Name { get; }
    public int BatchIterations { get; }
    public int Rounds { get; }
    public Func<int, ulong> Body { get; }
}
