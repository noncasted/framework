using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using UnityEditor.Build;

namespace Global.Telemetry.Tests;

// Pure-JS HTTP crash fallback and pre-WASM boot crash script: node tests and HTML injection.
public class TelemetryHttpCrashTests
{
    private const string Script = "window.telemetryCrash = {};";

    [Test]
    public void Inject_GoesIntoTheHead()
    {
        var html = TelemetryCrashInjection.Inject(
            "<!DOCTYPE html>\n<html>\n<HEAD lang=\"en\">\n<script src=\"TemplateData/web-shell.js\"></script>\n</HEAD>\n</html>",
            Script);

        var script = html.IndexOf(Script);
        Assert.Greater(script, html.IndexOf("<HEAD lang=\"en\">"));
        Assert.Less(script, html.IndexOf("web-shell.js"));
        StringAssert.Contains($"<script {TelemetryCrashInjection.Marker}>", html);
    }

    [Test]
    public void Inject_APageThatHasIt_StaysAsItIs()
    {
        var html = TelemetryCrashInjection.Inject("<html><head></head></html>", Script);

        Assert.AreEqual(html, TelemetryCrashInjection.Inject(html, Script));
    }

    [Test]
    public void Inject_APageWithoutAHead_FailsTheBuild()
    {
        Assert.Throws<BuildFailedException>(() => TelemetryCrashInjection.Inject("<html><header></header></html>", Script));
    }

    [Test]
    public void ScriptPath_IsTheScriptOfTheModule()
    {
        StringAssert.Contains("window.telemetryCrash", File.ReadAllText(TelemetryCrashInjection.ScriptPath()));
    }

    [Test]
    public void JslibAndBootScript_OnNode()
    {
        var script = Path.Combine(TelemetrySources.ModuleFolder, "Tests~", "telemetry-http-crash.test.js");
        var info = new ProcessStartInfo("node", $"--test \"{script}\"")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var process = Process.Start(info);
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        Assert.AreEqual(0, process.ExitCode, output + errors.Result);
    }
}
