#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using UnityEngine;

namespace Internal.Playtest;

public readonly struct PlaytestDiffMetrics
{
    public PlaytestDiffMetrics(float changedPixelRatio, float rmse, bool sizeMismatch)
    {
        ChangedPixelRatio = changedPixelRatio;
        Rmse = rmse;
        SizeMismatch = sizeMismatch;
    }

    public float ChangedPixelRatio { get; }
    public float Rmse { get; }
    public bool SizeMismatch { get; }
}

public static class PlaytestImageDiff
{
    // Compares two textures with per-channel tolerance (0..255). Optionally writes a red-highlighted diff texture.
    public static PlaytestDiffMetrics Compare(
        Texture2D baseline,
        Texture2D current,
        byte channelTolerance = 6,
        Texture2D diffOutput = null)
    {
        if (baseline == null)
            throw new ArgumentNullException(nameof(baseline));

        if (current == null)
            throw new ArgumentNullException(nameof(current));

        if (baseline.width != current.width || baseline.height != current.height)
            return new PlaytestDiffMetrics(1f, 1f, sizeMismatch: true);

        var basePixels = baseline.GetPixels32();
        var currPixels = current.GetPixels32();
        var total = basePixels.Length;

        if (total == 0)
            return new PlaytestDiffMetrics(0f, 0f, sizeMismatch: false);

        Color32[] diffPixels = diffOutput != null ? new Color32[total] : null;
        var changedCount = 0;
        double sumSquaredError = 0d;

        for (var i = 0; i < total; i++)
        {
            var a = basePixels[i];
            var b = currPixels[i];

            var dr = Math.Abs(a.r - b.r);
            var dg = Math.Abs(a.g - b.g);
            var db = Math.Abs(a.b - b.b);

            var maxDelta = Math.Max(dr, Math.Max(dg, db));
            var isChanged = maxDelta > channelTolerance;

            if (isChanged == true)
                changedCount++;

            var nr = dr / 255.0;
            var ng = dg / 255.0;
            var nb = db / 255.0;
            sumSquaredError += (nr * nr + ng * ng + nb * nb) / 3.0;

            if (diffPixels != null)
            {
                diffPixels[i] = isChanged == true
                    ? new Color32(255, 32, 32, 255)
                    : new Color32((byte)(b.r / 3), (byte)(b.g / 3), (byte)(b.b / 3), 255);
            }
        }

        if (diffOutput != null)
        {
            diffOutput.SetPixels32(diffPixels);
            diffOutput.Apply(false, false);
        }

        var ratio = (float)changedCount / total;
        var rmse = (float)Math.Sqrt(sumSquaredError / total);
        return new PlaytestDiffMetrics(ratio, rmse, sizeMismatch: false);
    }
}
#endif
