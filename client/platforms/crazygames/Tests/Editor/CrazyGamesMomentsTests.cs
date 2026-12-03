using System;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.CrazyGames.Tests
{
    // The plays reach CrazyGames as one gameplayStart when the first begins and one gameplayStop when the last ends; the
    // one-off moments by their table, an undefined one throws.
    public class CrazyGamesMomentsTests
    {
        private const string Start = FakeCrazyGamesSdk.GameplayStartCall;
        private const string Stop = FakeCrazyGamesSdk.GameplayStopCall;

        private FakeCrazyGamesSdk _sdk;
        private CrazyGamesMoments _moments;

        [SetUp]
        public void SetUp()
        {
            _sdk = new FakeCrazyGamesSdk();
            _moments = new CrazyGamesMoments(_sdk);
        }

        [Test]
        public void Play_StartsAndStopsWithItsLifetime()
        {
            var play = new Lifetime();

            try
            {
                _moments.Play(play);
                CollectionAssert.AreEqual(new[] { Start }, _sdk.Calls);
            }
            finally
            {
                play.Terminate();
            }

            CollectionAssert.AreEqual(new[] { Start, Stop }, _sdk.Calls);
        }

        [Test]
        public void OverlappingPlays_OneStartOneStop()
        {
            var first = new Lifetime();
            var second = new Lifetime();

            try
            {
                _moments.Play(first);
                _moments.Play(second);
                first.Terminate();

                CollectionAssert.AreEqual(new[] { Start }, _sdk.Calls);
            }
            finally
            {
                first.Terminate();
                second.Terminate();
            }

            CollectionAssert.AreEqual(new[] { Start, Stop }, _sdk.Calls);
        }

        [Test]
        public void PlaysOneAfterAnother_StartStopEach()
        {
            var first = new Lifetime();
            _moments.Play(first);
            first.Terminate();

            var second = new Lifetime();
            _moments.Play(second);
            second.Terminate();

            CollectionAssert.AreEqual(new[] { Start, Stop, Start, Stop }, _sdk.Calls);
        }

        [Test]
        public void EndedPlay_SendsNothing()
        {
            var ended = new Lifetime();
            ended.Terminate();

            _moments.Play(ended);

            CollectionAssert.IsEmpty(_sdk.Calls);
        }

        [Test]
        public void HappyTime_IsSent()
        {
            _moments.Report(PlatformMoment.HappyTime);

            CollectionAssert.AreEqual(new[] { FakeCrazyGamesSdk.HappyTimeCall }, _sdk.Calls);
        }

        // The Unity SDK measures the loading up to the first gameplay start: Loaded calls nothing.
        [Test]
        public void Loaded_SendsNothing()
        {
            _moments.Report(PlatformMoment.Loaded);

            CollectionAssert.IsEmpty(_sdk.Calls);
        }

        // Every moment of the enum has its row: a new value without one fails here, not on CrazyGames.
        [Test]
        public void EveryMoment_IsMapped()
        {
            foreach (PlatformMoment moment in Enum.GetValues(typeof(PlatformMoment)))
                Assert.DoesNotThrow(() => _moments.Report(moment), moment.ToString());
        }

        [Test]
        public void UndefinedMoment_Throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _moments.Report((PlatformMoment)999));
        }

        [TestCase(0)]
        [TestCase(42)]
        [TestCase(100)]
        public void Completed_IsSentAsPercentage(int percentage)
        {
            _moments.ReportCompleted(percentage);

            CollectionAssert.AreEqual(new[] { $"{FakeCrazyGamesSdk.CompletedCall} {percentage}" }, _sdk.Calls);
        }

        [TestCase(-1)]
        [TestCase(101)]
        public void Completed_OutOfRange_ThrowsAndSendsNothing(int percentage)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _moments.ReportCompleted(percentage));
            CollectionAssert.IsEmpty(_sdk.Calls);
        }
    }
}
