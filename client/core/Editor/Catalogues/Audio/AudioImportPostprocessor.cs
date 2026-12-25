using System;
using UnityEditor;
using UnityEngine;

namespace Internal;

// Import settings are defined by the folder: manual edits in the inspector are overwritten on reimport.
public sealed class AudioImportPostprocessor : AssetPostprocessor
{
    private static string SoundsFolder => NormalizeFolder(FrameworkSettings.SoundsFolder);
    private static string MusicFolder => NormalizeFolder(FrameworkSettings.MusicFolder);

    // Music can also ship as ready mp3 bytes "*.mp3.bytes" (EncodedAudio) and bypass this importer: for WebGL Unity
    // re-encodes any clip to AAC of at least ~100 kbps.
    private void OnPreprocessAudio()
    {
        var importer = (AudioImporter)assetImporter;
        var musicFolder = MusicFolder;
        var soundsFolder = SoundsFolder;

        if (string.IsNullOrEmpty(musicFolder) == false && assetPath.StartsWith(musicFolder, StringComparison.Ordinal))
        {
            // Decompress On Load would unpack the whole track to PCM, so music stays compressed in memory.
            Apply(importer, false, new AudioImporterSampleSettings
            {
                loadType = AudioClipLoadType.CompressedInMemory,
                compressionFormat = AudioCompressionFormat.Vorbis,
                quality = 0.45f,
                sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate,
            });
        }
        else if (string.IsNullOrEmpty(soundsFolder) == false && assetPath.StartsWith(soundsFolder, StringComparison.Ordinal))
        {
            // Short effects are decompressed in advance to play without delay.
            Apply(importer, true, new AudioImporterSampleSettings
            {
                loadType = AudioClipLoadType.DecompressOnLoad,
                compressionFormat = AudioCompressionFormat.Vorbis,
                quality = 0.5f,
                sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate,
                sampleRateOverride = 22050,
            });
        }
    }

    private static void Apply(AudioImporter importer, bool forceToMono, AudioImporterSampleSettings settings)
    {
        importer.forceToMono = forceToMono;
        importer.loadInBackground = true;

        // On WebGL Play() does not load the clip by itself and stays silent: the data is loaded with the asset from the bundle.
        settings.preloadAudioData = true;
        importer.defaultSampleSettings = settings;

        // Clear known platform overrides so the folder-defined common settings take effect across targets.
        importer.ClearSampleSettingOverride("WebGL");
        importer.ClearSampleSettingOverride("Standalone");
        importer.ClearSampleSettingOverride("iPhone");
        importer.ClearSampleSettingOverride("Android");
    }

    private static string NormalizeFolder(string folder)
    {
        if (string.IsNullOrEmpty(folder))
            return string.Empty;

        var normalized = folder.Replace('\\', '/').TrimEnd('/');
        return string.IsNullOrEmpty(normalized) ? string.Empty : normalized + "/";
    }
}
