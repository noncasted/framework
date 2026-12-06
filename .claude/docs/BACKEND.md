# Backend

The [framework index](INDEX.md#contracts-by-area) lists the backend contracts. For MatchMetrics, see
[MATCH_METRICS.md](MATCH_METRICS.md) and `backend/MatchMetrics/Contract/CONTRACT.md`.

## Persisted type names

States are stored with `$type`; `MovedTypesBinder` finds a type moved to another
assembly by its full name, so keep namespaces when moving persisted types between the framework and a project.
