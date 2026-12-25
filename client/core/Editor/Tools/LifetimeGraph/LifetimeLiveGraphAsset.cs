using System;
using System.IO;
using Unity.GraphToolkit.Editor;
using UnityEditor;
using UnityEngine;

namespace Internal;

// The transient asset file of the lifetime graph: loaded when valid, recreated when missing or corrupt.
internal static class LifetimeLiveGraphAsset
{
    private static readonly ILog _log = Logs.Of(typeof(LifetimeLiveGraphAsset));

    public static LifetimeLiveGraph Ensure()
    {
        var fullPath = Path.Combine(Application.dataPath, "..", LifetimeLiveGraph.AssetPath);
        var directory = Path.GetDirectoryName(fullPath);
        Directory.CreateDirectory(directory);

        if (File.Exists(fullPath))
        {
            try
            {
                var loaded = GraphDatabase.LoadGraph<LifetimeLiveGraph>(LifetimeLiveGraph.AssetPath);

                if (loaded != null)
                    return loaded;
            }
            catch (Exception exception)
            {
                _log.Exception(exception);
            }

            if (AssetDatabase.DeleteAsset(LifetimeLiveGraph.AssetPath) == false)
            {
                if (File.Exists(fullPath))
                    File.Delete(fullPath);

                if (File.Exists(fullPath + ".meta"))
                    File.Delete(fullPath + ".meta");
            }
        }

        return GraphDatabase.CreateGraph<LifetimeLiveGraph>(LifetimeLiveGraph.AssetPath);
    }
}
