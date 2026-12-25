using System;
using Global.Rendering;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Global.Rendering.Tests;

public class QuadMeshTests
{
    private sealed class ColoredQuadMesh : QuadMesh
    {
        public ColoredQuadMesh(Mesh mesh) : base(mesh)
        {
        }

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

    private Mesh _mesh;

    [SetUp]
    public void SetUp()
    {
        _mesh = new Mesh();
    }

    [TearDown]
    public void TearDown()
    {
        if (_mesh != null)
            Object.DestroyImmediate(_mesh);
    }

    [Test]
    public void Constructor_NullMesh_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new ColoredQuadMesh(null));
    }

    [Test]
    public void Constructor_ConfiguresUInt32IndexFormat()
    {
        var batch = new ColoredQuadMesh(_mesh);

        Assert.AreEqual(IndexFormat.UInt32, _mesh.indexFormat);
        Assert.GreaterOrEqual(batch.Capacity, 256);
    }

    [Test]
    public void BeginEnd_WritesVerticesIndicesColorsUvsAndBounds()
    {
        var batch = new ColoredQuadMesh(_mesh);
        var red = new Color32(255, 0, 0, 255);
        var blue = new Color32(0, 0, 255, 255);

        batch.Begin();
        batch.Add(1f, 2f, 3f, 6f, red);
        batch.Add(4f, 0f, 9f, 5f, blue);
        batch.End();

        Assert.AreEqual(2, batch.Count);
        Assert.AreEqual(8, _mesh.vertexCount);
        Assert.AreEqual(12, _mesh.GetIndices(0).Length);

        var vertices = _mesh.vertices;
        Assert.AreEqual(new Vector3(1f, 2f, 0f), vertices[0]);
        Assert.AreEqual(new Vector3(1f, 6f, 0f), vertices[1]);
        Assert.AreEqual(new Vector3(3f, 6f, 0f), vertices[2]);
        Assert.AreEqual(new Vector3(3f, 2f, 0f), vertices[3]);

        var indices = _mesh.GetIndices(0);
        CollectionAssert.AreEqual(new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 }, indices);

        var colors = _mesh.colors32;
        Assert.AreEqual(red, colors[0]);
        Assert.AreEqual(blue, colors[4]);

        var bounds = _mesh.bounds;
        Assert.AreEqual(new Vector3(5f, 3f, 0f), bounds.center);
        Assert.AreEqual(new Vector3(8f, 6f, 0f), bounds.size);
    }

    [Test]
    public void BeginEnd_ZeroQuads_ClearsMeshAndBounds()
    {
        var batch = new ColoredQuadMesh(_mesh);
        batch.Begin();
        batch.Add(0f, 0f, 2f, 2f, new Color32(255, 255, 255, 255));
        batch.End();

        batch.Begin();
        batch.End();

        Assert.AreEqual(0, batch.Count);
        Assert.AreEqual(0, _mesh.vertexCount);
        Assert.AreEqual(0, _mesh.GetIndices(0).Length);
        Assert.AreEqual(default(Bounds), _mesh.bounds);
    }

    [Test]
    public void ShrinkAndGrow_UpdatesMeshWithoutErrors()
    {
        var batch = new ColoredQuadMesh(_mesh);
        var white = new Color32(255, 255, 255, 255);

        batch.Begin();
        for (var i = 0; i < 10; i++)
            batch.Add(i, 0f, i + 1f, 1f, white);
        batch.End();
        Assert.AreEqual(40, _mesh.vertexCount);
        Assert.AreEqual(60, _mesh.GetIndices(0).Length);

        batch.Begin();
        batch.Add(0f, 0f, 1f, 1f, white);
        batch.Add(2f, 0f, 3f, 1f, white);
        batch.End();
        Assert.AreEqual(8, _mesh.vertexCount);
        Assert.AreEqual(12, _mesh.GetIndices(0).Length);

        batch.Begin();
        for (var i = 0; i < 5; i++)
            batch.Add(i, 0f, i + 1f, 2f, white);
        batch.End();
        Assert.AreEqual(20, _mesh.vertexCount);
        Assert.AreEqual(30, _mesh.GetIndices(0).Length);
    }

    [Test]
    public void AddBeyondInitialCapacity_ResizesAndPreservesExistingQuads()
    {
        var batch = new ColoredQuadMesh(_mesh);
        var initialCapacity = batch.Capacity;
        var count = initialCapacity + 44;
        var color = new Color32(10, 20, 30, 255);

        batch.Begin();
        for (var i = 0; i < count; i++)
            batch.Add(i, 0f, i + 1f, 1f, color);
        batch.End();

        Assert.AreEqual(count, batch.Count);
        Assert.GreaterOrEqual(batch.Capacity, count);
        Assert.AreEqual(count * 4, _mesh.vertexCount);
        Assert.AreEqual(count * 6, _mesh.GetIndices(0).Length);

        var vertices = _mesh.vertices;
        Assert.AreEqual(new Vector3(0f, 0f, 0f), vertices[0]);
        Assert.AreEqual(new Vector3(count, 1f, 0f), vertices[(count - 1) * 4 + 2]);

        var indices = _mesh.GetIndices(0);
        var lastBase = (count - 1) * 4;
        var lastIndex = (count - 1) * 6;
        Assert.AreEqual(lastBase, indices[lastIndex]);
        Assert.AreEqual(lastBase + 1, indices[lastIndex + 1]);
        Assert.AreEqual(lastBase + 2, indices[lastIndex + 2]);
        Assert.AreEqual(lastBase, indices[lastIndex + 3]);
        Assert.AreEqual(lastBase + 2, indices[lastIndex + 4]);
        Assert.AreEqual(lastBase + 3, indices[lastIndex + 5]);
    }

    [Test]
    public void RepeatedFramesWithinCapacity_KeepCapacityStable()
    {
        var batch = new ColoredQuadMesh(_mesh);
        var initialCapacity = batch.Capacity;
        var white = new Color32(255, 255, 255, 255);

        for (var frame = 0; frame < 5; frame++)
        {
            batch.Begin();
            for (var i = 0; i < 32; i++)
                batch.Add(i, frame, i + 1f, frame + 1f, white);
            batch.End();
        }

        Assert.AreEqual(initialCapacity, batch.Capacity);
        Assert.AreEqual(128, _mesh.vertexCount);
    }
}
