using Framework.Inspect.Output;
using Framework.Inspect.Workspace;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Framework.Inspect.Commands;

public static class StatesCommand
{
    public sealed record StateEntry(
        string Name,
        string Kind,
        string File,
        int Line);

    public sealed record TransitionEntry(
        string FromType,
        string Method,
        string TargetState,
        string File,
        int Line);

    public sealed record StatesResult(
        IReadOnlyList<StateEntry> States,
        IReadOnlyList<StateEntry> Machines,
        IReadOnlyList<TransitionEntry> Transitions);

    private static readonly HashSet<string> StateBaseTypes = new(StringComparer.Ordinal)
    {
        "IState",
        "IStateDefinition",
        "ObjectStateDefinition"
    };

    private static readonly HashSet<string> MachineBaseTypes = new(StringComparer.Ordinal)
    {
        "IStateMachine",
        "IStateHandle",
        "StateMachine"
    };

    private static readonly HashSet<string> TransitionMethods = new(StringComparer.Ordinal)
    {
        "Enter",
        "Switch",
        "TryEnter",
        "Transit"
    };

    public static void Execute(
        IReadOnlyList<SolutionLoader.ParsedFile> files,
        string format,
        TextWriter writer)
    {
        var states = new List<StateEntry>();
        var machines = new List<StateEntry>();
        var transitions = new List<TransitionEntry>();

        foreach (var file in files)
        {
            foreach (var typeDecl in file.Root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                var bases = ManifestReader.GetBaseTypeNames(typeDecl);
                var name = typeDecl.Identifier.Text;
                var line = ManifestReader.GetLineNumber(typeDecl);

                if (bases.Any(StateBaseTypes.Contains) || name.Equals("ObjectStateDefinition", StringComparison.Ordinal))
                {
                    states.Add(new StateEntry(name, "state", file.RelativePath, line));
                }

                var isMachine = bases.Any(MachineBaseTypes.Contains) ||
                                ReferencesMachineType(typeDecl);
                if (isMachine)
                {
                    machines.Add(new StateEntry(name, "state-machine", file.RelativePath, line));
                }

                CollectStateDefinitionFields(typeDecl, file.RelativePath, states);
                CollectTransitions(typeDecl, file.RelativePath, transitions);
            }
        }

        var result = new StatesResult(
            states.OrderBy(s => s.File, StringComparer.Ordinal).ThenBy(s => s.Line).ToArray(),
            machines.OrderBy(m => m.File, StringComparer.Ordinal).ThenBy(m => m.Line).ToArray(),
            transitions.OrderBy(t => t.File, StringComparer.Ordinal).ThenBy(t => t.Line).ToArray());

        if (format == "md")
            WriteMarkdown(writer, result);
        else
            JsonWriter.Write(writer, result);
    }

    private static bool ReferencesMachineType(TypeDeclarationSyntax typeDecl)
    {
        foreach (var field in typeDecl.Members.OfType<FieldDeclarationSyntax>())
        {
            var typeName = ManifestReader.SimpleName(field.Declaration.Type.ToString());
            if (MachineBaseTypes.Contains(typeName))
                return true;
        }

        foreach (var prop in typeDecl.Members.OfType<PropertyDeclarationSyntax>())
        {
            var typeName = ManifestReader.SimpleName(prop.Type.ToString());
            if (MachineBaseTypes.Contains(typeName))
                return true;
        }

        return false;
    }

    private static void CollectStateDefinitionFields(
        TypeDeclarationSyntax typeDecl,
        string relativePath,
        List<StateEntry> states)
    {
        foreach (var field in typeDecl.Members.OfType<FieldDeclarationSyntax>())
        {
            var typeName = ManifestReader.SimpleName(field.Declaration.Type.ToString());
            if (!typeName.Equals("ObjectStateDefinition", StringComparison.Ordinal))
                continue;

            foreach (var variable in field.Declaration.Variables)
            {
                states.Add(new StateEntry(
                    $"{typeDecl.Identifier.Text}.{variable.Identifier.Text}",
                    "state-definition",
                    relativePath,
                    ManifestReader.GetLineNumber(variable)));
            }
        }
    }

    private static void CollectTransitions(
        TypeDeclarationSyntax typeDecl,
        string relativePath,
        List<TransitionEntry> transitions)
    {
        foreach (var invocation in typeDecl.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (invocation.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault() != typeDecl)
                continue;

            var generic = invocation.Expression switch
            {
                MemberAccessExpressionSyntax { Name: GenericNameSyntax g } => g,
                GenericNameSyntax g => g,
                _ => null
            };

            if (generic is null || !TransitionMethods.Contains(generic.Identifier.Text))
                continue;

            var target = generic.TypeArgumentList.Arguments.FirstOrDefault()?.ToString() ?? string.Empty;
            transitions.Add(new TransitionEntry(
                typeDecl.Identifier.Text,
                generic.Identifier.Text,
                target,
                relativePath,
                ManifestReader.GetLineNumber(invocation)));
        }
    }

    private static void WriteMarkdown(TextWriter writer, StatesResult result)
    {
        MarkdownWriter.WriteHeading(writer, "States");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "Name", "Kind", "Location" },
            result.States.Select(s => (IReadOnlyList<string>)new[] { s.Name, s.Kind, $"{s.File}:{s.Line}" }).ToArray());

        MarkdownWriter.WriteHeading(writer, "State Machines");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "Name", "Kind", "Location" },
            result.Machines.Select(m => (IReadOnlyList<string>)new[] { m.Name, m.Kind, $"{m.File}:{m.Line}" }).ToArray());

        MarkdownWriter.WriteHeading(writer, "Transitions");
        MarkdownWriter.WriteTable(
            writer,
            new[] { "From", "Method", "Target", "Location" },
            result.Transitions.Select(t => (IReadOnlyList<string>)new[]
            {
                t.FromType,
                t.Method,
                t.TargetState,
                $"{t.File}:{t.Line}"
            }).ToArray());
    }
}
