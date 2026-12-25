using Microsoft.CodeAnalysis;

namespace Framework.Analyzers;

public sealed partial class WebGlCompatibilityAnalyzer
{
    private sealed class WellKnownSymbols
    {
        public INamedTypeSymbol? Task { get; private set; }
        public INamedTypeSymbol? TaskOfT { get; private set; }
        public INamedTypeSymbol? TaskFactory { get; private set; }
        public INamedTypeSymbol? TaskFactoryOfT { get; private set; }
        public INamedTypeSymbol? TaskAwaiter { get; private set; }
        public INamedTypeSymbol? TaskAwaiterOfT { get; private set; }
        public INamedTypeSymbol? ConfiguredTaskAwaiter { get; private set; }
        public INamedTypeSymbol? ConfiguredTaskAwaiterOfT { get; private set; }
        public INamedTypeSymbol? ValueTaskOfT { get; private set; }
        public INamedTypeSymbol? ValueTaskAwaiter { get; private set; }
        public INamedTypeSymbol? ValueTaskAwaiterOfT { get; private set; }
        public INamedTypeSymbol? ConfiguredValueTaskAwaiter { get; private set; }
        public INamedTypeSymbol? ConfiguredValueTaskAwaiterOfT { get; private set; }
        public INamedTypeSymbol? ThreadPool { get; private set; }
        public INamedTypeSymbol? Thread { get; private set; }
        public INamedTypeSymbol? Timer { get; private set; }
        public INamedTypeSymbol? CancellationTokenSource { get; private set; }
        public INamedTypeSymbol? Parallel { get; private set; }
        public INamedTypeSymbol? ParallelEnumerable { get; private set; }
        public INamedTypeSymbol? WaitHandle { get; private set; }
        public INamedTypeSymbol? ManualResetEventSlim { get; private set; }
        public INamedTypeSymbol? SemaphoreSlim { get; private set; }
        public INamedTypeSymbol? FileStream { get; private set; }
        public INamedTypeSymbol? UniTask { get; private set; }
        public INamedTypeSymbol? HttpClient { get; private set; }
        public INamedTypeSymbol? HttpClientHandler { get; private set; }
        public INamedTypeSymbol? SocketsHttpHandler { get; private set; }
        public INamedTypeSymbol? WebRequest { get; private set; }
        public INamedTypeSymbol? HttpWebRequest { get; private set; }
        public INamedTypeSymbol? WebClient { get; private set; }
        public INamedTypeSymbol? Socket { get; private set; }
        public INamedTypeSymbol? TcpClient { get; private set; }
        public INamedTypeSymbol? TcpListener { get; private set; }
        public INamedTypeSymbol? UdpClient { get; private set; }
        public INamedTypeSymbol? NetworkStream { get; private set; }
        public INamedTypeSymbol? ClientWebSocket { get; private set; }
        public INamedTypeSymbol? Dns { get; private set; }

        public static WellKnownSymbols Create(Compilation compilation)
        {
            return new WellKnownSymbols
            {
                Task = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task"),
                TaskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1"),
                TaskFactory = compilation.GetTypeByMetadataName("System.Threading.Tasks.TaskFactory"),
                TaskFactoryOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.TaskFactory`1"),
                TaskAwaiter = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.TaskAwaiter"),
                TaskAwaiterOfT = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.TaskAwaiter`1"),
                ConfiguredTaskAwaiter = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ConfiguredTaskAwaitable+ConfiguredTaskAwaiter"),
                ConfiguredTaskAwaiterOfT = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1+ConfiguredTaskAwaiter"),
                ValueTaskOfT = compilation.GetTypeByMetadataName("System.Threading.Tasks.ValueTask`1"),
                ValueTaskAwaiter = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ValueTaskAwaiter"),
                ValueTaskAwaiterOfT = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ValueTaskAwaiter`1"),
                ConfiguredValueTaskAwaiter = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable+ConfiguredValueTaskAwaiter"),
                ConfiguredValueTaskAwaiterOfT = compilation.GetTypeByMetadataName("System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1+ConfiguredValueTaskAwaiter"),
                ThreadPool = compilation.GetTypeByMetadataName("System.Threading.ThreadPool"),
                Thread = compilation.GetTypeByMetadataName("System.Threading.Thread"),
                Timer = compilation.GetTypeByMetadataName("System.Threading.Timer"),
                CancellationTokenSource = compilation.GetTypeByMetadataName("System.Threading.CancellationTokenSource"),
                Parallel = compilation.GetTypeByMetadataName("System.Threading.Tasks.Parallel"),
                ParallelEnumerable = compilation.GetTypeByMetadataName("System.Linq.ParallelEnumerable"),
                WaitHandle = compilation.GetTypeByMetadataName("System.Threading.WaitHandle"),
                ManualResetEventSlim = compilation.GetTypeByMetadataName("System.Threading.ManualResetEventSlim"),
                SemaphoreSlim = compilation.GetTypeByMetadataName("System.Threading.SemaphoreSlim"),
                FileStream = compilation.GetTypeByMetadataName("System.IO.FileStream"),
                UniTask = compilation.GetTypeByMetadataName("Cysharp.Threading.Tasks.UniTask"),
                HttpClient = compilation.GetTypeByMetadataName("System.Net.Http.HttpClient"),
                HttpClientHandler = compilation.GetTypeByMetadataName("System.Net.Http.HttpClientHandler"),
                SocketsHttpHandler = compilation.GetTypeByMetadataName("System.Net.Http.SocketsHttpHandler"),
                WebRequest = compilation.GetTypeByMetadataName("System.Net.WebRequest"),
                HttpWebRequest = compilation.GetTypeByMetadataName("System.Net.HttpWebRequest"),
                WebClient = compilation.GetTypeByMetadataName("System.Net.WebClient"),
                Socket = compilation.GetTypeByMetadataName("System.Net.Sockets.Socket"),
                TcpClient = compilation.GetTypeByMetadataName("System.Net.Sockets.TcpClient"),
                TcpListener = compilation.GetTypeByMetadataName("System.Net.Sockets.TcpListener"),
                UdpClient = compilation.GetTypeByMetadataName("System.Net.Sockets.UdpClient"),
                NetworkStream = compilation.GetTypeByMetadataName("System.Net.Sockets.NetworkStream"),
                ClientWebSocket = compilation.GetTypeByMetadataName("System.Net.WebSockets.ClientWebSocket"),
                Dns = compilation.GetTypeByMetadataName("System.Net.Dns"),
            };
        }
    }
}
