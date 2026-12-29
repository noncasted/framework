using System;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;

namespace Internal.Playtest.Editor;

[McpForUnityTool("playtest_snapshot", Description = "Capture a compact JSON snapshot of active DI scopes, state machines, UI stack/buttons, probes, and registered commands.")]
public static class PlaytestSnapshotTool
{
    public sealed class Parameters
    {
        [ToolParameter("Optional comma-separated sections to include: scopes,states,ui,probes,commands. Omit for all.", Required = false)]
        public string include { get; init; }

        [ToolParameter("Maximum scope tree depth (default 4).", Required = false, DefaultValue = "4")]
        public int max_depth { get; init; }
    }

    public static object HandleCommand(JObject parameters)
    {
        try
        {
            var sections = PlaytestMcpHelpers.GetStringSet(parameters, "include");
            var maxDepth = PlaytestMcpHelpers.GetInt(parameters, "max_depth", 4);

            var snapshot = PlaytestSnapshotCollector.Collect(
                includeScopes: sections == null || sections.Contains("scopes"),
                includeStates: sections == null || sections.Contains("states"),
                includeUi: sections == null || sections.Contains("ui"),
                includeProbes: sections == null || sections.Contains("probes"),
                includeCommands: sections == null || sections.Contains("commands"),
                maxDepth: maxDepth);

            return PlaytestMcpHelpers.Ok(snapshot);
        }
        catch (Exception exception)
        {
            return PlaytestMcpHelpers.Error(exception.Message);
        }
    }
}
