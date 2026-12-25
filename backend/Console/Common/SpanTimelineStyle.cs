using System.Globalization;

namespace Console.Common;

// Shared timeline axis, bar colors, and timestamp/duration formatting for span trees (client startups and backend traces).
public static class SpanTimelineStyle
{
    private const int _chartColors = 5;
    private const double _millisecondsInSecond = 1000;

    public const int AxisParts = 6;
    public const string GridLine = "stroke: var(--border); stroke-width: 1";

    public static string Bar(int depth, bool unfinished)
    {
        var dash = unfinished ? "; opacity: 0.5" : string.Empty;

        return $"fill: var(--chart-{depth % _chartColors + 1}, var(--primary)){dash}";
    }

    public static string Number(double value)
    {
        return Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);
    }

    public static string Milliseconds(double milliseconds)
    {
        return milliseconds >= _millisecondsInSecond
            ? $"{FormatNumber(Math.Round(milliseconds / _millisecondsInSecond, 2))} s"
            : $"{FormatNumber(Math.Round(milliseconds, 1))} ms";
    }

    public static string Timestamp(DateTime time)
    {
        return $"{time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC";
    }

    private static string FormatNumber(double value)
    {
        return value.ToString("#,0.##", CultureInfo.InvariantCulture);
    }
}
