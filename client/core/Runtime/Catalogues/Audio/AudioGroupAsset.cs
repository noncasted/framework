using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Internal;

public sealed class AudioGroupAsset : ScriptableObject
{
    [SerializeField] private AudioAssetEntry[] _entries = Array.Empty<AudioAssetEntry>();

    // Clips decoded from Encoded entries while the group is loaded.
    [NonSerialized] private Dictionary<string, AudioClip> _decoded;
    [NonSerialized] private int _decodeVersion;

    public Sound Get(string name)
    {
        var entry = FindEntry(name);

        if (entry == null)
            throw new InvalidOperationException($"Audio clip '{name}' is missing in {this.name}");

        var clip = entry.Encoded != null ? GetDecoded(name) : entry.Clip;

        if (clip == null)
            throw new InvalidOperationException($"Audio clip '{name}' is missing in {this.name}");

        return new Sound(clip, entry.Volume, this, name);
    }

    public async UniTask Decode(IReadOnlyLifetime lifetime = null)
    {
        if (lifetime is { IsTerminated: true })
            throw new OperationCanceledException(lifetime.Token);

        var version = ++_decodeVersion;
        var decoded = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        var tasks = new List<UniTask<Exception>>();

        foreach (var entry in _entries)
        {
            if (entry.Encoded != null)
                tasks.Add(DecodeEntry(entry, decoded));
        }

        // WhenAll ends at the first failure and the others would go on writing clips nobody destroys: every
        // decode is waited for, and a failure or cancellation destroys only local clips without touching a newer load.
        var failures = await UniTask.WhenAll(tasks);
        var failure = Array.Find(failures, exception => exception != null);

        if (failure != null)
        {
            DestroyClips(decoded);
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        if (lifetime is { IsTerminated: true })
        {
            DestroyClips(decoded);
            throw new OperationCanceledException(lifetime.Token);
        }

        if (_decodeVersion != version)
        {
            DestroyClips(decoded);
            throw new OperationCanceledException();
        }

        if (_decoded != null)
            DestroyClips(_decoded);

        _decoded = decoded;
    }

    public void ReleaseDecoded()
    {
        _decodeVersion++;

        if (_decoded == null)
            return;

        DestroyClips(_decoded);
        _decoded = null;
    }

    private AudioClip GetDecoded(string name)
    {
        if (_decoded == null || _decoded.TryGetValue(name, out var clip) == false)
            throw new InvalidOperationException($"Audio clip '{name}' of {this.name} is not decoded");

        return clip;
    }

    private static async UniTask<Exception> DecodeEntry(AudioAssetEntry entry, Dictionary<string, AudioClip> decoded)
    {
        try
        {
            decoded.Add(entry.Name, await EncodedAudioDecoder.Decode(entry.Encoded, entry.Name));
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    public float GetVolume(string name, float fallback)
    {
        var entry = FindEntry(name);
        return entry != null ? entry.Volume : fallback;
    }

#if UNITY_EDITOR
    public bool TrySetVolume(string name, float volume)
    {
        var entry = FindEntry(name);

        if (entry == null || Mathf.Approximately(entry.Volume, volume))
            return false;

        entry.SetVolume(volume);
        return true;
    }
#endif

    private static void DestroyClips(Dictionary<string, AudioClip> clips)
    {
        foreach (var clip in clips.Values)
            Destroy(clip);
    }

    private AudioAssetEntry FindEntry(string name)
    {
        return GroupEntries.Find(_entries, name, static entry => entry.Name);
    }
}