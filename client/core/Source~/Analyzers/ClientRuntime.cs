using System;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Framework.Analyzers;

// Distinguishes client assemblies and client runtime files from Editor, Tests/Benchmarks, ThirdParty, and Backend.
public static class ClientRuntime
{
    public static bool IsClientCompilation(Compilation compilation)
    {
        if (compilation.GetTypeByMetadataName("UnityEngine.Object") != null
            || compilation.GetTypeByMetadataName("UnityEngine.GameObject") != null)
            return true;

        foreach (var reference in compilation.ReferencedAssemblyNames)
        {
            if (reference.Name.Equals("UnityEngine", StringComparison.OrdinalIgnoreCase)
                || reference.Name.Equals("UnityEngine.CoreModule", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsEditorAssembly(string? assemblyName)
    {
        if (string.IsNullOrEmpty(assemblyName))
            return false;

        var name = assemblyName!.ToLowerInvariant();
        return name == "editor"
            || name.EndsWith(".editor", StringComparison.Ordinal)
            || name.EndsWith("-editor", StringComparison.Ordinal)
            || name.Contains(".editor.");
    }

    public static bool IsEditorPath(string path)
    {
        var segments = path.Replace('\\', '/').Split('/');

        // The last segment is the file itself.
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (segments[i].Equals("editor", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsClientRuntime(SyntaxTree tree, Compilation compilation, AnalyzerOptions options)
    {
        if (IsClientCompilation(compilation) == false)
            return false;

        if (IsEditorAssembly(compilation.AssemblyName))
            return false;

        if (ThirdParty.Is(tree, options))
            return false;

        if (CodeKind.IsTestOrBenchmark(tree, compilation.AssemblyName, options))
            return false;

        return IsEditorPath(tree.FilePath) == false;
    }

    public static bool IsClientCode(SyntaxTree tree, Compilation compilation, AnalyzerOptions options)
    {
        if (IsClientCompilation(compilation) == false)
            return false;

        if (ThirdParty.Is(tree, options))
            return false;

        return CodeKind.IsTestOrBenchmark(tree, compilation.AssemblyName, options) == false;
    }
}
