using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Global.Publisher.Itch;

public class ItchSaves : ISaves
{
    // JsonUtility writes [field: SerializeField] as "<Name>k__BackingField", so saves under
    // the old key (written by Newtonsoft) are not readable: they are deleted, the settings are reset once.
    private const string Key = "save_v2";
    private const string LegacyKey = "save";

    // The last broken save (Load), for a report.
    private const string CorruptKey = "save_v2_corrupt";

    private readonly JsonSaveEntries _entries = new("ItchSaves");

    private bool _isLoaded;

    // PlayerPrefs are read at once: the load completes in the call.
    public UniTask Load()
    {
        if (_isLoaded == true)
            throw new InvalidOperationException("[ItchSaves] Loaded twice");

        _isLoaded = true;

        if (PlayerPrefs.HasKey(LegacyKey) == true)
            PlayerPrefs.DeleteKey(LegacyKey);

        if (PlayerPrefs.HasKey(Key) == false)
            return UniTask.CompletedTask;

        var raw = PlayerPrefs.GetString(Key);

        try
        {
            _entries.Read(Key, raw);
        }
        catch (Exception exception)
        {
            // The start fails loudly once; left in place the same blob failed every next start, and the player
            // could not get past it. The blob is kept for the report, the next start begins with empty saves.
            _entries.Clear();
            PlayerPrefs.SetString(CorruptKey, raw);
            PlayerPrefs.DeleteKey(Key);
            PlayerPrefs.Save();

            throw new InvalidOperationException(
                $"[ItchSaves] {Key} is broken, kept as {CorruptKey}: the saves start empty from the next start",
                exception);
        }

        return UniTask.CompletedTask;
    }

    public T Get<T>() where T : class, new()
    {
        ThrowIfNotLoaded();

        var key = typeof(T).FullName!;

        if (_entries.TryGet(key, out var rawEntry) == false)
            return new T();

        return _entries.Parse<T>(key, rawEntry);
    }

    public UniTask Save<T>(T data)
    {
        ThrowIfNotLoaded();

        if (data == null)
            throw new ArgumentNullException(nameof(data), $"[ItchSaves] A null {typeof(T).Name} is saved");

        var key = typeof(T).FullName!;
        _entries.Set(key, JsonUtility.ToJson(data));
        PlayerPrefs.SetString(Key, _entries.Write());

        // F2.25: on the web an unflushed value is lost with the tab.
        PlayerPrefs.Save();

        return UniTask.CompletedTask;
    }

    private void ThrowIfNotLoaded()
    {
        if (_isLoaded == false)
            throw new InvalidOperationException("[ItchSaves] Used before Load");
    }
}
