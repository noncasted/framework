using System;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;

namespace Internal.Playtest.Editor;

[McpForUnityTool("playtest_time", Description = "Control the active Updater: pause, continue, speed, or deterministic step.")]
public static class PlaytestTimeTool
{
    public sealed class Parameters
    {
        [ToolParameter("Action: 'pause', 'continue', 'speed', or 'step'.", Required = true)]
        public string action { get; init; }

        [ToolParameter("Number of frames to step when action='step' (default 1).", Required = false, DefaultValue = "1")]
        public int frames { get; init; }

        [ToolParameter("Delta seconds per step when action='step' (default 0.0166667).", Required = false, DefaultValue = "0.0166667")]
        public float dt { get; init; }

        [ToolParameter("Updater speed multiplier when action='speed' (default 1).", Required = false, DefaultValue = "1")]
        public float speed { get; init; }

        [ToolParameter("Also run FixedUpdate passes when action='step' (default false).", Required = false, DefaultValue = "false")]
        public bool include_fixed { get; init; }
    }

    public static object HandleCommand(JObject parameters)
    {
        try
        {
            var action = PlaytestMcpHelpers.GetString(parameters, "action");

            if (string.IsNullOrWhiteSpace(action) == true)
                return PlaytestMcpHelpers.Error("Parameter 'action' is required ('pause', 'continue', 'speed', 'step').");

            var updater = PlaytestDriver.FindUpdater();

            if (updater == null)
                return PlaytestMcpHelpers.Error("No active Updater found in scene or DI scopes.");

            switch (action.ToLowerInvariant())
            {
                case "pause":
                    updater.Pause();
                    break;
                case "continue":
                    updater.Continue();
                    break;
                case "speed":
                    updater.SetSpeed(PlaytestMcpHelpers.GetFloat(parameters, "speed", 1f));
                    break;
                case "step":
                {
                    var frames = PlaytestMcpHelpers.GetInt(parameters, "frames", 1);
                    var dt = PlaytestMcpHelpers.GetFloat(parameters, "dt", 1f / 60f);
                    var includeFixed = PlaytestMcpHelpers.GetBool(parameters, "include_fixed", false);
                    PlaytestDriver.StepUpdater(updater, frames, dt, includeFixed);
                    break;
                }
                default:
                    return PlaytestMcpHelpers.Error($"Unknown action '{action}'. Expected 'pause', 'continue', 'speed', or 'step'.");
            }

            return PlaytestMcpHelpers.Ok(new
            {
                action,
                speed = updater.Speed.Value,
                paused = updater.IsPaused
            });
        }
        catch (Exception exception)
        {
            return PlaytestMcpHelpers.Error(exception.Message);
        }
    }
}
