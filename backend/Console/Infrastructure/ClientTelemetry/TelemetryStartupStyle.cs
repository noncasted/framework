using Console.Common;

namespace Console.Infrastructure.ClientTelemetry;

// The colors of the bars by depth, from the theme every game has. Inline: see TelemetryLayoutStyle.
public static class TelemetryStartupStyle
{
    public const int AxisParts = SpanTimelineStyle.AxisParts;
    public const string GridLine = SpanTimelineStyle.GridLine;

    public static string Bar(int depth, bool unfinished) => SpanTimelineStyle.Bar(depth, unfinished);
}
