using System;
using UnityEngine;

namespace Global.Resolution
{
    // The numbers of the adaptive render resolution (AdaptiveResolutionRule) of a phone or a tablet in the Auto mode: the render
    // pixel ratio steps down while the frames come late and back up once they keep the rate, so a weak GPU gets the frame rate
    // and a strong one the full ratio. A level is one step: the ratio of the mode times Step to the power of the level, never
    // under MinRatio (the page keeps it there: the deeper levels change nothing and are given up as not paying).
    [Serializable]
    public class AdaptiveResolutionOptions
    {
        [SerializeField] [Range(0.5f, 0.99f)] private float _step = 0.9f;
        [SerializeField] [Min(0.5f)] private float _minRatio = 1f;
        [SerializeField] [Min(0)] private int _maxLevel = 8;
        [SerializeField] [Min(0)] private int _iosStartLevel = 7;
        [SerializeField] [Min(1)] private int _maxRate = 60;
        [SerializeField] [Min(0.1f)] private float _windowSeconds = 1f;
        [SerializeField] [Min(1f)] private float _slowInterval = 1.06f;
        [SerializeField] [Min(1f)] private float _keptInterval = 1.03f;
        [SerializeField] [Min(1)] private int _dropWindows = 3;
        [SerializeField] [Min(1f)] private float _riseSeconds = 30f;
        [SerializeField] [Range(0.5f, 1f)] private float _gain = 0.95f;

        // The factor of the render pixel ratio per level (0.9: 19% fewer pixels).
        public float Step => _step;

        // The lowest render pixel ratio the levels go to: 1, a canvas pixel per CSS pixel (iPad 7 keeps 60 only there, 1080x740;
        // Redmi 12 at 1.2).
        public float MinRatio => _minRatio;

        public int MaxLevel => _maxLevel;

        // The level of the first start on iOS and iPadOS (no level remembered yet): their GPU is bound at the full ratio
        // already (iPad 7: 23 fps at DPR 2, 59 at 1), so they begin low and step up while the rate is kept.
        public int IosStartLevel => _iosStartLevel;

        // The highest rate aimed at: the target of the frame rate limit when it is lower, this one without a limit (a 120 Hz
        // screen is not a reason to drop the resolution).
        public int MaxRate => _maxRate;

        // The intervals of the frames are averaged over a window of this length; a frame later than a window after the previous
        // one (a hidden tab, a load) starts the count anew.
        public float WindowSeconds => _windowSeconds;

        // A window is slow when its average interval is above the target interval times SlowInterval, and keeps the rate when
        // it is at most the target times KeptInterval. Windows at 60 on a phone measure 59.5-59.7 a second (1.005); a steady 55
        // (1.09) must count as slow, or a level that misses the rate by a little stays (Redmi 12, 2026-12-04).
        public float SlowInterval => _slowInterval;
        public float KeptInterval => _keptInterval;

        // So many slow windows in a row step the level down.
        public int DropWindows => _dropWindows;

        // So long keeping the rate steps the level up once; a step up that brings slow windows back goes back down and is not
        // tried again in the session.
        public float RiseSeconds => _riseSeconds;

        // A step down must pay: a window after it must have an average interval at most Gain times the one before (or be slow no
        // more), within two steps, else the frames were not limited by the pixels (the CPU, the page) and the steps are taken
        // back for the session.
        public float Gain => _gain;

        public void Validate()
        {
            if (_keptInterval >= _slowInterval)
                throw new InvalidOperationException(
                    $"[Resolution] The kept interval {_keptInterval} must be below the slow one {_slowInterval}");

            if (_step <= 0f || _step >= 1f)
                throw new InvalidOperationException($"[Resolution] The step {_step} must be between 0 and 1");

            if (_iosStartLevel > _maxLevel)
                throw new InvalidOperationException(
                    $"[Resolution] The iOS start level {_iosStartLevel} must be at most the max level {_maxLevel}");

            if (_windowSeconds <= 0f)
                throw new InvalidOperationException($"[Resolution] The window {_windowSeconds} s must be positive");
        }
    }
}
