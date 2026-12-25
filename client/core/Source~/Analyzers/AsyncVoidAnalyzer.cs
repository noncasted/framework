using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Framework.Analyzers;

// FWR011: async void methods and local functions (ARCHITECTURE_PRINCIPLES.md P8). Exceptions from async void cannot
// be awaited by callers; only standard (object, EventArgs) event handlers are exempt.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AsyncVoidAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.AsyncVoid);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var eventArgs = start.Compilation.GetTypeByMetadataName("System.EventArgs");
            start.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeMethod(nodeContext, eventArgs),
                SyntaxKind.MethodDeclaration,
                SyntaxKind.LocalFunctionStatement);
        });
    }

    private static void AnalyzeMethod(SyntaxNodeAnalysisContext context, INamedTypeSymbol? eventArgs)
    {
        if (ThirdParty.Is(context.Node.SyntaxTree, context.Options))
            return;

        if (context.SemanticModel.GetDeclaredSymbol(context.Node, context.CancellationToken) is not IMethodSymbol method)
            return;

        if (method.IsAsync == false || method.ReturnsVoid == false)
            return;

        if (IsEventHandler(method, eventArgs))
            return;

        var location = context.Node switch
        {
            MethodDeclarationSyntax declaration => declaration.ReturnType.GetLocation(),
            LocalFunctionStatementSyntax local => local.ReturnType.GetLocation(),
            _ => context.Node.GetLocation()
        };

        context.ReportDiagnostic(Diagnostic.Create(Rules.AsyncVoid, location, method.Name));
    }

    private static bool IsEventHandler(IMethodSymbol method, INamedTypeSymbol? eventArgs)
    {
        if (eventArgs == null || method.Parameters.Length != 2)
            return false;

        if (method.Parameters[0].Type.SpecialType != SpecialType.System_Object)
            return false;

        for (var current = method.Parameters[1].Type; current != null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, eventArgs))
                return true;
        }

        return false;
    }
}
