using System;
using System.Collections.Generic;
using UnityEngine;

namespace Global.Rendering;

// Maps each TilemapRenderer material to its MeshRenderer twin carrying the _SPRITE_MESH keyword (so the shader
// reads vertex color directly instead of unity_SpriteColor / unity_SpriteProps, which are zero on a MeshRenderer).
[CreateAssetMenu(menuName = "Framework/Rendering/Tilemap Mesh Materials")]
public class TilemapMeshMaterials : ScriptableObject
{
    [Serializable]
    private struct Pair
    {
        public Pair(Material tilemap, Material mesh)
        {
            _tilemap = tilemap;
            _mesh = mesh;
        }

        [SerializeField] private Material _tilemap;
        [SerializeField] private Material _mesh;

        public Material Tilemap => _tilemap;
        public Material Mesh => _mesh;
    }

    [SerializeField] private List<Pair> _pairs = new();

    public Material MeshOf(Material tilemap)
    {
        if (tilemap == null)
            throw new ArgumentNullException(nameof(tilemap));

        foreach (var pair in _pairs)
        {
            if (pair.Tilemap == tilemap)
            {
                if (pair.Mesh == null)
                    throw new InvalidOperationException($"[StaticTilemaps] {name} has a null mesh twin for material {tilemap.name}");

                return pair.Mesh;
            }
        }

        throw new InvalidOperationException($"[StaticTilemaps] {name} has no mesh twin for material {tilemap.name}");
    }

    public void SetPair(Material tilemap, Material mesh)
    {
        if (tilemap == null)
            throw new ArgumentNullException(nameof(tilemap));

        if (mesh == null)
            throw new ArgumentNullException(nameof(mesh));

        for (var i = 0; i < _pairs.Count; i++)
        {
            if (_pairs[i].Tilemap == tilemap)
            {
                _pairs[i] = new Pair(tilemap, mesh);
                return;
            }
        }

        _pairs.Add(new Pair(tilemap, mesh));
    }
}
