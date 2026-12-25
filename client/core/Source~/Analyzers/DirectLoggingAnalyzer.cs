using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Framework.Analyzers;

// FWR012: direct UnityEngine.Debug.Log* or System.Console.Write* calls outside logging sinks (LOGGING.md).
// Active on runtime and editor code; skips tests, benchmarks, and third-party code.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DirectLoggingAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.DirectLogging);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var unityDebug = start.Compilation.GetTypeByMetadataName("UnityEngine.Debug");
            var systemConsole = start.Compilation.GetTypeByMetadataName("System.Console");

            if (unityDebug == null && systemConsole == null)
                return;

            var assemblyName = start.Compilation.AssemblyName;
            start.RegisterOperationAction(
                operation => AnalyzeInvocation(operation, unityDebug, systemConsole, assemblyName),
                OperationKind.Invocation);
        });
    }

    private static void AnalyzeInvocation(
        OperationAnalysisContext context,
        INamedTypeSymbol? unityDebug,
        INamedTypeSymbol? systemConsole,
        string? assemblyName)
    {
        var tree = context.Operation.Syntax.SyntaxTree;

        if (ThirdParty.Is(tree, context.Options) || CodeKind.IsTestOrBenchmark(tree, assemblyName, context.Options))
            return;

        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod.OriginalDefinition;
        var containingType = method.ContainingType?.OriginalDefinition;

        if (containingType == null)
            return;

        if (unityDebug != null
            && SymbolEqualityComparer.Default.Equals(containingType, unityDebug)
            && IsUnityDebugLogMethod(method.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.DirectLogging,
                invocation.Syntax.GetLocation(),
                $"UnityEngine.Debug.{method.Name}"));
            return;
        }

        if (systemConsole != null
            && SymbolEqualityComparer.Default.Equals(containingType, systemConsole)
            && (method.Name == "Write" || method.Name == "WriteLine"))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.DirectLogging,
                invocation.Syntax.GetLocation(),
                $"System.Console.{method.Name}"));
        }
    }

    private static bool IsUnityDebugLogMethod(string name)
    {
        return name is "Log"
            or "LogWarning"
            or "LogError"
            or "LogException"
            or "LogFormat"
            or "LogWarningFormat"
            or "LogErrorFormat"
            or "LogAssertion"
            or "LogAssertionFormat";
    }
}
