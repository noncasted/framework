using Framework.Inspect.Output;
using Framework.Inspect.Workspace;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Inspect.Commands;

public static class NetworkCommand
{
    public sealed record MessageEntry(
        string Name,
        string Kind,
        string File,
        int Line,
        IReadOnlyList<string> BaseTypes);

    public sealed record UnionEntry(
        string BaseType,
        string Tag,
        string TargetType,
        string File,
        int Line);

    public sealed record PropertyEntry(
        string ContainerType,
        string MemberName,
        string PropertyType,
        string File,
        int Line);

    public sealed record ExplicitIdEntry(
        string ContainerType,
        string FieldName,
        string? Initializer,
        string File,
        int Line);

    public sealed record NetworkResult(
        IReadOnlyList<MessageEntry> Messages,
        IReadOnlyList<UnionEntry> Unions,
        IReadOnlyList<PropertyEntry> Properties,
        IReadOnlyList<ExplicitIdEntry> ExplicitIds);

    public static void Execute(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        string format,
        TextWriter writer)
    {
        var messages = new List<MessageEntry>();
        var unions = new List<UnionEntry>();
        var properties = new List<PropertyEntry>();
        var explicitIds = new List<ExplicitIdEntry>();

        foreach (var file in files)
        {
            foreach (var typeDecl in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                InspectType(typeDecl, file.RelativePath, messages, unions, properties, explicitIds);
            }
        }

        var result = new NetworkResult(
            messages.OrderBy(m => m.File, StringComparer.Ordinal).ThenBy(m => m.Line).ToArray(),
            unions.OrderBy(u => u.File, StringComparer.Ordinal).ThenBy(u => u.Line).ToArray(),
            properties.OrderBy(p => p.File, StringComparer.Ordinal).ThenBy(p => p.Line).ToArray(),
            explicitIds.OrderBy(e => e.File, StringComparer.Ordinal).ThenBy(e => e.Line).ToArray());

        if (format == "md")
            WriteMarkdown(writer, result);
        else
            JsonWriter.Write(writer, result);
    }

    private static void InspectType(
        TypeDeclarationSyntax typeDecl,
        string relativePath,
        List<MessageEntry> messages,
        List<UnionEntry> unions,
        List<PropertyEntry> properties,
        List<ExplicitIdEntry> explicitIds)
    {
        var name = typeDecl.Identifier.Text;
        var bases = ManifestReader.GetBaseTypeNames(typeDecl);
        var attrs = typeDecl.AttributeLists.SelectMany(a => a.Attributes).ToArray();

        var isMemoryPackable = attrs.Any(a => IsAttribute(a, "MemoryPackable"));
        var isMessageName = name.StartsWith("OneWayMessage", StringComparison.Ordinal) ||
                            name.StartsWith("ResponseMessage", StringComparison.Ordinal) ||
                            name.StartsWith("RequestMessage", StringComparison.Ordinal) ||
                            bases.Any(b => b.StartsWith("OneWayMessage", StringComparison.Ordinal) ||
                                           b.StartsWith("ResponseMessage", StringComparison.Ordinal) ||
                                           b.StartsWith("RequestMessage", StringComparison.Ordinal) ||
                                           b.Equals("IMessageFromClient", StringComparison.Ordinal) ||
                                           b.Equals("IMessageFromServer", StringComparison.Ordinal));

        if (isMemoryPackable || isMessageName)
        {
            var kind = isMessageName ? "message" : "memorypackable";
            messages.Add(new MessageEntry(name, kind, relativePath, ManifestReader.GetLineNumber(typeDecl), bases));
        }

        foreach (var attr in attrs)
        {
            if (!IsAttribute(attr, "MemoryPackUnion"))
                continue;

            var args = attr.ArgumentList?.Arguments;
            if (args is null || args.Value.Count < 2)
                continue;

            var tag = args.Value[0].Expression.ToString();
            var target = ExtractTypeOf(args.Value[1].Expression);
            unions.Add(new UnionEntry(name, tag, target, relativePath, ManifestReader.GetLineNumber(attr)));
        }

        foreach (var field in typeDecl.Members.OfType<FieldDeclarationSyntax>())
        {
            var fieldType = field.Declaration.Type.ToString();
            var isNetProp = ManifestReader.SimpleName(fieldType)
                .StartsWith("NetworkProperty", StringComparison.Ordinal);

            foreach (var variable in field.Declaration.Variables)
            {
                var varName = variable.Identifier.Text;
                if (isNetProp)
                {
                    properties.Add(new PropertyEntry(
                        name,
                        varName,
                        fieldType,
                        relativePath,
                        ManifestReader.GetLineNumber(variable)));
                }

                if (varName.Equals("_id", StringComparison.Ordinal))
                {
                    explicitIds.Add(new ExplicitIdEntry(
                        name,
                        varName,
                        variable.Initializer?.Value.ToString(),
                        relativePath,
                        ManifestReader.GetLineNumber(variable)));
                }
            }
        }

        foreach (var prop in typeDecl.Members.OfType<PropertyDeclarationSyntax>())
        {
            var propType = prop.Type.ToString();
            if (ManifestReader.SimpleName(propType)
                .StartsWith("NetworkProperty", StringComparison.Ordinal))
            {
                properties.Add(new PropertyEntry(
                    name,
                    prop.Identifier.Text,
                    propType,
                    relativePath,
                    ManifestReader.GetLineNumber(prop)));
            }
        }
    }

    private static bool IsAttribute(AttributeSyntax attr, string expected)
    {
        var simple = ManifestReader.SimpleName(attr.Name.ToString());
        return simple.Equals(expected, StringComparison.Ordinal) ||
               simple.Equals($"{expected}Attribute", StringComparison.Ordinal);
    }

    private static string ExtractTypeOf(ExpressionSyntax expr)
    {
        return expr is TypeOfExpressionSyntax typeOfExpr
            ? typeOfExpr.Type.ToString()
            : expr.ToString();
    }

    private static void WriteMarkdown(TextWriter writer, NetworkResult result)
    {
        MarkdownWriter.WriteHeading(writer, "Network Messages");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "Name", "Kind", "Bases", "Location" },
            result.Messages.Select(m => (IReadOnlyList<string>)new[]
            {
                m.Name,
                m.Kind,
                string.Join(", ", m.BaseTypes),
                $"{m.File}:{m.Line}"
            }).ToArray());

        MarkdownWriter.WriteHeading(writer, "MemoryPack Unions");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "Base", "Tag", "Target", "Location" },
            result.Unions.Select(u => (IReadOnlyList<string>)new[]
            {
                u.BaseType,
                u.Tag,
                u.TargetType,
                $"{u.File}:{u.Line}"
            }).ToArray());

        if (result.Properties.Count > 0)
        {
            MarkdownWriter.WriteHeading(writer, "Network Properties");
            MarkdownWriter.WriteTable(
                writer,
                new[] { "Type", "Member", "PropertyType", "Location" },
                result.Properties.Select(p => (IReadOnlyList<string>)new[]
                {
                    p.ContainerType,
                    p.MemberName,
                    p.PropertyType,
                    $"{p.File}:{p.Line}"
                }).ToArray());
        }

        if (result.ExplicitIds.Count > 0)
        {
            MarkdownWriter.WriteHeading(writer, "Explicit Network IDs");
            MarkdownWriter.WriteTable(
                writer,
                new[] { "Type", "Field", "Initializer", "Location" },
                result.ExplicitIds.Select(e => (IReadOnlyList<string>)new[]
                {
                    e.ContainerType,
                    e.FieldName,
                    e.Initializer ?? "-",
                    $"{e.File}:{e.Line}"
                }).ToArray());
        }
    }
}
