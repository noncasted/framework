using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;

[assembly: InternalsVisibleTo("Internal.Rendering.Editor")]

namespace Global.Rendering;

// Replaces enabled TilemapRenderers under this hierarchy with static MeshRenderers instantiated from _template
// (one per tilemap and main texture), preserving sorting and tilemap bounds. Supports both runtime baking in Awake
// and skipping runtime mesh construction when pre-baked in the Editor by StaticTilemapsBaker.
[DisallowMultipleComponent]
public class StaticTilemaps : MonoBehaviour
{
    [Serializable]
    private struct SecondaryTextureBinding
    {
        [SerializeField] private string _name;
        [SerializeField] private Texture2D _texture;

        public string Name => _name;
        public Texture2D Texture => _texture;
    }

    [Serializable]
    private struct BakedPart
    {
        [SerializeField] private MeshRenderer _renderer;
        [SerializeField] private Mesh _mesh;
        [SerializeField] private Texture2D _mainTexture;
        [SerializeField] private SecondaryTextureBinding[] _secondary;

        public MeshRenderer Renderer => _renderer;
        public Mesh Mesh => _mesh;
        public Texture2D MainTexture => _mainTexture;
        public SecondaryTextureBinding[] Secondary => _secondary;
    }

    private static readonly int MainTexId = Shader.PropertyToID("_MainTex");
    private static readonly int MainTexelSizeId = Shader.PropertyToID("_MainTex_TexelSize");

    [SerializeField] private MeshRenderer _template;
    [SerializeField] private TilemapMeshMaterials _materials;
    [SerializeField] private List<BakedPart> _bakedParts = new();
    [SerializeField] private List<TilemapRenderer> _bakedSources = new();

    private readonly List<Mesh> _runtimeMeshes = new();
    private readonly List<Mesh> _meshes = new();

    private bool _applied;

    public MeshRenderer Template => _template;
    public TilemapMeshMaterials Materials => _materials;
    public bool IsPreBaked => _bakedParts.Count > 0 || _bakedSources.Count > 0;
    public bool IsBaked => _applied;
    public IReadOnlyList<Mesh> Meshes => _meshes;

    public void Configure(MeshRenderer template, TilemapMeshMaterials materials)
    {
        if (template == null)
            throw new ArgumentNullException(nameof(template));

        if (materials == null)
            throw new ArgumentNullException(nameof(materials));

        _template = template;
        _materials = materials;
    }

    public void Bake()
    {
        if (_applied)
            throw new InvalidOperationException($"[StaticTilemaps] {name} is baked already");

        if (IsPreBaked)
            throw new InvalidOperationException($"[StaticTilemaps] {name} is pre-baked; runtime Bake cannot run over pre-baked parts");

        if (_template == null)
            throw new InvalidOperationException($"[StaticTilemaps] {name} has no MeshRenderer template assigned");

        if (_materials == null)
            throw new InvalidOperationException($"[StaticTilemaps] {name} has no TilemapMeshMaterials assigned");

        var block = new MaterialPropertyBlock();

        foreach (var source in GetComponentsInChildren<TilemapRenderer>())
        {
            if (source.enabled == false)
                continue;

            if (source.mode != TilemapRenderer.Mode.Chunk)
                throw new InvalidOperationException($"[StaticTilemaps] {source.name} is not in the Chunk mode");

            var material = _materials.MeshOf(source.sharedMaterial);
            var tilemap = source.GetComponent<Tilemap>();

            foreach (var part in TilemapMeshes.Collect(tilemap))
            {
                var mesh = part.CreateMesh($"{source.name} {part.Texture.name}", tilemap.localBounds);
                _runtimeMeshes.Add(mesh);
                _meshes.Add(mesh);
                var renderer = Host(source, mesh, material);
                ApplyTextureBlock(renderer, block, part.Texture, part.Secondary);
            }

            source.enabled = false;
        }

        _applied = true;
    }

    // Restores non-serialized MaterialPropertyBlocks on editor-baked MeshRenderers without constructing meshes.
    public void ApplyPreBaked()
    {
        if (_applied)
            throw new InvalidOperationException($"[StaticTilemaps] {name} is baked already");

        if (IsPreBaked == false)
            throw new InvalidOperationException($"[StaticTilemaps] {name} has no pre-baked parts");

        var block = new MaterialPropertyBlock();
        _meshes.Clear();

        foreach (var part in _bakedParts)
        {
            if (part.Renderer == null)
                throw new InvalidOperationException($"[StaticTilemaps] {name} has a missing pre-baked MeshRenderer");

            if (part.Mesh == null)
                throw new InvalidOperationException($"[StaticTilemaps] {name} has a missing pre-baked Mesh");

            if (part.MainTexture == null)
                throw new InvalidOperationException($"[StaticTilemaps] {name} has a missing pre-baked main texture");

            _meshes.Add(part.Mesh);
            block.Clear();
            SetMainTexture(block, part.MainTexture);

            if (part.Secondary != null)
            {
                foreach (var secondary in part.Secondary)
                    block.SetTexture(secondary.Name, secondary.Texture);
            }

            part.Renderer.SetPropertyBlock(block);
        }

        _applied = true;
    }

    internal static void ConfigureHost(MeshRenderer renderer, TilemapRenderer source, Mesh mesh, Material material)
    {
        renderer.name = mesh.name;
        renderer.gameObject.layer = source.gameObject.layer;
        renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
        renderer.sharedMaterial = material;
        renderer.sortingLayerID = source.sortingLayerID;
        renderer.sortingOrder = source.sortingOrder;
        renderer.renderingLayerMask = source.renderingLayerMask;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.enabled = true;
    }

    internal static void ApplyTextureBlock(
        MeshRenderer renderer,
        MaterialPropertyBlock block,
        Texture2D mainTexture,
        IReadOnlyList<SecondarySpriteTexture> secondary)
    {
        block.Clear();
        SetMainTexture(block, mainTexture);

        foreach (var entry in secondary)
            block.SetTexture(entry.name, entry.texture);

        renderer.SetPropertyBlock(block);
    }

    private void Awake()
    {
        if (IsPreBaked)
            ApplyPreBaked();
        else
            Bake();
    }

    private void OnDestroy()
    {
        foreach (var mesh in _runtimeMeshes)
        {
            if (mesh == null)
                continue;

            if (Application.isPlaying)
                Destroy(mesh);
            else
                DestroyImmediate(mesh);
        }

        _runtimeMeshes.Clear();
    }

    private MeshRenderer Host(TilemapRenderer source, Mesh mesh, Material material)
    {
        var renderer = Instantiate(_template, source.transform, false);
        ConfigureHost(renderer, source, mesh, material);
        return renderer;
    }

    private static void SetMainTexture(MaterialPropertyBlock block, Texture2D texture)
    {
        block.SetTexture(MainTexId, texture);
        block.SetVector(MainTexelSizeId, new Vector4(1f / texture.width, 1f / texture.height, texture.width, texture.height));
    }
}
