namespace Game.ClientTelemetry;

// A metric, a mark and a unit are named in code: the closed alphabet leaves no room for a free text.
public static class TelemetryNames
{
    public static bool IsValidName(string name)
    {
        return IsValid(name, ClientTelemetryLimits.MaxNameLength);
    }

    public static bool IsValidUnit(string unit)
    {
        return IsValid(unit, ClientTelemetryLimits.MaxUnitLength);
    }

    // The full name of a type of the code as the logger of the framework writes it: words of [A-Za-z0-9_] that start with a letter or
    // '_', between dots and angle brackets, ", " only between generic arguments. No other space, no '@', '=', '/', ':'.
    public static bool IsValidCategory(string category)
    {
        if (category.Length == 0 || category.Length > ClientTelemetryLimits.MaxCategoryLength)
            return false;

        var depth = 0;
        var needsWord = true;

        for (var i = 0; i < category.Length; i++)
        {
            var symbol = category[i];
            var afterTypeArguments = i > 0 && category[i - 1] == '>';

            if (char.IsAsciiLetter(symbol) || symbol == '_' || (!needsWord && char.IsAsciiDigit(symbol)))
            {
                if (afterTypeArguments)
                    return false;

                needsWord = false;
                continue;
            }

            if (needsWord)
                return false;

            switch (symbol)
            {
                case '<' when !afterTypeArguments:
                    depth++;
                    break;
                case '>' when depth > 0:
                    depth--;
                    continue;
                case ',' when depth > 0 && i + 1 < category.Length && category[i + 1] == ' ':
                    i++;
                    break;
                case '.':
                    break;
                default:
                    return false;
            }

            needsWord = true;
        }

        return depth == 0 && !needsWord;
    }

    // The last segment of an address: words of [A-Za-z0-9_-] between dots, no path, query, host or address.
    public static bool IsValidFile(string file)
    {
        if (file.Length == 0 || file.Length > ClientTelemetryLimits.MaxStartupFileLength || file[0] == '.' || file[^1] == '.' || file.Contains(".."))
            return false;

        foreach (var symbol in file)
        {
            var allowed = symbol is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '.' or '_' or '-';
            if (!allowed)
                return false;
        }

        return true;
    }

    private static bool IsValid(string text, int maxLength)
    {
        if (text.Length == 0 || text.Length > maxLength)
            return false;

        foreach (var symbol in text)
        {
            var allowed = symbol is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_';
            if (!allowed)
                return false;
        }

        return true;
    }
}
