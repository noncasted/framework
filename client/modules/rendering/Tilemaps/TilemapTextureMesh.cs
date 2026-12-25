using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Global.Rendering;

// Collects all tiles of a tilemap that share a single main texture into one Mesh in the tilemap's local space.
// Secondary sprite textures are merged across all sprites on the page and validated for conflicts.
public class TilemapTextureMesh
{
    public TilemapTextureMesh(Sprite sprite)
    {
        if (sprite == null)
            throw new ArgumentNullException(nameof(sprite));

        Texture = sprite.texture;
    }

    private readonly List<Vector3> _vertices = new();
    private readonly List<Vector2> _uvs = new();
    private readonly List<Color32> _colors = new();
    private readonly List<int> _triangles = new();
    private readonly List<SecondarySpriteTexture> _secondary = new();

    public Texture2D Texture { get; }
    public IReadOnlyList<SecondarySpriteTexture> Secondary => _secondary;
    public int Tiles { get; private set; }

    // Adds a tile sprite at its local transform (sprite space -> tilemap local space) with combined tint.
    public void Add(Sprite sprite, Matrix4x4 transform, Color32 color)
    {
        if (sprite == null)
            throw new ArgumentNullException(nameof(sprite));

        AddSecondary(sprite);
        var first = _vertices.Count;

        foreach (var vertex in sprite.vertices)
            _vertices.Add(transform.MultiplyPoint3x4(vertex));

        _uvs.AddRange(sprite.uv);

        for (var i = first; i < _vertices.Count; i++)
            _colors.Add(color);

        foreach (var index in sprite.triangles)
            _triangles.Add(first + index);

        Tiles++;
    }

    // Builds the Mesh with the tilemap's full bounds so sorting matches TilemapRenderer Chunk mode.
    public Mesh CreateMesh(string name, Bounds bounds, bool markNoLongerReadable = true)
    {
        var mesh = new Mesh { name = name };

        if (_vertices.Count > ushort.MaxValue)
            mesh.indexFormat = IndexFormat.UInt32;

        mesh.SetVertices(_vertices);
        mesh.SetUVs(0, _uvs);
        mesh.SetColors(_colors);
        mesh.SetTriangles(_triangles, 0);
        mesh.bounds = bounds;
        mesh.UploadMeshData(markNoLongerReadable);
        return mesh;
    }

    private void AddSecondary(Sprite sprite)
    {
        var count = sprite.GetSecondaryTextureCount();

        if (count == 0)
            return;

        var textures = new SecondarySpriteTexture[count];
        sprite.GetSecondaryTextures(textures);

        foreach (var texture in textures)
        {
            var known = _secondary.FindIndex(t => t.name == texture.name);

            if (known < 0)
            {
                _secondary.Add(texture);
            }
            else if (_secondary[known].texture != texture.texture)
            {
                throw new InvalidOperationException(
                    $"[TilemapTextureMesh] {Texture.name}: {sprite.name} has {texture.name} {texture.texture.name}, " +
                    $"conflicting with {_secondary[known].texture.name}");
            }
        }
    }
}
