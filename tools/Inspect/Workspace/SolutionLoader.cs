using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Inspect.Workspace;

public static class SolutionLoader
{
    public sealed record ParsedFile(
        string FullPath,
        string RelativePath,
        SyntaxTree Tree,
        CompilationUnitSyntax Root,
        bool IsGenerated);

    private static readonly CSharpParseOptions ParseOptions =
        new(LanguageVersion.Preview, DocumentationMode.None);

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        ".build",
        "Library",
        "Temp",
        "PackageCache",
        "Source~",
        ".git",
        "node_modules"
    };

    private static readonly HashSet<string> TestDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Tests",
        "Tests~",
        "Benchmarks"
    };

    public static IReadOnlyList<ParsedFile> Load(string rootPath, bool includeTests)
    {
        var files = CollectFiles(rootPath, includeTests, generatedOnly: false);
        return ParseFiles(rootPath, files, isGenerated: false);
    }

    public static IReadOnlyList<ParsedFile> LoadGeneratedManifests(string rootPath, bool includeTests)
    {
        var files = CollectFiles(rootPath, includeTests, generatedOnly: true);
        var manifestFiles = new ConcurrentBag<string>();

        Parallel.ForEach(files, file =>
        {
            var text = File.ReadAllText(file);
            if (text.Contains("ContainerManifest", StringComparison.Ordinal) ||
                text.Contains("ContainerGraph", StringComparison.Ordinal))
            {
                manifestFiles.Add(file);
            }
        });

        return ParseFiles(rootPath, manifestFiles.ToArray(), isGenerated: true);
    }

    private static List<string> CollectFiles(string rootPath, bool includeTests, bool generatedOnly)
    {
        var results = new List<string>();
        var stack = new Stack<string>();
        stack.Push(rootPath);

        while (stack.Count > 0)
        {
            var current = stack.Pop();

            foreach (var dir in Directory.EnumerateDirectories(current))
            {
                var name = Path.GetFileName(dir);
                if (ShouldSkipDirectory(rootPath, dir, name, includeTests))
                    continue;

                stack.Push(dir);
            }

            foreach (var file in Directory.EnumerateFiles(current, "*.cs"))
            {
                var isGenerated = file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase);
                if (generatedOnly ? isGenerated : !isGenerated)
                    results.Add(file);
            }
        }

        return results;
    }

    private static bool ShouldSkipDirectory(string rootPath, string fullDir, string name, bool includeTests)
    {
        if (SkippedDirectories.Contains(name))
            return true;

        if (!includeTests && TestDirectories.Contains(name))
            return true;

        var rel = Path.GetRelativePath(rootPath, fullDir).Replace('\\', '/');

        if (rel.Equals("client/packages", StringComparison.OrdinalIgnoreCase) ||
            rel.EndsWith("/client/packages", StringComparison.OrdinalIgnoreCase))
            return true;

        if (rel.Equals("Assets/Plugins", StringComparison.OrdinalIgnoreCase) ||
            rel.EndsWith("/Assets/Plugins", StringComparison.OrdinalIgnoreCase))
            return true;

        if (name.StartsWith("com.", StringComparison.OrdinalIgnoreCase))
        {
            var parentName = Path.GetFileName(Path.GetDirectoryName(fullDir));
            if (string.Equals(parentName, "Packages", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static IReadOnlyList<ParsedFile> ParseFiles(string rootPath, IReadOnlyCollection<string> files, bool isGenerated)
    {
        var parsed = new ConcurrentBag<ParsedFile>();

        Parallel.ForEach(files, file =>
        {
            var text = File.ReadAllText(file);
            var tree = CSharpSyntaxTree.ParseText(text, ParseOptions, path: file);
            var root = tree.GetCompilationUnitRoot();
            var rel = Path.GetRelativePath(rootPath, file).Replace('\\', '/');
            parsed.Add(new ParsedFile(file, rel, tree, root, isGenerated));
        });

        return parsed
            .OrderBy(f => f.RelativePath, StringComparer.Ordinal)
            .ToArray();
    }
}
