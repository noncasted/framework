using System;
using System.Linq;
using Internal;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Global.Publisher.Reddit.Tests
{
    // Loaded is App.Ready of Reddit Journeys, sent once a session; the other moments send nothing; a refused App.Ready
    // is a warning.
    public class RedditMomentsTests
    {
        private const string AppReadyCall = "POST " + RedditPaths.AppReady;

        [Test]
        public void Loaded_SendsAppReadyOnce()
        {
            var api = Server();
            var moments = new RedditMoments(api, new Lifetime());

            moments.Report(PlatformMoment.Loaded);
            moments.Report(PlatformMoment.Loaded);

            Assert.AreEqual(1, api.Calls.Count(call => call == AppReadyCall));
        }

        [Test]
        public void OtherMoments_SendNothing()
        {
            var api = Server();
            var moments = new RedditMoments(api, new Lifetime());

            moments.Report(PlatformMoment.HappyTime);
            moments.Play(new Lifetime());
            moments.ReportCompleted(50);

            Assert.IsEmpty(api.Calls);
        }

        [Test]
        public void AppReadyRefused_Warning()
        {
            var api = Server();
            api.Route("POST", RedditPaths.AppReady, _ => throw EditorDevvitApi.Refusal(RedditPaths.AppReady, 500, "down"));
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("App.Ready"));

            new RedditMoments(api, new Lifetime()).Report(PlatformMoment.Loaded);
        }

        [Test]
        public void UnknownMoment_Throws()
        {
            var moments = new RedditMoments(Server(), new Lifetime());

            Assert.Catch<ArgumentOutOfRangeException>(() => moments.Report((PlatformMoment)99));
            Assert.Catch<ArgumentOutOfRangeException>(() => moments.ReportCompleted(101));
        }

        private static EditorDevvitApi Server()
        {
            var api = new EditorDevvitApi();
            EditorPlatformRoutes.Add(api, "neo");
            return api;
        }
    }
}
