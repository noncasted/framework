using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Framework.Analyzers.Verify;

// dotnet_diagnostic.<id>.severity and generated_code of the .editorconfig of a case, per file, as the compiler takes
// them in a build.
public sealed class SeverityProvider : SyntaxTreeOptionsProvider
{
    public SeverityProvider(
        Dictionary<string, ImmutableDictionary<string, ReportDiagnostic>> severities,
        Dictionary<string, ImmutableDictionary<string, string>> options)
    {
        _severities = severities;
        _options = options;
    }

    private readonly Dictionary<string, ImmutableDictionary<string, ReportDiagnostic>> _severities;
    private readonly Dictionary<string, ImmutableDictionary<string, string>> _options;

    public override GeneratedKind IsGenerated(SyntaxTree tree, CancellationToken cancellationToken)
    {
        if (_options.TryGetValue(tree.FilePath, out var map)
            && map.TryGetValue("generated_code", out var value))
        {
            if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
                return GeneratedKind.MarkedGenerated;

            if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
                return GeneratedKind.NotGenerated;
        }

        return GeneratedKind.Unknown;
    }

    public override bool TryGetDiagnosticValue(SyntaxTree tree, string diagnosticId, CancellationToken cancellationToken,
        out ReportDiagnostic severity)
    {
        return _severities[tree.FilePath].TryGetValue(diagnosticId, out severity);
    }

    public override bool TryGetGlobalDiagnosticValue(string diagnosticId, CancellationToken cancellationToken,
        out ReportDiagnostic severity)
    {
        severity = ReportDiagnostic.Default;
        return false;
    }
}
