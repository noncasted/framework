using Framework.Inspect.Output;
using Framework.Inspect.Workspace;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Inspect.Commands;

public static class DepsCommand
{
    public sealed record DependencyEdge(
        string From,
        string To,
        int Weight);

    public sealed record DependencyInversion(
        string From,
        string To,
        string Reason);

    public sealed record DepsResult(
        IReadOnlyList<string> Nodes,
        IReadOnlyList<DependencyEdge> Edges,
        IReadOnlyList<DependencyInversion> Inversions);

    private static readonly HashSet<string> UtilityFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Common",
        "Shared",
        "Utils",
        "Utilities",
        "Core",
        "Abstract",
        "Infrastructure",
        "Output",
        "Workspace"
    };

    public static void Execute(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        string rootPath,
        string? featureRoot,
        string format,
        TextWriter writer)
    {
        var baseDir = featureRoot ?? rootPath;
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        var namespaceToNode = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var typeToNode = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var fileNodes = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var file in files)
        {
            if (featureRoot is not null && !IsUnderDirectory(file.FullPath, featureRoot))
                continue;

            var node = ResolveNodeName(baseDir, file.FullPath);
            nodes.Add(node);
            fileNodes[file.RelativePath] = node;

            foreach (var ns in file.Root.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>())
            {
                AddMap(namespaceToNode, ns.Name.ToString(), node);
            }

            foreach (var typeDecl in file.Root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                AddMap(typeToNode, typeDecl.Identifier.Text, node);
            }
        }

        var edgeWeights = new Dictionary<(string From, string To), int>();

        foreach (var file in files)
        {
            if (!fileNodes.TryGetValue(file.RelativePath, out var fromNode))
                continue;

            foreach (var usingDir in file.Root.DescendantNodes().OfType<UsingDirectiveSyntax>())
            {
                var targetNs = usingDir.Name?.ToString();
                if (string.IsNullOrWhiteSpace(targetNs))
                    continue;

                if (namespaceToNode.TryGetValue(targetNs, out var targets))
                {
                    foreach (var toNode in targets)
                        IncrementEdge(edgeWeights, fromNode, toNode);
                }
            }

            foreach (var id in file.Root.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (!typeToNode.TryGetValue(id.Identifier.Text, out var targets) || targets.Count != 1)
                    continue;

                var toNode = targets.First();
                IncrementEdge(edgeWeights, fromNode, toNode);
            }
        }

        var orderedNodes = nodes.OrderBy(n => n, StringComparer.Ordinal).ToArray();
        var orderedEdges = edgeWeights
            .Select(kv => new DependencyEdge(kv.Key.From, kv.Key.To, kv.Value))
            .OrderBy(e => e.From, StringComparer.Ordinal)
            .ThenBy(e => e.To, StringComparer.Ordinal)
            .ToArray();

        var inversions = DetectInversions(orderedEdges, featureRoot is not null);
        var result = new DepsResult(orderedNodes, orderedEdges, inversions);

        if (format == "md")
            WriteMarkdown(writer, result);
        else
            JsonWriter.Write(writer, result);
    }

    private static IReadOnlyList<DependencyInversion> DetectInversions(
        IReadOnlyList<DependencyEdge> edges,
        bool strictFeatureMode)
    {
        var edgeSet = new HashSet<(string, string)>(edges.Select(e => (e.From, e.To)));
        var inversions = new List<DependencyInversion>();

        foreach (var edge in edges)
        {
            var fromIsUtil = IsUtilityNode(edge.From);
            var toIsUtil = IsUtilityNode(edge.To);

            if (fromIsUtil && !toIsUtil)
            {
                inversions.Add(new DependencyInversion(
                    edge.From,
                    edge.To,
                    "P14: utility folder depends on feature folder"));
                continue;
            }

            if (edgeSet.Contains((edge.To, edge.From)) &&
                string.CompareOrdinal(edge.From, edge.To) < 0)
            {
                inversions.Add(new DependencyInversion(
                    edge.From,
                    edge.To,
                    "P14: mutual dependency cycle between folders"));
                continue;
            }

            if (strictFeatureMode && !fromIsUtil && !toIsUtil &&
                !edge.From.Equals("<root>", StringComparison.Ordinal) &&
                !edge.To.Equals("<root>", StringComparison.Ordinal))
            {
                inversions.Add(new DependencyInversion(
                    edge.From,
                    edge.To,
                    "P14: sibling feature cross-dependency"));
            }
        }

        return inversions
            .OrderBy(i => i.From, StringComparer.Ordinal)
            .ThenBy(i => i.To, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsUtilityNode(string node)
    {
        var lastSegment = node.Contains('/') ? node[(node.LastIndexOf('/') + 1)..] : node;
        return UtilityFolders.Contains(lastSegment);
    }

    private static string ResolveNodeName(string baseDir, string fullPath)
    {
        var rel = Path.GetRelativePath(baseDir, fullPath).Replace('\\', '/');
        var slash = rel.IndexOf('/');
        return slash < 0 ? "<root>" : rel[..slash];
    }

    private static bool IsUnderDirectory(string filePath, string dirPath)
    {
        var rel = Path.GetRelativePath(dirPath, filePath);
        return !rel.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(rel);
    }

    private static void AddMap(Dictionary<string, HashSet<string>> map, string key, string value)
    {
        if (!map.TryGetValue(key, out var set))
        {
            set = new HashSet<string>(StringComparer.Ordinal);
            map[key] = set;
        }

        set.Add(value);
    }

    private static void IncrementEdge(Dictionary<(string, string), int> edges, string from, string to)
    {
        if (string.Equals(from, to, StringComparison.Ordinal))
            return;

        edges.TryGetValue((from, to), out var current);
        edges[(from, to)] = current + 1;
    }

    private static void WriteMarkdown(TextWriter writer, DepsResult result)
    {
        MarkdownWriter.WriteHeading(writer, "Dependencies");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "From", "To", "Weight" },
            result.Edges.Select(e => (IReadOnlyList<string>)new[] { e.From, e.To, e.Weight.ToString() }).ToArray());

        MarkdownWriter.WriteHeading(writer, "Potential P14 Inversions");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "From", "To", "Reason" },
            result.Inversions.Select(i => (IReadOnlyList<string>)new[] { i.From, i.To, i.Reason }).ToArray());
    }
}
