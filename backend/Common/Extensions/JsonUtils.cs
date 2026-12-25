using Newtonsoft.Json;

namespace Common.Extensions;

public static class JsonUtils
{
    public static readonly JsonSerializerSettings Settings = new()
    {
        Formatting = Formatting.Indented,
        TypeNameHandling = TypeNameHandling.All,
        SerializationBinder = new MovedTypesBinder(),
    };

    public static string Serialize(object value)
    {
        return JsonConvert.SerializeObject(value, Settings);
    }

    public static T Deserialize<T>(string raw)
    {
        return JsonConvert.DeserializeObject<T>(raw, Settings) ??
               throw new InvalidOperationException($"Failed to deserialize JSON into {typeof(T)}");
    }
}