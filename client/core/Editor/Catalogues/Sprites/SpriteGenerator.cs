using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;

namespace Internal;

[NoAutoStaticsCleanup]
public static class SpriteGenerator
{
    private static readonly ILog _log = Logs.Of(typeof(SpriteGenerator));

    public static string GroupsFolder => FrameworkSettings.Content("Runtime/Catalogues/Sprites");


    private static readonly CatalogGenerationRunner Runner = new("SpriteGenerator", GenerateInternal);

    [InitializeOnLoadMethod]
    private static void OnEditorReload()
    {
        Runner.RunDelayed();
    }

    [MenuItem(FrameworkMenu.Codegen + "Sprites", priority = FrameworkMenu.TrailingPriority)]
    public static void Generate()
    {
        Runner.Run();
    }

    public static void GenerateNow()
    {
        Runner.RunNow();
    }

    public static void ScheduleGenerate()
    {
        Runner.Schedule();
    }

    internal static void ValidateBakedPaths(IReadOnlyList<SpriteSource> sources)
    {
        var bakedSources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in sources)
        {
            if (source.IsMultipleAnimations == false || IsAseprite(source.Path) == false)
                continue;

            var bakedPath = AsepriteAnimationBaker.GetBakedPath(
                CatalogNaming.ToGroupKey(source.Group),
                source.PropertyName);

            if (bakedSources.TryGetValue(bakedPath, out var existing))
            {
                throw new InvalidOperationException(
                    $"Baked animation texture '{bakedPath}' collides between '{existing}' and '{source.Path}'.");
            }

            bakedSources.Add(bakedPath, source.Path);
        }
    }

    private static void GenerateInternal()
    {
        if (SpriteArtRoots.HasExistingFolder == false)
            return;

        var sources = SpriteSourceCollector.CollectSources();
        var preparedBakes = PrepareAnimations(sources);
        var groups = SpriteGroupBuilder.BuildGroups(sources);
        SpritesClassGenerator.Validate(groups);

        // Baking happens outside StartAssetEditing: new sprites must become assets right away
        // so groups can reference them.
        var writtenBakedPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (source, prepared) in preparedBakes)
            source.SetBakedAnimations(AsepriteAnimationBaker.BakePrepared(prepared, writtenBakedPaths));

        AsepriteAnimationBaker.DeleteStale(writtenBakedPaths);

        if (preparedBakes.Count > 0)
            groups = SpriteGroupBuilder.BuildGroups(sources);

        AssetDatabase.StartAssetEditing();

        try
        {
            SpriteGroupAssetWriter.WriteGroupAssets(groups, GroupsFolder);
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }

        SpritesClassGenerator.Generate(groups);
        // The ContentRoot lists the group assets: one written, renamed or deleted changes it.
        ContentRootGenerator.ScheduleGenerate();
        SpriteGroupsRegistry.Instance.Invalidate();
        AssetDatabase.SaveAssets();

        _log.Info("Generated {Groups} sprite group(s).", groups.Count);
    }

    private static List<(SpriteSource Source, AsepriteAnimationBaker.PreparedBake Prepared)> PrepareAnimations(
        List<SpriteSource> sources)
    {
        ValidateBakedPaths(sources);

        var preparedBakes = new List<(SpriteSource Source, AsepriteAnimationBaker.PreparedBake Prepared)>();

        foreach (var source in sources)
        {
            if (source.IsMultipleAnimations == false)
                continue;

            // A PNG strip is not baked: its clips take the sprites of the file.
            if (IsAseprite(source.Path) == false)
            {
                source.SetBakedAnimations(SpriteStripClips.Cut(source.Path, source.Metadata));
                continue;
            }

            var prepared = AsepriteAnimationBaker.Prepare(
                source.Path,
                CatalogNaming.ToGroupKey(source.Group),
                source.PropertyName,
                source.Metadata);
            source.SetBakedAnimations(prepared.PlaceholderAnimations);
            preparedBakes.Add((source, prepared));
        }

        return preparedBakes;
    }

    private static bool IsAseprite(string path)
    {
        var importer = AssetImporter.GetAtPath(path);

        if (importer != null)
            return SpriteCatalogMetadata.IsAsepriteImporter(importer);

        var extension = System.IO.Path.GetExtension(path);
        return extension.Equals(".aseprite", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals(".ase", StringComparison.OrdinalIgnoreCase);
    }
}
