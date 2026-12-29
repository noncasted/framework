using System;
using Cysharp.Threading.Tasks;
using Internal;
using NUnit.Framework;

namespace Global.Publisher.Reddit.Tests;

// The saves round trip through the platform routes of the Devvit server, a logged out viewer has none (401), a save
// above the limit is refused here, a refusal of the server (413) reaches the caller of Save, a broken save fails one
// start and is cleared, the writes go in their order.
public class RedditSavesTests
{
    [Test]
    public void Saved_IsLoadedByTheNextStart()
    {
        var api = Server();
        Loaded(api).Save(new SavedData { Value = 5 }).GetAwaiter().GetResult();

        Assert.AreEqual(5, Loaded(api).Get<SavedData>().Value);
    }

    [Test]
    public void Load_Pending_CannotReadOrWriteUntilReady()
    {
        var gate = new UniTaskCompletionSource<string>();
        var api = new GatedDevvitApi(Server()) { ReadGate = gate };
        var lifetime = new Lifetime();
        var saves = new RedditSaves(api, lifetime);

        try
        {
            var load = saves.Load();
            Assert.Throws<InvalidOperationException>(() => saves.Get<SavedData>());
            Assert.Throws<InvalidOperationException>(() => saves.Save(new SavedData()));
            Assert.Throws<InvalidOperationException>(() => saves.Load().GetAwaiter().GetResult());
            Assert.IsEmpty(api.Posts);
            gate.TrySetResult(" { \"json\" : \"\" } ");
            load.GetAwaiter().GetResult();
            Assert.AreEqual(0, saves.Get<SavedData>().Value);
        }
        finally
        {
            lifetime.Terminate();
        }
    }

    [TestCase("{}")]
    [TestCase("{\"json\":null}")]
    [TestCase("{\"json\":42}")]
    [TestCase("{\"json\":{}}")]
    public void Load_MalformedEnvelope_NeverClearsOrEnablesWrites(string response)
    {
        var api = Server();
        var posts = 0;
        api.Route("GET", RedditPaths.Saves, _ => response);
        api.Route("POST", RedditPaths.Saves, _ => { posts++; return "{}"; });
        var lifetime = new Lifetime();
        var saves = new RedditSaves(api, lifetime);

        try
        {
            Assert.Throws<InvalidOperationException>(() => saves.Load().GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => saves.Save(new SavedData()));
            Assert.AreEqual(0, posts);
        }
        finally
        {
            lifetime.Terminate();
        }
    }

    [Test]
    public void Load_FailedRequest_RemainsUnavailable()
    {
        var api = Server();
        api.Route("GET", RedditPaths.Saves, _ => throw EditorDevvitApi.Refusal(RedditPaths.Saves, 503, "busy"));
        var lifetime = new Lifetime();
        var saves = new RedditSaves(api, lifetime);

        try
        {
            Assert.Throws<DevvitApiException>(() => saves.Load().GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => saves.Get<SavedData>());
            Assert.Throws<InvalidOperationException>(() => saves.Save(new SavedData()));
        }
        finally
        {
            lifetime.Terminate();
        }
    }

    [Test]
    public void NoSave_GivesNewData()
    {
        Assert.AreEqual(0, Loaded(Server()).Get<SavedData>().Value);
    }

    [Test]
    public void TwoTypes_AreOneSave()
    {
        var api = Server();
        var saves = Loaded(api);

        saves.Save(new SavedData { Value = 1 }).GetAwaiter().GetResult();
        saves.Save(new OtherData { Name = "a" }).GetAwaiter().GetResult();

        var next = Loaded(api);
        Assert.AreEqual(1, next.Get<SavedData>().Value);
        Assert.AreEqual("a", next.Get<OtherData>().Name);
    }

    [Test]
    public void LoggedOut_LoadIsRefused401()
    {
        var api = new EditorDevvitApi();
        EditorPlatformRoutes.Add(api, null);

        var exception = Assert.Catch<DevvitApiException>(() => Loaded(api));

        Assert.AreEqual(401, exception.Status);
        Assert.AreEqual(DevvitRefusal.NoLogin, exception.Refusal);
    }

    [Test]
    public void AboveTheLimit_Throws_StoredSaveStays()
    {
        var api = Server();
        var saves = Loaded(api);
        saves.Save(new OtherData { Name = "small" }).GetAwaiter().GetResult();

        var big = new OtherData { Name = new string('x', RedditSaves.LimitBytes) };

        Assert.Throws<InvalidOperationException>(() => saves.Save(big));
        Assert.AreEqual("small", saves.Get<OtherData>().Name, "the refused value stays out of memory");
        Assert.AreEqual("small", Loaded(api).Get<OtherData>().Name);
    }

    [Test]
    public void ServerRefuses413_SaveFails()
    {
        var api = Server();
        var saves = Loaded(api);
        api.Route("POST", RedditPaths.Saves, _ => throw EditorDevvitApi.Refusal(RedditPaths.Saves, 413, "save too large"));

        var exception = Assert.Catch<DevvitApiException>(() => saves.Save(new SavedData { Value = 1 }).GetAwaiter().GetResult());

        Assert.AreEqual(413, exception.Status);
        Assert.AreEqual(DevvitRefusal.None, exception.Refusal, "413 is a broken contract, not a refusal");
    }

    [Test]
    public void ServerRefusesOnce_NextSaveIsSent()
    {
        var api = Server();
        var saves = Loaded(api);
        api.Route("POST", RedditPaths.Saves, _ => throw EditorDevvitApi.Refusal(RedditPaths.Saves, 500, "down"));
        Assert.Catch<DevvitApiException>(() => saves.Save(new SavedData { Value = 1 }).GetAwaiter().GetResult());

        var stored = string.Empty;
        api.Route("POST", RedditPaths.Saves, body => { stored = body; return "{\"ok\":true}"; });
        saves.Save(new SavedData { Value = 2 }).GetAwaiter().GetResult();

        StringAssert.Contains("Value", stored);
    }

    [Test]
    public void SaveWhileWriting_WaitsAndTheLatestWins()
    {
        var api = Server();
        var slow = new GatedDevvitApi(api);
        var ordered = new RedditSaves(slow, new Lifetime());
        ordered.Load().GetAwaiter().GetResult();

        var a = ordered.Save(new SavedData { Value = 1 });
        var b = ordered.Save(new SavedData { Value = 2 });
        var c = ordered.Save(new SavedData { Value = 3 });

        Assert.AreEqual(1, slow.Posts.Count, "one write at a time");

        slow.OpenFirst();

        a.GetAwaiter().GetResult();
        b.GetAwaiter().GetResult();
        c.GetAwaiter().GetResult();

        Assert.AreEqual(2, slow.Posts.Count, "the waiting saves are one write");
        StringAssert.Contains("3", slow.Posts[1]);
    }

    [Test]
    public void BrokenSave_FailsOnce_IsCleared()
    {
        var api = Server();
        api.Route("GET", RedditPaths.Saves, _ => "{\"json\":\"{not json\"}");
        var cleared = (string)null;
        api.Route("POST", RedditPaths.Saves, body => { cleared = body; return "{\"ok\":true}"; });

        Assert.Catch<InvalidOperationException>(() => Loaded(api));
        Assert.AreEqual("{\"json\":\"\"}", cleared);
    }

    [Test]
    public void UsedBeforeLoad_Throws()
    {
        var saves = new RedditSaves(Server(), new Lifetime());

        Assert.Catch<InvalidOperationException>(() => saves.Get<SavedData>());
        Assert.Catch<InvalidOperationException>(() => saves.Save(new SavedData()));
    }

    [Test]
    public void SaveNull_Throws()
    {
        Assert.Catch<ArgumentNullException>(() => Loaded(Server()).Save<SavedData>(null));
    }

    private static EditorDevvitApi Server()
    {
        var api = new EditorDevvitApi();
        EditorPlatformRoutes.Add(api, "neo");
        return api;
    }

    private static RedditSaves Loaded(IDevvitApi api)
    {
        var saves = new RedditSaves(api, new Lifetime());
        saves.Load().GetAwaiter().GetResult();
        return saves;
    }

    [Serializable]
    public class SavedData
    {
        public int Value;
    }

    [Serializable]
    public class OtherData
    {
        public string Name;
    }
}
