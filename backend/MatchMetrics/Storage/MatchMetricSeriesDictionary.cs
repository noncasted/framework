using System.Collections.Concurrent;
using Common.Extensions;
using Npgsql;
using NpgsqlTypes;
using Shared;

namespace Game.MatchMetrics;

// Only committed rows enter the host cache. A rejected batch must leave no new name, kind or id behind.
internal sealed class MatchMetricSeriesDictionary
{
    public MatchMetricSeriesDictionary(IDbSource db)
    {
        _db = db;
    }

    private readonly IDbSource _db;
    private readonly ConcurrentDictionary<MatchSeriesKey, MatchMetricSlot> _known = new();

    public async Task<MatchMetricSlot> Resolve(MatchSeriesKey key, SharedMatchMetrics.MatchSeriesKind kind)
    {
        if (_known.TryGetValue(key, out var known))
            return RequireKind(key, kind, known);

        await using var connection = await _db.OpenConnection();
        var slot = await Resolve(connection, key, kind);
        Remember(key, slot);
        return slot;
    }

    public void Remember(MatchSeriesKey key, MatchMetricSlot slot) => _known.TryAdd(key, slot);

    private static MatchMetricSlot RequireKind(MatchSeriesKey key, SharedMatchMetrics.MatchSeriesKind kind, MatchMetricSlot known)
    {
        if (known.Kind != kind)
            throw new MatchMetricsRejectedException($"The series {key.Name} {key.Tags} is a {known.Kind}, not a {kind}");

        return known;
    }

    public async Task<MatchMetricSlot> Resolve(NpgsqlConnection connection, MatchSeriesKey key, SharedMatchMetrics.MatchSeriesKind kind)
    {
        if (_known.TryGetValue(key, out var known))
            return RequireKind(key, kind, known);

        await using var command = connection.CreateCommand();

        command.CommandText = $"""
                               INSERT INTO {MatchMetricsSchema.Series} (name, kind, tags) VALUES (@name, @kind, @tags)
                               ON CONFLICT (name, tags) DO UPDATE SET name = EXCLUDED.name
                               RETURNING id, kind
                               """;
        command.Parameters.AddWithValue("name", key.Name);
        command.Parameters.AddWithValue("kind", (short)kind);
        command.Parameters.Add(new NpgsqlParameter("tags", NpgsqlDbType.Jsonb) { Value = key.Tags });

        await using var reader = await command.ExecuteReaderAsync();

        if (await reader.ReadAsync() == false)
            throw new InvalidOperationException($"[MatchMetrics] No id for the series {key.Name}");

        var slot = new MatchMetricSlot(reader.GetInt32(0), (SharedMatchMetrics.MatchSeriesKind)reader.GetInt16(1));
        return RequireKind(key, kind, slot);
    }
}
