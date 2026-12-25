using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Framework.Analyzers;

// FWR015: ContainsKey(key) followed by dict[key] read inside the guarded branch (CODE_STYLE_FULL.md).
// Suggests TryGetValue(key, out var value) to avoid a redundant hash lookup.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DoubleDictionaryLookupAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Rules.DoubleDictionaryLookup);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var iDictionary = start.Compilation.GetTypeByMetadataName("System.Collections.Generic.IDictionary`2");
            var iReadOnlyDictionary = start.Compilation.GetTypeByMetadataName("System.Collections.Generic.IReadOnlyDictionary`2");
            var dictionary = start.Compilation.GetTypeByMetadataName("System.Collections.Generic.Dictionary`2");
            var concurrentDictionary = start.Compilation.GetTypeByMetadataName("System.Collections.Concurrent.ConcurrentDictionary`2");

            if (iDictionary == null && iReadOnlyDictionary == null && dictionary == null && concurrentDictionary == null)
                return;

            start.RegisterSyntaxNodeAction(
                nodeContext => AnalyzeIf(nodeContext, iDictionary, iReadOnlyDictionary, dictionary, concurrentDictionary),
                SyntaxKind.IfStatement);
        });
    }

    private static void AnalyzeIf(
        SyntaxNodeAnalysisContext context,
        INamedTypeSymbol? iDictionary,
        INamedTypeSymbol? iReadOnlyDictionary,
        INamedTypeSymbol? dictionary,
        INamedTypeSymbol? concurrentDictionary)
    {
        if (ThirdParty.Is(context.Node.SyntaxTree, context.Options))
            return;

        var ifStatement = (IfStatementSyntax)context.Node;
        var checks = new List<(InvocationExpressionSyntax Invocation, ExpressionSyntax Receiver, ExpressionSyntax Key)>();
        CollectPositiveContainsKeyChecks(ifStatement.Condition, checks);

        if (checks.Count == 0)
            return;

        foreach (var (invocation, receiver, key) in checks)
        {
            if (IsDictionaryContainsKey(invocation, context.SemanticModel, iDictionary, iReadOnlyDictionary, dictionary, concurrentDictionary, context.CancellationToken) == false)
                continue;

            if (HasMatchingIndexerRead(ifStatement.Statement, receiver, key) == false)
                continue;

            context.ReportDiagnostic(Diagnostic.Create(
                Rules.DoubleDictionaryLookup,
                invocation.GetLocation(),
                receiver.ToString()));
        }
    }

    private static void CollectPositiveContainsKeyChecks(
        ExpressionSyntax condition,
        List<(InvocationExpressionSyntax Invocation, ExpressionSyntax Receiver, ExpressionSyntax Key)> results)
    {
        var unwrapped = UnwrapParentheses(condition);

        if (unwrapped is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.LogicalAndExpression))
        {
            CollectPositiveContainsKeyChecks(binary.Left, results);
            CollectPositiveContainsKeyChecks(binary.Right, results);
            return;
        }

        if (unwrapped is BinaryExpressionSyntax equality
            && equality.IsKind(SyntaxKind.EqualsExpression)
            && equality.Right.IsKind(SyntaxKind.TrueLiteralExpression))
        {
            CollectPositiveContainsKeyChecks(equality.Left, results);
            return;
        }

        if (unwrapped is InvocationExpressionSyntax invocation
            && invocation.Expression is MemberAccessExpressionSyntax memberAccess
            && memberAccess.Name.Identifier.ValueText == "ContainsKey"
            && invocation.ArgumentList.Arguments.Count == 1)
        {
            results.Add((invocation, UnwrapParentheses(memberAccess.Expression), UnwrapParentheses(invocation.ArgumentList.Arguments[0].Expression)));
        }
    }

    private static bool IsDictionaryContainsKey(
        InvocationExpressionSyntax invocation,
        SemanticModel semanticModel,
        INamedTypeSymbol? iDictionary,
        INamedTypeSymbol? iReadOnlyDictionary,
        INamedTypeSymbol? dictionary,
        INamedTypeSymbol? concurrentDictionary,
        System.Threading.CancellationToken ct)
    {
        if (semanticModel.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol method)
            return false;

        if (method.Name != "ContainsKey" || method.Parameters.Length != 1)
            return false;

        var receiverType = method.ContainingType;

        if (receiverType == null)
            return false;

        return IsDictionaryType(receiverType, iDictionary, iReadOnlyDictionary, dictionary, concurrentDictionary);
    }

    private static bool IsDictionaryType(
        ITypeSymbol type,
        INamedTypeSymbol? iDictionary,
        INamedTypeSymbol? iReadOnlyDictionary,
        INamedTypeSymbol? dictionary,
        INamedTypeSymbol? concurrentDictionary)
    {
        var original = type.OriginalDefinition;

        if (SymbolEquals(original, iDictionary)
            || SymbolEquals(original, iReadOnlyDictionary)
            || SymbolEquals(original, dictionary)
            || SymbolEquals(original, concurrentDictionary))
            return true;

        foreach (var iface in type.AllInterfaces)
        {
            var ifaceOrig = iface.OriginalDefinition;

            if (SymbolEquals(ifaceOrig, iDictionary) || SymbolEquals(ifaceOrig, iReadOnlyDictionary))
                return true;
        }

        return false;
    }

    private static bool HasMatchingIndexerRead(SyntaxNode branch, ExpressionSyntax receiver, ExpressionSyntax key)
    {
        foreach (var node in branch.DescendantNodes(descendIntoChildren: ShouldDescend))
        {
            if (node is not ElementAccessExpressionSyntax elementAccess)
                continue;

            if (elementAccess.ArgumentList.Arguments.Count != 1)
                continue;

            if (IsWriteOnlyTarget(elementAccess))
                continue;

            var accessReceiver = UnwrapParentheses(elementAccess.Expression);
            var accessKey = UnwrapParentheses(elementAccess.ArgumentList.Arguments[0].Expression);

            if (SyntaxFactory.AreEquivalent(accessReceiver, receiver)
                && SyntaxFactory.AreEquivalent(accessKey, key))
                return true;
        }

        return false;
    }

    private static bool ShouldDescend(SyntaxNode node)
    {
        return node is not AnonymousFunctionExpressionSyntax
            && node is not LocalFunctionStatementSyntax;
    }

    private static bool IsWriteOnlyTarget(ElementAccessExpressionSyntax elementAccess)
    {
        if (elementAccess.Parent is AssignmentExpressionSyntax assignment
            && assignment.Left == elementAccess
            && assignment.IsKind(SyntaxKind.SimpleAssignmentExpression))
            return true;

        return false;
    }

    private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
            expression = parenthesized.Expression;

        return expression;
    }

    private static bool SymbolEquals(ISymbol? a, ISymbol? b)
    {
        return a != null && b != null && SymbolEqualityComparer.Default.Equals(a, b);
    }
}
