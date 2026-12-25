using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Framework.Analyzers;

// FWR003: one top-level type per file; X may share it with IX and XExtensions. FWR006: the file is named after its
// type (any of an allowed group: IX.cs, X.cs and XExtensions.cs all hold the same group).
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class TopLevelTypesAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.TopLevelTypes, Rules.FileName);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(Analyze);
    }

    private static void Analyze(SyntaxTreeAnalysisContext context)
    {
        if (ThirdParty.Is(context.Tree, context.Options))
            return;

        var declarations = TopLevelTypes.Of(context.Tree.GetRoot(context.CancellationToken));

        if (declarations.Count == 0)
            return;

        var entries = declarations
            .Select(declaration => (Namespace: TopLevelTypes.NamespaceOf(declaration), Name: TopLevelTypes.NameOf(declaration)))
            .Distinct()
            .ToList();
        var stem = TopLevelTypes.FileStem(context.Tree.FilePath);
        var main = MainEntry(entries, stem);
        var allowed = new HashSet<string> { main.Name, "I" + main.Name, main.Name + "Extensions" };

        foreach (var declaration in declarations)
        {
            var name = TopLevelTypes.NameOf(declaration);
            var ns = TopLevelTypes.NamespaceOf(declaration);

            if (ns == main.Namespace && allowed.Contains(name))
                continue;

            var location = TopLevelTypes.LocationOf(declaration);
            context.ReportDiagnostic(Diagnostic.Create(Rules.TopLevelTypes, location, name, main.Name));
        }

        if (stem.Length == 0 || entries.Any(entry => entry.Namespace == main.Namespace && entry.Name == stem))
            return;

        var mainDeclaration = declarations.First(declaration =>
            TopLevelTypes.NamespaceOf(declaration) == main.Namespace && TopLevelTypes.NameOf(declaration) == main.Name);
        var fileName = System.IO.Path.GetFileName(context.Tree.FilePath);
        context.ReportDiagnostic(Diagnostic.Create(
            Rules.FileName,
            TopLevelTypes.LocationOf(mainDeclaration),
            fileName,
            main.Name));
    }

    // The type the file is about: the one whose IX / XExtensions companions in the same namespace cover the most
    // names, the type the file is named after first.
    private static (string Namespace, string Name) MainEntry(List<(string Namespace, string Name)> entries, string stem)
    {
        var best = entries[0];
        var bestCovered = -1;

        foreach (var candidate in entries)
        {
            var covered = entries.Count(entry =>
                entry.Namespace == candidate.Namespace
                && (entry.Name == candidate.Name
                    || entry.Name == "I" + candidate.Name
                    || entry.Name == candidate.Name + "Extensions"));
            var isBetter = covered > bestCovered
                || (covered == bestCovered && candidate.Name == stem && best.Name != stem);

            if (isBetter)
            {
                best = candidate;
                bestCovered = covered;
            }
        }

        return best;
    }
}
