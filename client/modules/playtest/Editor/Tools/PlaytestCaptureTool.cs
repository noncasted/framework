using System;
using System.IO;
using MCPForUnity.Editor.Tools;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Internal.Playtest.Editor;

[McpForUnityTool("playtest_capture", Description = "Capture an off-focus camera screenshot to PNG without stealing Editor focus, with optional baseline diff.")]
public static class PlaytestCaptureTool
{
    public sealed class Parameters
    {
        [ToolParameter("Optional camera GameObject name. Omit to use ICurrentCamera or Camera.main.", Required = false)]
        public string camera { get; init; }

        [ToolParameter("Output PNG path. Omit to write under Temp/Playtest/.", Required = false)]
        public string output_path { get; init; }

        [ToolParameter("Capture width in pixels (default 1280).", Required = false, DefaultValue = "1280")]
        public int width { get; init; }

        [ToolParameter("Capture height in pixels (default 720).", Required = false, DefaultValue = "720")]
        public int height { get; init; }

        [ToolParameter("Optional baseline PNG path to compare against.", Required = false)]
        public string baseline_path { get; init; }

        [ToolParameter("Changed pixel ratio threshold (0..1, default 0.005).", Required = false, DefaultValue = "0.005")]
        public float diff_threshold { get; init; }

        [ToolParameter("Per-channel byte tolerance (0..255, default 6).", Required = false, DefaultValue = "6")]
        public int channel_tolerance { get; init; }
    }

    public static object HandleCommand(JObject parameters)
    {
        try
        {
            var cameraName = PlaytestMcpHelpers.GetString(parameters, "camera");
            var camera = PlaytestDriver.FindActiveCamera(cameraName);

            if (camera == null)
            {
                var detail = string.IsNullOrWhiteSpace(cameraName)
                    ? "No active Camera found."
                    : $"Camera '{cameraName}' not found.";
                return PlaytestMcpHelpers.Error(detail);
            }

            var outputPath = PlaytestMcpHelpers.GetString(parameters, "output_path");

            if (string.IsNullOrWhiteSpace(outputPath) == true)
            {
                var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
                outputPath = Path.Combine(projectRoot, "Temp", "Playtest", $"capture_{stamp}.png");
            }

            var width = PlaytestMcpHelpers.GetInt(parameters, "width", 1280);
            var height = PlaytestMcpHelpers.GetInt(parameters, "height", 720);
            var baselinePath = PlaytestMcpHelpers.GetString(parameters, "baseline_path");
            var diffThreshold = PlaytestMcpHelpers.GetFloat(parameters, "diff_threshold", 0.005f);
            var tolerance = (byte)Math.Clamp(PlaytestMcpHelpers.GetInt(parameters, "channel_tolerance", 6), 0, 255);

            var result = PlaytestCameraCapture.CaptureToFile(
                camera,
                outputPath,
                width,
                height,
                baselinePath,
                diffThreshold,
                tolerance);

            return PlaytestMcpHelpers.Ok(result);
        }
        catch (Exception exception)
        {
            return PlaytestMcpHelpers.Error(exception.Message);
        }
    }
}
