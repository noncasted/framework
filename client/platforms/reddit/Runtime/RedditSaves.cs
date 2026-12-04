using System;
using System.Text;
using Cysharp.Threading.Tasks;
using Internal;
using UnityEngine;

namespace Global.Publisher.Reddit
{
    // The saves of a logged in Reddit user on the Devvit server (/api/platform/saves: one JSON text in Redis, the format of
    // ItchSaves). Load reads them once while the scope is built; a save is sent at once, the writes go one at a time in
    // their order (two fetches may arrive in any order), a save made while one is sent replaces the waiting one.
    public class RedditSaves : ISaves
    {
        public RedditSaves(IDevvitApi api, IReadOnlyLifetime lifetime)
        {
            _api = api;
            _lifetime = lifetime;
        }

        // The server refuses a save above it (413): a save that does not fit is refused here before it is sent, the
        // stored one stays.
        public const int LimitBytes = 256 * 1024;

        private readonly IDevvitApi _api;
        private readonly IReadOnlyLifetime _lifetime;
        private readonly RedditSaveEntries _entries = new();

        private bool _isLoaded;
        private bool _isWriting;
        private string _queued;
        private UniTaskCompletionSource _queuedDone;

        public async UniTask Load()
        {
            if (_isLoaded == true)
                throw new InvalidOperationException("[RedditSaves] Loaded twice");

            _isLoaded = true;

            var answer = await _api.Get(_lifetime, RedditPaths.Saves);
            var raw = RedditSaveEntries.Parse<RedditSavesBody>(RedditPaths.Saves, answer).json;

            if (string.IsNullOrEmpty(raw) == true)
                return;

            try
            {
                _entries.Read(raw);
            }
            catch (Exception exception)
            {
                // As ItchSaves: the start fails loudly once, the next start is empty. The server keeps one save, so the
                // broken one goes into the report (the start of it, its size) and is cleared on the server.
                await _api.Post(_lifetime, RedditPaths.Saves, JsonUtility.ToJson(new RedditSavesBody { json = string.Empty }));

                var head = raw.Length > 200 ? raw.Substring(0, 200) : raw;

                throw new InvalidOperationException(
                    $"[RedditSaves] The saves are broken ({raw.Length} chars, cleared: the next start is empty): {head}",
                    exception);
            }
        }

        public T Get<T>() where T : class, new()
        {
            ThrowIfNotLoaded();

            var key = typeof(T).FullName!;

            if (_entries.TryGet(key, out var json) == false)
                return new T();

            return RedditSaveEntries.Parse<T>(key, json);
        }

        public UniTask Save<T>(T data)
        {
            ThrowIfNotLoaded();

            if (data == null)
                throw new ArgumentNullException(nameof(data), $"[RedditSaves] A null {typeof(T).Name} is saved");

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
                    $"[RedditSaves] The saves with {typeof(T).Name} take {size} bytes, the Devvit server keeps {LimitBytes}");
            }

            _queued = json;
            _queuedDone ??= new UniTaskCompletionSource();
            var done = _queuedDone;

            if (_isWriting == false)
                Write().NoAwait();

            return done.Task;
        }

        // One write at a time; a failed one fails the saves that waited for it, the next one is sent anyway.
        private async UniTask Write()
        {
            _isWriting = true;

            while (_queued != null)
            {
                var json = _queued;
                var done = _queuedDone;

                _queued = null;
                _queuedDone = null;

                try
                {
                    await _api.Post(_lifetime, RedditPaths.Saves, JsonUtility.ToJson(new RedditSavesBody { json = json }));
                    done.TrySetResult();
                }
                catch (Exception exception)
                {
                    // The caller of Save gets the failure (a 413, no answer, the end of the lifetime).
                    done.TrySetException(exception);
                }
            }

            _isWriting = false;
        }

        private void ThrowIfNotLoaded()
        {
            if (_isLoaded == false)
                throw new InvalidOperationException("[RedditSaves] Used before Load");
        }
    }
}
