using Framework.Inspect.Output;
using Framework.Inspect.Workspace;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Inspect.Commands;

public static class SymbolsCommand
{
    public sealed record SymbolEntry(
        string Name,
        string Kind,
        string? Container,
        string Namespace,
        string File,
        int Line);

    public sealed record AuditFinding(
        string Rule,
        string Symbol,
        string File,
        int Line);

    public sealed record SymbolsResult(IReadOnlyList<SymbolEntry> Symbols);

    public sealed record AuditResult(IReadOnlyList<AuditFinding> Findings);

    private static readonly HashSet<string> OwnershipSymbols = new(StringComparer.Ordinal)
    {
        "IsLocal",
        "IsHost",
        "IsOwner"
    };

    public static void Execute(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        string? query,
        string? kind,
        string? audit,
        string format,
        TextWriter writer)
    {
        if (audit is not null)
        {
            RunAudit(files, audit, format, writer);
            return;
        }

        RunLookup(files, query, kind, format, writer);
    }

    private static void RunLookup(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        string? query,
        string? kind,
        string format,
        TextWriter writer)
    {
        var symbols = new List<SymbolEntry>();

        foreach (var file in files)
        {
            foreach (var node in file.Root.DescendantNodes())
            {
                var entry = node switch
                {
                    ClassDeclarationSyntax c => CreateTypeEntry(c.Identifier.Text, "class", c, file.RelativePath),
                    RecordDeclarationSyntax r => CreateTypeEntry(r.Identifier.Text, r.ClassOrStructKeyword.Text == "struct" ? "struct" : "class", r, file.RelativePath),
                    InterfaceDeclarationSyntax i => CreateTypeEntry(i.Identifier.Text, "interface", i, file.RelativePath),
                    StructDeclarationSyntax s => CreateTypeEntry(s.Identifier.Text, "struct", s, file.RelativePath),
                    EnumDeclarationSyntax e => CreateTypeEntry(e.Identifier.Text, "enum", e, file.RelativePath),
                    MethodDeclarationSyntax m => CreateMethodEntry(m, file.RelativePath),
                    _ => null
                };

                if (entry is null)
                    continue;

                if (kind is not null && !entry.Kind.Equals(kind, StringComparison.Ordinal))
                    continue;

                if (query is not null && !entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                symbols.Add(entry);
            }
        }

        var ordered = symbols
            .OrderBy(s => s.File, StringComparer.Ordinal)
            .ThenBy(s => s.Line)
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToArray();

        var result = new SymbolsResult(ordered);

        if (format == "md")
            WriteSymbolsMarkdown(writer, result);
        else
            JsonWriter.Write(writer, result);
    }

    private static void RunAudit(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        string auditMode,
        string format,
        TextWriter writer)
    {
        var checkAddComponent = auditMode is "add-component" or "all";
        var checkIsLocal = auditMode is "is-local" or "all";
        var checkSwitch = auditMode is "switch" or "all";

        var findings = new List<AuditFinding>();

        foreach (var file in files)
        {
            if (checkAddComponent)
                CollectAddComponentFindings(file, findings);

            if (checkIsLocal)
                CollectOwnershipFindings(file, findings);

            if (checkSwitch)
                CollectSwitchFindings(file, findings);
        }

        var ordered = findings
            .OrderBy(f => f.File, StringComparer.Ordinal)
            .ThenBy(f => f.Line)
            .ThenBy(f => f.Rule, StringComparer.Ordinal)
            .ToArray();

        var result = new AuditResult(ordered);

        if (format == "md")
            WriteAuditMarkdown(writer, result);
        else
            JsonWriter.Write(writer, result);
    }

    private static void CollectAddComponentFindings(SolutionLoader.ParsedFile file, List<AuditFinding> findings)
    {
        foreach (var inv in file.Root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = inv.Expression switch
            {
                MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
                GenericNameSyntax g => g.Identifier.Text,
                IdentifierNameSyntax id => id.Identifier.Text,
                _ => null
            };

            if (name is "AddComponent")
            {
                findings.Add(new AuditFinding(
                    "add-component",
                    inv.Expression.ToString(),
                    file.RelativePath,
                    ManifestReader.GetLineNumber(inv)));
            }
        }
    }

    private static void CollectOwnershipFindings(SolutionLoader.ParsedFile file, List<AuditFinding> findings)
    {
        foreach (var id in file.Root.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (!OwnershipSymbols.Contains(id.Identifier.Text))
                continue;

            var inBranchCondition = id.Ancestors().Any(a => a switch
            {
                IfStatementSyntax ifStmt => ifStmt.Condition.Span.Contains(id.Span),
                ConditionalExpressionSyntax condExpr => condExpr.Condition.Span.Contains(id.Span),
                SwitchStatementSyntax swStmt => swStmt.Expression.Span.Contains(id.Span),
                SwitchExpressionSyntax swExpr => swExpr.GoverningExpression.Span.Contains(id.Span),
                _ => false
            });
            if (!inBranchCondition)
                continue;

            findings.Add(new AuditFinding(
                "is-local",
                id.Identifier.Text,
                file.RelativePath,
                ManifestReader.GetLineNumber(id)));
        }
    }

    private static void CollectSwitchFindings(SolutionLoader.ParsedFile file, List<AuditFinding> findings)
    {
        foreach (var sw in file.Root.DescendantNodes().OfType<SwitchStatementSyntax>())
        {
            findings.Add(new AuditFinding(
                "switch",
                $"switch ({sw.Expression})",
                file.RelativePath,
                ManifestReader.GetLineNumber(sw)));
        }

        foreach (var swExpr in file.Root.DescendantNodes().OfType<SwitchExpressionSyntax>())
        {
            findings.Add(new AuditFinding(
                "switch",
                $"{swExpr.GoverningExpression} switch",
                file.RelativePath,
                ManifestReader.GetLineNumber(swExpr)));
        }
    }

    private static SymbolEntry CreateTypeEntry(string name, string kind, SyntaxNode node, string file)
    {
        var parentType = node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
        return new SymbolEntry(name, kind, parentType, ManifestReader.GetNamespace(node), file, ManifestReader.GetLineNumber(node));
    }

    private static SymbolEntry CreateMethodEntry(MethodDeclarationSyntax method, string file)
    {
        var parentType = method.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.Text;
        return new SymbolEntry(
            method.Identifier.Text,
            "method",
            parentType,
            ManifestReader.GetNamespace(method),
            file,
            ManifestReader.GetLineNumber(method));
    }

    private static void WriteSymbolsMarkdown(TextWriter writer, SymbolsResult result)
    {
        MarkdownWriter.WriteHeading(writer, "Symbols");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "Name", "Kind", "Container", "Namespace", "Location" },
            result.Symbols.Select(s => (IReadOnlyList<string>)new[]
            {
                s.Name,
                s.Kind,
                s.Container ?? "-",
                s.Namespace,
                $"{s.File}:{s.Line}"
            }).ToArray());
    }

    private static void WriteAuditMarkdown(TextWriter writer, AuditResult result)
    {
        MarkdownWriter.WriteHeading(writer, "Audit Findings");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "Rule", "Symbol", "Location" },
            result.Findings.Select(f => (IReadOnlyList<string>)new[]
            {
                f.Rule,
                f.Symbol,
                $"{f.File}:{f.Line}"
            }).ToArray());
    }
}
