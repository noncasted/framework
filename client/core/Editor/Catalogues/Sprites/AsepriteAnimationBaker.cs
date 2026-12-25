using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Internal;

// Multiple Animations: each animation is its own set of layers, so the importer's ready sprites
// (merged from all visible layers) do not fit. Frames are composed again and baked
// into a texture with sprite sub-assets; it is rebuilt only when the file or settings change.
public static class AsepriteAnimationBaker
{
    public static string BakedFolder => FrameworkSettings.Content("Runtime/Catalogues/Sprites/Baked");

    private const string LogTag = "AsepriteAnimationBaker";
    private const int BakeVersion = 2;

    private static readonly ILog _log = Logs.Of(typeof(AsepriteAnimationBaker));

    public static List<BakedAnimation> Bake(
        string assetPath,
        string group,
        string fileIdentifier,
        SpriteCatalogMetadata metadata,
        HashSet<string> writtenPaths)
    {
        var prepared = Prepare(assetPath, group, fileIdentifier, metadata);
        return BakePrepared(prepared, writtenPaths);
    }

    internal static string GetBakedPath(string group, string fileIdentifier)
    {
        return $"{BakedFolder}/{group}_{fileIdentifier}.asset";
    }

    internal static PreparedBake Prepare(
        string assetPath,
        string group,
        string fileIdentifier,
        SpriteCatalogMetadata metadata)
    {
        var document = AsepriteDocument.Read(assetPath);
        var requests = AsepriteBakePlan.ResolveRequests(assetPath, document, metadata);

        if (requests.Count == 0)
            throw new InvalidOperationException($"[{LogTag}] No animations to bake in {assetPath}");

        var frames = AsepriteBakePlan.CollectFrames(requests);
        var settings = AsepriteBakeSettings.From(AssetImporter.GetAtPath(assetPath));
        var bakedPath = GetBakedPath(group, fileIdentifier);
        var placeholders = new List<BakedAnimation>(requests.Count);

        foreach (var request in requests)
        {
            // A custom animation plays at the speed of its source tag.
            var framesPerSecond = metadata.GetFramesPerSecond(request.Tag.Name);

            if (float.IsFinite(framesPerSecond) == false || framesPerSecond <= 0f)
            {
                throw new InvalidOperationException(
                    $"[{LogTag}] Invalid FPS {framesPerSecond} for tag '{request.Tag.Name}' in {assetPath}");
            }

            placeholders.Add(new BakedAnimation(
                request.Name,
                Array.Empty<Sprite>(),
                request.FrameIndices.Length / framesPerSecond));
        }

        return new PreparedBake(
            assetPath,
            fileIdentifier,
            bakedPath,
            document,
            settings,
            requests,
            frames,
            metadata,
            placeholders);
    }

    internal static List<BakedAnimation> BakePrepared(PreparedBake prepared, HashSet<string> writtenPaths)
    {
        writtenPaths.Add(prepared.BakedPath);

        var hash = ComputeHash(prepared.AssetPath, prepared.Document, prepared.Settings, prepared.Frames);
        var sprites = AsepriteBakedTexture.LoadIfUpToDate(prepared.BakedPath, hash, prepared.Frames.Count) ??
                      AsepriteBakedTexture.Write(
                          BakedFolder,
                          prepared.BakedPath,
                          hash,
                          prepared.FileIdentifier,
                          prepared.Document,
                          prepared.Settings,
                          prepared.Frames);

        var result = new List<BakedAnimation>(prepared.Requests.Count);

        foreach (var request in prepared.Requests)
        {
            var animationSprites = new Sprite[request.FrameIndices.Length];

            for (var i = 0; i < animationSprites.Length; i++)
                animationSprites[i] = sprites[request.FrameIndices[i]];

            var framesPerSecond = prepared.Metadata.GetFramesPerSecond(request.Tag.Name);
            result.Add(new BakedAnimation(request.Name, animationSprites, animationSprites.Length / framesPerSecond));
        }

        return result;
    }

    internal sealed class PreparedBake
    {
        public PreparedBake(
            string assetPath,
            string fileIdentifier,
            string bakedPath,
            AsepriteDocument document,
            AsepriteBakeSettings settings,
            List<AsepriteBakeRequest> requests,
            List<AsepriteFrameKey> frames,
            SpriteCatalogMetadata metadata,
            List<BakedAnimation> placeholderAnimations)
        {
            AssetPath = assetPath;
            FileIdentifier = fileIdentifier;
            BakedPath = bakedPath;
            Document = document;
            Settings = settings;
            Requests = requests;
            Frames = frames;
            Metadata = metadata;
            PlaceholderAnimations = placeholderAnimations;
        }

        public string AssetPath { get; }
        public string FileIdentifier { get; }
        public string BakedPath { get; }
        public AsepriteDocument Document { get; }
        public AsepriteBakeSettings Settings { get; }
        public List<AsepriteBakeRequest> Requests { get; }
        public List<AsepriteFrameKey> Frames { get; }
        public SpriteCatalogMetadata Metadata { get; }
        public List<BakedAnimation> PlaceholderAnimations { get; }
    }

    public static void DeleteStale(HashSet<string> writtenPaths)
    {
        if (AssetDatabase.IsValidFolder(BakedFolder) == false)
            return;

        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { BakedFolder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);

            if (writtenPaths.Contains(path))
                continue;

            AssetDatabase.DeleteAsset(path);
            _log.Info("Deleted stale baked animations: {Path}", path);
        }
    }

    private static string ComputeHash(
        string assetPath,
        AsepriteDocument document,
        AsepriteBakeSettings settings,
        IReadOnlyList<AsepriteFrameKey> frames)
    {
        var hash = new Hash128();
        hash.Append(BakeVersion);
        hash.Append(File.ReadAllBytes(assetPath));
        hash.Append(document.Width);
        hash.Append(document.Height);
        hash.Append(settings.PixelsPerUnit);
        hash.Append(settings.Pivot.x);
        hash.Append(settings.Pivot.y);
        hash.Append((int)settings.FilterMode);

        foreach (var frame in frames)
            hash.Append(frame.Id);

        return hash.ToString();
    }
}
