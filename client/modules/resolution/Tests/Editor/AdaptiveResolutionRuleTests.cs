using NUnit.Framework;

namespace Global.Resolution.Tests
{
    // The adaptive resolution on a made-up time line: frames at a given interval, against a target of 60 a second. The interval of
    // a level is given by a function of the level, as a GPU bound by its pixels would give it.
    public class AdaptiveResolutionRuleTests
    {
        private const double Target = 1000d / 60d;

        private AdaptiveResolutionOptions _options;
        private AdaptiveResolutionRule _rule;
        private double _now;
        private int _changes;

        [SetUp]
        public void SetUp()
        {
            _options = new AdaptiveResolutionOptions();
            _now = 100d;
            _changes = 0;
        }

        [Test]
        public void TheOptionsAreValid()
        {
            _options.Validate();
            Assert.That(_options.Step, Is.EqualTo(0.9f));
            Assert.That(_options.MaxRate, Is.EqualTo(60));
            Assert.That(_options.MinRatio, Is.EqualTo(1f));
            Assert.That(_options.IosStartLevel, Is.LessThanOrEqualTo(_options.MaxLevel));
        }

        [Test]
        public void LateFramesStepDownUntilTheRateIsKept()
        {
            _rule = new AdaptiveResolutionRule(_options, 0);

            // 40 ms at level 0, each level 19% fewer pixels: level 4 is no longer slow (40 * 0.81^4 = 17.2 ms, within 6% of 16.7),
            // so the steps down stop there.
            Run(80d, level => 40d * System.Math.Pow(0.81, level));

            Assert.That(_rule.Level, Is.EqualTo(4));
        }

        [Test]
        public void AStepThatDoesNotPayIsTakenBack()
        {
            _rule = new AdaptiveResolutionRule(_options, 0);

            // Bound by something else than the pixels: 30 ms at any level.
            Run(60d, _ => 30d);

            Assert.That(_rule.Level, Is.Zero);
            Assert.That(_changes, Is.EqualTo(3), "Two steps down, both back, then no more");
        }

        [Test]
        public void AGainHiddenByTheIntervalsOfTheDisplayIsFound()
        {
            _rule = new AdaptiveResolutionRule(_options, 0);

            // iPad 7: a display of whole 16.7 ms intervals, levels 0 and 1 both at 41 ms, 2-3 at 33.3, level 4 keeps the rate.
            Run(120d, level => level < 2 ? 41d : level < 4 ? 2d * Target : Target);

            Assert.That(_rule.Level, Is.EqualTo(4));
        }

        [Test]
        public void TheLevelStopsWhereItStopsPaying()
        {
            _rule = new AdaptiveResolutionRule(_options, 0);

            // The pixels pay down to level 2, below it the CPU holds 25 ms.
            Run(90d, level => System.Math.Max(25d, 40d * System.Math.Pow(0.81, level)));

            Assert.That(_rule.Level, Is.EqualTo(2));
        }

        [Test]
        public void KeptRateStepsUpAfterTheHold()
        {
            _rule = new AdaptiveResolutionRule(_options, 3);
            Assert.That(_rule.Level, Is.EqualTo(3), "The remembered level starts the rule");

            Run(_options.RiseSeconds - 2d, _ => Target);
            Assert.That(_rule.Level, Is.EqualTo(3), "Not before the hold");

            Run(4d, _ => Target);
            Assert.That(_rule.Level, Is.EqualTo(2));
        }

        [Test]
        public void AFailedStepUpIsNotTriedAgain()
        {
            _rule = new AdaptiveResolutionRule(_options, 3);

            // Level 2 is too slow, level 3 keeps the rate.
            Run(200d, level => level >= 3 ? Target : 22d);

            Assert.That(_rule.Level, Is.EqualTo(3));
            Assert.That(_changes, Is.EqualTo(2), "Up once, back down, then it stays");
        }

        // A steady 55 a second is slow: the level goes down until the rate is kept.
        [Test]
        public void ASteady55IsSlow()
        {
            _rule = new AdaptiveResolutionRule(_options, 4);

            Run(20d, level => level == 4 ? 1000d / 55d : Target);

            Assert.That(_rule.Level, Is.EqualTo(5));
        }

        [Test]
        public void AGapStartsTheCountAnew()
        {
            _rule = new AdaptiveResolutionRule(_options, 0);

            for (var i = 0; i < 10; i++)
            {
                Run(_options.DropWindows * _options.WindowSeconds, _ => 30d);
                Frame(_options.WindowSeconds + 1d, 0);
            }

            Assert.That(_rule.Level, Is.Zero);
        }

        [Test]
        public void ALimitedRateIsTheTarget()
        {
            _rule = new AdaptiveResolutionRule(_options, 0);

            // 30 ms frames are on time for a limit of 30.
            for (var t = 0d; t < 60d; t += 0.030)
                Frame(0.030, 1000d / 30d);

            Assert.That(_rule.Level, Is.Zero);
        }

        [Test]
        public void TheLevelStaysInItsRange()
        {
            Assert.That(new AdaptiveResolutionRule(_options, 99).Level, Is.EqualTo(_options.MaxLevel));
            Assert.That(new AdaptiveResolutionRule(_options, -1).Level, Is.Zero);

            _rule = new AdaptiveResolutionRule(_options, 0);
            Run(300d, level => 100d * System.Math.Pow(0.81, level));
            Assert.That(_rule.Level, Is.EqualTo(_options.MaxLevel));
            Assert.That(_rule.Scale(2), Is.EqualTo(0.81f).Within(1e-6));
        }

        private void Run(double seconds, System.Func<int, double> intervalOfLevel)
        {
            var end = _now + seconds;

            while (_now < end)
                Frame(intervalOfLevel(_rule.Level) / 1000d, Target);
        }

        private void Frame(double interval, double target)
        {
            _now += interval;

            if (_rule.Feed(_now, target == 0 ? Target : target) == true)
                _changes++;
        }
    }
}
