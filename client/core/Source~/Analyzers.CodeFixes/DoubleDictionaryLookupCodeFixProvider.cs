using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Analyzers.CodeFixes;

// Code fix for FWR015: rewrites 'if (dict.ContainsKey(key)) { ... dict[key] ... }' into
// 'if (dict.TryGetValue(key, out var value)) { ... value ... }', picking a non-colliding local name.
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(DoubleDictionaryLookupCodeFixProvider))]
[Shared]
public sealed class DoubleDictionaryLookupCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds { get; } =
        ImmutableArray.Create(Rules.DoubleDictionaryLookup.Id);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);

        if (root == null)
            return;

        var diagnostic = context.Diagnostics[0];
        var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        var invocation = node.FirstAncestorOrSelf<InvocationExpressionSyntax>();

        if (invocation == null
            || invocation.Expression is not MemberAccessExpressionSyntax memberAccess
            || memberAccess.Name.Identifier.ValueText != "ContainsKey"
            || invocation.ArgumentList.Arguments.Count != 1)
            return;

        var ifStatement = invocation.FirstAncestorOrSelf<IfStatementSyntax>();

        if (ifStatement == null || IsPositiveConjunct(ifStatement.Condition, invocation) == false)
            return;

        var receiver = UnwrapParentheses(memberAccess.Expression);
        var key = UnwrapParentheses(invocation.ArgumentList.Arguments[0].Expression);

        if (TryCollectSafeReads(ifStatement.Statement, receiver, key, out var reads) == false)
            return;

        context.RegisterCodeFix(
            CodeAction.Create(
                title: "Use TryGetValue",
                createChangedDocument: ct => RewriteToTryGetValueAsync(
                    context.Document,
                    ifStatement,
                    invocation,
                    memberAccess,
                    reads,
                    ct),
                equivalenceKey: "FWR015_TryGetValue"),
            diagnostic);
    }

    private static async Task<Document> RewriteToTryGetValueAsync(
        Document document,
        IfStatementSyntax ifStatement,
        InvocationExpressionSyntax invocation,
        MemberAccessExpressionSyntax memberAccess,
        List<ElementAccessExpressionSyntax> reads,
        CancellationToken ct)
    {
        var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);

        if (root == null)
            return document;

        var semanticModel = await document.GetSemanticModelAsync(ct).ConfigureAwait(false);
        var localName = ChooseLocalName(ifStatement, semanticModel);

        var firstArg = invocation.ArgumentList.Arguments[0].WithoutTrailingTrivia();
        var outArg = SyntaxFactory.Argument(
                SyntaxFactory.DeclarationExpression(
                    SyntaxFactory.IdentifierName("var").WithTrailingTrivia(SyntaxFactory.Space),
                    SyntaxFactory.SingleVariableDesignation(SyntaxFactory.Identifier(localName))))
            .WithRefKindKeyword(SyntaxFactory.Token(
                SyntaxFactory.TriviaList(SyntaxFactory.Space),
                SyntaxKind.OutKeyword,
                SyntaxFactory.TriviaList(SyntaxFactory.Space)));

        var newArgumentList = SyntaxFactory.ArgumentList(
            SyntaxFactory.SeparatedList<ArgumentSyntax>(
                new SyntaxNodeOrToken[]
                {
                    firstArg,
                    SyntaxFactory.Token(SyntaxKind.CommaToken),
                    outArg
                }));

        var tryGetValue = invocation
            .WithExpression(memberAccess.WithName(
                SyntaxFactory.IdentifierName("TryGetValue").WithTriviaFrom(memberAccess.Name)))
            .WithArgumentList(newArgumentList)
            .WithTriviaFrom(invocation);

        var targets = new List<SyntaxNode>(reads.Count + 1) { invocation };
        targets.AddRange(reads);

        var newRoot = root.ReplaceNodes(targets, (original, _) =>
        {
            if (original == invocation)
                return tryGetValue;

            return SyntaxFactory.IdentifierName(localName).WithTriviaFrom(original);
        });

        return document.WithSyntaxRoot(newRoot);
    }

    private static bool IsPositiveConjunct(ExpressionSyntax condition, InvocationExpressionSyntax target)
    {
        var unwrapped = UnwrapParentheses(condition);

        if (unwrapped == target)
            return true;

        if (unwrapped is BinaryExpressionSyntax binary && binary.IsKind(SyntaxKind.LogicalAndExpression))
            return IsPositiveConjunct(binary.Left, target) || IsPositiveConjunct(binary.Right, target);

        if (unwrapped is BinaryExpressionSyntax equality
            && equality.IsKind(SyntaxKind.EqualsExpression)
            && equality.Right.IsKind(SyntaxKind.TrueLiteralExpression))
            return IsPositiveConjunct(equality.Left, target);

        return false;
    }

    private static bool TryCollectSafeReads(
        StatementSyntax branch,
        ExpressionSyntax receiver,
        ExpressionSyntax key,
        out List<ElementAccessExpressionSyntax> reads)
    {
        reads = new List<ElementAccessExpressionSyntax>();
        var firstWriteStart = int.MaxValue;

        foreach (var node in branch.DescendantNodes(descendIntoChildren: ShouldDescend))
        {
            if (node is not ElementAccessExpressionSyntax elementAccess)
                continue;

            if (elementAccess.ArgumentList.Arguments.Count != 1)
                continue;

            var accessReceiver = UnwrapParentheses(elementAccess.Expression);
            var accessKey = UnwrapParentheses(elementAccess.ArgumentList.Arguments[0].Expression);

            if (SyntaxFactory.AreEquivalent(accessReceiver, receiver) == false
                || SyntaxFactory.AreEquivalent(accessKey, key) == false)
                continue;

            if (IsWriteTarget(elementAccess))
            {
                if (IsInsideLoopWithin(elementAccess, branch))
                    return false;

                if (elementAccess.SpanStart < firstWriteStart)
                    firstWriteStart = elementAccess.SpanStart;

                continue;
            }

            reads.Add(elementAccess);
        }

        if (reads.Count == 0)
            return false;

        foreach (var read in reads)
        {
            if (read.SpanStart > firstWriteStart)
                return false;
        }

        return true;
    }

    private static string ChooseLocalName(IfStatementSyntax ifStatement, SemanticModel? semanticModel)
    {
        var used = new HashSet<string>();

        if (semanticModel != null)
        {
            foreach (var symbol in semanticModel.LookupSymbols(ifStatement.SpanStart))
            {
                if (symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol)
                    used.Add(symbol.Name);
            }
        }

        var scopeRoot = FindEnclosingExecutableRoot(ifStatement);

        foreach (var node in scopeRoot.DescendantNodes())
        {
            switch (node)
            {
                case VariableDeclaratorSyntax declarator:
                    used.Add(declarator.Identifier.ValueText);
                    break;
                case SingleVariableDesignationSyntax designation:
                    used.Add(designation.Identifier.ValueText);
                    break;
                case ParameterSyntax parameter:
                    used.Add(parameter.Identifier.ValueText);
                    break;
                case ForEachStatementSyntax forEach:
                    used.Add(forEach.Identifier.ValueText);
                    break;
                case CatchDeclarationSyntax catchDecl when catchDecl.Identifier.IsKind(SyntaxKind.IdentifierToken):
                    used.Add(catchDecl.Identifier.ValueText);
                    break;
                case LocalFunctionStatementSyntax localFunction:
                    used.Add(localFunction.Identifier.ValueText);
                    break;
                case IdentifierNameSyntax identifier:
                    used.Add(identifier.Identifier.ValueText);
                    break;
            }
        }

        if (used.Contains("value") == false)
            return "value";

        for (var index = 1; ; index++)
        {
            var candidate = "value" + index;

            if (used.Contains(candidate) == false)
                return candidate;
        }
    }

    private static SyntaxNode FindEnclosingExecutableRoot(SyntaxNode node)
    {
        var executable = node.Ancestors().FirstOrDefault(ancestor =>
            ancestor is BaseMethodDeclarationSyntax
                or AccessorDeclarationSyntax
                or LocalFunctionStatementSyntax
                or AnonymousFunctionExpressionSyntax
                or GlobalStatementSyntax);

        return executable ?? node.SyntaxTree.GetRoot();
    }

    private static bool ShouldDescend(SyntaxNode node)
    {
        return node is not AnonymousFunctionExpressionSyntax
            && node is not LocalFunctionStatementSyntax;
    }

    private static bool IsInsideLoopWithin(SyntaxNode node, SyntaxNode boundary)
    {
        for (var current = node.Parent; current != null; current = current.Parent)
        {
            if (current is ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax)
                return true;

            if (current == boundary)
                break;
        }

        return false;
    }

    private static bool IsWriteTarget(ElementAccessExpressionSyntax elementAccess) =>
        (elementAccess.Parent is AssignmentExpressionSyntax assignment && assignment.Left == elementAccess)
        || (elementAccess.Parent is PrefixUnaryExpressionSyntax prefix
            && (prefix.IsKind(SyntaxKind.PreIncrementExpression) || prefix.IsKind(SyntaxKind.PreDecrementExpression)))
        || (elementAccess.Parent is PostfixUnaryExpressionSyntax postfix
            && (postfix.IsKind(SyntaxKind.PostIncrementExpression) || postfix.IsKind(SyntaxKind.PostDecrementExpression)))
        || (elementAccess.Parent is ArgumentSyntax argument
            && (argument.RefKindKeyword.IsKind(SyntaxKind.RefKeyword) || argument.RefKindKeyword.IsKind(SyntaxKind.OutKeyword)));

    private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
            expression = parenthesized.Expression;

        return expression;
    }
}
