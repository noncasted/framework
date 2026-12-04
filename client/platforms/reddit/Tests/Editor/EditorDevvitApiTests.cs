using System;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.Reddit.Tests
{
    // The table of routes of the editor: a route answers its body, a refusal and a path without a route fail the task,
    // an ended lifetime cancels it, the calls are written down.
    public class EditorDevvitApiTests
    {
        [Test]
        public void Route_AnswersTheBody()
        {
            var api = new EditorDevvitApi();
            api.Route("POST", "/api/echo", body => "got " + body);

            Assert.AreEqual("got {}", api.Post(new Lifetime(), "/api/echo", "{}").GetAwaiter().GetResult());
            CollectionAssert.AreEqual(new[] { "POST /api/echo" }, api.Calls);
        }

        [Test]
        public void NoRoute_404()
        {
            var exception = Assert.Catch<DevvitApiException>(
                () => new EditorDevvitApi().Get(new Lifetime(), "/api/none").GetAwaiter().GetResult());

            Assert.AreEqual(404, exception.Status);
            Assert.AreEqual(DevvitRefusal.NotFound, exception.Refusal);
        }

        [Test]
        public void Refusal_FailsTheTask()
        {
            var api = new EditorDevvitApi();
            api.Route("GET", "/api/x", _ => throw EditorDevvitApi.Refusal("/api/x", 409, "used"));

            var task = api.Get(new Lifetime(), "/api/x");
            var exception = Assert.Catch<DevvitApiException>(() => task.GetAwaiter().GetResult());

            Assert.AreEqual(DevvitRefusal.Conflict, exception.Refusal);
            Assert.AreEqual("{\"error\":\"used\"}", exception.Text);
        }

        [Test]
        public void EndedLifetime_Cancels()
        {
            var api = new EditorDevvitApi();
            api.Route("GET", "/api/x", _ => "{}");
            var lifetime = new Lifetime();
            lifetime.Terminate();

            Assert.Catch<OperationCanceledException>(() => api.Get(lifetime, "/api/x").GetAwaiter().GetResult());
        }

        [Test]
        public void WrongMethod_Throws()
        {
            Assert.Catch<ArgumentOutOfRangeException>(() => new EditorDevvitApi().Route("PUT", "/api/x", _ => ""));
        }

        [TestCase(0, DevvitRefusal.Unavailable, true)]
        [TestCase(401, DevvitRefusal.NoLogin, false)]
        [TestCase(413, DevvitRefusal.None, false)]
        [TestCase(422, DevvitRefusal.Implausible, false)]
        [TestCase(503, DevvitRefusal.Unavailable, true)]
        public void Status_Refusal(int status, DevvitRefusal refusal, bool isTransient)
        {
            var exception = new DevvitApiException("/api/x", status, "");

            Assert.AreEqual(refusal, exception.Refusal);
            Assert.AreEqual(isTransient, exception.IsTransient);
        }
    }
}
