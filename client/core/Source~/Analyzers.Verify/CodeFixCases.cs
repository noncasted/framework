using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Framework.Analyzers.CodeFixes;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Framework.Analyzers.Verify;

// Verifies FWR011 and FWR015 CodeFixProviders via AdhocWorkspace: exact rewritten source, clean compilation, and 0
// remaining diagnostics after applying the fix.
internal static class CodeFixCases
{
    private static readonly ImmutableArray<MetadataReference> _platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToImmutableArray();

    private static readonly MetadataReference _uniTask = Harness.Library(
        "UniTaskStub",
        """
        using System;
        using System.Runtime.CompilerServices;

        namespace Cysharp.Threading.Tasks
        {
            [AsyncMethodBuilder(typeof(AsyncUniTaskMethodBuilder))]
            public readonly struct UniTask
            {
                public Awaiter GetAwaiter() => default;

                public readonly struct Awaiter : INotifyCompletion
                {
                    public bool IsCompleted => true;
                    public void OnCompleted(Action continuation) { }
                    public void GetResult() { }
                }
            }

            public struct AsyncUniTaskMethodBuilder
            {
                public static AsyncUniTaskMethodBuilder Create() => default;
                public UniTask Task => default;
                public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => stateMachine.MoveNext();
                public void SetStateMachine(IAsyncStateMachine stateMachine) { }
                public void SetResult() { }
                public void SetException(Exception exception) { }
                public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
                    where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine { }
                public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
                    where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine { }
            }
        }
        """);

    public static void Run(Harness harness)
    {
        VerifyFix(
            harness,
            "FWR011 codefix: async void to async UniTask with using",
            new AsyncVoidAnalyzer(),
            new AsyncVoidCodeFixProvider(),
            before:
            """
            namespace Game
            {
                public sealed class Loader
                {
                    public async void Load()
                    {
                        await System.Threading.Tasks.Task.CompletedTask;
                    }
                }
            }
            """,
            expected:
            """
            using Cysharp.Threading.Tasks;
            namespace Game
            {
                public sealed class Loader
                {
                    public async UniTask Load()
                    {
                        await System.Threading.Tasks.Task.CompletedTask;
                    }
                }
            }
            """,
            references: new[] { _uniTask });

        VerifyFix(
            harness,
            "FWR011 codefix: local function to async UniTask without duplicate using",
            new AsyncVoidAnalyzer(),
            new AsyncVoidCodeFixProvider(),
            before:
            """
            using Cysharp.Threading.Tasks;

            namespace Game
            {
                public sealed class Loader
                {
                    public void Run()
                    {
                        async void Local()
                        {
                            await System.Threading.Tasks.Task.CompletedTask;
                        }

                        Local();
                    }
                }
            }
            """,
            expected:
            """
            using Cysharp.Threading.Tasks;

            namespace Game
            {
                public sealed class Loader
                {
                    public void Run()
                    {
                        async UniTask Local()
                        {
                            await System.Threading.Tasks.Task.CompletedTask;
                        }

                        Local();
                    }
                }
            }
            """,
            references: new[] { _uniTask });

        VerifyFix(
            harness,
            "FWR011 codefix: async void to async Task without UniTask reference",
            new AsyncVoidAnalyzer(),
            new AsyncVoidCodeFixProvider(),
            before:
            """
            namespace Game
            {
                public sealed class Worker
                {
                    public async void Run()
                    {
                        await System.Threading.Tasks.Task.CompletedTask;
                    }
                }
            }
            """,
            expected:
            """
            using System.Threading.Tasks;
            namespace Game
            {
                public sealed class Worker
                {
                    public async Task Run()
                    {
                        await System.Threading.Tasks.Task.CompletedTask;
                    }
                }
            }
            """);

        VerifyFix(
            harness,
            "FWR015 codefix: simple ContainsKey and indexer read to TryGetValue",
            new DoubleDictionaryLookupAnalyzer(),
            new DoubleDictionaryLookupCodeFixProvider(),
            before:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public int Get(Dictionary<string, int> dict, string key)
                    {
                        if (dict.ContainsKey(key))
                        {
                            return dict[key];
                        }

                        return 0;
                    }
                }
            }
            """,
            expected:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public int Get(Dictionary<string, int> dict, string key)
                    {
                        if (dict.TryGetValue(key, out var value))
                        {
                            return value;
                        }

                        return 0;
                    }
                }
            }
            """);

        VerifyFix(
            harness,
            "FWR015 codefix: logical-and chain with multiple reads",
            new DoubleDictionaryLookupAnalyzer(),
            new DoubleDictionaryLookupCodeFixProvider(),
            before:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public int Sum(Dictionary<string, int> dict, string key, bool enabled)
                    {
                        if (enabled && dict.ContainsKey(key))
                        {
                            return dict[key] + dict[key];
                        }

                        return 0;
                    }
                }
            }
            """,
            expected:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public int Sum(Dictionary<string, int> dict, string key, bool enabled)
                    {
                        if (enabled && dict.TryGetValue(key, out var value))
                        {
                            return value + value;
                        }

                        return 0;
                    }
                }
            }
            """);

        VerifyFix(
            harness,
            "FWR015 codefix: avoids local name collision with existing value",
            new DoubleDictionaryLookupAnalyzer(),
            new DoubleDictionaryLookupCodeFixProvider(),
            before:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public int Combine(Dictionary<string, int> dict, string key, int value)
                    {
                        if (dict.ContainsKey(key))
                        {
                            return value + dict[key];
                        }

                        return value;
                    }
                }
            }
            """,
            expected:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public int Combine(Dictionary<string, int> dict, string key, int value)
                    {
                        if (dict.TryGetValue(key, out var value1))
                        {
                            return value + value1;
                        }

                        return value;
                    }
                }
            }
            """);

        VerifyFix(
            harness,
            "FWR015 codefix: replaces read before later write to same key",
            new DoubleDictionaryLookupAnalyzer(),
            new DoubleDictionaryLookupCodeFixProvider(),
            before:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public void Increment(Dictionary<string, int> dict, string key)
                    {
                        if (dict.ContainsKey(key))
                        {
                            var current = dict[key];
                            dict[key] = current + 1;
                        }
                    }
                }
            }
            """,
            expected:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public void Increment(Dictionary<string, int> dict, string key)
                    {
                        if (dict.TryGetValue(key, out var value))
                        {
                            var current = value;
                            dict[key] = current + 1;
                        }
                    }
                }
            }
            """);

        VerifyFix(
            harness,
            "FWR011 codefix: respects namespace-scoped using without duplicating",
            new AsyncVoidAnalyzer(),
            new AsyncVoidCodeFixProvider(),
            before:
            """
            namespace Game
            {
                using System.Threading.Tasks;

                public sealed class Worker
                {
                    public async void Run()
                    {
                        await Task.CompletedTask;
                    }
                }
            }
            """,
            expected:
            """
            namespace Game
            {
                using System.Threading.Tasks;

                public sealed class Worker
                {
                    public async Task Run()
                    {
                        await Task.CompletedTask;
                    }
                }
            }
            """);

        VerifyFix(
            harness,
            "FWR015 codefix: avoids shadowing member referenced in else branch",
            new DoubleDictionaryLookupAnalyzer(),
            new DoubleDictionaryLookupCodeFixProvider(),
            before:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    private readonly int value = 42;

                    public int Get(Dictionary<string, int> dict, string key)
                    {
                        if (dict.ContainsKey(key))
                        {
                            return dict[key];
                        }
                        else
                        {
                            return value;
                        }
                    }
                }
            }
            """,
            expected:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    private readonly int value = 42;

                    public int Get(Dictionary<string, int> dict, string key)
                    {
                        if (dict.TryGetValue(key, out var value1))
                        {
                            return value1;
                        }
                        else
                        {
                            return value;
                        }
                    }
                }
            }
            """);

        VerifyNoFix(
            harness,
            "FWR015 codefix: skips when write occurs inside loop in guarded branch",
            new DoubleDictionaryLookupAnalyzer(),
            new DoubleDictionaryLookupCodeFixProvider(),
            source:
            """
            using System.Collections.Generic;

            namespace Game
            {
                public sealed class Cache
                {
                    public void LoopMutate(Dictionary<string, int> dict, string key)
                    {
                        if (dict.ContainsKey(key))
                        {
                            for (var i = 0; i < 3; i++)
                            {
                                var current = dict[key];
                                dict[key] = current + 1;
                            }
                        }
                    }
                }
            }
            """,
            expectedDiagnostic: "FWR015@9");
    }

    private static void VerifyFix(
        Harness harness,
        string name,
        DiagnosticAnalyzer analyzer,
        CodeFixProvider provider,
        string before,
        string expected,
        MetadataReference[]? references = null)
    {
        var fixedSource = ApplyFix(analyzer, provider, before, references ?? Array.Empty<MetadataReference>());

        if (NormalizeNewlines(fixedSource) != NormalizeNewlines(expected))
            throw new InvalidOperationException(
                $"{name}: transformed source mismatch.\n--- EXPECTED ---\n{expected}\n--- ACTUAL ---\n{fixedSource}");

        harness.Case(
            name,
            new[] { new Source("Test.cs", fixedSource) },
            Array.Empty<string>(),
            references: references);
    }

    private static void VerifyNoFix(
        Harness harness,
        string name,
        DiagnosticAnalyzer analyzer,
        CodeFixProvider provider,
        string source,
        string expectedDiagnostic,
        MetadataReference[]? references = null)
    {
        var actions = CollectCodeActions(analyzer, provider, source, references ?? Array.Empty<MetadataReference>(), out var workspace, out _);

        using (workspace)
        {
            if (actions.Count != 0)
                throw new InvalidOperationException($"{name}: expected 0 code actions, got {actions.Count}.");
        }

        harness.Case(
            name,
            new[] { new Source("Test.cs", source) },
            new[] { expectedDiagnostic },
            references: references);
    }

    private static string ApplyFix(
        DiagnosticAnalyzer analyzer,
        CodeFixProvider provider,
        string source,
        MetadataReference[] references)
    {
        var actions = CollectCodeActions(analyzer, provider, source, references, out var workspace, out var documentId);

        using (workspace)
        {
            if (actions.Count == 0)
                throw new InvalidOperationException($"CodeFixProvider {provider.GetType().Name} registered no code actions.");

            var operations = actions[0].GetOperationsAsync(CancellationToken.None).GetAwaiter().GetResult();
            var apply = operations.OfType<ApplyChangesOperation>().Single();
            var updatedDocument = apply.ChangedSolution.GetDocument(documentId)!;
            return updatedDocument.GetTextAsync().GetAwaiter().GetResult().ToString();
        }
    }

    private static List<CodeAction> CollectCodeActions(
        DiagnosticAnalyzer analyzer,
        CodeFixProvider provider,
        string source,
        MetadataReference[] references,
        out AdhocWorkspace workspace,
        out DocumentId documentId)
    {
        workspace = new AdhocWorkspace();
        var projectId = ProjectId.CreateNewId();
        documentId = DocumentId.CreateNewId(projectId);
        var solution = workspace.CurrentSolution
            .AddProject(projectId, "Game", "Game", LanguageNames.CSharp)
            .WithProjectCompilationOptions(projectId, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithProjectParseOptions(projectId, CSharpParseOptions.Default)
            .AddMetadataReferences(projectId, _platform.AddRange(references))
            .AddDocument(documentId, "Test.cs", SourceText.From(source), filePath: "/project/Test.cs");

        var document = solution.GetDocument(documentId)!;
        var compilation = document.Project.GetCompilationAsync().GetAwaiter().GetResult()!;
        var diagnostics = compilation
            .WithAnalyzers(ImmutableArray.Create(analyzer))
            .GetAnalyzerDiagnosticsAsync()
            .GetAwaiter()
            .GetResult()
            .Where(d => provider.FixableDiagnosticIds.Contains(d.Id))
            .ToArray();

        if (diagnostics.Length == 0)
            throw new InvalidOperationException($"Analyzer {analyzer.GetType().Name} reported no fixable diagnostic.");

        var actions = new List<CodeAction>();
        var context = new CodeFixContext(
            document,
            diagnostics[0],
            (action, _) => actions.Add(action),
            CancellationToken.None);
        provider.RegisterCodeFixesAsync(context).GetAwaiter().GetResult();
        return actions;
    }

    private static string NormalizeNewlines(string text) => text.Replace("\r\n", "\n");
}
