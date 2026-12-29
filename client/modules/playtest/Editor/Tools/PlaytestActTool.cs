using System;
using System.Threading;
using System.Threading.Tasks;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;

namespace Internal.Playtest.Editor;

[McpForUnityTool("playtest_act", Description = "Trigger a semantic UI click (kind='ui_click') or execute an opt-in IPlaytestCommand (kind='command').")]
public static class PlaytestActTool
{
    public sealed class Parameters
    {
        [ToolParameter("Action kind: 'ui_click' or 'command'.", Required = true)]
        public string kind { get; init; }

        [ToolParameter("Target UI semantic ID (e.g. 'MenuBindings/PlayButton') or IPlaytestCommand name.", Required = true)]
        public string target { get; init; }

        [ToolParameter("Optional JSON arguments object for kind='command'.", Required = false)]
        public string args { get; init; }

        [ToolParameter("Command timeout in milliseconds (default 10000).", Required = false, DefaultValue = "10000")]
        public int timeout_ms { get; init; }
    }

    public static async Task<object> HandleCommand(JObject parameters)
    {
        try
        {
            var kind = PlaytestMcpHelpers.GetString(parameters, "kind");
            var target = PlaytestMcpHelpers.GetString(parameters, "target");

            if (string.IsNullOrWhiteSpace(kind) == true)
                return PlaytestMcpHelpers.Error("Parameter 'kind' is required ('ui_click' or 'command').");

            if (string.IsNullOrWhiteSpace(target) == true)
                return PlaytestMcpHelpers.Error("Parameter 'target' is required.");

            if (string.Equals(kind, "ui_click", StringComparison.OrdinalIgnoreCase) == true)
            {
                if (PlaytestDriver.TryClickUi(target, out var error) == false)
                    return PlaytestMcpHelpers.Error(error);

                return PlaytestMcpHelpers.Ok(new { kind = "ui_click", target, clicked = true });
            }

            if (string.Equals(kind, "command", StringComparison.OrdinalIgnoreCase) == true)
            {
                var args = PlaytestMcpHelpers.GetObjectArgs(parameters, "args");
                var timeoutMs = PlaytestMcpHelpers.GetInt(parameters, "timeout_ms", 10000);
                using var cts = new CancellationTokenSource(Math.Max(100, timeoutMs));
                var result = await PlaytestDriver.ExecuteCommandAsync(target, args, cts.Token);
                return PlaytestMcpHelpers.Ok(new { kind = "command", target, result });
            }

            return PlaytestMcpHelpers.Error($"Unknown kind '{kind}'. Expected 'ui_click' or 'command'.");
        }
        catch (Exception exception)
        {
            return PlaytestMcpHelpers.Error(exception.Message);
        }
    }
}
