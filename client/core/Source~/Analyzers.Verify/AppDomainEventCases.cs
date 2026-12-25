using System;
using Microsoft.CodeAnalysis;

namespace Framework.Analyzers.Verify;

// FWR014: System.AppDomain event subscriptions (+=) in client assemblies.
internal static class AppDomainEventCases
{
    public static void Run(Harness harness)
    {
        var unityRef = Harness.Library("UnityEngine.CoreModule", """
            namespace UnityEngine { public class Object { } }
            """);

        var source = new[]
        {
            new Source("Runtime/Lifecycle.cs", """
                using System;
                public class Lifecycle
                {
                    public void Subscribe()
                    {
                        AppDomain.CurrentDomain.ProcessExit += OnExit;
                        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
                        AppDomain.CurrentDomain.DomainUnload += OnExit;
                        AppDomain.CurrentDomain.ProcessExit -= OnExit;
                    }

                    private void OnExit(object? sender, EventArgs e) { }
                    private void OnUnhandled(object sender, UnhandledExceptionEventArgs e) { }
                }
                """)
        };

        harness.Case("FWR014 client += subscriptions reported, -= unsubscribe allowed", source,
            new[] { "FWR014@6", "FWR014@7", "FWR014@8" }, references: new[] { unityRef });

        harness.Case("FWR014 backend assembly without Unity reference is skipped", source,
            Array.Empty<string>(), assemblyName: "Backend.Service");

        harness.Case("FWR014 client Tests assembly is skipped", source,
            Array.Empty<string>(), assemblyName: "Game.Tests", references: new[] { unityRef });

        harness.Case("FWR014 third-party code is skipped", new[]
        {
            new Source("Assets/Plugins/Vendor.cs", source[0].Text)
        }, Array.Empty<string>(), references: new[] { unityRef });
    }
}
