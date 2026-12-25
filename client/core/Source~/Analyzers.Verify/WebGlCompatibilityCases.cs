using System;
using Microsoft.CodeAnalysis;

namespace Framework.Analyzers.Verify;

// Comprehensive positive and negative compile-only fixtures for FWR007 / FWR008 / FWR009 across WebGL, Editor, and Desktop defines.
internal static class WebGlCompatibilityCases
{
    private static readonly string[] WebGl = { "UNITY_WEBGL" };
    private static readonly string[] Editor = { "UNITY_EDITOR" };
    private static readonly string[] Desktop = { "UNITY_STANDALONE" };
    private static readonly string[] WebGlInEditor = { "UNITY_WEBGL", "UNITY_EDITOR" };

    public static void Run(Harness harness)
    {
        var uniTaskRef = Harness.Library("UniTask", """
            using System;
            using System.Threading;
            namespace Cysharp.Threading.Tasks
            {
                public struct UniTask
                {
                    public static UniTask Delay(int millisecondsDelay, CancellationToken ct = default) => default;
                    public static UniTask RunOnThreadPool(Action action) => default;
                    public static UniTask Run(Action action) => default;
                    public static SwitchToThreadPoolAwaitable SwitchToThreadPool() => default;
                    public struct Awaiter : System.Runtime.CompilerServices.INotifyCompletion
                    {
                        public bool IsCompleted => true;
                        public void GetResult() { }
                        public void OnCompleted(Action c) { }
                    }
                    public Awaiter GetAwaiter() => default;
                }
                public struct SwitchToThreadPoolAwaitable
                {
                    public UniTask.Awaiter GetAwaiter() => default;
                }
            }
            """);

        var unityWebRequestRef = Harness.Library("UnityEngine.UnityWebRequestModule", """
            namespace UnityEngine.Networking
            {
                public class UnityWebRequest
                {
                    public static UnityWebRequest Get(string uri) => new UnityWebRequest();
                }
            }
            """);

        // --- 1. Positive fixtures: Threading / TPL / Timers (FWR007) across 3 define configs ---
        var threadingSource = new[]
        {
            new Source("Runtime/Worker.cs", """
                using System;
                using System.IO;
                using System.Linq;
                using System.Threading;
                using System.Threading.Tasks;

                namespace Game
                {
                    public class Worker
                    {
                        public async Task RunAll(int[] items, FileStream fs)
                        {
                            await Task.Run(() => { });
                            await Task.Delay(10);
                            ThreadPool.QueueUserWorkItem(_ => { });
                            var t = new Thread(() => { });
                            t.Start();
                            var timer = new Timer(_ => { }, null, 10, 10);
                            var cts = new CancellationTokenSource(100);
                            cts.CancelAfter(50);
                            Parallel.For(0, 10, _ => { });
                            Parallel.ForEach(items, _ => { });
                            Parallel.Invoke(() => { });
                            var q = items.AsParallel().ToArray();
                            await fs.ReadAsync(new byte[4], 0, 4);
                        }
                    }
                }
                """)
        };

        var threadingExpected = new[]
        {
            "FWR007@13", // Task.Run
            "FWR007@14", // Task.Delay
            "FWR007@15", // ThreadPool.QueueUserWorkItem
            "FWR007@16", // new Thread
            "FWR007@17", // t.Start()
            "FWR007@18", // new Timer
            "FWR007@19", // new CancellationTokenSource(100)
            "FWR007@20", // cts.CancelAfter
            "FWR007@21", // Parallel.For
            "FWR007@22", // Parallel.ForEach
            "FWR007@23", // Parallel.Invoke
            "FWR007@24", // items.AsParallel()
            "FWR007@25", // fs.ReadAsync
        };

        harness.Case("FWR007 threading positive [WebGL]", threadingSource, threadingExpected, defines: WebGl);
        harness.Case("FWR007 threading clean [Editor]", threadingSource, Array.Empty<string>(), defines: Editor);
        harness.Case("FWR007 threading clean [Desktop]", threadingSource, Array.Empty<string>(), defines: Desktop);
        harness.Case("FWR007 threading clean [WebGL+Editor]", threadingSource, Array.Empty<string>(), defines: WebGlInEditor);

        // --- 2. Positive fixtures: Networking / HTTP (FWR008) across 3 define configs ---
        var networkingSource = new[]
        {
            new Source("Runtime/NetClient.cs", """
                using System.Net;
                using System.Net.Http;
                using System.Net.Sockets;
                using System.Net.WebSockets;

                namespace Game
                {
                    public class NetClient
                    {
                        public void Connect()
                        {
                            var c = new HttpClient();
                            var h1 = new HttpClientHandler();
                            var h2 = new SocketsHttpHandler();
                            var req = WebRequest.Create("https://example.com");
                            var wc = new WebClient();
                            var sock = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                            var tcp = new TcpClient();
                            var ws = new ClientWebSocket();
                            var host = Dns.GetHostEntry("example.com");
                        }
                    }
                }
                """)
        };

        var networkingExpected = new[]
        {
            "FWR008@12", // new HttpClient
            "FWR008@13", // new HttpClientHandler
            "FWR008@14", // new SocketsHttpHandler
            "FWR008@15", // WebRequest.Create
            "FWR008@16", // new WebClient
            "FWR008@17", // new Socket
            "FWR008@18", // new TcpClient
            "FWR008@19", // new ClientWebSocket
            "FWR008@20", // Dns.GetHostEntry
        };

        harness.Case("FWR008 networking positive [WebGL]", networkingSource, networkingExpected, defines: WebGl);
        harness.Case("FWR008 networking clean [Editor]", networkingSource, Array.Empty<string>(), defines: Editor);
        harness.Case("FWR008 networking clean [Desktop]", networkingSource, Array.Empty<string>(), defines: Desktop);

        // --- 3. Positive fixtures: Blocking waits (FWR009) across 3 define configs ---
        var blockingSource = new[]
        {
            new Source("Runtime/Blocker.cs", """
                using System.Threading;
                using System.Threading.Tasks;

                namespace Game
                {
                    public class Blocker
                    {
                        public void Block(Task task, Task<int> intTask, ManualResetEvent evt)
                        {
                            task.Wait();
                            var x = intTask.Result;
                            var y = intTask.GetAwaiter().GetResult();
                            evt.WaitOne();
                            WaitHandle.WaitAll(new WaitHandle[] { evt });
                            Thread.Sleep(5);
                        }
                    }
                }
                """)
        };

        var blockingExpected = new[]
        {
            "FWR009@10", // task.Wait()
            "FWR009@11", // intTask.Result
            "FWR009@12", // intTask.GetAwaiter().GetResult()
            "FWR009@13", // evt.WaitOne()
            "FWR009@14", // WaitHandle.WaitAll
            "FWR009@15", // Thread.Sleep
        };

        harness.Case("FWR009 blocking waits positive [WebGL]", blockingSource, blockingExpected, defines: WebGl);
        harness.Case("FWR009 blocking waits clean [Editor]", blockingSource, Array.Empty<string>(), defines: Editor);
        harness.Case("FWR009 blocking waits clean [Desktop]", blockingSource, Array.Empty<string>(), defines: Desktop);

        // --- 4. Positive fixtures: Symbol resolution edge cases (aliases, using static, global::, method group delegates) ---
        var symbolResolutionSource = new[]
        {
            new Source("Runtime/AliasesAndDelegates.cs", """
                using System;
                using T = System.Threading.Tasks.Task;
                using static System.Threading.Tasks.Task;

                namespace Game
                {
                    public class AliasesAndDelegates
                    {
                        public void Run()
                        {
                            T.Run(() => { });
                            Delay(10);
                            global::System.Threading.Tasks.Task.Run(() => { });
                            Func<Action, T> f = T.Run;
                            Func<int, T> d = Delay;
                        }
                    }
                }
                """)
        };

        harness.Case(
            "FWR007 aliases, using static, global::, method group delegates [WebGL]",
            symbolResolutionSource,
            new[] { "FWR007@11", "FWR007@12", "FWR007@13", "FWR007@14", "FWR007@15" },
            defines: WebGl);
        harness.Case(
            "FWR007 aliases, using static, global::, method group delegates [Editor]",
            symbolResolutionSource,
            Array.Empty<string>(),
            defines: Editor);
        harness.Case(
            "FWR007 aliases, using static, global::, method group delegates [Desktop]",
            symbolResolutionSource,
            Array.Empty<string>(),
            defines: Desktop);

        // --- 5. Positive fixture: UniTask.RunOnThreadPool / SwitchToThreadPool vs Negative: UniTask.Delay ---
        var uniTaskSource = new[]
        {
            new Source("Runtime/UniTaskUser.cs", """
                using System.Threading.Tasks;
                using Cysharp.Threading.Tasks;

                namespace Game
                {
                    public class UniTaskUser
                    {
                        public async Task Work()
                        {
                            await UniTask.Delay(100);
                            await UniTask.RunOnThreadPool(() => { });
                            await UniTask.SwitchToThreadPool();
                        }
                    }
                }
                """)
        };

        harness.Case(
            "FWR007 UniTask.Delay clean, RunOnThreadPool & SwitchToThreadPool flagged [WebGL]",
            uniTaskSource,
            new[] { "FWR007@11", "FWR007@12" },
            references: new[] { uniTaskRef },
            defines: WebGl);
        harness.Case(
            "FWR007 UniTask clean [Desktop]",
            uniTaskSource,
            Array.Empty<string>(),
            references: new[] { uniTaskRef },
            defines: Desktop);

        // --- 6. Positive fixture: unguarded call in shared/common code compiled for WebGL ---
        var sharedCodeSource = new[]
        {
            new Source("common/SharedHelper.cs", """
                using System.Threading.Tasks;

                namespace Internal
                {
                    public static class SharedHelper
                    {
                        public static Task DoWork() => Task.Run(() => { });
                    }
                }
                """)
        };

        harness.Case(
            "FWR007 unguarded call in common/ flagged [WebGL]",
            sharedCodeSource,
            new[] { "FWR007@7" },
            assemblyName: "Framework.Common",
            defines: WebGl);
        harness.Case(
            "FWR007 unguarded call in common/ clean [Desktop]",
            sharedCodeSource,
            Array.Empty<string>(),
            assemblyName: "Framework.Common",
            defines: Desktop);

        // --- 7. Negative fixtures: safe .NET / Unity APIs under WebGL ---
        var safeApisSource = new[]
        {
            new Source("Runtime/SafeApis.cs", """
                using System;
                using System.Net.Sockets;
                using System.Threading;
                using System.Threading.Tasks;
                using Cysharp.Threading.Tasks;
                using UnityEngine.Networking;

                namespace Game
                {
                    public class SafeApis
                    {
                        public async Task<int> RunSafe(Task<int> input)
                        {
                            await UniTask.Delay(50);
                            var req = UnityWebRequest.Get("https://example.com");
                            var cts = new CancellationTokenSource();
                            var tcs = new TaskCompletionSource<int>();
                            var done = Task.CompletedTask;
                            var from = Task.FromResult(42);
                            ValueTask<int> vt = new ValueTask<int>(1);
                            var opt = new LingerOption(false, 0);
                            SocketException? ex = null;
                            var val = await input;
                            return val + await vt + (ex == null ? 0 : 1);
                        }
                    }
                }
                """)
        };

        harness.Case(
            "FWR007+FWR008+FWR009 safe APIs and await clean [WebGL]",
            safeApisSource,
            Array.Empty<string>(),
            references: new[] { uniTaskRef, unityWebRequestRef },
            defines: WebGl);

        // --- 8. Negative fixtures: preprocessor guards (#if !UNITY_WEBGL, #if UNITY_EDITOR) ---
        var guardedSource = new[]
        {
            new Source("Runtime/Guarded.cs", """
                using System.Net.Http;
                using System.Threading.Tasks;

                namespace Game
                {
                    public class Guarded
                    {
                        public void Run()
                        {
                #if !UNITY_WEBGL
                            Task.Run(() => { });
                            var c = new HttpClient();
                #endif
                #if UNITY_EDITOR
                            Task.Delay(10).Wait();
                #endif
                        }
                    }
                }
                """)
        };

        harness.Case("FWR007+FWR008+FWR009 preprocessor guarded paths clean [WebGL]", guardedSource, Array.Empty<string>(), defines: WebGl);
        harness.Case("FWR007+FWR008+FWR009 preprocessor guarded paths clean [Editor]", guardedSource, Array.Empty<string>(), defines: Editor);
        harness.Case("FWR007+FWR008+FWR009 preprocessor guarded paths clean [Desktop]", guardedSource, Array.Empty<string>(), defines: Desktop);

        // --- 9. Negative fixtures: unrelated user types with matching names ---
        var matchingNamesSource = new[]
        {
            new Source("Runtime/MatchingNames.cs", """
                using System;

                namespace Custom
                {
                    public static class MyTask
                    {
                        public static void Run(Action a) => a();
                        public static void Delay(int ms) { }
                    }

                    public static class Parallel
                    {
                        public static void For(int a, int b, Action<int> body) { }
                    }

                    public class HttpClient { }

                    public class Consumer
                    {
                        public void Use()
                        {
                            MyTask.Run(() => { });
                            MyTask.Delay(10);
                            Parallel.For(0, 5, _ => { });
                            var c = new HttpClient();
                        }
                    }
                }
                """)
        };

        harness.Case("FWR007+FWR008+FWR009 user types with matching names clean [WebGL]", matchingNamesSource, Array.Empty<string>(), defines: WebGl);

        // --- 10. Negative fixtures: Editor assemblies, Editor folders, Tests, Third-party ---
        var editorAsmSource = new[]
        {
            new Source("Tools/BuildHelper.cs", """
                using System.Net.Http;
                using System.Threading.Tasks;
                namespace Game.Editor
                {
                    public class BuildHelper
                    {
                        public void Run() { Task.Run(() => { }).Wait(); new HttpClient(); }
                    }
                }
                """)
        };

        harness.Case("FWR007+FWR008+FWR009 Editor assembly clean [WebGL]", editorAsmSource, Array.Empty<string>(), assemblyName: "Game.Editor", defines: WebGl);
        harness.Case("FWR007+FWR008+FWR009 Assembly-CSharp-Editor clean [WebGL]", editorAsmSource, Array.Empty<string>(), assemblyName: "Assembly-CSharp-Editor", defines: WebGl);
        harness.Case(
            "FWR007+FWR008+FWR009 Editor folder clean [WebGL]",
            new[] { new Source("client/core/Editor/Tool.cs", editorAsmSource[0].Text) },
            Array.Empty<string>(),
            defines: WebGl);
        harness.Case(
            "FWR007+FWR008+FWR009 Tests assembly clean [WebGL]",
            editorAsmSource,
            Array.Empty<string>(),
            assemblyName: "Game.Tests",
            defines: WebGl);
        harness.Case(
            "FWR007+FWR008+FWR009 Third-party Plugins clean [WebGL]",
            new[] { new Source("Assets/Plugins/Vendor.cs", editorAsmSource[0].Text) },
            Array.Empty<string>(),
            defines: WebGl);

        // --- 11. .editorconfig opt-in override (webgl_compat = true even without UNITY_WEBGL) ---
        harness.Case(
            "FWR007 editorconfig webgl_compat=true forces check without define",
            sharedCodeSource,
            new[] { "FWR007@7" },
            editorConfig: "framework_rules.webgl_compat = true",
            assemblyName: "Framework.Common",
            defines: Desktop);

        // --- 12. Methods on HttpClient / handlers / WebClient / WebRequest (I69) ---
        var httpMethodsSource = new[]
        {
            new Source("Runtime/HttpCaller.cs", """
                using System.Net;
                using System.Net.Http;

                namespace Game
                {
                    public class HttpCaller
                    {
                        public void Call(HttpClient client, HttpClientHandler h1, SocketsHttpHandler h2, WebClient wc, WebRequest req)
                        {
                            _ = client.GetStringAsync("https://example.com");
                            h1.Dispose();
                            h2.Dispose();
                            _ = wc.DownloadString("https://example.com");
                            _ = req.GetResponse();
                        }
                    }
                }
                """)
        };

        harness.Case(
            "FWR008 methods on HttpClient, handlers, WebClient, WebRequest flagged [WebGL]",
            httpMethodsSource,
            new[] { "FWR008@10", "FWR008@11", "FWR008@12", "FWR008@13", "FWR008@14" },
            defines: WebGl);

        // --- 13. nameof(...) does not trigger FWR007 / FWR009 (I70) ---
        var nameOfSource = new[]
        {
            new Source("Runtime/NameOfOnly.cs", """
                using System.Threading.Tasks;

                namespace Game
                {
                    public class NameOfOnly
                    {
                        public string Names()
                        {
                            return nameof(Task<int>.Result) + nameof(Task.Run) + nameof(ValueTask<int>.Result);
                        }
                    }
                }
                """)
        };

        harness.Case(
            "FWR007+FWR009 nameof does not trigger diagnostics [WebGL]",
            nameOfSource,
            Array.Empty<string>(),
            defines: WebGl);

        // --- 14. ConfiguredTaskAwaiter, ValueTaskAwaiter, ConfiguredValueTaskAwaiter, ValueTask<T>.Result (I71) ---
        var valueTaskBlockingSource = new[]
        {
            new Source("Runtime/ValueTaskBlocker.cs", """
                using System.Threading.Tasks;

                namespace Game
                {
                    public class ValueTaskBlocker
                    {
                        public void Block(Task task, Task<int> intTask, ValueTask vt, ValueTask<int> intVt)
                        {
                            task.ConfigureAwait(false).GetAwaiter().GetResult();
                            _ = intTask.ConfigureAwait(false).GetAwaiter().GetResult();
                            vt.GetAwaiter().GetResult();
                            _ = intVt.GetAwaiter().GetResult();
                            vt.ConfigureAwait(false).GetAwaiter().GetResult();
                            _ = intVt.ConfigureAwait(false).GetAwaiter().GetResult();
                            _ = intVt.Result;
                        }
                    }
                }
                """)
        };

        harness.Case(
            "FWR009 ConfiguredTaskAwaiter, ValueTaskAwaiter, ConfiguredValueTaskAwaiter, ValueTask.Result [WebGL]",
            valueTaskBlockingSource,
            new[] { "FWR009@9", "FWR009@10", "FWR009@11", "FWR009@12", "FWR009@13", "FWR009@14", "FWR009@15" },
            defines: WebGl);

        // --- 15. Property access on passed-in HttpClient / WebClient / WebRequest (I69) ---
        var httpPropsSource = new[]
        {
            new Source("Runtime/HttpProps.cs", """
                using System;
                using System.Net;
                using System.Net.Http;

                namespace Game
                {
                    public class HttpProps
                    {
                        public string Inspect(HttpClient client, HttpClientHandler h1, WebClient wc, WebRequest req)
                        {
                            client.Timeout = TimeSpan.FromSeconds(5);
                            _ = h1.UseCookies;
                            _ = wc.Encoding;
                            req.Method = "POST";
                            return nameof(HttpClient.Timeout);
                        }
                    }
                }
                """)
        };

        harness.Case(
            "FWR008 property access on passed-in HttpClient, handler, WebClient, WebRequest flagged and nameof clean [WebGL]",
            httpPropsSource,
            new[] { "FWR008@11", "FWR008@12", "FWR008@13", "FWR008@14" },
            defines: WebGl);
    }
}
