using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Global.Rendering;

// Collects the tiles of a Tilemap grouped by texture, bottom row up and left to right.
public static class TilemapMeshes
{
    public static List<TilemapTextureMesh> Collect(Tilemap tilemap)
    {
        if (tilemap == null)
            throw new ArgumentNullException(nameof(tilemap));

        var meshes = new List<TilemapTextureMesh>();
        var byTexture = new Dictionary<Texture2D, TilemapTextureMesh>();
        var bounds = tilemap.cellBounds;
        var anchor = tilemap.tileAnchor;
        var orientation = tilemap.orientationMatrix;

        for (var y = bounds.yMin; y < bounds.yMax; y++)
        {
            for (var x = bounds.xMin; x < bounds.xMax; x++)
            {
                var cell = new Vector3Int(x, y, 0);
                var sprite = tilemap.GetSprite(cell);

                if (sprite == null)
                    continue;

                if (byTexture.TryGetValue(sprite.texture, out var mesh) == false)
                {
                    mesh = new TilemapTextureMesh(sprite);
                    byTexture.Add(sprite.texture, mesh);
                    meshes.Add(mesh);
                }

                var place = Matrix4x4.Translate(tilemap.CellToLocalInterpolated(cell + anchor)) * orientation *
                            tilemap.GetTransformMatrix(cell);
                mesh.Add(sprite, place, tilemap.color * tilemap.GetColor(cell));
            }
        }

        return meshes;
    }
}
