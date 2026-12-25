using System;
using Cysharp.Threading.Tasks;
using Internal;
using UnityEngine;
using UnityEngine.Networking;

namespace Global.Backend;

public interface IBackendMedia
{
    UniTask<AudioClip> GetAudio(IReadOnlyLifetime lifetime, IGetRequest request, AudioType audioType);
    UniTask<Texture2D> GetImage(IReadOnlyLifetime lifetime, IGetRequest request);
}

public class BackendMedia : IBackendMedia
{
    public BackendMedia(BackendOptions options)
    {
        _options = options;
    }

    private const float AudioDecodeTimeout = 30f;

    private readonly BackendOptions _options;

    public async UniTask<AudioClip> GetAudio(IReadOnlyLifetime lifetime, IGetRequest request, AudioType audioType)
    {
        using var trace = GameProfiler.Concurrent($"GET audio {request.Uri}");

        using var downloadHandlerAudioClip = new DownloadHandlerAudioClip(request.Uri, audioType);
        using var webRequest = new UnityWebRequest(request.Uri, "GET", downloadHandlerAudioClip, null);

        webRequest.SetHeaders(request.Headers, _options);

        // A failure (a network error, an error status, the timeout) throws UnityWebRequestException.
        await webRequest.SendWebRequest().ToUniTask(cancellationToken: lifetime.Token);

        var clip = downloadHandlerAudioClip.audioClip;

        if (clip == null)
            throw new InvalidOperationException($"[BackendMedia] No audio clip decoded from {request.Uri}");

        // WebGL decodes after the download ends (decodeAudioData) and reports Unloaded until it is done:
        // a clip played before that stays silent. Elsewhere the clip arrives already Loaded.
        var deadline = Time.realtimeSinceStartup + AudioDecodeTimeout;

        try
        {
            while (clip.loadState is AudioDataLoadState.Unloaded or AudioDataLoadState.Loading)
            {
                if (Time.realtimeSinceStartup > deadline)
                    throw new TimeoutException($"[BackendMedia] Audio from {request.Uri} is not decoded in {AudioDecodeTimeout} s");

                await UniTask.Yield(cancellationToken: lifetime.Token);
            }

            if (clip.loadState != AudioDataLoadState.Loaded)
                throw new InvalidOperationException($"[BackendMedia] Failed to decode audio from {request.Uri}: {clip.loadState}");

            return clip;
        }
        catch
        {
            if (Application.isPlaying == true)
                UnityEngine.Object.Destroy(clip);
            else
                UnityEngine.Object.DestroyImmediate(clip);

            throw;
        }
    }

    public async UniTask<Texture2D> GetImage(IReadOnlyLifetime lifetime, IGetRequest request)
    {
        using var trace = GameProfiler.Concurrent($"GET image {request.Uri}");

        using var downloadHandler = new DownloadHandlerTexture(true);
        using var webRequest = new UnityWebRequest(request.Uri, "GET", downloadHandler, null);

        // The headers too: the image of an authorized endpoint was refused.
        webRequest.SetHeaders(request.Headers, _options);

        await webRequest.SendWebRequest().ToUniTask(cancellationToken: lifetime.Token);

        return downloadHandler.texture;
    }
}