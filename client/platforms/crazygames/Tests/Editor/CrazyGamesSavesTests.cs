using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Global.Publisher.CrazyGames.Tests;

// The saves round trip through the Data module, a broken blob is backed up and recovered cleanly, a save above the
// limit of the Data module is refused and leaves the stored one as it was.
public class CrazyGamesSavesTests
{
    private const string Key = "crazygames_save_v1";
    private const string CorruptKey = "crazygames_save_v1_corrupt";

    [Test]
    public void Saved_IsLoadedByTheNextStart()
    {
        var sdk = new FakeCrazyGamesSdk();
        Loaded(sdk).Save(new SavedData { Value = 5 });

        var next = Loaded(sdk);

        Assert.AreEqual(5, next.Get<SavedData>().Value);
    }

    [Test]
    public void NoSave_GivesNewData()
    {
        Assert.AreEqual(0, Loaded(new FakeCrazyGamesSdk()).Get<SavedData>().Value);
    }

    [Test]
    public void TwoTypes_AreOneKey()
    {
        var sdk = new FakeCrazyGamesSdk();
        var saves = Loaded(sdk);

        saves.Save(new SavedData { Value = 1 });
        saves.Save(new OtherData { Name = "a" });

        Assert.AreEqual(1, sdk.Data.Count);
        Assert.AreEqual(1, Loaded(sdk).Get<SavedData>().Value);
        Assert.AreEqual("a", Loaded(sdk).Get<OtherData>().Name);
    }

    [Test]
    public void AboveTheLimit_Throws_StoredSaveStays()
    {
        var sdk = new FakeCrazyGamesSdk();
        var saves = Loaded(sdk);
        saves.Save(new OtherData { Name = "small" });
        var stored = sdk.Data[Key];

        var big = new OtherData { Name = new string('x', CrazyGamesSaves.LimitBytes) };

        Assert.Throws<InvalidOperationException>(() => saves.Save(big));
        Assert.AreEqual(stored, sdk.Data[Key]);
        Assert.AreEqual("small", saves.Get<OtherData>().Name, "the refused value stays in memory");
    }

    [Test]
    public void JustBelowTheLimit_IsSaved()
    {
        var sdk = new FakeCrazyGamesSdk();
        var saves = Loaded(sdk);

        saves.Save(new OtherData { Name = new string('x', CrazyGamesSaves.LimitBytes - 1000) });

        Assert.LessOrEqual(sdk.Data[Key].Length, CrazyGamesSaves.LimitBytes);
    }

    [Test]
    public void CorruptSave_RecoversCleanly_KeptUnderOwnKey()
    {
        const string blob = "{not json";
        var sdk = new FakeCrazyGamesSdk();
        sdk.SetData(Key, blob);

        LogAssert.Expect(LogType.Error, new Regex("crazygames_save_v1 is broken"));
        var saves = Loaded(sdk);

        Assert.AreEqual(0, saves.Get<SavedData>().Value);
        Assert.AreEqual(blob, sdk.Data[CorruptKey]);
        Assert.IsFalse(sdk.Data.ContainsKey(Key));
        Assert.DoesNotThrow(() => Loaded(sdk));
    }

    [Test]
    public void BrokenEntry_RecoversCleanly()
    {
        var sdk = new FakeCrazyGamesSdk();
        sdk.SetData(Key, "{\"Entries\":[{\"Key\":\"a\",\"Value\":\"\"}]}");

        LogAssert.Expect(LogType.Error, new Regex("crazygames_save_v1 is broken"));
        var saves = Loaded(sdk);

        Assert.AreEqual(0, saves.Get<SavedData>().Value);
        Assert.IsTrue(sdk.Data.ContainsKey(CorruptKey));
        Assert.IsFalse(sdk.Data.ContainsKey(Key));
    }

    [Test]
    public void Load_FailedSdkRead_CannotOverwriteStorage()
    {
        var sdk = new FakeCrazyGamesSdk { ReadError = new InvalidOperationException("Read failed") };
        sdk.SetData(Key, "stored");
        var saves = new CrazyGamesSaves(sdk);
        Assert.Throws<InvalidOperationException>(() => saves.Load());
        Assert.Throws<InvalidOperationException>(() => saves.Save(new SavedData()));
        Assert.AreEqual("stored", sdk.Data[Key]);
    }

    [Test]
    public void UseBeforeLoad_Throws()
    {
        var saves = new CrazyGamesSaves(new FakeCrazyGamesSdk());

        Assert.Catch<InvalidOperationException>(() => saves.Get<SavedData>());
        Assert.Catch<InvalidOperationException>(() => saves.Save(new SavedData()));
    }

    [Test]
    public void LoadTwice_Throws()
    {
        var saves = Loaded(new FakeCrazyGamesSdk());

        Assert.Catch<InvalidOperationException>(() => saves.Load());
    }

    [Test]
    public void SaveNull_Throws()
    {
        Assert.Catch<ArgumentNullException>(() => Loaded(new FakeCrazyGamesSdk()).Save<SavedData>(null));
    }

    // The Data module is read by the init of the SDK: the load completes in the call.
    private static CrazyGamesSaves Loaded(FakeCrazyGamesSdk sdk)
    {
        var saves = new CrazyGamesSaves(sdk);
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
