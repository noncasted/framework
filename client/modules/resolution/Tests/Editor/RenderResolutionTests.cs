using System.Collections.Generic;
using Internal;
using NUnit.Framework;

namespace Global.Resolution.Tests
{
    // The resolution of the settings is handed to the platform at the setup and on every change only, while the scope lives; the
    // adaptive resolution runs only in the Auto mode on a phone or a tablet, and only while that mode lasts.
    public class RenderResolutionTests
    {
        private Lifetime _lifetime;

        [SetUp]
        public void SetUp()
        {
            _lifetime = new Lifetime();
        }

        [TearDown]
        public void TearDown()
        {
            _lifetime.Terminate();
            PlatformOptions.SetMobileCheck(null);
        }

        private RenderResolution Create(FakeSetting setting, FakePixelRatio pixelRatio, FakeAdaptive adaptive, bool isMobile)
        {
            PlatformOptions.SetMobileCheck(() => isMobile);
            return new RenderResolution(setting, pixelRatio, adaptive, new PlatformOptions(), Logs.Of<RenderResolution>());
        }

        [Test]
        public void ThePlatformGetsTheResolutionAtTheSetupAndOnEveryChange()
        {
            var setting = new FakeSetting();
            var pixelRatio = new FakePixelRatio();

            Create(setting, pixelRatio, new FakeAdaptive(), false).OnSetup(_lifetime);
            Assert.That(pixelRatio.Applied, Is.EqualTo(new[] { ResolutionMode.Auto }));

            setting.Set(ResolutionMode.High);
            setting.Set(ResolutionMode.High);
            setting.Set(ResolutionMode.Low);
            Assert.That(pixelRatio.Applied,
                Is.EqualTo(new[] { ResolutionMode.Auto, ResolutionMode.High, ResolutionMode.Low }),
                "An equal value is not handed again");

            _lifetime.Terminate();
            setting.Set(ResolutionMode.Auto);
            Assert.That(pixelRatio.Applied.Count, Is.EqualTo(3), "Nothing after the end of the scope");
        }

        [Test]
        public void TheAdaptiveResolutionRunsWhileAutoLastsOnAPhone()
        {
            var setting = new FakeSetting();
            var adaptive = new FakeAdaptive();

            Create(setting, new FakePixelRatio(), adaptive, true).OnSetup(_lifetime);
            Assert.That(adaptive.Runs, Is.EqualTo(1));
            Assert.That(adaptive.IsRunning, Is.True);

            setting.Set(ResolutionMode.High);
            Assert.That(adaptive.IsRunning, Is.False, "A mode the player picked ends it");

            setting.Set(ResolutionMode.Auto);
            Assert.That(adaptive.Runs, Is.EqualTo(2));

            _lifetime.Terminate();
            Assert.That(adaptive.IsRunning, Is.False);
        }

        [Test]
        public void TheAdaptiveResolutionDoesNotRunOnADesktop()
        {
            var adaptive = new FakeAdaptive();

            Create(new FakeSetting(), new FakePixelRatio(), adaptive, false).OnSetup(_lifetime);

            Assert.That(adaptive.Runs, Is.Zero);
        }

        private class FakePixelRatio : IRenderPixelRatio
        {
            public List<ResolutionMode> Applied { get; } = new();

            public void Apply(ResolutionMode mode) => Applied.Add(mode);

            public void Scale(float scale, float minRatio)
            {
            }

            public bool IsIos => false;
        }

        private class FakeAdaptive : IAdaptiveResolution
        {
            public int Runs { get; private set; }
            public bool IsRunning { get; private set; }

            public void Run(IReadOnlyLifetime lifetime)
            {
                Runs++;
                IsRunning = true;
                lifetime.Listen(() => IsRunning = false);
            }
        }

        private class FakeSetting : IResolutionSetting
        {
            private readonly ViewableProperty<ResolutionMode> _resolution = new();

            public IViewableProperty<ResolutionMode> Resolution => _resolution;

            public void Set(ResolutionMode mode) => _resolution.Set(mode);
        }
    }
}
