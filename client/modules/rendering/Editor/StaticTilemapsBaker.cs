using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Global.Rendering.Editor;

// Optional editor/build-time baker for StaticTilemaps: constructs static meshes ahead of time and serializes
// the baked MeshRenderers and texture bindings onto StaticTilemaps so runtime Awake skips mesh construction.
public static class StaticTilemapsBaker
{
    private readonly struct ValidatedTilemap
    {
        public ValidatedTilemap(TilemapRenderer source, Tilemap tilemap, Material material, List<TilemapTextureMesh> parts)
        {
            Source = source;
            Tilemap = tilemap;
            Material = material;
            Parts = parts;
        }

        public TilemapRenderer Source { get; }
        public Tilemap Tilemap { get; }
        public Material Material { get; }
        public List<TilemapTextureMesh> Parts { get; }
    }

    // Bakes all enabled Chunk-mode TilemapRenderers under target atomically (validates every tilemap before mutating
    // the hierarchy). When meshAssetFolder is provided (e.g. "Assets/Generated/TilemapMeshes"), each Mesh is saved as
    // a standalone .asset; otherwise meshes stay embedded in the scene or Prefab Mode stage.
    public static int Bake(StaticTilemaps target, string meshAssetFolder = null)
    {
        if (target == null)
            throw new ArgumentNullException(nameof(target));

        if (EditorUtility.IsPersistent(target))
            throw new InvalidOperationException($"[StaticTilemapsBaker] {target.name} is a persistent prefab asset. Open the prefab in Prefab Mode or bake a scene instance.");

        if (target.Template == null)
            throw new InvalidOperationException($"[StaticTilemapsBaker] {target.name} has no MeshRenderer template assigned");

        if (target.Materials == null)
            throw new InvalidOperationException($"[StaticTilemapsBaker] {target.name} has no TilemapMeshMaterials assigned");

        // Phase 1: validate and collect all tilemaps before mutating any objects or creating any meshes.
        var validated = ValidateAndCollect(target);

        // Phase 2: clear previous bake and commit meshes, hosts, and serialized references.
        Clear(target);

        if (string.IsNullOrEmpty(meshAssetFolder) == false)
            EnsureFolder(meshAssetFolder);

        var serialized = new SerializedObject(target);
        var partsProp = serialized.FindProperty("_bakedParts");
        var sourcesProp = serialized.FindProperty("_bakedSources");
        var block = new MaterialPropertyBlock();
        var bakedCount = 0;

        foreach (var entry in validated)
        {
            foreach (var part in entry.Parts)
            {
                var meshName = $"{entry.Source.name}_{part.Texture.name}";
                var mesh = part.CreateMesh(meshName, entry.Tilemap.localBounds, markNoLongerReadable: false);
                PersistMesh(mesh, target, meshAssetFolder, bakedCount);

                var renderer = InstantiateHost(target.Template, entry.Source, mesh, entry.Material);
                StaticTilemaps.ApplyTextureBlock(renderer, block, part.Texture, part.Secondary);
                AppendBakedPart(partsProp, renderer, mesh, part);
                bakedCount++;
            }

            AppendBakedSource(sourcesProp, entry.Source);
            entry.Source.enabled = false;
            EditorUtility.SetDirty(entry.Source);
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);

        if (string.IsNullOrEmpty(meshAssetFolder) == false)
            AssetDatabase.SaveAssets();

        return bakedCount;
    }

    // Removes editor-baked MeshRenderer children and re-enables only the TilemapRenderers that were baked.
    public static void Clear(StaticTilemaps target)
    {
        if (target == null)
            throw new ArgumentNullException(nameof(target));

        if (EditorUtility.IsPersistent(target))
            throw new InvalidOperationException($"[StaticTilemapsBaker] {target.name} is a persistent prefab asset. Open the prefab in Prefab Mode or clear a scene instance.");

        var serialized = new SerializedObject(target);
        var partsProp = serialized.FindProperty("_bakedParts");
        var sourcesProp = serialized.FindProperty("_bakedSources");

        for (var i = 0; i < partsProp.arraySize; i++)
        {
            var element = partsProp.GetArrayElementAtIndex(i);
            var renderer = element.FindPropertyRelative("_renderer").objectReferenceValue as MeshRenderer;
            var mesh = element.FindPropertyRelative("_mesh").objectReferenceValue as Mesh;

            if (renderer != null)
                UnityEngine.Object.DestroyImmediate(renderer.gameObject);

            if (mesh != null && EditorUtility.IsPersistent(mesh) == false)
                UnityEngine.Object.DestroyImmediate(mesh);
        }

        for (var i = 0; i < sourcesProp.arraySize; i++)
        {
            var source = sourcesProp.GetArrayElementAtIndex(i).objectReferenceValue as TilemapRenderer;

            if (source != null && source.enabled == false)
            {
                source.enabled = true;
                EditorUtility.SetDirty(source);
            }
        }

        partsProp.ClearArray();
        sourcesProp.ClearArray();
        serialized.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(target);
    }

    [MenuItem("CONTEXT/StaticTilemaps/Bake Static Meshes")]
    private static void BakeFromContext(MenuCommand command)
    {
        if (command.context is StaticTilemaps target)
            Bake(target);
    }

    [MenuItem("CONTEXT/StaticTilemaps/Clear Baked Meshes")]
    private static void ClearFromContext(MenuCommand command)
    {
        if (command.context is StaticTilemaps target)
            Clear(target);
    }

    private static List<ValidatedTilemap> ValidateAndCollect(StaticTilemaps target)
    {
        var previouslyBaked = ReadBakedSources(target);
        var result = new List<ValidatedTilemap>();

        foreach (var source in target.GetComponentsInChildren<TilemapRenderer>(true))
        {
            if (source.enabled == false && previouslyBaked.Contains(source) == false)
                continue;

            if (source.mode != TilemapRenderer.Mode.Chunk)
                throw new InvalidOperationException($"[StaticTilemapsBaker] {source.name} is not in the Chunk mode");

            var tilemap = source.GetComponent<Tilemap>();

            if (tilemap == null)
                throw new InvalidOperationException($"[StaticTilemapsBaker] {source.name} has no Tilemap component");

            var material = target.Materials.MeshOf(source.sharedMaterial);
            var parts = TilemapMeshes.Collect(tilemap);
            result.Add(new ValidatedTilemap(source, tilemap, material, parts));
        }

        return result;
    }

    private static HashSet<TilemapRenderer> ReadBakedSources(StaticTilemaps target)
    {
        var sources = new HashSet<TilemapRenderer>();
        var serialized = new SerializedObject(target);
        var sourcesProp = serialized.FindProperty("_bakedSources");

        for (var i = 0; i < sourcesProp.arraySize; i++)
        {
            if (sourcesProp.GetArrayElementAtIndex(i).objectReferenceValue is TilemapRenderer source)
                sources.Add(source);
        }

        return sources;
    }

    private static void PersistMesh(Mesh mesh, StaticTilemaps target, string folder, int index)
    {
        if (string.IsNullOrEmpty(folder))
            return;

        var safeName = SanitizeFileName($"{target.name}_{mesh.name}_{index}");
        var path = $"{folder.TrimEnd('/')}/{safeName}.asset";

        if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null)
            AssetDatabase.DeleteAsset(path);

        AssetDatabase.CreateAsset(mesh, path);
    }

    private static MeshRenderer InstantiateHost(MeshRenderer template, TilemapRenderer source, Mesh mesh, Material material)
    {
        MeshRenderer renderer;

        if (PrefabUtility.IsPartOfPrefabAsset(template))
            renderer = (MeshRenderer)PrefabUtility.InstantiatePrefab(template, source.transform);
        else
            renderer = UnityEngine.Object.Instantiate(template, source.transform, false);

        StaticTilemaps.ConfigureHost(renderer, source, mesh, material);
        return renderer;
    }

    private static void AppendBakedSource(SerializedProperty sourcesProp, TilemapRenderer source)
    {
        var index = sourcesProp.arraySize;
        sourcesProp.arraySize = index + 1;
        sourcesProp.GetArrayElementAtIndex(index).objectReferenceValue = source;
    }

    private static void AppendBakedPart(SerializedProperty partsProp, MeshRenderer renderer, Mesh mesh, TilemapTextureMesh part)
    {
        var index = partsProp.arraySize;
        partsProp.arraySize = index + 1;
        var element = partsProp.GetArrayElementAtIndex(index);
        element.FindPropertyRelative("_renderer").objectReferenceValue = renderer;
        element.FindPropertyRelative("_mesh").objectReferenceValue = mesh;
        element.FindPropertyRelative("_mainTexture").objectReferenceValue = part.Texture;

        var secondaryProp = element.FindPropertyRelative("_secondary");
        secondaryProp.arraySize = part.Secondary.Count;

        for (var i = 0; i < part.Secondary.Count; i++)
        {
            var entryProp = secondaryProp.GetArrayElementAtIndex(i);
            entryProp.FindPropertyRelative("_name").stringValue = part.Secondary[i].name;
            entryProp.FindPropertyRelative("_texture").objectReferenceValue = part.Secondary[i].texture;
        }
    }

    private static void EnsureFolder(string assetFolder)
    {
        var normalized = assetFolder.Replace('\\', '/').TrimEnd('/');

        if (AssetDatabase.IsValidFolder(normalized))
            return;

        var parts = normalized.Split('/');
        var current = parts[0];

        for (var i = 1; i < parts.Length; i++)
        {
            var next = $"{current}/{parts[i]}";

            if (AssetDatabase.IsValidFolder(next) == false)
                AssetDatabase.CreateFolder(current, parts[i]);

            current = next;
        }
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');

        return name.Replace(' ', '_');
    }
}
