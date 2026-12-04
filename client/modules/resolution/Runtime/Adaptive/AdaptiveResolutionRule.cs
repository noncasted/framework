namespace Global.Resolution
{
    // The decision of the adaptive resolution (AdaptiveResolutionOptions), fed with the time of every frame and the target
    // interval. Level 0 is the ratio of the mode, each level one Step lower. The intervals are averaged over windows; the
    // window after a change is skipped (the canvas and the render targets are made anew). Down: DropWindows slow windows in a
    // row; the next window must be faster by Gain, else the level goes back and stays the lowest one of the session. Up: after
    // RiseSeconds of windows that keep the rate; a slow window right after it goes back and makes the level the highest one of
    // the session. A gap in the frames starts the count anew.
    public class AdaptiveResolutionRule
    {
        public AdaptiveResolutionRule(AdaptiveResolutionOptions options, int level)
        {
            _options = options;
            _lowest = options.MaxLevel;
            Level = level < 0 ? 0 : level > options.MaxLevel ? options.MaxLevel : level;
        }

        private readonly AdaptiveResolutionOptions _options;

        private bool _hasFrame;
        private double _lastFrame;
        private double _windowStart;
        private int _windowFrames;
        private bool _settling = true;
        private int _slowWindows;
        private double _slowSum;
        private double _keptSeconds;
        private Check _check;
        private double _before;
        private int _highest;
        private int _lowest;

        public int Level { get; private set; }

        public float Scale(int level)
        {
            var scale = 1f;

            for (var i = 0; i < level; i++)
                scale *= _options.Step;

            return scale;
        }

        // The time of the frame in seconds and the target interval in milliseconds; true when the level has changed.
        public bool Feed(double now, double targetMs)
        {
            if (_hasFrame == false || now - _lastFrame > _options.WindowSeconds)
            {
                _hasFrame = true;
                _lastFrame = now;
                Restart(now);
                return false;
            }

            _lastFrame = now;
            _windowFrames++;

            var elapsed = now - _windowStart;

            if (elapsed < _options.WindowSeconds)
                return false;

            var average = elapsed * 1000d / _windowFrames;
            StartWindow(now);

            if (_settling == true)
            {
                _settling = false;
                return false;
            }

            var slow = average > targetMs * _options.SlowInterval;
            var kept = average <= targetMs * _options.KeptInterval;

            if (_check == Check.Drop)
            {
                _check = Check.None;

                if (average > _before * _options.Gain)
                {
                    _lowest = Level - 1;
                    return Change(Level - 1, Check.None);
                }
            }
            else if (_check == Check.Rise)
            {
                _check = Check.None;

                if (slow == true)
                {
                    _highest = Level + 1;
                    return Change(Level + 1, Check.None);
                }
            }

            if (slow == true)
            {
                _keptSeconds = 0d;
                _slowWindows++;
                _slowSum += average;

                if (_slowWindows < _options.DropWindows || Level >= _lowest)
                    return false;

                _before = _slowSum / _slowWindows;
                return Change(Level + 1, Check.Drop);
            }

            _slowWindows = 0;
            _slowSum = 0d;

            if (kept == false)
            {
                _keptSeconds = 0d;
                return false;
            }

            _keptSeconds += elapsed;

            if (_keptSeconds < _options.RiseSeconds || Level <= _highest)
                return false;

            return Change(Level - 1, Check.Rise);
        }

        private bool Change(int level, Check check)
        {
            Level = level;
            _check = check;
            _settling = true;
            _slowWindows = 0;
            _slowSum = 0d;
            _keptSeconds = 0d;
            return true;
        }

        private void Restart(double now)
        {
            _settling = true;
            _slowWindows = 0;
            _slowSum = 0d;
            _keptSeconds = 0d;
            StartWindow(now);
        }

        private void StartWindow(double now)
        {
            _windowStart = now;
            _windowFrames = 0;
        }

        private enum Check
        {
            None,
            Drop,
            Rise
        }
    }
}
