using System.Collections;
using System.Collections.Generic;
using Global.Rendering;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace Global.Rendering.PlayMode.Tests;

public class StaticTilemapsPlayModeTests
{
    private readonly List<Object> _created = new();
    private GameObject _root;
    private MeshRenderer _template;
    private Material _tilemapMaterial;
    private Material _meshMaterial;
    private TilemapMeshMaterials _materials;
    private Texture2D _texture;
    private Tile _tile;

    [SetUp]
    public void SetUp()
    {
        _root = new GameObject("StaticTilemapsPlayModeRoot");
        _created.Add(_root);

        var templateGo = new GameObject("Template");
        templateGo.transform.SetParent(_root.transform, false);
        templateGo.AddComponent<MeshFilter>();
        _template = templateGo.AddComponent<MeshRenderer>();
        _template.enabled = false;

        var shader = Shader.Find("Sprites/Default");
        _tilemapMaterial = new Material(shader) { name = "PlayModeTilemapMat" };
        _meshMaterial = new Material(shader) { name = "PlayModeMeshMat" };
        _meshMaterial.EnableKeyword("_SPRITE_MESH");
        _created.Add(_tilemapMaterial);
        _created.Add(_meshMaterial);

        _materials = ScriptableObject.CreateInstance<TilemapMeshMaterials>();
        _materials.SetPair(_tilemapMaterial, _meshMaterial);
        _created.Add(_materials);

        _texture = new Texture2D(16, 16, TextureFormat.RGBA32, false) { name = "PlayModeTex" };
        _texture.Apply();
        _created.Add(_texture);

        var sprite = Sprite.Create(_texture, new Rect(0, 0, 16, 16), new Vector2(0.5f, 0.5f), 16f);
        _created.Add(sprite);
        _tile = ScriptableObject.CreateInstance<Tile>();
        _tile.sprite = sprite;
        _created.Add(_tile);
    }

    [TearDown]
    public void TearDown()
    {
        for (var i = _created.Count - 1; i >= 0; i--)
        {
            if (_created[i] != null)
                Object.Destroy(_created[i]);
        }

        _created.Clear();
    }

    [UnityTest]
    public IEnumerator Awake_RuntimeBake_DisablesTilemapAndCreatesStaticMesh()
    {
        var gridGo = new GameObject("Grid");
        gridGo.SetActive(false);
        gridGo.transform.SetParent(_root.transform, false);
        gridGo.AddComponent<Grid>();

        var layerGo = new GameObject("Floor");
        layerGo.transform.SetParent(gridGo.transform, false);
        var tilemap = layerGo.AddComponent<Tilemap>();
        var renderer = layerGo.AddComponent<TilemapRenderer>();
        renderer.mode = TilemapRenderer.Mode.Chunk;
        renderer.sharedMaterial = _tilemapMaterial;
        renderer.sortingOrder = 5;
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tile);
        tilemap.SetTile(new Vector3Int(1, 0, 0), _tile);

        var staticTilemaps = gridGo.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);

        gridGo.SetActive(true);
        yield return null;

        Assert.IsTrue(staticTilemaps.IsBaked);
        Assert.IsFalse(renderer.enabled);
        Assert.AreEqual(1, staticTilemaps.Meshes.Count);

        var baked = renderer.GetComponentInChildren<MeshRenderer>();
        Assert.IsNotNull(baked);
        Assert.IsTrue(baked.enabled);
        Assert.AreSame(_meshMaterial, baked.sharedMaterial);
        Assert.AreEqual(5, baked.sortingOrder);

        var block = new MaterialPropertyBlock();
        baked.GetPropertyBlock(block);
        Assert.AreSame(_texture, block.GetTexture("_MainTex"));
    }

    [UnityTest]
    public IEnumerator OnDestroy_DestroysRuntimeBakedMeshes()
    {
        var gridGo = new GameObject("Grid");
        gridGo.SetActive(false);
        gridGo.transform.SetParent(_root.transform, false);
        gridGo.AddComponent<Grid>();

        var layerGo = new GameObject("Floor");
        layerGo.transform.SetParent(gridGo.transform, false);
        var tilemap = layerGo.AddComponent<Tilemap>();
        var renderer = layerGo.AddComponent<TilemapRenderer>();
        renderer.mode = TilemapRenderer.Mode.Chunk;
        renderer.sharedMaterial = _tilemapMaterial;
        tilemap.SetTile(new Vector3Int(0, 0, 0), _tile);

        var staticTilemaps = gridGo.AddComponent<StaticTilemaps>();
        staticTilemaps.Configure(_template, _materials);

        gridGo.SetActive(true);
        yield return null;

        var mesh = staticTilemaps.Meshes[0];
        Assert.IsTrue(mesh != null);

        Object.Destroy(gridGo);
        yield return null;

        Assert.IsTrue(mesh == null);
    }
}
