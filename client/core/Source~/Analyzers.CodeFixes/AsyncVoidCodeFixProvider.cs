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

// Code fix for FWR011: replaces 'async void' with 'async UniTask' (when Cysharp.Threading.Tasks.UniTask is
// referenced) or 'async Task', adding the matching using directive if needed.
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AsyncVoidCodeFixProvider))]
[Shared]
public sealed class AsyncVoidCodeFixProvider : CodeFixProvider
{
    private const string UniTaskMetadataName = "Cysharp.Threading.Tasks.UniTask";
    private const string UniTaskNamespace = "Cysharp.Threading.Tasks";
    private const string TaskNamespace = "System.Threading.Tasks";

    public override ImmutableArray<string> FixableDiagnosticIds { get; } =
        ImmutableArray.Create(Rules.AsyncVoid.Id);

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);

        if (root == null)
            return;

        var diagnostic = context.Diagnostics[0];
        var node = root.FindNode(diagnostic.Location.SourceSpan);
        var declaration = node.FirstAncestorOrSelf<SyntaxNode>(
            candidate => candidate is MethodDeclarationSyntax or LocalFunctionStatementSyntax);

        if (declaration == null)
            return;

        var semanticModel = await context.Document.GetSemanticModelAsync(context.CancellationToken).ConfigureAwait(false);
        var hasUniTask = semanticModel?.Compilation.GetTypeByMetadataName(UniTaskMetadataName) != null;
        var typeName = hasUniTask ? "UniTask" : "Task";
        var targetNamespace = hasUniTask ? UniTaskNamespace : TaskNamespace;

        context.RegisterCodeFix(
            CodeAction.Create(
                title: $"Change return type to {typeName}",
                createChangedDocument: ct => ReplaceReturnTypeAsync(context.Document, declaration, typeName, targetNamespace, ct),
                equivalenceKey: $"FWR011_{typeName}"),
            diagnostic);
    }

    private static async Task<Document> ReplaceReturnTypeAsync(
        Document document,
        SyntaxNode declaration,
        string typeName,
        string targetNamespace,
        CancellationToken ct)
    {
        var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);

        if (root == null)
            return document;

        SyntaxNode? updatedDeclaration = declaration switch
        {
            MethodDeclarationSyntax method => method.WithReturnType(
                SyntaxFactory.IdentifierName(typeName).WithTriviaFrom(method.ReturnType)),
            LocalFunctionStatementSyntax local => local.WithReturnType(
                SyntaxFactory.IdentifierName(typeName).WithTriviaFrom(local.ReturnType)),
            _ => null
        };

        if (updatedDeclaration == null)
            return document;

        var newRoot = root.ReplaceNode(declaration, updatedDeclaration);

        if (newRoot is CompilationUnitSyntax compilationUnit
            && HasNamespaceInScope(compilationUnit, declaration, targetNamespace) == false)
        {
            var eol = DetectLineEnding(compilationUnit);
            var usingDirective = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(targetNamespace))
                .WithUsingKeyword(SyntaxFactory.Token(
                    SyntaxFactory.TriviaList(),
                    SyntaxKind.UsingKeyword,
                    SyntaxFactory.TriviaList(SyntaxFactory.Space)))
                .WithSemicolonToken(SyntaxFactory.Token(
                    SyntaxFactory.TriviaList(),
                    SyntaxKind.SemicolonToken,
                    SyntaxFactory.TriviaList(eol)));

            newRoot = compilationUnit.AddUsings(usingDirective);
        }

        return document.WithSyntaxRoot(newRoot);
    }

    private static bool HasNamespaceInScope(
        CompilationUnitSyntax compilationUnit,
        SyntaxNode declaration,
        string targetNamespace)
    {
        if (ContainsUsing(compilationUnit.Usings, targetNamespace))
            return true;

        foreach (var ns in declaration.Ancestors().OfType<BaseNamespaceDeclarationSyntax>())
        {
            if (ns.Name.ToString() == targetNamespace)
                return true;

            if (ContainsUsing(ns.Usings, targetNamespace))
                return true;
        }

        return false;
    }

    private static bool ContainsUsing(SyntaxList<UsingDirectiveSyntax> usings, string targetNamespace)
    {
        foreach (var directive in usings)
        {
            if (directive.Alias != null || directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                continue;

            if (directive.Name != null && directive.Name.ToString() == targetNamespace)
                return true;
        }

        return false;
    }

    private static SyntaxTrivia DetectLineEnding(SyntaxNode root)
    {
        foreach (var trivia in root.DescendantTrivia())
        {
            if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
                return trivia;
        }

        return SyntaxFactory.LineFeed;
    }
}
