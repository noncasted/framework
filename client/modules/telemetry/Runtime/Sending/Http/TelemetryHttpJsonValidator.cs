using System;

namespace Global.Telemetry;

// Validates the JSON responses of the HTTP telemetry endpoints before JsonUtility parses them: JsonUtility silently
// defaults missing or wrong-typed booleans to false, so top-level "enabled": true|false is checked on the raw text.
internal static class TelemetryHttpJsonValidator
{
    public static bool IsEmptyObject(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return false;

        var index = 0;
        SkipWhitespace(json, ref index);

        if (index >= json.Length || json[index] != '{')
            return false;

        index++;
        SkipWhitespace(json, ref index);

        if (index >= json.Length || json[index] != '}')
            return false;

        index++;
        SkipWhitespace(json, ref index);
        return index == json.Length;
    }

    public static bool HasBooleanEnabled(string json)
    {
        var index = 0;
        SkipWhitespace(json, ref index);

        if (index >= json.Length || json[index] != '{')
            return false;

        index++;

        while (true)
        {
            SkipWhitespace(json, ref index);

            if (index >= json.Length || json[index] == '}')
                return false;

            if (TryReadString(json, ref index, out var keyStart, out var keyLength, out var hasEscape) == false)
                return false;

            SkipWhitespace(json, ref index);

            if (index >= json.Length || json[index] != ':')
                return false;

            index++;
            SkipWhitespace(json, ref index);

            if (hasEscape == false && keyLength == "enabled".Length &&
                string.CompareOrdinal(json, keyStart, "enabled", 0, keyLength) == 0)
            {
                return TryMatchBooleanLiteral(json, ref index);
            }

            if (TrySkipValue(json, ref index) == false)
                return false;

            SkipWhitespace(json, ref index);

            if (index >= json.Length)
                return false;

            if (json[index] == ',')
            {
                index++;
                continue;
            }

            return false;
        }
    }

    private static void SkipWhitespace(string json, ref int index)
    {
        while (index < json.Length && char.IsWhiteSpace(json[index]))
            index++;
    }

    private static bool TryReadString(string json, ref int index, out int contentStart, out int contentLength, out bool hasEscape)
    {
        contentStart = 0;
        contentLength = 0;
        hasEscape = false;

        if (index >= json.Length || json[index] != '"')
            return false;

        index++;
        contentStart = index;

        while (index < json.Length)
        {
            var symbol = json[index];

            if (symbol == '\\')
            {
                hasEscape = true;
                index += 2;
                continue;
            }

            if (symbol == '"')
            {
                contentLength = index - contentStart;
                index++;
                return true;
            }

            index++;
        }

        return false;
    }

    private static bool TryMatchBooleanLiteral(string json, ref int index)
    {
        if (MatchKeyword(json, ref index, "true") || MatchKeyword(json, ref index, "false"))
        {
            SkipWhitespace(json, ref index);
            return index < json.Length && (json[index] == ',' || json[index] == '}');
        }

        return false;
    }

    private static bool MatchKeyword(string json, ref int index, string keyword)
    {
        if (index + keyword.Length > json.Length)
            return false;

        if (string.CompareOrdinal(json, index, keyword, 0, keyword.Length) != 0)
            return false;

        index += keyword.Length;
        return true;
    }

    private static bool TrySkipValue(string json, ref int index)
    {
        if (index >= json.Length)
            return false;

        var symbol = json[index];

        if (symbol == '"')
            return TryReadString(json, ref index, out _, out _, out _);

        if (symbol == '{' || symbol == '[')
        {
            var depth = 0;

            while (index < json.Length)
            {
                var current = json[index];

                if (current == '"')
                {
                    if (TryReadString(json, ref index, out _, out _, out _) == false)
                        return false;

                    continue;
                }

                if (current == '{' || current == '[')
                    depth++;
                else if (current == '}' || current == ']')
                {
                    depth--;

                    if (depth == 0)
                    {
                        index++;
                        return true;
                    }
                }

                index++;
            }

            return false;
        }

        var start = index;

        while (index < json.Length && json[index] != ',' && json[index] != '}' && char.IsWhiteSpace(json[index]) == false)
            index++;

        return index > start;
    }
}
