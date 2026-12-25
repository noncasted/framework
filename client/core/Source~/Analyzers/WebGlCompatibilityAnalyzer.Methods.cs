using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Framework.Analyzers;

public sealed partial class WebGlCompatibilityAnalyzer
{
    private static void CheckMethod(OperationAnalysisContext context, IMethodSymbol method, ITypeSymbol? receiverType, Location location, WellKnownSymbols s)
    {
        var original = method.OriginalDefinition;
        var containingType = original.ContainingType?.OriginalDefinition;

        if (containingType == null)
            return;

        // FWR007: Threading / TPL / Timers
        if (SymbolEquals(containingType, s.Task))
        {
            if (original.Name == "Run")
            {
                Report(context, Rules.WebGlThreading, location, "System.Threading.Tasks.Task.Run",
                    "use UniTask / Awaitable on main thread or guard with #if !UNITY_WEBGL");
                return;
            }

            if (original.Name == "Delay")
            {
                Report(context, Rules.WebGlThreading, location, "System.Threading.Tasks.Task.Delay",
                    "use UniTask.Delay or Awaitable.WaitForSecondsAsync");
                return;
            }

            if (original.Name is "Wait" or "WaitAll" or "WaitAny")
            {
                Report(context, Rules.WebGlBlockingWait, location, $"System.Threading.Tasks.Task.{original.Name}",
                    "await the task instead of blocking the main thread");
                return;
            }
        }

        if (SymbolEquals(containingType, s.TaskFactory) || SymbolEquals(containingType, s.TaskFactoryOfT))
        {
            if (original.Name == "StartNew")
            {
                Report(context, Rules.WebGlThreading, location, $"{containingType.Name}.StartNew",
                    "schedules on ThreadPool by default; use UniTask / Awaitable");
                return;
            }
        }

        if (SymbolEquals(containingType, s.ThreadPool))
        {
            if (original.Name is "QueueUserWorkItem" or "UnsafeQueueUserWorkItem"
                or "RegisterWaitForSingleObject" or "UnsafeRegisterWaitForSingleObject")
            {
                Report(context, Rules.WebGlThreading, location, $"System.Threading.ThreadPool.{original.Name}",
                    "ThreadPool is unavailable on WebGL");
                return;
            }
        }

        if (SymbolEquals(containingType, s.Thread))
        {
            if (original.Name == "Start")
            {
                Report(context, Rules.WebGlThreading, location, "System.Threading.Thread.Start",
                    "managed threads are not supported on WebGL");
                return;
            }

            if (original.Name is "Sleep" or "Join")
            {
                Report(context, Rules.WebGlBlockingWait, location, $"System.Threading.Thread.{original.Name}",
                    "blocks the WebGL main thread; use UniTask.Delay / Awaitable");
                return;
            }
        }

        if (SymbolEquals(containingType, s.Parallel))
        {
            if (original.Name is "For" or "ForEach" or "ForEachAsync" or "Invoke")
            {
                Report(context, Rules.WebGlThreading, location, $"System.Threading.Tasks.Parallel.{original.Name}",
                    "use a sequential loop or Unity Jobs/Burst instead");
                return;
            }
        }

        if (SymbolEquals(containingType, s.ParallelEnumerable)
            && original.Name is "AsParallel" or "Range" or "Repeat")
        {
            Report(context, Rules.WebGlThreading, location, $"System.Linq.ParallelEnumerable.{original.Name}",
                "PLINQ relies on ThreadPool; use sequential loops or Enumerable");
            return;
        }

        if (SymbolEquals(containingType, s.CancellationTokenSource) && original.Name == "CancelAfter")
        {
            Report(context, Rules.WebGlThreading, location, "System.Threading.CancellationTokenSource.CancelAfter",
                "relies on System.Threading.Timer which cannot fire on WebGL; use UniTask timeout");
            return;
        }

        if (SymbolEquals(containingType, s.UniTask))
        {
            if (original.Name is "RunOnThreadPool" or "SwitchToThreadPool" or "Run")
            {
                Report(context, Rules.WebGlThreading, location, $"Cysharp.Threading.Tasks.UniTask.{original.Name}",
                    "calls ThreadPool.QueueUserWorkItem without a WebGL guard");
                return;
            }
        }

        if ((SymbolEquals(containingType, s.FileStream)
                || (s.FileStream != null && receiverType != null && InheritsFromOrEquals(receiverType, s.FileStream)))
            && original.Name is "ReadAsync" or "WriteAsync" or "FlushAsync" or "CopyToAsync")
        {
            Report(context, Rules.WebGlThreading, location, $"System.IO.FileStream.{original.Name}",
                "async FileStream I/O relies on ThreadPool and hangs WebGL; use synchronous I/O on MEMFS");
            return;
        }

        // FWR008: Networking / HTTP
        var isObjectMethod = containingType.SpecialType == SpecialType.System_Object;

        if (SymbolEquals(containingType, s.HttpClient)
            || (!isObjectMethod && s.HttpClient != null && receiverType != null && InheritsFromOrEquals(receiverType, s.HttpClient)))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.Http.HttpClient.{original.Name}",
                "default handler hangs on WebGL; use UnityWebRequest");
            return;
        }

        if (SymbolEquals(containingType, s.HttpClientHandler)
            || (!isObjectMethod && s.HttpClientHandler != null && receiverType != null && InheritsFromOrEquals(receiverType, s.HttpClientHandler)))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.Http.HttpClientHandler.{original.Name}",
                "unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (SymbolEquals(containingType, s.SocketsHttpHandler)
            || (!isObjectMethod && s.SocketsHttpHandler != null && receiverType != null && InheritsFromOrEquals(receiverType, s.SocketsHttpHandler)))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.Http.SocketsHttpHandler.{original.Name}",
                "uses raw sockets unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (SymbolEquals(containingType, s.WebClient)
            || (!isObjectMethod && s.WebClient != null && receiverType != null && InheritsFromOrEquals(receiverType, s.WebClient)))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.WebClient.{original.Name}",
                "unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (SymbolEquals(containingType, s.WebRequest)
            || (!isObjectMethod && s.WebRequest != null && receiverType != null && InheritsFromOrEquals(receiverType, s.WebRequest)))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.WebRequest.{original.Name}",
                "use UnityWebRequest instead");
            return;
        }

        if (SymbolEquals(containingType, s.HttpWebRequest))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.HttpWebRequest.{original.Name}",
                "use UnityWebRequest instead");
            return;
        }

        if (SymbolEquals(containingType, s.Socket)
            || SymbolEquals(containingType, s.TcpClient)
            || SymbolEquals(containingType, s.TcpListener)
            || SymbolEquals(containingType, s.UdpClient)
            || SymbolEquals(containingType, s.NetworkStream))
        {
            Report(context, Rules.WebGlNetworking, location, $"{containingType.ToDisplayString()}.{original.Name}",
                "raw POSIX sockets are unavailable in browser sandboxes");
            return;
        }

        if (SymbolEquals(containingType, s.ClientWebSocket))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.WebSockets.ClientWebSocket.{original.Name}",
                "use framework JsWebSocket on WebGL");
            return;
        }

        if (SymbolEquals(containingType, s.Dns))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.Dns.{original.Name}",
                "DNS socket lookups are unavailable in browser sandboxes");
            return;
        }

        // FWR009: Blocking waits
        if (SymbolEquals(containingType, s.TaskAwaiter)
            || SymbolEquals(containingType, s.TaskAwaiterOfT)
            || SymbolEquals(containingType, s.ConfiguredTaskAwaiter)
            || SymbolEquals(containingType, s.ConfiguredTaskAwaiterOfT)
            || SymbolEquals(containingType, s.ValueTaskAwaiter)
            || SymbolEquals(containingType, s.ValueTaskAwaiterOfT)
            || SymbolEquals(containingType, s.ConfiguredValueTaskAwaiter)
            || SymbolEquals(containingType, s.ConfiguredValueTaskAwaiterOfT))
        {
            if (original.Name == "GetResult")
            {
                Report(context, Rules.WebGlBlockingWait, location, $"{containingType.Name}.GetResult",
                    "await the task instead of blocking with GetAwaiter().GetResult()");
                return;
            }
        }

        if (s.WaitHandle != null && InheritsFromOrEquals(containingType, s.WaitHandle))
        {
            if (original.Name is "WaitOne" or "WaitAll" or "WaitAny" or "SignalAndWait")
            {
                Report(context, Rules.WebGlBlockingWait, location, $"{containingType.ToDisplayString()}.{original.Name}",
                    "blocking WaitHandle calls hang or are no-ops on WebGL");
                return;
            }
        }

        if ((SymbolEquals(containingType, s.ManualResetEventSlim) || SymbolEquals(containingType, s.SemaphoreSlim))
            && original.Name == "Wait")
        {
            Report(context, Rules.WebGlBlockingWait, location, $"{containingType.ToDisplayString()}.Wait",
                "blocks the single-threaded WebGL main thread");
        }
    }

    private static void CheckNetworkingProperty(OperationAnalysisContext context, IPropertySymbol property, ITypeSymbol? receiverType, Location location, WellKnownSymbols s)
    {
        var containingType = property.ContainingType?.OriginalDefinition;

        if (containingType == null)
            return;

        if (MatchesOrInherits(containingType, receiverType, s.HttpClient))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.Http.HttpClient.{property.Name}",
                "default handler hangs on WebGL; use UnityWebRequest");
            return;
        }

        if (MatchesOrInherits(containingType, receiverType, s.HttpClientHandler))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.Http.HttpClientHandler.{property.Name}",
                "unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (MatchesOrInherits(containingType, receiverType, s.SocketsHttpHandler))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.Http.SocketsHttpHandler.{property.Name}",
                "uses raw sockets unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (MatchesOrInherits(containingType, receiverType, s.WebClient))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.WebClient.{property.Name}",
                "unsupported on WebGL; use UnityWebRequest");
            return;
        }

        if (MatchesOrInherits(containingType, receiverType, s.WebRequest))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.WebRequest.{property.Name}",
                "use UnityWebRequest instead");
            return;
        }

        if (MatchesOrInherits(containingType, receiverType, s.HttpWebRequest))
        {
            Report(context, Rules.WebGlNetworking, location, $"System.Net.HttpWebRequest.{property.Name}",
                "use UnityWebRequest instead");
        }
    }

    private static bool MatchesOrInherits(INamedTypeSymbol containingType, ITypeSymbol? receiverType, INamedTypeSymbol? target)
    {
        if (target == null)
            return false;

        return SymbolEquals(containingType, target)
            || (receiverType != null && InheritsFromOrEquals(receiverType, target));
    }
}
