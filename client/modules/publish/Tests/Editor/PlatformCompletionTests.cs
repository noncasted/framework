using System;
using NUnit.Framework;

namespace Global.Publisher.Tests;

// The share completed is a whole percent rounded down: 100 only when everything is done.
public class PlatformCompletionTests
{
    [TestCase(0, 21, 0)]
    [TestCase(1, 21, 4)]
    [TestCase(20, 21, 95)]
    [TestCase(21, 21, 100)]
    [TestCase(25_000_000, 100_000_000, 25)]
    [TestCase(int.MaxValue - 1, int.MaxValue, 99)]
    [TestCase(int.MaxValue, int.MaxValue, 100)]
    public void Of_RoundsDown(int done, int total, int expected)
    {
        Assert.That(PlatformCompletion.Of(done, total), Is.EqualTo(expected));
    }

    [TestCase(-1, 21)]
    [TestCase(22, 21)]
    [TestCase(0, 0)]
    public void Of_Invalid_Throws(int done, int total)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlatformCompletion.Of(done, total));
    }
}
