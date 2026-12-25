namespace Framework.Inspect;

public sealed class CliOptions
{
    private static readonly HashSet<string> ValidCommands = new(StringComparer.Ordinal)
    {
        "scopes",
        "entities",
        "states",
        "network",
        "deps",
        "symbols"
    };

    private static readonly HashSet<string> ValidFormats = new(StringComparer.Ordinal)
    {
        "json",
        "md"
    };

    private static readonly HashSet<string> ValidKinds = new(StringComparer.Ordinal)
    {
        "class",
        "interface",
        "struct",
        "enum",
        "method"
    };

    private static readonly HashSet<string> ValidAudits = new(StringComparer.Ordinal)
    {
        "add-component",
        "is-local",
        "switch",
        "all"
    };

    private CliOptions(
        string command,
        string rootPath,
        string format,
        bool includeTests,
        string? query,
        string? kind,
        string? audit,
        string? featureRoot)
    {
        Command = command;
        RootPath = rootPath;
        Format = format;
        IncludeTests = includeTests;
        Query = query;
        Kind = kind;
        Audit = audit;
        FeatureRoot = featureRoot;
    }

    public string Command { get; }
    public string RootPath { get; }
    public string Format { get; }
    public bool IncludeTests { get; }
    public string? Query { get; }
    public string? Kind { get; }
    public string? Audit { get; }
    public string? FeatureRoot { get; }

    public static string Usage =>
        "Usage: fw-inspect <scopes|entities|states|network|deps|symbols> " +
        "[--root <dir>] [--format json|md] [--include-tests] " +
        "[--query <name>] [--kind class|interface|struct|enum|method] " +
        "[--audit add-component|is-local|switch|all] [--feature-root <dir>]";

    public static CliOptions Parse(string[] args)
    {
        if (args.Length == 0)
            throw new ArgumentException($"Missing command. {Usage}");

        var command = args[0];
        if (!ValidCommands.Contains(command))
            throw new ArgumentException($"Unknown command '{command}'. {Usage}");

        var rootPath = Directory.GetCurrentDirectory();
        var format = "json";
        var includeTests = false;
        string? query = null;
        string? kind = null;
        string? audit = null;
        string? featureRoot = null;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--root":
                    rootPath = ReadValue(args, ref i, "--root");
                    break;
                case "--format":
                    format = ReadValue(args, ref i, "--format");
                    if (!ValidFormats.Contains(format))
                        throw new ArgumentException($"Invalid format '{format}'. Expected 'json' or 'md'.");
                    break;
                case "--include-tests":
                    includeTests = true;
                    break;
                case "--query":
                    query = ReadValue(args, ref i, "--query");
                    break;
                case "--kind":
                    kind = ReadValue(args, ref i, "--kind");
                    if (!ValidKinds.Contains(kind))
                        throw new ArgumentException($"Invalid kind '{kind}'. Expected class, interface, struct, enum, or method.");
                    break;
                case "--audit":
                    audit = ReadValue(args, ref i, "--audit");
                    if (!ValidAudits.Contains(audit))
                        throw new ArgumentException($"Invalid audit '{audit}'. Expected add-component, is-local, switch, or all.");
                    break;
                case "--feature-root":
                    featureRoot = ReadValue(args, ref i, "--feature-root");
                    break;
                default:
                    throw new ArgumentException($"Unknown flag '{arg}'. {Usage}");
            }
        }

        var fullRoot = Path.GetFullPath(rootPath);
        if (!Directory.Exists(fullRoot))
            throw new ArgumentException($"Root directory does not exist: '{fullRoot}'.");

        string? fullFeatureRoot = null;
        if (featureRoot is not null)
        {
            fullFeatureRoot = Path.IsPathRooted(featureRoot)
                ? Path.GetFullPath(featureRoot)
                : Path.GetFullPath(Path.Combine(fullRoot, featureRoot));
            if (!Directory.Exists(fullFeatureRoot))
                throw new ArgumentException($"Feature root directory does not exist: '{fullFeatureRoot}'.");
        }

        return new CliOptions(command, fullRoot, format, includeTests, query, kind, audit, fullFeatureRoot);
    }

    private static string ReadValue(string[] args, ref int index, string flag)
    {
        if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"Missing value for '{flag}'.");

        index++;
        return args[index];
    }
}
