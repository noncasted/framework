using System;
using System.IO;
using UnityEditor;

namespace Internal;

public sealed class AssetCatalogPostprocessor : AssetPostprocessor
{
    private static void OnPostprocessAllAssets(
        string[] importedAssets,
        string[] deletedAssets,
        string[] movedAssets,
        string[] movedFromAssetPaths)
    {
        if (ContainsAsset(deletedAssets) ||
            ContainsAsset(movedAssets) ||
            ContainsAsset(movedFromAssetPaths) ||
            ContainsCatalogAsset(importedAssets))
            AssetCatalogGenerator.ScheduleGenerate();
    }

    private static bool ContainsAsset(string[] paths)
    {
        if (paths == null)
            return false;

        for (var i = 0; i < paths.Length; i++)
        {
            if (IsSourceAssetPath(paths[i]))
                return true;
        }

        return false;
    }

    private static bool ContainsCatalogAsset(string[] paths)
    {
        if (paths == null)
            return false;

        for (var i = 0; i < paths.Length; i++)
        {
            var path = paths[i];

            if (IsSourceAssetPath(path) == false)
                continue;

            var importer = AssetImporter.GetAtPath(path);

            if (importer == null)
                continue;

            // Removal from the catalog also arrives as a reimport (Apply, a pulled .meta with included: false),
            // and the group must be rebuilt.
            if (AssetCatalogMetadata.TryRead(importer, out _))
                return true;
        }

        return false;
    }

    private static bool IsSourceAssetPath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;

        if (Path.GetExtension(path).Equals(".asset", StringComparison.OrdinalIgnoreCase) == false)
            return false;

        // Generated catalog group assets live under ContentFolder; ignore them to prevent self-trigger loops.
        var contentFolder = FrameworkSettings.ContentFolder;

        if (string.IsNullOrEmpty(contentFolder) == false)
        {
            var prefix = contentFolder.Replace('\\', '/').TrimEnd('/') + "/";

            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }
}
