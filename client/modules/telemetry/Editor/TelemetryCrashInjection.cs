using Internal;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Global.Telemetry;

// Puts WebTemplate~/telemetry-crash.js into the <head> of the index.html of a web build (BuiltPageScripts), so a
// template that configures window.telemetryCrash reports load failures before Unity starts and hands off to
// TelemetryHttp.jslib once the client initializes.
public class TelemetryCrashInjection : IPostprocessBuildWithReport
{
    public const string Marker = "data-telemetry-crash";

    public int callbackOrder => 1;

    public void OnPostprocessBuild(BuildReport report)
    {
        BuiltPageScripts.InjectIntoBuild(report, Marker, ScriptPath());
    }

    public static string Inject(string html, string script)
    {
        return BuiltPageScripts.Inject(html, Marker, script);
    }

    public static string ScriptPath()
    {
        return BuiltPageScripts.ScriptPath(typeof(TelemetryCrashInjection), "telemetry-crash.js");
    }
}
