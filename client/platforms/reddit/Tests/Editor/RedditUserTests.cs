using System;
using Internal;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Global.Publisher.Reddit.Tests
{
    // The user of GET /api/platform/user: logged in with the name, logged out without one; no answer is a logged out
    // session, an answer of another shape throws.
    public class RedditUserTests
    {
        [Test]
        public void Parse_LoggedIn()
        {
            var user = RedditUser.Parse("{\"loggedIn\":true,\"name\":\"neo\"}");

            Assert.IsTrue(user.IsLoggedIn);
            Assert.AreEqual("neo", user.Name);
        }

        [Test]
        public void Parse_LoggedOut_NoName()
        {
            var user = RedditUser.Parse("{\"loggedIn\":false,\"name\":\"\"}");

            Assert.IsFalse(user.IsLoggedIn);
            Assert.IsNull(user.Name);
        }

        [Test]
        public void Parse_LoggedInWithoutName_Throws()
        {
            Assert.Catch<ArgumentException>(() => RedditUser.Parse("{\"loggedIn\":true}"));
        }

        [TestCase("")]
        [TestCase("{not json")]
        public void Parse_NotAUser_Throws(string json)
        {
            Assert.Catch<Exception>(() => RedditUser.Parse(json));
        }

        [Test]
        public void Read_FromThePlatformRoutes()
        {
            var api = new EditorDevvitApi();
            EditorPlatformRoutes.Add(api, "neo");

            var user = RedditUser.Read(api, new Lifetime()).GetAwaiter().GetResult();

            Assert.AreEqual("neo", user.Name);
        }

        [Test]
        public void Read_NoAnswer_LoggedOut()
        {
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("logged out"));

            var user = RedditUser.Read(new EditorDevvitApi(), new Lifetime()).GetAwaiter().GetResult();

            Assert.IsFalse(user.IsLoggedIn);
        }
    }
}
