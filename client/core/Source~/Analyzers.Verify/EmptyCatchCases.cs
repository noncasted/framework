using System;

namespace Framework.Analyzers.Verify;

// FWR010: empty catch blocks (exempting OperationCanceledException and derived types, and non-empty blocks).
internal static class EmptyCatchCases
{
    public static void Run(Harness harness)
    {
        harness.Case("FWR010 empty catch blocks reported", One("""
            using System;
            public class Sample
            {
                public void Run()
                {
                    try { }
                    catch { }

                    try { }
                    catch (Exception) { }

                    try { }
                    catch (InvalidOperationException ex) when (ex.Message.Length > 0) { }
                }
            }
            """), new[] { "FWR010@7", "FWR010@10", "FWR010@13" });

        harness.Case("FWR010 OperationCanceledException, TaskCanceledException, and non-empty catches allowed", One("""
            using System;
            using System.Threading.Tasks;
            public class Sample
            {
                public int Run()
                {
                    try { }
                    catch (OperationCanceledException) { }

                    try { }
                    catch (TaskCanceledException) { }

                    try { }
                    catch (Exception)
                    {
                        throw;
                    }

                    try { return 1; }
                    catch (InvalidOperationException)
                    {
                        return 0;
                    }
                }
            }
            """), Array.Empty<string>());

        harness.Case("FWR010 third-party code is skipped", new[]
        {
            new Source("Assets/Plugins/Vendor.cs", """
                public class Vendor
                {
                    public void Run() { try { } catch { } }
                }
                """)
        }, Array.Empty<string>());

        harness.Case("FWR010 test assemblies are skipped", One("""
            using System;
            public class FailureIsolationTests
            {
                public void Run() { try { } catch (Exception) { } }
            }
            """), Array.Empty<string>(), assemblyName: "Game.Tests");
    }

    private static Source[] One(string text)
    {
        return new[] { new Source("Runtime/Sample.cs", text) };
    }
}
