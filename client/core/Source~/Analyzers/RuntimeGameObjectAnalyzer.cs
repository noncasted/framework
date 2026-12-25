using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Framework.Analyzers;

// FWR013: runtime new GameObject(...), GameObject.Find*, Object.FindObject*, and Resources.Load* (P3).
// Active on client runtime assemblies only; skips Editor, Tests/Benchmarks, ThirdParty, and Backend.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RuntimeGameObjectAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.RuntimeGameObject);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            if (ClientRuntime.IsClientCompilation(start.Compilation) == false)
                return;

            if (ClientRuntime.IsEditorAssembly(start.Compilation.AssemblyName))
                return;

            var gameObject = start.Compilation.GetTypeByMetadataName("UnityEngine.GameObject");
            var unityObject = start.Compilation.GetTypeByMetadataName("UnityEngine.Object");
            var resources = start.Compilation.GetTypeByMetadataName("UnityEngine.Resources");

            if (gameObject == null && unityObject == null && resources == null)
                return;

            start.RegisterOperationAction(
                operation => AnalyzeObjectCreation(operation, gameObject),
                OperationKind.ObjectCreation);

            start.RegisterOperationAction(
                operation => AnalyzeInvocation(operation, gameObject, unityObject, resources),
                OperationKind.Invocation);
        });
    }

    private static void AnalyzeObjectCreation(OperationAnalysisContext context, INamedTypeSymbol? gameObject)
    {
        if (gameObject == null)
            return;

        if (ClientRuntime.IsClientRuntime(context.Operation.Syntax.SyntaxTree, context.Compilation, context.Options) == false)
            return;

        var creation = (IObjectCreationOperation)context.Operation;
        var type = creation.Type?.OriginalDefinition;

        if (type != null && SymbolEqualityComparer.Default.Equals(type, gameObject))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.RuntimeGameObject,
                creation.Syntax.GetLocation(),
                "new UnityEngine.GameObject"));
        }
    }

    private static void AnalyzeInvocation(
        OperationAnalysisContext context,
        INamedTypeSymbol? gameObject,
        INamedTypeSymbol? unityObject,
        INamedTypeSymbol? resources)
    {
        if (ClientRuntime.IsClientRuntime(context.Operation.Syntax.SyntaxTree, context.Compilation, context.Options) == false)
            return;

        var invocation = (IInvocationOperation)context.Operation;
        var method = invocation.TargetMethod.OriginalDefinition;
        var containingType = method.ContainingType?.OriginalDefinition;

        if (containingType == null)
            return;

        if (gameObject != null
            && SymbolEqualityComparer.Default.Equals(containingType, gameObject)
            && IsGameObjectFind(method.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.RuntimeGameObject,
                invocation.Syntax.GetLocation(),
                $"UnityEngine.GameObject.{method.Name}"));
            return;
        }

        if (unityObject != null
            && SymbolEqualityComparer.Default.Equals(containingType, unityObject)
            && IsUnityObjectFind(method.Name))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.RuntimeGameObject,
                invocation.Syntax.GetLocation(),
                $"UnityEngine.Object.{method.Name}"));
            return;
        }

        if (resources != null
            && SymbolEqualityComparer.Default.Equals(containingType, resources)
            && method.Name.StartsWith("Load", StringComparison.Ordinal))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Rules.RuntimeGameObject,
                invocation.Syntax.GetLocation(),
                $"UnityEngine.Resources.{method.Name}"));
        }
    }

    private static bool IsGameObjectFind(string name)
    {
        return name is "Find" or "FindWithTag" or "FindGameObjectWithTag" or "FindGameObjectsWithTag";
    }

    private static bool IsUnityObjectFind(string name)
    {
        return name.StartsWith("FindObject", StringComparison.Ordinal)
            || name == "FindFirstObjectByType"
            || name == "FindAnyObjectByType";
    }
}
