using Microsoft.CodeAnalysis;

namespace Framework.Analyzers;

// The rules of CODE_STYLE_FULL.md and ARCHITECTURE_PRINCIPLES.md (P6, P11) of the framework docs. Every rule is a
// warning by default; a game tunes it with dotnet_diagnostic.FWR00N.severity in .editorconfig or a ruleset.
public static class Rules
{
    private const string Category = "Framework";

    public static readonly DiagnosticDescriptor PublicSetter = new(
        "FWR001",
        "Public setter or public mutable field",
        "{0} '{1}' is changed from outside: make it {2}",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "Data changes only through methods (CODE_STYLE_FULL.md). Allowed: { get; init; } on [MemoryPackable] types " +
        "({ get; set; } only on Shared.OneWayMessageFromClient and Shared.ResponseMessageFromClient), [Serializable] " +
        "types without logic read by JsonUtility, Blazor parameters, attribute arguments, overrides and " +
        "implementations of a foreign member.");

    public static readonly DiagnosticDescriptor FileLength = new(
        "FWR002",
        "File above the line limit",
        "The file has {0} lines, the limit is {1}: split it or say in the audit why it stays",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "A file of runtime code or of an editor tool above 300 lines is split (CODE_STYLE_FULL.md, P11). Generated code, " +
        "tests and benchmarks have no limit.");

    public static readonly DiagnosticDescriptor TopLevelTypes = new(
        "FWR003",
        "More than one top-level type in a file",
        "'{0}' is a second top-level type in a file of '{1}': move it to its own file",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "One top-level type per file (CODE_STYLE_FULL.md, P11). Allowed together: IX + X, X + XExtensions.");

    public static readonly DiagnosticDescriptor CommentLanguage = new(
        "FWR004",
        "Cyrillic in a comment",
        "The comment has Cyrillic text: comments are in English",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "A comment is in English (CODE_STYLE_FULL.md).");

    public static readonly DiagnosticDescriptor LifetimeLock = new(
        "FWR005",
        "lock on a lifetime",
        "lock on '{0}', a lifetime: Lifetime locks on itself, take a private lock object",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "Lifetime takes its own monitor; a lock on a lifetime outside Lifetime shares it and may deadlock with its listeners.");

    public static readonly DiagnosticDescriptor FileName = new(
        "FWR006",
        "File not named after its type",
        "The file '{0}' holds '{1}': name the file after its type",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "The file is named after its top-level type (CODE_STYLE_FULL.md, P11); a part of a partial type may add a suffix " +
        "after a dot (X.Host.cs).");

    public static readonly DiagnosticDescriptor WebGlThreading = new(
        "FWR007",
        "Unsupported threading or TPL API in WebGL player",
        "'{0}' relies on managed threading, ThreadPool, or Timers and is unsupported on WebGL: {1}",
        Category,
        DiagnosticSeverity.Error,
        true,
        "WebGL has no managed ThreadPool or OS threads. Task.Run, Task.Delay, ThreadPool, Parallel, PLINQ, Thread, Timer, " +
        "and UniTask.RunOnThreadPool hang or fail in the browser. Use UniTask.Delay / Awaitable or guard with #if !UNITY_WEBGL.");

    public static readonly DiagnosticDescriptor WebGlNetworking = new(
        "FWR008",
        "Unsupported .NET networking or HTTP API in WebGL player",
        "'{0}' uses raw sockets or default .NET HTTP handlers unsupported on WebGL: {1}",
        Category,
        DiagnosticSeverity.Error,
        true,
        "Browser sandboxes do not expose raw POSIX sockets. HttpClient, HttpClientHandler, SocketsHttpHandler, WebRequest, " +
        "WebClient, System.Net.Sockets, and ClientWebSocket fail or hang on WebGL. Use UnityWebRequest or JsWebSocket.");

    public static readonly DiagnosticDescriptor WebGlBlockingWait = new(
        "FWR009",
        "Blocking wait on WebGL main thread",
        "'{0}' blocks the single-threaded WebGL main thread and can hang the browser: {1}",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "Blocking waits (Task.Wait, Task<T>.Result, TaskAwaiter.GetResult, WaitHandle.WaitOne, Thread.Sleep/Join) " +
        "cannot yield to the browser event loop and cause unrecoverable hangs on WebGL. Use async/await with UniTask or Awaitable.");

    public static readonly DiagnosticDescriptor EmptyCatch = new(
        "FWR010",
        "Empty catch block",
        "Empty catch block swallows exceptions: handle, log, or rethrow",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "Fail fast, catch at boundaries (ARCHITECTURE_PRINCIPLES.md P8, CODE_STYLE_FULL.md). An empty catch block hides " +
        "failures. Catch OperationCanceledException explicitly when ignoring cancellation, or handle / rethrow.");

    public static readonly DiagnosticDescriptor AsyncVoid = new(
        "FWR011",
        "Avoid async void",
        "'async void' on '{0}' cannot be awaited and crashes on unobserved exceptions: return UniTask or Task",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "Fail fast, catch at boundaries (ARCHITECTURE_PRINCIPLES.md P8, CODE_STYLE_FULL.md). Exceptions from async void " +
        "cannot be awaited by callers. Return UniTask or Task; only standard (object, EventArgs) event handlers are exempt.");

    public static readonly DiagnosticDescriptor DirectLogging = new(
        "FWR012",
        "Direct Debug.Log or Console.Write call",
        "Direct call to '{0}': use framework ILog<T> / Logs instead",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "Use structured framework logging (LOGGING.md) instead of UnityEngine.Debug.Log* or System.Console.Write*. " +
        "Suppress with #pragma warning disable FWR012 only inside logging sinks.");

    public static readonly DiagnosticDescriptor RuntimeGameObject = new(
        "FWR013",
        "Runtime GameObject creation, global Find, or Resources.Load",
        "'{0}' is disallowed in client runtime code: use prefabs, hierarchy bindings, or content bundles (P3)",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "Views and UI are prefabs, not built or discovered by global search in runtime code (ARCHITECTURE_PRINCIPLES.md P3, " +
        "HIERARCHY_BINDINGS.md). Avoid new GameObject(...), GameObject.Find*, Object.FindObject*, and Resources.Load* in client runtime code.");

    public static readonly DiagnosticDescriptor AppDomainEvent = new(
        "FWR014",
        "AppDomain event subscription in client code",
        "Subscribing to 'System.AppDomain.{0}' leaks across Unity AssemblyLoadContext reloads: use IReadOnlyLifetime or Unity lifecycle callbacks",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "In Unity 7 (.NET 10 / AssemblyLoadContext), subscribing to System.AppDomain events pins the unloaded " +
        "AssemblyLoadContext and leaks memory across domain reloads (CLIENT_CORE.md).");

    public static readonly DiagnosticDescriptor DoubleDictionaryLookup = new(
        "FWR015",
        "Double dictionary lookup",
        "Dictionary '{0}' is looked up twice with ContainsKey and indexer: use TryGetValue instead",
        Category,
        DiagnosticSeverity.Warning,
        true,
        "Avoid calling ContainsKey(key) followed by dict[key] (CODE_STYLE_FULL.md). Use TryGetValue(key, out var value) " +
        "to perform a single hash lookup.");
}
