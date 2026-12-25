using System;
using Global.Rendering;
using UnityEngine;

namespace Measurement;

// Concrete QuadMesh with per-vertex colors and UVs for WebGL batching and upload microbenchmarks.
internal sealed class BenchQuadMesh : QuadMesh
{
    public BenchQuadMesh(Mesh mesh) : base(mesh)
    {
        _mesh = mesh;
    }

    private readonly Mesh _mesh;
    private Color32[] _colors;
    private Vector2[] _uvs;

    public void Add(float x, float y, float right, float top, Color32 color)
    {
        var first = AddQuad(x, y, right, top);
        _colors[first] = color;
        _colors[first + 1] = color;
        _colors[first + 2] = color;
        _colors[first + 3] = color;
        _uvs[first] = new Vector2(0f, 0f);
        _uvs[first + 1] = new Vector2(0f, 1f);
        _uvs[first + 2] = new Vector2(1f, 1f);
        _uvs[first + 3] = new Vector2(1f, 0f);
    }

    public ulong RunBatch(int iterations)
    {
        var sum = 0UL;
        for (var i = 0; i < iterations; i++)
        {
            var count = (i & 1) == 0 ? 256 : 192;
            Begin();
            var offset = (i & 15) * 0.25f;
            for (var q = 0; q < count; q++)
            {
                var x = (q & 15) * 1.5f + offset;
                var y = (q >> 4) * 1.5f;
                var c = (byte)((q + i) & 0xFF);
                Add(x, y, x + 1f, y + 1f, new Color32(c, (byte)(255 - c), 128, 255));
            }

            End();
            var size = _mesh.bounds.size;
            sum += (ulong)_mesh.vertexCount + (ulong)_mesh.GetIndexCount(0) + (ulong)Count
                   + (ulong)Mathf.RoundToInt(size.x * 100f) + (ulong)Mathf.RoundToInt(size.y * 100f);
        }

        return sum;
    }

    protected override void ResizeAttributes(int vertices)
    {
        Array.Resize(ref _colors, vertices);
        Array.Resize(ref _uvs, vertices);
    }

    protected override void SetAttributes(Mesh mesh, int vertices)
    {
        mesh.SetColors(_colors, 0, vertices, Flags);
        mesh.SetUVs(0, _uvs, 0, vertices, Flags);
    }
}
