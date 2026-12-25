using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Framework.Analyzers;

// FWR014: System.AppDomain event subscriptions (+=) in client assemblies leak across Unity 7 AssemblyLoadContext
// reloads (CLIENT_CORE.md). Active on client code; skips Tests/Benchmarks, ThirdParty, and Backend.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class AppDomainEventAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.AppDomainEvent);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (ClientRuntime.IsClientCompilation(start.Compilation) == false)
                return;

            var appDomain = start.Compilation.GetTypeByMetadataName("System.AppDomain");

            if (appDomain == null)
                return;

            start.RegisterOperationAction(
                operation => AnalyzeEventAssignment(operation, appDomain),
                OperationKind.EventAssignment);
        });
    }

    private static void AnalyzeEventAssignment(OperationAnalysisContext context, INamedTypeSymbol appDomain)
    {
        if (ClientRuntime.IsClientCode(context.Operation.Syntax.SyntaxTree, context.Compilation, context.Options) == false)
            return;

        var assignment = (IEventAssignmentOperation)context.Operation;

        if (assignment.Adds == false)
            return;

        if (assignment.EventReference is not IEventReferenceOperation eventRef)
            return;

        var containingType = eventRef.Event.ContainingType?.OriginalDefinition;

        if (containingType == null || SymbolEqualityComparer.Default.Equals(containingType, appDomain) == false)
            return;

        context.ReportDiagnostic(Diagnostic.Create(
            Rules.AppDomainEvent,
            assignment.Syntax.GetLocation(),
            eventRef.Event.Name));
    }
}
