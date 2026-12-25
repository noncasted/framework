using System;
using System.Collections.Generic;

namespace Internal;

// What a file bakes into: the animations of its tags and custom animations, and the unique frames they use.
internal static class AsepriteBakePlan
{
    internal static List<AsepriteBakeRequest> ResolveRequests(
        string assetPath,
        AsepriteDocument document,
        SpriteCatalogMetadata metadata)
    {
        var requests = new List<AsepriteBakeRequest>();

        foreach (var tag in document.Tags)
        {
            var layers = metadata.FindAnimation(tag.Name)?.Layers ?? document.GetVisibleLayerNames();
            requests.Add(new AsepriteBakeRequest(tag.Name, tag, OrderLayers(assetPath, tag.Name, document, layers)));
        }

        foreach (var custom in metadata.CustomAnimations)
        {
            var tag = document.FindTag(custom.Source);

            if (tag == null)
            {
                throw new InvalidOperationException(
                    $"Custom animation '{custom.Name}' in {assetPath} refers to missing tag '{custom.Source}'");
            }

            requests.Add(new AsepriteBakeRequest(
                custom.Name,
                tag,
                OrderLayers(assetPath, custom.Name, document, custom.Layers)));
        }

        return requests;
    }

    // An equal frame with equal layers is one sprite of the texture.
    internal static List<AsepriteFrameKey> CollectFrames(IReadOnlyList<AsepriteBakeRequest> requests)
    {
        var frames = new List<AsepriteFrameKey>();
        var frameIndices = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var request in requests)
        {
            var indices = new int[request.Tag.FrameCount];
            request.SetFrameIndices(indices);

            for (var i = 0; i < request.Tag.FrameCount; i++)
            {
                var key = new AsepriteFrameKey(request.Tag.From + i, request.Layers);

                if (frameIndices.TryGetValue(key.Id, out var index) == false)
                {
                    index = frames.Count;
                    frames.Add(key);
                    frameIndices.Add(key.Id, index);
                }

                indices[i] = index;
            }
        }

        return frames;
    }

    // Layer order in the frame key is the file order, so identical sets produce one sprite.
    private static List<string> OrderLayers(
        string assetPath,
        string animationName,
        AsepriteDocument document,
        IReadOnlyList<string> selected)
    {
        var documentLayers = new HashSet<string>(StringComparer.Ordinal);

        foreach (var layer in document.Layers)
            documentLayers.Add(layer.Name);

        var selectedSet = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in selected)
        {
            if (documentLayers.Contains(name) == false)
            {
                throw new InvalidOperationException(
                    $"Animation '{animationName}' in {assetPath} refers to missing layer '{name}'");
            }

            selectedSet.Add(name);
        }

        var ordered = new List<string>(selectedSet.Count);

        foreach (var layer in document.Layers)
        {
            if (selectedSet.Contains(layer.Name))
                ordered.Add(layer.Name);
        }

        return ordered;
    }
}
