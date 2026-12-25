using Framework.Inspect.Output;
using Framework.Inspect.Workspace;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Inspect.Commands;

public static class ScopesCommand
{
    public sealed record ScopeEntry(
        string Name,
        string Kind,
        string File,
        int Line,
        IReadOnlyList<string> Registrations,
        IReadOnlyList<string> Dependencies);

    public sealed record ScopesResult(
        IReadOnlyList<ScopeEntry> Scopes,
        IReadOnlyList<ManifestReader.ManifestEntry> Manifests);

    private static readonly HashSet<string> ScopeBaseTypes = new(StringComparer.Ordinal)
    {
        "IScopeSetup",
        "ScopeSetup",
        "ISceneService",
        "IScopeBuilder",
        "ScopeBuilder"
    };

    public static void Execute(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        IReadOnlyList<SolutionLoader.ParsedFile> generatedFiles,
        string format,
        TextWriter writer)
    {
        var scopes = new List<ScopeEntry>();

        foreach (var ext in ManifestReader.ReadBuilderExtensions(files, "IScopeBuilder"))
        {
            var kind = ext.IsExtensionBlock ? "scope-extension-block" : "scope-extension";
            scopes.Add(new ScopeEntry(
                $"{ext.ContainerType}.{ext.MethodName}",
                kind,
                ext.File,
                ext.Line,
                ext.Registrations,
                ext.Dependencies));
        }

        foreach (var file in files)
        {
            foreach (var typeDecl in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var bases = ManifestReader.GetBaseTypeNames(typeDecl);
                var matchesBase = bases.Any(ScopeBaseTypes.Contains);
                var hasBuilderMethod = typeDecl.Members
                    .OfType<MethodDeclarationSyntax>()
                    .Any(m => m.ParameterList.Parameters.Any(p =>
                        !p.Modifiers.Any(mod => mod.Text == "this") &&
                        ManifestReader.MatchesTypeName(p.Type?.ToString(), "IScopeBuilder")));

                if (!matchesBase && !hasBuilderMethod)
                    continue;

                var kind = matchesBase ? "scope-setup" : "scope-root";
                scopes.Add(new ScopeEntry(
                    typeDecl.Identifier.Text,
                    kind,
                    file.RelativePath,
                    ManifestReader.GetLineNumber(typeDecl),
                    ManifestReader.ExtractRegistrations(typeDecl),
                    ManifestReader.ExtractDependencies(typeDecl)));
            }
        }

        var allForManifest = files.Concat(generatedFiles).ToArray();
        var manifests = ManifestReader.ReadManifests(allForManifest);

        var ordered = scopes
            .OrderBy(s => s.File, StringComparer.Ordinal)
            .ThenBy(s => s.Line)
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToArray();

        var result = new ScopesResult(ordered, manifests);

        if (format == "md")
            WriteMarkdown(writer, result);
        else
            JsonWriter.Write(writer, result);
    }

    private static void WriteMarkdown(TextWriter writer, ScopesResult result)
    {
        MarkdownWriter.WriteHeading(writer, "Scopes");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "Name", "Kind", "Location", "Registrations", "Dependencies" },
            result.Scopes.Select(s => (IReadOnlyList<string>)new[]
            {
                s.Name,
                s.Kind,
                $"{s.File}:{s.Line}",
                string.Join(", ", s.Registrations),
                string.Join(", ", s.Dependencies)
            }).ToArray());

        if (result.Manifests.Count > 0)
        {
            MarkdownWriter.WriteHeading(writer, "Manifests");
            MarkdownWriter.WriteTable(
                writer,
                new[] { "Name", "Kind", "Location", "Registrations" },
                result.Manifests.Select(m => (IReadOnlyList<string>)new[]
                {
                    m.Name,
                    m.Kind,
                    $"{m.File}:{m.Line}",
                    string.Join(", ", m.Registrations)
                }).ToArray());
        }
    }
}
