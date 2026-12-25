using System.Collections.Generic;

namespace Internal;

// What ContentBundleLayout puts into one bundle: its assets under their GUIDs (the roots, the lazy targets it owns and
// the assets its assets and its scenes both need), its scenes, the GUIDs of its roots and the lazy targets it owns, for
// the catalog. Whatever else its assets reference directly the engine copies in as it builds.
public sealed class ContentBundlePlan
{
    public ContentBundlePlan(ContentBundle bundle)
    {
        Bundle = bundle;
        Name = bundle.Name;
        IsPreloaded = bundle.IsPreloaded;
        IsGzip = bundle.IsGzip;
    }

    private readonly List<string> _assets = new();
    private readonly List<string> _scenes = new();
    private readonly List<string> _roots = new();
    private readonly List<ContentCatalogObjectEntry> _objects = new();
    private readonly List<ContentCatalogSceneEntry> _sceneEntries = new();
    private readonly Dictionary<string, string> _implicit = new();

    // The asset, for the layout only: the bundle build unloads the assets it does not use, the plan keeps what it read.
    internal ContentBundle Bundle { get; }

    public string Name { get; }
    public bool IsPreloaded { get; }
    public bool IsGzip { get; }

    public IReadOnlyList<string> Assets => _assets;
    public IReadOnlyList<string> Scenes => _scenes;
    public IReadOnlyList<string> Roots => _roots;
    public IReadOnlyList<ContentCatalogObjectEntry> Objects => _objects;
    public IReadOnlyList<ContentCatalogSceneEntry> SceneEntries => _sceneEntries;

    // The assets the engine copies into the bundle (no other bundle holds them), with the asset that needs each first.
    public IReadOnlyDictionary<string, string> Implicit => _implicit;

    internal void AddAsset(string path)
    {
        _assets.Add(path);
    }

    internal void AddAssets(IEnumerable<string> paths)
    {
        _assets.AddRange(paths);
    }

    internal void AddScenes(IEnumerable<string> paths)
    {
        _scenes.AddRange(paths);
    }

    internal void AddRoots(IEnumerable<string> guids)
    {
        _roots.AddRange(guids);
    }

    internal void AddObject(ContentCatalogObjectEntry entry)
    {
        _objects.Add(entry);
    }

    internal void AddSceneEntry(ContentCatalogSceneEntry entry)
    {
        _sceneEntries.Add(entry);
    }

    internal void SetImplicit(string path, string through)
    {
        _implicit[path] = through;
    }
}
