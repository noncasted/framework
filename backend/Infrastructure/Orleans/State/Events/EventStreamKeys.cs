using System.Globalization;
using Shared;

namespace Infrastructure.State;

// A stream id is "<prefix>:<grain key>" (or "<prefix>:<grain key>+<extension>" for compound keys).
internal static class EventStreamKeys
{
    public static string BuildStreamId(GrainStateInfo stateInfo, GrainId grainId)
    {
        return BuildStreamId(stateInfo, grainId.ToIdentity(stateInfo));
    }

    public static string BuildStreamId(GrainStateInfo stateInfo, StateIdentity identity)
    {
        var key = stateInfo.KeyType switch
        {
            GrainKeyType.Guid or GrainKeyType.GuidAndString => FormatGuidKey(identity.Key),
            GrainKeyType.String => identity.Key.ToString()!,
            GrainKeyType.Integer or GrainKeyType.IntegerAndString =>
                Convert.ToInt64(identity.Key, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            _ => throw new InvalidOperationException($"[EventStorage] Unsupported key type: {stateInfo.KeyType}")
        };

        if (stateInfo.KeyType is GrainKeyType.GuidAndString or GrainKeyType.IntegerAndString)
        {
            if (identity.Extension == null)
                throw new InvalidOperationException($"[EventStorage] State '{stateInfo.Name}' requires a key extension.");

            return $"{stateInfo.Name}:{key}+{identity.Extension}";
        }

        return $"{stateInfo.Name}:{key}";
    }

    public static TKey Parse<TKey>(string value, GrainKeyType keyType) => keyType switch
    {
        GrainKeyType.Guid => (TKey)(object)Guid.Parse(value),
        GrainKeyType.GuidAndString => (TKey)(object)Guid.Parse(StripExtension(value)),
        GrainKeyType.String => (TKey)(object)value,
        GrainKeyType.Integer => (TKey)(object)long.Parse(value, CultureInfo.InvariantCulture),
        GrainKeyType.IntegerAndString => (TKey)(object)long.Parse(StripExtension(value), CultureInfo.InvariantCulture),
        _ => throw new InvalidOperationException($"[EventStorage] Unsupported key type: {keyType}")
    };

    public static TKey ParseStream<TKey>(string streamId)
    {
        var grainKey = GrainKey(streamId);

        if (typeof(TKey) == typeof(Guid))
            return (TKey)(object)Guid.Parse(StripExtension(grainKey));

        if (typeof(TKey) == typeof(string))
            return (TKey)(object)grainKey;

        if (typeof(TKey) == typeof(long))
            return (TKey)(object)long.Parse(StripExtension(grainKey), CultureInfo.InvariantCulture);

        throw new InvalidOperationException($"[EventStorage] Unsupported batch key type: {typeof(TKey).Name}");
    }

    public static string GrainKey(string streamId)
    {
        var colonIndex = streamId.IndexOf(':');
        return colonIndex >= 0 ? streamId.Substring(colonIndex + 1) : streamId;
    }

    private static string FormatGuidKey(object key) => key switch
    {
        Guid guid => guid.ToString("D"),
        string raw => Guid.Parse(raw).ToString("D"),
        _ => throw new InvalidOperationException($"[EventStorage] Expected Guid key, got {key.GetType().Name}")
    };

    private static string StripExtension(string value)
    {
        var plusIndex = value.IndexOf('+');
        return plusIndex >= 0 ? value[..plusIndex] : value;
    }
}
