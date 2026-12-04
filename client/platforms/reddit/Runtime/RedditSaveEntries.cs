using System;
using System.Collections.Generic;
using UnityEngine;

namespace Global.Publisher.Reddit
{
    // The saves of the player as one JSON text, the format of ItchSaves: an entry per type (its full name -> its JsonUtility
    // JSON).
    public class RedditSaveEntries
    {
        private readonly Dictionary<string, string> _entries = new();

        public bool TryGet(string key, out string json)
        {
            return _entries.TryGetValue(key, out json);
        }

        public void Set(string key, string json)
        {
            _entries[key] = json;
        }

        public void Remove(string key)
        {
            _entries.Remove(key);
        }

        public string Write()
        {
            var container = new SaveEntries();

            foreach (var (key, value) in _entries)
                container.Entries.Add(new SaveEntry { Key = key, Value = value });

            return JsonUtility.ToJson(container);
        }

        // Only Write makes the text: a value that does not parse or an entry without a key is a broken save.
        public void Read(string raw)
        {
            var container = Parse<SaveEntries>("the saves", raw);

            if (container.Entries == null)
                throw new InvalidOperationException("[RedditSaves] The saves have no entries list");

            foreach (var entry in container.Entries)
            {
                if (string.IsNullOrEmpty(entry.Key) == true)
                    throw new InvalidOperationException("[RedditSaves] The saves have an entry without a key");

                // The type of the value is not known here: it has to be a JSON object at least, as Save writes it.
                Parse<SaveValue>(entry.Key, entry.Value);

                _entries[entry.Key] = entry.Value;
            }
        }

        // JsonUtility throws on malformed JSON and returns null for an empty one: both fail.
        public static T Parse<T>(string key, string json) where T : class
        {
            if (string.IsNullOrEmpty(json) == true)
                throw new InvalidOperationException($"[RedditSaves] {key}: the saved value is empty");

            var value = JsonUtility.FromJson<T>(json);

            if (value == null)
                throw new InvalidOperationException($"[RedditSaves] {key}: the saved value is not a {typeof(T).Name}");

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
