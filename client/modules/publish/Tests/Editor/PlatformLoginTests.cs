using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.Tests
{
    public class PlatformLoginTests
    {
        private FakePlatformUser _user;
        private FakePageReload _reload;
        private Lifetime _scope;

        [SetUp]
        public void SetUp()
        {
            _user = new FakePlatformUser();
            _reload = new FakePageReload();
            _scope = new Lifetime();
        }

        [TearDown]
        public void TearDown()
        {
            _scope.Terminate();
        }

        [Test]
        public void Login_ReloadsPage()
        {
            new PlatformLogin(_user, _reload).OnSetup(_scope);

            Assert.That(_user.LoginListeners.Count, Is.EqualTo(1));
            Assert.That(_reload.Reloads, Is.Zero);

            _user.LogIn();

            Assert.That(_reload.Reloads, Is.EqualTo(1));
        }

        [Test]
        public void ScopeEnd_NoReload()
        {
            new PlatformLogin(_user, _reload).OnSetup(_scope);

            _scope.Terminate();
            _user.LogIn();

            Assert.That(_user.LoginListeners, Is.Empty);
            Assert.That(_reload.Reloads, Is.Zero);
        }

        [Test]
        public void NoAccounts_NeverReloads()
        {
            new PlatformLogin(new PlatformUser(), _reload).OnSetup(_scope);
            _scope.Terminate();

            Assert.That(_reload.Reloads, Is.Zero);
        }

        private class FakePlatformUser : IPlatformUser
        {
            private readonly List<Action> _listeners = new();

            public IReadOnlyList<Action> LoginListeners => _listeners;

            public UniTask<string> GetName() => throw new NotSupportedException();
            public UniTask<string> GetAvatarUrl() => throw new NotSupportedException();

            public void ListenLogin(IReadOnlyLifetime lifetime, Action listener)
            {
                if (lifetime.IsTerminated == true)
                    return;

                _listeners.Add(listener);
                lifetime.Listen(() => _listeners.Remove(listener));
            }

            public void LogIn()
            {
                foreach (var listener in _listeners.ToArray())
                    listener();
            }
        }

        private class FakePageReload : IPageReload
        {
            public int Reloads { get; private set; }

            public void Reload()
            {
                Reloads++;
            }
        }
    }
}
