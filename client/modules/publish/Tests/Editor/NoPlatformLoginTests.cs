using System;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.Tests
{
    public class NoPlatformLoginTests
    {
        [Test]
        public void IsOffered_IsFalse()
        {
            var login = new NoPlatformLogin();

            Assert.That(login.IsOffered(new Lifetime()).GetAwaiter().GetResult(), Is.False);
        }

        [Test]
        public void Prompt_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => new NoPlatformLogin().Prompt(new Lifetime()));
        }
    }
}
