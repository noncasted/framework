using System;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Framework.Analyzers;

// FWR007 / FWR008 / FWR009: symbol-based WebGL compatibility analyzer for unsupported .NET threading, networking,
// and blocking-wait APIs in WebGL player builds.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed partial class WebGlCompatibilityAnalyzer : DiagnosticAnalyzer
{
    public const string Option = "framework_rules.webgl_compat";

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
        Rules.WebGlThreading,
        Rules.WebGlNetworking,
        Rules.WebGlBlockingWait);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var assemblyName = start.Compilation.AssemblyName;

            if (assemblyName != null && IsEditorAssembly(assemblyName))
                return;

            var symbols = WellKnownSymbols.Create(start.Compilation);

            start.RegisterOperationAction(
                operation => AnalyzeInvocation(operation, symbols, assemblyName),
                OperationKind.Invocation);

            start.RegisterOperationAction(
                operation => AnalyzeMethodReference(operation, symbols, assemblyName),
                OperationKind.MethodReference);

            start.RegisterOperationAction(
                operation => AnalyzeObjectCreation(operation, symbols, assemblyName),
                OperationKind.ObjectCreation);

            start.RegisterOperationAction(
                operation => AnalyzePropertyReference(operation, symbols, assemblyName),
                OperationKind.PropertyReference);
        });
    }

    private static bool ShouldAnalyze(OperationAnalysisContext context, string? assemblyName)
    {
        var tree = context.Operation.Syntax.SyntaxTree;

        if (ThirdParty.Is(tree, context.Options))
            return false;

        if (CodeKind.IsTestOrBenchmark(tree, assemblyName, context.Options))
            return false;

        if (IsEditorPath(tree.FilePath))
            return false;

        var config = context.Options.AnalyzerConfigOptionsProvider.GetOptions(tree);

        if (config.TryGetValue(Option, out var mode))
        {
            switch (mode)
            {
                case "true":
                    return true;
                case "false":
                    return false;
                case "auto":
                    break;
                default:
                    throw new InvalidOperationException($"{Option} = '{mode}' must be true, false, or auto");
            }
        }

        if (tree.Options is not CSharpParseOptions parseOptions)
            return false;

        var hasWebGl = parseOptions.PreprocessorSymbolNames.Contains("UNITY_WEBGL");
        var hasEditor = parseOptions.PreprocessorSymbolNames.Contains("UNITY_EDITOR");

        return hasWebGl && !hasEditor;
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, WellKnownSymbols symbols, string? assemblyName)
    {
        if (ShouldAnalyze(context, assemblyName) == false)
            return;

        var invocation = (IInvocationOperation)context.Operation;
        CheckMethod(context, invocation.TargetMethod, invocation.Instance?.Type, invocation.Syntax.GetLocation(), symbols);
    }

    private static void AnalyzeMethodReference(OperationAnalysisContext context, WellKnownSymbols symbols, string? assemblyName)
    {
        if (ShouldAnalyze(context, assemblyName) == false || IsInsideNameOf(context.Operation))
            return;

        var methodRef = (IMethodReferenceOperation)context.Operation;
        CheckMethod(context, methodRef.Method, methodRef.Instance?.Type, methodRef.Syntax.GetLocation(), symbols);
    }

    private static void AnalyzeObjectCreation(OperationAnalysisContext context, WellKnownSymbols s, string? assemblyName)
    {
        if (ShouldAnalyze(context, assemblyName) == false)
            return;

        var creation = (IObjectCreationOperation)context.Operation;
        var type = creation.Type?.OriginalDefinition;

        if (type == null)
            return;

        var location = creation.Syntax.GetLocation();

        // FWR007: Threading / Timers
        if (SymbolEquals(type, s.Thread))
        {
            Report(context, Rules.WebGlThreading, location, "new System.Threading.Thread",
                "managed threads are not supported on WebGL");
            return;
        }

        if (SymbolEquals(type, s.Timer))
        {
            Report(context, Rules.WebGlThreading, location, "new System.Threading.Timer",
                "System.Threading.Timer relies on ThreadPool and cannot fire on WebGL");
            return;
        }

        if (SymbolEquals(type, s.CancellationTokenSource) && creation.Constructor != null && creation.Constructor.Parameters.Length > 0)
        {
            Report(context, Rules.WebGlThreading, location, "new System.Threading.CancellationTokenSource(timeout)",
                "timeout constructor relies on System.Threading.Timer; use parameterless CancellationTokenSource with UniTask timeout");
            return;
        }

        // FWR008: Networking / HTTP
        if (SymbolEquals(type, s.HttpClient))
        {
            Report(context, Rules.WebGlNetworking, location, "new System.Net.Http.HttpClient",
                "default handler hangs on WebGL; use UnityWebRequest");
            return;
        }

        if (SymbolEquals(type, s.HttpClientHandler))
        {
            Report(context, Rules.WebGlNetworking, location, "new System.Net.Http.HttpClientHandler",
                "unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (SymbolEquals(type, s.SocketsHttpHandler))
        {
            Report(context, Rules.WebGlNetworking, location, "new System.Net.Http.SocketsHttpHandler",
                "uses raw sockets unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (SymbolEquals(type, s.WebClient))
        {
            Report(context, Rules.WebGlNetworking, location, "new System.Net.WebClient",
                "unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (SymbolEquals(type, s.Socket)
            || SymbolEquals(type, s.TcpClient)
            || SymbolEquals(type, s.TcpListener)
            || SymbolEquals(type, s.UdpClient)
            || SymbolEquals(type, s.NetworkStream))
        {
            Report(context, Rules.WebGlNetworking, location, $"new {type.ToDisplayString()}",
                "raw POSIX sockets are unavailable in browser sandboxes");
            return;
        }

        if (SymbolEquals(type, s.ClientWebSocket))
        {
            Report(context, Rules.WebGlNetworking, location, "new System.Net.WebSockets.ClientWebSocket",
                "use framework JsWebSocket on WebGL");
        }
    }

    private static void AnalyzePropertyReference(OperationAnalysisContext context, WellKnownSymbols s, string? assemblyName)
    {
        if (ShouldAnalyze(context, assemblyName) == false || IsInsideNameOf(context.Operation))
            return;

        var propRef = (IPropertyReferenceOperation)context.Operation;
        var prop = propRef.Property.OriginalDefinition;
        var containingType = prop.ContainingType?.OriginalDefinition;

        if (SymbolEquals(containingType, s.TaskOfT) && prop.Name == "Result")
        {
            Report(context, Rules.WebGlBlockingWait, propRef.Syntax.GetLocation(), "System.Threading.Tasks.Task<T>.Result",
                "await the task instead of blocking on .Result");
            return;
        }

        if (SymbolEquals(containingType, s.ValueTaskOfT) && prop.Name == "Result")
        {
            Report(context, Rules.WebGlBlockingWait, propRef.Syntax.GetLocation(), "System.Threading.Tasks.ValueTask<T>.Result",
                "await the task instead of blocking on .Result");
        }
    }

    private static bool IsInsideNameOf(IOperation operation)
    {
        for (var current = operation.Parent; current != null; current = current.Parent)
        {
            if (current is INameOfOperation)
                return true;
        }

        return false;
    }

    private static void Report(OperationAnalysisContext context, DiagnosticDescriptor descriptor, Location location, string api, string guidance)
    {
        context.ReportDiagnostic(Diagnostic.Create(descriptor, location, api, guidance));
    }

    private static bool SymbolEquals(ISymbol? a, ISymbol? b)
    {
        return a != null && b != null && SymbolEqualityComparer.Default.Equals(a, b);
    }

    private static bool InheritsFromOrEquals(ITypeSymbol type, INamedTypeSymbol target)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, target))
                return true;
        }

        return false;
    }

    private static bool IsEditorAssembly(string assemblyName)
    {
        var name = assemblyName.ToLowerInvariant();
        return name == "editor"
            || name.EndsWith(".editor", StringComparison.Ordinal)
            || name.EndsWith("-editor", StringComparison.Ordinal)
            || name.Contains(".editor.");
    }

    private static bool IsEditorPath(string path)
    {
        var segments = path.Replace('\\', '/').Split('/');

        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (segments[i].Equals("editor", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
