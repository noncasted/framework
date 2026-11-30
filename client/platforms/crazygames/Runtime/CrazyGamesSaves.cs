using System;
using System.Collections.Generic;
using System.Text;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Global.Publisher.CrazyGames
{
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

        // The Data module keeps at most 1 MB of JSON and stops the backup above it (error dataLimitExcedeed): a save that
        // does not fit is refused before it is written, the stored one stays.
        public const int LimitBytes = 1_000_000;

        private readonly ICrazyGamesSdk _sdk;
        private readonly Dictionary<string, string> _entries = new();

        private bool _isLoaded;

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
                Read(raw);
            }
            catch (Exception exception)
            {
                // As ItchSaves: the start fails loudly once, the blob is kept for the report, the next start is empty.
                _entries.Clear();
                _sdk.SetData(CorruptKey, raw);
                _sdk.DeleteData(Key);

                throw new InvalidOperationException(
                    $"[CrazyGamesSaves] {Key} is broken, kept as {CorruptKey}: the saves start empty from the next start",
                    exception);
            }

            return UniTask.CompletedTask;
        }

        public T Get<T>() where T : class, new()
        {
            ThrowIfNotLoaded();

            var key = typeof(T).FullName!;

            if (_entries.TryGetValue(key, out var rawEntry) == false)
                return new T();

            return Parse<T>(key, rawEntry);
        }

        public UniTask Save<T>(T data)
        {
            ThrowIfNotLoaded();

            if (data == null)
                throw new ArgumentNullException(nameof(data), $"[CrazyGamesSaves] A null {typeof(T).Name} is saved");

            var key = typeof(T).FullName!;
            var hadEntry = _entries.TryGetValue(key, out var previous);

            _entries[key] = JsonUtility.ToJson(data);

            var json = Write();
            var size = Encoding.UTF8.GetByteCount(json);

            if (size > LimitBytes)
            {
                if (hadEntry == true)
                    _entries[key] = previous;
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

        private string Write()
        {
            var container = new SaveEntries();

            foreach (var (entryKey, value) in _entries)
                container.Entries.Add(new SaveEntry { Key = entryKey, Value = value });

            return JsonUtility.ToJson(container);
        }

        // Only Save writes the key: a value that does not parse or an entry without a key is a broken save.
        private void Read(string raw)
        {
            var container = Parse<SaveEntries>(Key, raw);

            if (container.Entries == null)
                throw new InvalidOperationException($"[CrazyGamesSaves] {Key} has no entries list");

            foreach (var entry in container.Entries)
            {
                if (string.IsNullOrEmpty(entry.Key) == true)
                    throw new InvalidOperationException($"[CrazyGamesSaves] {Key} has an entry without a key");

                // The type of the value is not known here: it has to be a JSON object at least, as Save writes it.
                Parse<SaveValue>(entry.Key, entry.Value);

                _entries[entry.Key] = entry.Value;
            }
        }

        // JsonUtility throws on malformed JSON and returns null for an empty one: both fail the load.
        private static T Parse<T>(string key, string json) where T : class
        {
            if (string.IsNullOrEmpty(json) == true)
                throw new InvalidOperationException($"[CrazyGamesSaves] {key}: the saved value is empty");

            var value = JsonUtility.FromJson<T>(json);

            if (value == null)
                throw new InvalidOperationException($"[CrazyGamesSaves] {key}: the saved value is not a {typeof(T).Name}");

            return value;
        }

        [Serializable]
        private class SaveValue
        {
        }

        [Serializable]
        private class SaveEntries
        {
            public List<SaveEntry> Entries = new();
        }

        [Serializable]
        private class SaveEntry
        {
            public string Key;
            public string Value;
        }
    }
}
