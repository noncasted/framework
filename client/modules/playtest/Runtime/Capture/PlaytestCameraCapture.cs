#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Internal.Playtest;

// Off-focus camera capture via temporary RenderTexture (never steals Editor GameView focus).
public static class PlaytestCameraCapture
{
    public static PlaytestCaptureResult CaptureToFile(
        Camera sourceCamera,
        string outputPath,
        int width = 1280,
        int height = 720,
        string baselinePath = null,
        float diffThreshold = 0.005f,
        byte channelTolerance = 6)
    {
        if (sourceCamera == null)
            throw new ArgumentNullException(nameof(sourceCamera));

        if (string.IsNullOrWhiteSpace(outputPath) == true)
            throw new ArgumentException("Output path is required.", nameof(outputPath));

        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), $"Invalid capture resolution {width}x{height}.");

        var directory = Path.GetDirectoryName(outputPath);

        if (string.IsNullOrEmpty(directory) == false)
            Directory.CreateDirectory(directory);

        var captured = RenderOffFocus(sourceCamera, width, height);

        try
        {
            File.WriteAllBytes(outputPath, captured.EncodeToPNG());

            if (string.IsNullOrWhiteSpace(baselinePath) == true || File.Exists(baselinePath) == false)
            {
                return new PlaytestCaptureResult
                {
                    Path = outputPath,
                    Camera = sourceCamera.name,
                    Width = width,
                    Height = height,
                    HasDiff = false
                };
            }

            var baseline = new Texture2D(2, 2, TextureFormat.RGB24, false);

            try
            {
                baseline.LoadImage(File.ReadAllBytes(baselinePath));
                var diffTexture = new Texture2D(width, height, TextureFormat.RGB24, false);

                try
                {
                    var metrics = PlaytestImageDiff.Compare(baseline, captured, channelTolerance, diffTexture);
                    var changed = metrics.SizeMismatch == true || metrics.ChangedPixelRatio > diffThreshold;
                    string diffPath = null;

                    if (changed == true && metrics.SizeMismatch == false)
                    {
                        diffPath = Path.ChangeExtension(outputPath, null) + ".diff.png";
                        File.WriteAllBytes(diffPath, diffTexture.EncodeToPNG());
                    }

                    return new PlaytestCaptureResult
                    {
                        Path = outputPath,
                        Camera = sourceCamera.name,
                        Width = width,
                        Height = height,
                        HasDiff = true,
                        Changed = changed,
                        ChangedPixelRatio = metrics.ChangedPixelRatio,
                        Rmse = metrics.Rmse,
                        DiffPath = diffPath
                    };
                }
                finally
                {
                    Object.DestroyImmediate(diffTexture);
                }
            }
            finally
            {
                Object.DestroyImmediate(baseline);
            }
        }
        finally
        {
            Object.DestroyImmediate(captured);
        }
    }

    public static Texture2D RenderOffFocus(Camera sourceCamera, int width, int height)
    {
        var previousTarget = sourceCamera.targetTexture;
        var previousAspect = sourceCamera.aspect;
        var previousActive = RenderTexture.active;
        var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);

        try
        {
            sourceCamera.targetTexture = rt;
            sourceCamera.aspect = (float)width / height;
            sourceCamera.Render();

            RenderTexture.active = rt;
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply(false, false);
            return texture;
        }
        finally
        {
            sourceCamera.targetTexture = previousTarget;
            sourceCamera.aspect = previousAspect;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
#endif
