using System;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.Tests
{
    public class NoPlatformMomentsTests
    {
        [TestCase(PlatformMoment.Loaded)]
        [TestCase(PlatformMoment.HappyTime)]
        public void Report_KnownMoment_IsAccepted(PlatformMoment moment)
        {
            Assert.DoesNotThrow(() => new NoPlatformMoments().Report(moment));
        }

        // A value cast from a number nobody declared is a bug of the caller, not a moment to drop silently.
        [Test]
        public void Report_UndefinedMoment_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new NoPlatformMoments().Report((PlatformMoment)999));
        }

        [TestCase(0)]
        [TestCase(100)]
        public void ReportCompleted_InRange_IsAccepted(int percentage)
        {
            Assert.DoesNotThrow(() => new NoPlatformMoments().ReportCompleted(percentage));
        }

        [TestCase(-1)]
        [TestCase(101)]
        public void ReportCompleted_OutOfRange_Throws(int percentage)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new NoPlatformMoments().ReportCompleted(percentage));
        }

        [Test]
        public void Play_OverlappingLifetimes_AreAccepted()
        {
            var moments = new NoPlatformMoments();
            var first = new Lifetime();
            var second = new Lifetime();

            Assert.DoesNotThrow(() =>
            {
                moments.Play(first);
                moments.Play(second);
                first.Terminate();
                second.Terminate();
            });
        }
    }
}
