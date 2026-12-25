using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Internal.Playtest.Editor;

internal static class PlaytestMcpHelpers
{
    public static object Error(string message)
    {
        return new
        {
            success = false,
            error = message
        };
    }

    public static object Ok(object data)
    {
        return new
        {
            success = true,
            data
        };
    }

    public static string GetString(JObject parameters, string name, string fallback = null)
    {
        var token = Token(parameters, name);
        return token == null || token.Type == JTokenType.Null ? fallback : token.ToString();
    }

    public static int GetInt(JObject parameters, string name, int fallback)
    {
        var token = Token(parameters, name);
        return token == null || token.Type == JTokenType.Null ? fallback : token.Value<int>();
    }

    public static float GetFloat(JObject parameters, string name, float fallback)
    {
        var token = Token(parameters, name);
        return token == null || token.Type == JTokenType.Null ? fallback : token.Value<float>();
    }

    public static bool GetBool(JObject parameters, string name, bool fallback)
    {
        var token = Token(parameters, name);
        return token == null || token.Type == JTokenType.Null ? fallback : token.Value<bool>();
    }

    public static IReadOnlyDictionary<string, object> GetObjectArgs(JObject parameters, string name)
    {
        var token = Token(parameters, name);

        if (token == null || token.Type == JTokenType.Null)
            return null;

        if (token is JObject obj)
            return ToPlainDictionary(obj);

        if (token.Type == JTokenType.String && string.IsNullOrWhiteSpace(token.ToString()) == false)
        {
            var parsed = JObject.Parse(token.ToString());
            return ToPlainDictionary(parsed);
        }

        return null;
    }

    public static HashSet<string> GetStringSet(JObject parameters, string name)
    {
        var token = Token(parameters, name);

        if (token == null || token.Type == JTokenType.Null)
            return null;

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (token is JArray array)
        {
            for (var i = 0; i < array.Count; i++)
            {
                var item = array[i]?.ToString()?.Trim();

                if (string.IsNullOrEmpty(item) == false)
                    set.Add(item);
            }

            return set.Count > 0 ? set : null;
        }

        var text = token.ToString();

        if (string.IsNullOrWhiteSpace(text) == true)
            return null;

        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();

            if (string.IsNullOrEmpty(trimmed) == false)
                set.Add(trimmed);
        }

        return set.Count > 0 ? set : null;
    }

    private static JToken Token(JObject parameters, string name)
    {
        if (parameters == null)
            return null;

        return parameters.TryGetValue(name, StringComparison.OrdinalIgnoreCase, out var token) ? token : null;
    }

    private static Dictionary<string, object> ToPlainDictionary(JObject obj)
    {
        var result = new Dictionary<string, object>(StringComparer.Ordinal);

        foreach (var property in obj.Properties())
            result[property.Name] = ConvertToken(property.Value);

        return result;
    }

    private static object ConvertToken(JToken token)
    {
        return token switch
        {
            null or { Type: JTokenType.Null } => null,
            JValue value => value.Value,
            JObject obj => ToPlainDictionary(obj),
            JArray array => ConvertArray(array),
            _ => token.ToString()
        };
    }

    private static List<object> ConvertArray(JArray array)
    {
        var list = new List<object>(array.Count);

        for (var i = 0; i < array.Count; i++)
            list.Add(ConvertToken(array[i]));

        return list;
    }
}
