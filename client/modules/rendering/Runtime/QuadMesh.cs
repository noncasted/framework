using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Global.Rendering;

// Dynamic quad batch written into a Mesh (Begin, Add of a derived mesh, End): 4 vertices per quad, positions and
// indices managed here, extra attributes in the derived mesh. Arrays grow to the largest frame and keep indices
// written once, so a frame writes only active vertices and passes slices + bounds to the mesh: no Mesh.Clear,
// no RecalculateBounds, no index validation, and zero allocations once capacity is reached.
// Uses SetVertices/SetIndices (and SetColors/SetUVs in derived meshes) — never the low-level vertex buffer API,
// which triggers memory access out of bounds in the Unity WebGL player.
public abstract class QuadMesh
{
    // Calls ResizeAttributes: a derived mesh only resizes its attribute arrays there.
    protected QuadMesh(Mesh mesh)
    {
        if (mesh == null)
            throw new ArgumentNullException(nameof(mesh));

        _mesh = mesh;
        _mesh.indexFormat = IndexFormat.UInt32;
        _mesh.MarkDynamic();
        Resize(MinCapacity);
    }

    protected const MeshUpdateFlags Flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

    private const int MinCapacity = 256;

    private readonly Mesh _mesh;

    private Vector3[] _positions;
    private int[] _indices;
    private int _count;
    private int _meshVertices;
    private Vector2 _min;
    private Vector2 _max;

    // Quads added since Begin.
    public int Count => _count;

    // Current quad capacity before the backing arrays grow.
    public int Capacity => _positions.Length / 4;

    public void Begin()
    {
        _count = 0;
        _min = new Vector2(float.MaxValue, float.MaxValue);
        _max = new Vector2(float.MinValue, float.MinValue);
    }

    public void End()
    {
        var vertices = _count * 4;

        // Indices must never point past the mesh vertex count: shrink indices before vertices when shrinking.
        if (vertices < _meshVertices)
        {
            SetIndices();
            SetVertices(vertices);
        }
        else
        {
            SetVertices(vertices);
            SetIndices();
        }

        _meshVertices = vertices;
        _mesh.bounds = _count > 0 ? new Bounds((_min + _max) * 0.5f, _max - _min) : default;
    }

    // Appends a quad from (x, y) to (right, top) in local units; returns the index of its first vertex
    // (lower-left, upper-left, upper-right, lower-right) for the derived mesh to fill attributes.
    protected int AddQuad(float x, float y, float right, float top)
    {
        var first = _count * 4;

        if (first == _positions.Length)
            Resize(_count * 2);

        _positions[first] = new Vector3(x, y, 0f);
        _positions[first + 1] = new Vector3(x, top, 0f);
        _positions[first + 2] = new Vector3(right, top, 0f);
        _positions[first + 3] = new Vector3(right, y, 0f);
        _min = Vector2.Min(_min, new Vector2(x, y));
        _max = Vector2.Max(_max, new Vector2(right, top));
        _count++;
        return first;
    }

    // Resizes the derived attribute arrays for this vertex count, preserving existing entries.
    protected abstract void ResizeAttributes(int vertices);

    // Uploads the first vertex count of derived attributes into the mesh (using Flags).
    protected abstract void SetAttributes(Mesh mesh, int vertices);

    private void SetVertices(int vertices)
    {
        _mesh.SetVertices(_positions, 0, vertices, Flags);
        SetAttributes(_mesh, vertices);
    }

    private void SetIndices()
    {
        _mesh.SetIndices(_indices, 0, _count * 6, MeshTopology.Triangles, 0, false);
    }

    private void Resize(int capacity)
    {
        var from = _indices == null ? 0 : _indices.Length / 6;
        Array.Resize(ref _positions, capacity * 4);
        Array.Resize(ref _indices, capacity * 6);
        ResizeAttributes(capacity * 4);

        for (var i = from; i < capacity; i++)
        {
            var first = i * 4;
            var index = i * 6;
            _indices[index] = first;
            _indices[index + 1] = first + 1;
            _indices[index + 2] = first + 2;
            _indices[index + 3] = first;
            _indices[index + 4] = first + 2;
            _indices[index + 5] = first + 3;
        }
    }
}
