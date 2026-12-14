using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ContainerGenerator; 
internal static class SymbolExtensions {
    public static bool CanCallFromSameAssembly(this IMethodSymbol method) {
        switch (method.DeclaredAccessibility) {
            case Accessibility.Public:
            case Accessibility.Internal:
            case Accessibility.ProtectedOrInternal:
                return true;
            default:
                return false;
        }
    }

    public static bool InheritsFrom(this INamedTypeSymbol type, INamedTypeSymbol? baseType) {
        if (baseType == null)
            return false;

        var current = type;
        while (current != null) {
            if (SymbolEqualityComparer.Default.Equals(current, baseType))
                return true;

            current = current.BaseType;
        }

        return false;
    }

    public static bool Implements(this ITypeSymbol type, INamedTypeSymbol? interfaceType) {
        if (interfaceType == null)
            return false;

        if (SymbolEqualityComparer.Default.Equals(type, interfaceType))
            return true;

        foreach (var implemented in type.AllInterfaces) {
            if (SymbolEqualityComparer.Default.Equals(implemented, interfaceType) ||
                SymbolEqualityComparer.Default.Equals(implemented.OriginalDefinition, interfaceType))
                return true;
        }

        return false;
    }

    public static IEnumerable<INamedTypeSymbol> GetAllTypes(this INamespaceSymbol ns) {
        foreach (var type in ns.GetTypeMembers()) {
            yield return type;
            foreach (var nested in GetNested(type))
                yield return nested;
        }

        foreach (var child in ns.GetNamespaceMembers()) {
            foreach (var type in GetAllTypes(child))
                yield return type;
        }
    }

    public static INamedTypeSymbol? EnclosingType(this IMethodSymbol method) {
        var type = method.ContainingType;
        if (type != null && type.IsExtension)
            return type.ContainingType;
        return type;
    }

    public static IReadOnlyList<ITypeSymbol> AllTypeArguments(this IMethodSymbol method) {
        var container = method.ContainingType;
        if (container == null || container.IsExtension == false || container.TypeArguments.Length == 0)
            return method.TypeArguments;

        var result = new ITypeSymbol[container.TypeArguments.Length + method.TypeArguments.Length];
        for (var i = 0; i < container.TypeArguments.Length; i++)
            result[i] = container.TypeArguments[i];
        for (var i = 0; i < method.TypeArguments.Length; i++)
            result[container.TypeArguments.Length + i] = method.TypeArguments[i];
        return result;
    }

    private static IEnumerable<INamedTypeSymbol> GetNested(INamedTypeSymbol type) {
        foreach (var nested in type.GetTypeMembers()) {
            if (nested.IsExtension)
                continue;
            yield return nested;
            foreach (var inner in GetNested(nested))
                yield return inner;
        }
    }
}
