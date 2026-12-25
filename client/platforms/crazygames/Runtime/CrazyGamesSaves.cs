using System;
using System.Text;
using Cysharp.Threading.Tasks;
using Internal;
using UnityEngine;

namespace Global.Publisher.CrazyGames;

// The saves in the Data module of CrazyGames (the CrazyGames account or the local storage of the page; PlayerPrefs in
// the editor): one JSON string under one key, the format of ItchSaves. The module is read by the init of the SDK, so
// the load completes in the call; its writes are sent by the SDK with a debounce of about a second.
public class CrazyGamesSaves : ISaves
{
    public CrazyGamesSaves(ICrazyGamesSdk sdk)
    {
        _sdk = sdk;
    }

    // Its own key: in the editor the Data module is PlayerPrefs, the saves of ItchSaves are left alone.
    private const string Key = "crazygames_save_v1";

    // The last broken save (Load), for a report.
    private const string CorruptKey = "crazygames_save_v1_corrupt";

    private static readonly ILog _log = Logs.Of(typeof(CrazyGamesSaves));

    private readonly ICrazyGamesSdk _sdk;
    private readonly JsonSaveEntries _entries = new("CrazyGamesSaves");

    private bool _isLoaded;

    // The Data module keeps at most 1 MB of JSON and stops the backup above it (error dataLimitExcedeed): a save that
    // does not fit is refused before it is written, the stored one stays.
    public const int LimitBytes = 1_000_000;

    public UniTask Load()
    {
        if (_isLoaded == true)
            throw new InvalidOperationException("[CrazyGamesSaves] Loaded twice");

        _isLoaded = true;

        if (_sdk.HasData(Key) == false)
            return UniTask.CompletedTask;

        var raw = _sdk.GetData(Key);

        try
        {
            _entries.Read(Key, raw);
        }
        catch (Exception exception)
        {
            // Keep the broken blob for diagnostics and recover with clean saves instead of aborting boot.
            _entries.Clear();

            try
            {
                _sdk.SetData(CorruptKey, raw);
                _sdk.DeleteData(Key);
            }
            catch (Exception backupException)
            {
                _log.Warning("Failed to back up corrupt save {Key}: {Message}", Key, backupException.Message);
            }

            _log.Error(
                "{Key} is broken, kept as {CorruptKey}: recovered with empty saves ({Message})",
                Key,
                CorruptKey,
                exception.Message);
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
            throw new ArgumentNullException(nameof(data), $"[CrazyGamesSaves] A null {typeof(T).Name} is saved");

        var key = typeof(T).FullName!;
        var hadEntry = _entries.TryGet(key, out var previous);

        _entries.Set(key, JsonUtility.ToJson(data));

        var json = _entries.Write();
        var size = Encoding.UTF8.GetByteCount(json);

        if (size > LimitBytes)
        {
            if (hadEntry == true)
                _entries.Set(key, previous);
            else
                _entries.Remove(key);

            throw new InvalidOperationException(
                $"[CrazyGamesSaves] The saves with {typeof(T).Name} take {size} bytes, the Data module keeps {LimitBytes}");
        }

        _sdk.SetData(Key, json);

        return UniTask.CompletedTask;
    }

    private void ThrowIfNotLoaded()
    {
        if (_isLoaded == false)
            throw new InvalidOperationException("[CrazyGamesSaves] Used before Load");
    }
}
