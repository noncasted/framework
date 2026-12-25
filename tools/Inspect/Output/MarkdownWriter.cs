namespace Framework.Inspect.Output;

public static class MarkdownWriter
{
    public static void WriteHeading(TextWriter writer, string title)
    {
        writer.WriteLine($"## {title}");
        writer.WriteLine();
    }

    public static void WriteTable(
        TextWriter writer,
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        if (rows.Count == 0)
        {
            writer.WriteLine("_none_");
            writer.WriteLine();
            return;
        }

        writer.Write("| ");
        writer.Write(string.Join(" | ", headers.Select(Escape)));
        writer.WriteLine(" |");

        writer.Write("| ");
        writer.Write(string.Join(" | ", headers.Select(_ => "---")));
        writer.WriteLine(" |");

        foreach (var row in rows)
        {
            writer.Write("| ");
            writer.Write(string.Join(" | ", row.Select(Escape)));
            writer.WriteLine(" |");
        }

        writer.WriteLine();
    }

    private static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r\n", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\r", " ", StringComparison.Ordinal);
    }
}
