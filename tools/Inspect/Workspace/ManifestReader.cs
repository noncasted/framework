using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Inspect.Workspace;

public static class ManifestReader
{
    public sealed record ManifestEntry(
        string Name,
        string Kind,
        string File,
        int Line,
        IReadOnlyList<string> Registrations,
        IReadOnlyList<string> Dependencies);

    public sealed record BuilderExtensionEntry(
        string TargetType,
        string ContainerType,
        string MethodName,
        string File,
        int Line,
        bool IsExtensionBlock,
        IReadOnlyList<string> Registrations,
        IReadOnlyList<string> Dependencies);

    public static IReadOnlyList<ManifestEntry> ReadManifests(IReadOnlyList<SolutionLoader.ParsedFile> files)
    {
        var results = new List<ManifestEntry>();

        foreach (var file in files)
        {
            foreach (var attrList in file.Root.AttributeLists)
            {
                foreach (var attr in attrList.Attributes)
                {
                    if (!IsManifestAttribute(attr.Name.ToString()))
                        continue;

                    var args = ExtractAttributeArgs(attr);
                    var name = args.Count > 0 ? args[0] : Path.GetFileNameWithoutExtension(file.RelativePath);
                    results.Add(new ManifestEntry(
                        name,
                        "assembly-manifest",
                        file.RelativePath,
                        GetLineNumber(attr),
                        args.Skip(1).ToArray(),
                        Array.Empty<string>()));
                }
            }

            foreach (var typeDecl in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var hasManifestAttr = typeDecl.AttributeLists
                    .SelectMany(a => a.Attributes)
                    .Any(a => IsManifestAttribute(a.Name.ToString()));
                var isContainerGraph = typeDecl.Identifier.Text.Contains("ContainerGraph", StringComparison.Ordinal);

                if (!hasManifestAttr && !isContainerGraph)
                    continue;

                var regs = ExtractRegistrations(typeDecl);
                var deps = ExtractDependencies(typeDecl);
                results.Add(new ManifestEntry(
                    typeDecl.Identifier.Text,
                    hasManifestAttr ? "manifest" : "container-graph",
                    file.RelativePath,
                    GetLineNumber(typeDecl),
                    regs,
                    deps));
            }
        }

        return results
            .OrderBy(m => m.File, StringComparer.Ordinal)
            .ThenBy(m => m.Line)
            .ToArray();
    }

    public static IReadOnlyList<BuilderExtensionEntry> ReadBuilderExtensions(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        string targetInterfaceName)
    {
        var results = new List<BuilderExtensionEntry>();

        foreach (var file in files)
        {
            foreach (var extBlock in file.Root.DescendantNodes().OfType<ExtensionBlockDeclarationSyntax>())
            {
                var receiverType = extBlock.ParameterList?.Parameters.FirstOrDefault()?.Type?.ToString();
                if (!MatchesTypeName(receiverType, targetInterfaceName))
                    continue;

                var container = FindEnclosingTypeName(extBlock);
                foreach (var method in extBlock.Members.OfType<MethodDeclarationSyntax>())
                {
                    results.Add(new BuilderExtensionEntry(
                        targetInterfaceName,
                        container,
                        method.Identifier.Text,
                        file.RelativePath,
                        GetLineNumber(method),
                        true,
                        ExtractRegistrations(method),
                        ExtractDependencies(method)));
                }
            }

            foreach (var method in file.Root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                if (method.Parent is ExtensionBlockDeclarationSyntax)
                    continue;

                var firstParam = method.ParameterList.Parameters.FirstOrDefault();
                if (firstParam is null || !firstParam.Modifiers.Any(m => m.Text == "this"))
                    continue;

                if (!MatchesTypeName(firstParam.Type?.ToString(), targetInterfaceName))
                    continue;

                results.Add(new BuilderExtensionEntry(
                    targetInterfaceName,
                    FindEnclosingTypeName(method),
                    method.Identifier.Text,
                    file.RelativePath,
                    GetLineNumber(method),
                    false,
                    ExtractRegistrations(method),
                    ExtractDependencies(method)));
            }
        }

        return results
            .OrderBy(e => e.File, StringComparer.Ordinal)
            .ThenBy(e => e.Line)
            .ToArray();
    }

    public static IReadOnlyList<string> ExtractRegistrations(SyntaxNode node)
    {
        var regs = new HashSet<string>(StringComparer.Ordinal);

        foreach (var invocation in node.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var name = GetInvokedName(invocation);
            if (name is null)
                continue;

            if (name.StartsWith("Register", StringComparison.Ordinal) ||
                name.StartsWith("Add", StringComparison.Ordinal) ||
                name.StartsWith("Request", StringComparison.Ordinal) ||
                name.Equals("With", StringComparison.Ordinal) ||
                name.Equals("CreateViews", StringComparison.Ordinal))
            {
                regs.Add(FormatInvocation(invocation, name));
            }
        }

        return regs.OrderBy(r => r, StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<string> ExtractDependencies(SyntaxNode node)
    {
        var deps = new HashSet<string>(StringComparer.Ordinal);

        foreach (var method in node.DescendantNodesAndSelf().OfType<MethodDeclarationSyntax>())
        {
            foreach (var param in method.ParameterList.Parameters)
            {
                var typeName = param.Type?.ToString();
                if (!string.IsNullOrWhiteSpace(typeName) &&
                    !MatchesTypeName(typeName, "IScopeBuilder") &&
                    !MatchesTypeName(typeName, "IEntityBuilder"))
                {
                    deps.Add(typeName);
                }
            }
        }

        foreach (var ctor in node.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
        {
            foreach (var param in ctor.ParameterList.Parameters)
            {
                var typeName = param.Type?.ToString();
                if (!string.IsNullOrWhiteSpace(typeName))
                    deps.Add(typeName);
            }
        }

        return deps.OrderBy(d => d, StringComparer.Ordinal).ToArray();
    }

    public static IReadOnlyList<string> GetBaseTypeNames(BaseTypeDeclarationSyntax typeDecl)
    {
        if (typeDecl.BaseList is null)
            return Array.Empty<string>();

        return typeDecl.BaseList.Types
            .Select(t => SimpleName(t.Type.ToString()))
            .ToArray();
    }

    public static string GetNamespace(SyntaxNode node)
    {
        var ns = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault();
        return ns?.Name.ToString() ?? string.Empty;
    }

    public static int GetLineNumber(SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        return span.StartLinePosition.Line + 1;
    }

    public static bool MatchesTypeName(string? typeName, string expected)
    {
        if (string.IsNullOrWhiteSpace(typeName))
            return false;

        return string.Equals(SimpleName(typeName), expected, StringComparison.Ordinal);
    }

    public static string SimpleName(string typeName)
    {
        var trimmed = StripGeneric(typeName.Trim()).TrimEnd('?');
        var alias = trimmed.LastIndexOf("::", StringComparison.Ordinal);
        if (alias >= 0)
            trimmed = trimmed[(alias + 2)..];
        var dot = trimmed.LastIndexOf('.');
        return dot >= 0 ? trimmed[(dot + 1)..] : trimmed;
    }

    public static string StripGeneric(string name)
    {
        var angle = name.IndexOf('<');
        return angle >= 0 ? name[..angle] : name;
    }

    private static bool IsManifestAttribute(string attrName)
    {
        var simple = SimpleName(attrName);
        return simple.Equals("ContainerManifest", StringComparison.Ordinal) ||
               simple.Equals("ContainerManifestAttribute", StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> ExtractAttributeArgs(AttributeSyntax attr)
    {
        if (attr.ArgumentList is null)
            return Array.Empty<string>();

        return attr.ArgumentList.Arguments
            .Select(a => a.Expression.ToString().Trim('"'))
            .ToArray();
    }

    private static string FindEnclosingTypeName(SyntaxNode node)
    {
        var typeDecl = node.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault();
        return typeDecl?.Identifier.Text ?? "<global>";
    }

    private static string? GetInvokedName(InvocationExpressionSyntax invocation)
    {
        return invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            GenericNameSyntax generic => generic.Identifier.Text,
            IdentifierNameSyntax id => id.Identifier.Text,
            _ => null
        };
    }

    private static string FormatInvocation(InvocationExpressionSyntax invocation, string name)
    {
        var genericArgs = invocation.Expression switch
        {
            MemberAccessExpressionSyntax { Name: GenericNameSyntax g } => g.TypeArgumentList.ToString(),
            GenericNameSyntax g => g.TypeArgumentList.ToString(),
            _ => string.Empty
        };

        return $"{name}{genericArgs}";
    }
}
