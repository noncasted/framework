using System;
using Microsoft.CodeAnalysis;

namespace Framework.Analyzers.Verify;

// FWR012: direct UnityEngine.Debug.Log* and System.Console.Write* calls.
internal static class DirectLoggingCases
{
    public static void Run(Harness harness)
    {
        var unityRef = Harness.Library("UnityEngine.CoreModule", """
            using System;
            namespace UnityEngine
            {
                public enum LogType { Error, Assert, Warning, Log, Exception }
                public enum LogOption { None, NoStacktrace }
                public class Object { }
                public static class Debug
                {
                    public static void Log(object message) { }
                    public static void LogWarning(object message) { }
                    public static void LogError(object message) { }
                    public static void LogException(Exception exception) { }
                    public static void LogFormat(LogType logType, LogOption logOption, Object context, string format, params object[] args) { }
                    public static void LogWarningFormat(string format, params object[] args) { }
                    public static void LogErrorFormat(string format, params object[] args) { }
                    public static void LogAssertion(object message) { }
                    public static void LogAssertionFormat(string format, params object[] args) { }
                    public static void Assert(bool condition) { }
                }
            }
            """);

        harness.Case("FWR012 Debug.Log* and Console.Write* reported in runtime and editor", new[]
        {
            new Source("Runtime/Sample.cs", """
                using System;
                using UnityEngine;
                public class Sample
                {
                    public void Run()
                    {
                        Debug.Log("a");
                        Debug.LogWarning("b");
                        Debug.LogError("c");
                        Debug.LogException(new Exception());
                        Debug.LogFormat(LogType.Log, LogOption.None, null, "{0}", "d");
                        Debug.LogWarningFormat("{0}", "e");
                        Debug.LogErrorFormat("{0}", "f");
                        Debug.LogAssertion("g");
                        Debug.LogAssertionFormat("{0}", "h");
                        Console.Write("i");
                        Console.WriteLine("j");
                    }
                }
                """)
        }, new[]
        {
            "FWR012@7", "FWR012@8", "FWR012@9", "FWR012@10", "FWR012@11",
            "FWR012@12", "FWR012@13", "FWR012@14", "FWR012@15", "FWR012@16", "FWR012@17"
        }, references: new[] { unityRef });

        harness.Case("FWR012 Editor code is checked too", new[]
        {
            new Source("Editor/Tool.cs", """
                using UnityEngine;
                public class Tool
                {
                    public void Run() { Debug.Log("editor"); }
                }
                """)
        }, new[] { "FWR012@4" }, assemblyName: "Game.Editor", references: new[] { unityRef });

        harness.Case("FWR012 Debug.Assert, custom Debug, Tests, ThirdParty, and pragma are clean", new[]
        {
            new Source("Runtime/Clean.cs", """
                using UnityEngine;
                public class Clean
                {
                    public void Run()
                    {
                        Debug.Assert(true);
                #pragma warning disable FWR012
                        Debug.Log("suppressed");
                #pragma warning restore FWR012
                    }
                }
                """),
            new Source("Tests/SampleTests.cs", """
                using System;
                using UnityEngine;
                public class SampleTests
                {
                    public void Run() { Debug.Log("t"); Console.WriteLine("t"); }
                }
                """),
            new Source("Assets/Plugins/Vendor.cs", """
                using UnityEngine;
                public class Vendor
                {
                    public void Run() { Debug.Log("v"); }
                }
                """)
        }, Array.Empty<string>(), references: new[] { unityRef });
    }
}
