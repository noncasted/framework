using Framework.Inspect.Output;
using Framework.Inspect.Workspace;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Inspect.Commands;

public static class EntitiesCommand
{
    public sealed record EntityEntry(
        string Name,
        string Kind,
        string? Variant,
        string File,
        int Line,
        IReadOnlyList<string> Components);

    public sealed record EntitiesResult(
        IReadOnlyList<EntityEntry> Entities,
        IReadOnlyList<ManifestReader.BuilderExtensionEntry> Extensions);

    private static readonly Dictionary<string, string> EntityBaseKinds = new(StringComparer.Ordinal)
    {
        ["ScopeEntityView"] = "entity-view",
        ["IScopeEntityView"] = "entity-view",
        ["IEntityComponent"] = "entity-component",
        ["IEntityScopeLoader"] = "entity-loader",
        ["EntityScopeLoader"] = "entity-loader",
        ["IEntityBuilder"] = "entity-builder",
        ["EntityBuilder"] = "entity-builder"
    };

    public static void Execute(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        string format,
        TextWriter writer)
    {
        var entities = new List<EntityEntry>();
        var extensions = ManifestReader.ReadBuilderExtensions(files, "IEntityBuilder");

        foreach (var file in files)
        {
            foreach (var typeDecl in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var name = typeDecl.Identifier.Text;
                var bases = ManifestReader.GetBaseTypeNames(typeDecl);
                var matchedKind = FindBaseKind(bases);
                var variant = DetectVariant(name, bases);

                var takesEntityBuilder = typeDecl.Members
                    .OfType<MethodDeclarationSyntax>()
                    .Any(m => m.ParameterList.Parameters.Any(p =>
                        !p.Modifiers.Any(mod => mod.Text == "this") &&
                        ManifestReader.MatchesTypeName(p.Type?.ToString(), "IEntityBuilder")));

                if (matchedKind is null && !takesEntityBuilder && variant is null)
                    continue;

                var kind = matchedKind ?? (takesEntityBuilder ? "entity-root" : "entity-variant");
                var components = ManifestReader.ExtractRegistrations(typeDecl);

                entities.Add(new EntityEntry(
                    name,
                    kind,
                    variant,
                    file.RelativePath,
                    ManifestReader.GetLineNumber(typeDecl),
                    components));
            }
        }

        var ordered = entities
            .OrderBy(e => e.File, StringComparer.Ordinal)
            .ThenBy(e => e.Line)
            .ThenBy(e => e.Name, StringComparer.Ordinal)
            .ToArray();

        var result = new EntitiesResult(ordered, extensions);

        if (format == "md")
            WriteMarkdown(writer, result);
        else
            JsonWriter.Write(writer, result);
    }

    private static string? FindBaseKind(IReadOnlyList<string> bases)
    {
        foreach (var baseName in bases)
        {
            if (EntityBaseKinds.TryGetValue(baseName, out var kind))
                return kind;
        }

        return null;
    }

    private static string? DetectVariant(string name, IReadOnlyList<string> bases)
    {
        if (IsLocalName(name) || bases.Any(IsLocalName))
            return "local";

        if (IsRemoteName(name) || bases.Any(IsRemoteName))
            return "remote";

        return null;
    }

    private static bool IsLocalName(string name)
    {
        return (name.StartsWith("ILocal", StringComparison.Ordinal) && name.Length > 6 && char.IsUpper(name[6])) ||
               (name.StartsWith("Local", StringComparison.Ordinal) && name.Length > 5 && char.IsUpper(name[5]));
    }

    private static bool IsRemoteName(string name)
    {
        return (name.StartsWith("IRemote", StringComparison.Ordinal) && name.Length > 7 && char.IsUpper(name[7])) ||
               (name.StartsWith("Remote", StringComparison.Ordinal) && name.Length > 6 && char.IsUpper(name[6]));
    }

    private static void WriteMarkdown(TextWriter writer, EntitiesResult result)
    {
        MarkdownWriter.WriteHeading(writer, "Entities");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "Name", "Kind", "Variant", "Location", "Components" },
            result.Entities.Select(e => (IReadOnlyList<string>)new[]
            {
                e.Name,
                e.Kind,
                e.Variant ?? "-",
                $"{e.File}:{e.Line}",
                string.Join(", ", e.Components)
            }).ToArray());

        if (result.Extensions.Count > 0)
        {
            MarkdownWriter.WriteHeading(writer, "Entity Builder Extensions");
            MarkdownWriter.WriteTable(
                writer,
                new[] { "Extension", "Block", "Location", "Registrations" },
                result.Extensions.Select(e => (IReadOnlyList<string>)new[]
                {
                    $"{e.ContainerType}.{e.MethodName}",
                    e.IsExtensionBlock ? "yes" : "no",
                    $"{e.File}:{e.Line}",
                    string.Join(", ", e.Registrations)
                }).ToArray());
        }
    }
}
