#if FRAMEWORK_TILEMAP
using System;
using System.Collections.Generic;
using System.Linq;
using Global.Rendering.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace Global.Rendering.Tests;

public class StaticTilemapsTests
{
    private readonly List<Object> _created = new();
    private GameObject _root;
    private MeshRenderer _template;
    private Material _tilemapMaterial;
    private Material _meshMaterial;
    private TilemapMeshMaterials _materials;
    private Texture2D _textureA;
    private Texture2D _textureB;
    private Tile _tileA;
    private Tile _tileB;

    [SetUp]
    public void SetUp()
    {
        _root = new GameObject("StaticTilemapsTestsRoot");
        _created.Add(_root);

        var templateGo = new GameObject("Template");
        templateGo.transform.SetParent(_root.transform, false);
        templateGo.AddComponent<MeshFilter>();
        _template = templateGo.AddComponent<MeshRenderer>();
        _template.enabled = false;

        var shader = Shader.Find("Sprites/Default");
        _tilemapMaterial = new Material(shader) { name = "TestTilemapMat" };
        _meshMaterial = new Material(shader) { name = "TestMeshMat" };
        _meshMaterial.EnableKeyword("_SPRITE_MESH");
        _created.Add(_tilemapMaterial);
        _created.Add(_meshMaterial);

        _materials = ScriptableObject.CreateInstance<TilemapMeshMaterials>();
        _materials.SetPair(_tilemapMaterial, _meshMaterial);
        _created.Add(_materials);

        _textureA = CreateTexture("TexA", 16, 16, Color.red);
        _textureB = CreateTexture("TexB", 8, 8, Color.blue);
        _tileA = CreateTile(_textureA);
        _tileB = CreateTile(_textureB);
    }

    [TearDown]
    public void TearDown()
    {
        for (var i = _created.Count - 1; i >= 0; i--)
        {
            if (_created[i] != null)
                Object.DestroyImmediate(_created[i]);
        }

        _created.Clear();
    }

    [Test]
    public void TilemapMeshMaterials_MeshOf_ReturnsMappedAndThrowsOnMissing()
    {
        Assert.AreSame(_meshMaterial, _materials.MeshOf(_tilemapMaterial));

        var unknown = new Material(Shader.Find("Sprites/Default")) { name = "UnknownMat" };
        _created.Add(unknown);
        Assert.Throws<InvalidOperationException>(() => _materials.MeshOf(unknown));
        Assert.Throws<ArgumentNullException>(() => _materials.MeshOf(null));
    }

    [Test]
    public void TilemapMeshes_Collect_GroupsByTextureAndCountsTiles()
    {
        var grid = CreateGridWithTilemap(out var tilemap, out _);
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);
        tilemap.SetTile(new Vector3Int(1, 0, 0), _tileA);
        tilemap.SetTile(new Vector3Int(2, 1, 0), _tileB);

        var parts = TilemapMeshes.Collect(tilemap);

        Assert.AreEqual(2, parts.Count);
        Assert.AreEqual(3, parts.Sum(p => p.Tiles));
        Assert.AreEqual(2, parts.Single(p => p.Texture == _textureA).Tiles);
        Assert.AreEqual(1, parts.Single(p => p.Texture == _textureB).Tiles);
        Assert.IsNotNull(grid);
    }

    [Test]
    public void Bake_ReplacesTilemapRendererAndPreservesSortingAndBounds()
    {
        var grid = CreateGridWithTilemap(out var tilemap, out var renderer);
        renderer.sortingOrder = 17;
        renderer.gameObject.layer = 3;
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);
        tilemap.SetTile(new Vector3Int(2, 1, 0), _tileB);
        tilemap.CompressBounds();

        var staticTilemaps = grid.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);
        staticTilemaps.Bake();

        Assert.IsTrue(staticTilemaps.IsBaked);
        Assert.IsFalse(staticTilemaps.IsPreBaked);
        Assert.IsFalse(renderer.enabled);
        Assert.AreEqual(2, staticTilemaps.Meshes.Count);

        var bakedRenderers = renderer.GetComponentsInChildren<MeshRenderer>();
        Assert.AreEqual(2, bakedRenderers.Length);

        var block = new MaterialPropertyBlock();
        foreach (var baked in bakedRenderers)
        {
            Assert.IsTrue(baked.enabled);
            Assert.AreSame(_meshMaterial, baked.sharedMaterial);
            Assert.AreEqual(renderer.sortingLayerID, baked.sortingLayerID);
            Assert.AreEqual(17, baked.sortingOrder);
            Assert.AreEqual(3, baked.gameObject.layer);
            Assert.AreEqual(tilemap.localBounds, baked.GetComponent<MeshFilter>().sharedMesh.bounds);

            baked.GetPropertyBlock(block);
            var mainTex = block.GetTexture("_MainTex");
            Assert.IsTrue(mainTex == _textureA || mainTex == _textureB);
        }
    }

    [Test]
    public void Bake_Twice_Throws()
    {
        var grid = CreateGridWithTilemap(out var tilemap, out _);
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);

        var staticTilemaps = grid.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);
        staticTilemaps.Bake();

        Assert.Throws<InvalidOperationException>(() => staticTilemaps.Bake());
    }

    [Test]
    public void Bake_NonChunkMode_Throws()
    {
        var grid = CreateGridWithTilemap(out var tilemap, out var renderer);
        renderer.mode = TilemapRenderer.Mode.Individual;
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);

        var staticTilemaps = grid.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);

        Assert.Throws<InvalidOperationException>(() => staticTilemaps.Bake());
    }

    [Test]
    public void Baker_BakeAndApplyPreBaked_RestoresPropertyBlockWithoutRebuilding()
    {
        var grid = CreateGridWithTilemap(out var tilemap, out var renderer);
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);
        tilemap.SetTile(new Vector3Int(1, 0, 0), _tileB);

        var staticTilemaps = grid.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);

        var bakedCount = StaticTilemapsBaker.Bake(staticTilemaps);

        Assert.AreEqual(2, bakedCount);
        Assert.IsTrue(staticTilemaps.IsPreBaked);
        Assert.IsFalse(renderer.enabled);

        var bakedRenderers = renderer.GetComponentsInChildren<MeshRenderer>();
        Assert.AreEqual(2, bakedRenderers.Length);

        // Simulate runtime load where MaterialPropertyBlock was not serialized.
        foreach (var baked in bakedRenderers)
            baked.SetPropertyBlock(null);

        staticTilemaps.ApplyPreBaked();

        Assert.IsTrue(staticTilemaps.IsBaked);
        Assert.AreEqual(2, staticTilemaps.Meshes.Count);
        var block = new MaterialPropertyBlock();
        foreach (var baked in bakedRenderers)
        {
            baked.GetPropertyBlock(block);
            var mainTex = block.GetTexture("_MainTex");
            Assert.IsTrue(mainTex == _textureA || mainTex == _textureB);
        }
    }

    [Test]
    public void Baker_Clear_RemovesBakedChildrenAndReEnablesTilemapRenderer()
    {
        var grid = CreateGridWithTilemap(out var tilemap, out var renderer);
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);

        var staticTilemaps = grid.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);

        Assert.AreEqual(1, StaticTilemapsBaker.Bake(staticTilemaps));
        Assert.IsTrue(staticTilemaps.IsPreBaked);
        Assert.IsFalse(renderer.enabled);

        StaticTilemapsBaker.Clear(staticTilemaps);

        Assert.IsFalse(staticTilemaps.IsPreBaked);
        Assert.IsTrue(renderer.enabled);
        Assert.AreEqual(0, renderer.GetComponentsInChildren<MeshRenderer>().Length);
    }

    [Test]
    public void Baker_BakeAndClear_KeepsIntentionallyDisabledTilemapDisabled()
    {
        var grid = CreateGridWithTilemap(out var enabledTilemap, out var enabledRenderer);
        enabledTilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);

        var disabledLayerGo = new GameObject("DisabledLayer");
        disabledLayerGo.transform.SetParent(grid.transform, false);
        var disabledTilemap = disabledLayerGo.AddComponent<Tilemap>();
        var disabledRenderer = disabledLayerGo.AddComponent<TilemapRenderer>();
        disabledRenderer.mode = TilemapRenderer.Mode.Chunk;
        disabledRenderer.sharedMaterial = _tilemapMaterial;
        disabledTilemap.SetTile(new Vector3Int(0, 0, 0), _tileB);
        disabledRenderer.enabled = false;

        var staticTilemaps = grid.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);

        Assert.AreEqual(1, StaticTilemapsBaker.Bake(staticTilemaps));
        Assert.IsFalse(enabledRenderer.enabled);
        Assert.IsFalse(disabledRenderer.enabled);
        Assert.AreEqual(0, disabledRenderer.GetComponentsInChildren<MeshRenderer>().Length);

        StaticTilemapsBaker.Clear(staticTilemaps);

        Assert.IsTrue(enabledRenderer.enabled);
        Assert.IsFalse(disabledRenderer.enabled);
    }

    [Test]
    public void Baker_PersistentPrefabAsset_Throws()
    {
        var grid = CreateGridWithTilemap(out var tilemap, out _);
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);

        var staticTilemaps = grid.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);

        const string prefabPath = "Assets/_TempStaticTilemapsBakerTest.prefab";

        try
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(grid, prefabPath);
            var prefabTarget = prefab.GetComponent<StaticTilemaps>();
            Assert.IsTrue(EditorUtility.IsPersistent(prefabTarget));

            Assert.Throws<InvalidOperationException>(() => StaticTilemapsBaker.Bake(prefabTarget));
            Assert.Throws<InvalidOperationException>(() => StaticTilemapsBaker.Clear(prefabTarget));
        }
        finally
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null)
                AssetDatabase.DeleteAsset(prefabPath);
        }
    }

    [Test]
    public void Baker_SecondTilemapInvalid_ThrowsWithoutMutatingFirstTilemap()
    {
        var grid = CreateGridWithTilemap(out var firstTilemap, out var firstRenderer);
        firstTilemap.SetTile(new Vector3Int(0, 0, 0), _tileA);

        var secondGo = new GameObject("InvalidLayer");
        secondGo.transform.SetParent(grid.transform, false);
        var secondTilemap = secondGo.AddComponent<Tilemap>();
        var secondRenderer = secondGo.AddComponent<TilemapRenderer>();
        secondRenderer.mode = TilemapRenderer.Mode.Individual;
        secondRenderer.sharedMaterial = _tilemapMaterial;
        secondTilemap.SetTile(new Vector3Int(0, 0, 0), _tileB);

        var staticTilemaps = grid.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);

        Assert.Throws<InvalidOperationException>(() => StaticTilemapsBaker.Bake(staticTilemaps));
        Assert.IsTrue(firstRenderer.enabled);
        Assert.AreEqual(0, firstRenderer.GetComponentsInChildren<MeshRenderer>().Length);
        Assert.IsFalse(staticTilemaps.IsPreBaked);
    }

    private GameObject CreateGridWithTilemap(out Tilemap tilemap, out TilemapRenderer renderer)
    {
        var gridGo = new GameObject("Grid");
        gridGo.transform.SetParent(_root.transform, false);
        gridGo.AddComponent<Grid>();

        var layerGo = new GameObject("Floor");
        layerGo.transform.SetParent(gridGo.transform, false);
        tilemap = layerGo.AddComponent<Tilemap>();
        renderer = layerGo.AddComponent<TilemapRenderer>();
        renderer.mode = TilemapRenderer.Mode.Chunk;
        renderer.sharedMaterial = _tilemapMaterial;
        return gridGo;
    }

    private Texture2D CreateTexture(string name, int width, int height, Color color)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = name };
        var pixels = new Color[width * height];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = color;
        tex.SetPixels(pixels);
        tex.Apply();
        _created.Add(tex);
        return tex;
    }

    private Tile CreateTile(Texture2D texture)
    {
        var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 16f);
        _created.Add(sprite);
        var tile = ScriptableObject.CreateInstance<Tile>();
        tile.sprite = sprite;
        _created.Add(tile);
        return tile;
    }
}
#endif
