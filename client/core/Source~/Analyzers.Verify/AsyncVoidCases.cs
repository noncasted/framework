using System;

namespace Framework.Analyzers.Verify;

// FWR011: async void methods and local functions (exempting standard (object, EventArgs) event handlers).
internal static class AsyncVoidCases
{
    public static void Run(Harness harness)
    {
        harness.Case("FWR011 async void methods and local functions reported", One("""
            using System.Threading.Tasks;
            public class Sample
            {
                public async void FireAndForget()
                {
                    await Task.CompletedTask;
                }

                public void Outer()
                {
                    async void Local()
                    {
                        await Task.CompletedTask;
                    }

                    Local();
                }
            }
            """), new[] { "FWR011@4", "FWR011@11" });

        harness.Case("FWR011 async Task, sync void, and (object, EventArgs) event handlers allowed", One("""
            using System;
            using System.Threading.Tasks;
            public sealed class CustomEventArgs : EventArgs { }
            public class Sample
            {
                public void SyncMethod() { }

                public async Task AsyncTaskMethod()
                {
                    await Task.CompletedTask;
                }

                public async void OnClicked(object sender, EventArgs args)
                {
                    await Task.CompletedTask;
                }

                public async void OnCustom(object sender, CustomEventArgs args)
                {
                    await Task.CompletedTask;
                }
            }
            """), Array.Empty<string>());

        harness.Case("FWR011 non-EventArgs two-parameter async void is still reported", One("""
            using System.Threading.Tasks;
            public class Sample
            {
                public async void OnSomething(object sender, string payload)
                {
                    await Task.CompletedTask;
                }
            }
            """), new[] { "FWR011@4" });

        harness.Case("FWR011 third-party code is skipped", new[]
        {
            new Source("Assets/Plugins/Vendor.cs", """
                using System.Threading.Tasks;
                public class Vendor
                {
                    public async void Run() { await Task.CompletedTask; }
                }
                """)
        }, Array.Empty<string>());
    }

    private static Source[] One(string text)
    {
        return new[] { new Source("Runtime/Sample.cs", text) };
    }
}
