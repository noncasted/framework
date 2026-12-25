using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Framework.Analyzers;

// FWR010: empty catch block (ARCHITECTURE_PRINCIPLES.md P8). Swallowing exceptions hides failures; only
// OperationCanceledException (and derived types such as TaskCanceledException) may be caught with an empty body.
// Skips tests, benchmarks, third-party, and generated code.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EmptyCatchAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.EmptyCatch);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var operationCanceled = start.Compilation.GetTypeByMetadataName("System.OperationCanceledException");
            var assemblyName = start.Compilation.AssemblyName;
            start.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeCatch(nodeContext, operationCanceled, assemblyName),
                SyntaxKind.CatchClause);
        });
    }

    private static void AnalyzeCatch(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol? operationCanceled,
        string? assemblyName)
    {
        var tree = context.Node.SyntaxTree;

        if (ThirdParty.Is(tree, context.Options) || CodeKind.IsTestOrBenchmark(tree, assemblyName, context.Options))
            return;

        var catchClause = (CatchClauseSyntax)context.Node;

        if (catchClause.Block.Statements.Count > 0)
            return;

        if (catchClause.Declaration != null && operationCanceled != null)
        {
            var caughtType = context.SemanticModel.GetTypeInfo(catchClause.Declaration.Type, context.CancellationToken).Type;

            if (caughtType != null && IsOrDerivesFrom(caughtType, operationCanceled))
                return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Rules.EmptyCatch, catchClause.CatchKeyword.GetLocation()));
    }

    private static bool IsOrDerivesFrom(ITypeSymbol type, INamedTypeSymbol target)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, target))
                return true;
        }

        return false;
    }
}
