using UnityEngine;

/// <summary>
/// The points a panel gives light from: a few for every tile of its image, each with a position and an area vector (it
/// points the way the surface faces there, and its length is the area the point stands for, in square meters). They are
/// read from the panel's mesh through its UVs, so a panel may be any surface the image is mapped on: a rectangle, a flat
/// cut-out shape, or a curved one. Where the mesh does not cover a tile the area is zero, and the tile gives no light there.
/// Order: tile after tile (rows along V, tilesX tiles in a row), and in a tile its Side x Side points (along U first).
/// </summary>
public static class LedGiPanelSamples
{
    /// <summary>Points along each side of a tile.</summary>
    public const int Side = 2;
    /// <summary>Points of a tile.</summary>
    public const int PerTile = Side * Side;
    // Positions of the mesh read for each point, along each side
    private const int Raster = 4;

    /// <summary>The points of a rectangle (origin at UV (0,0), axisX along U, axisY along V) that faces normal.</summary>
    public static void FromRectangle(Vector3 origin, Vector3 axisX, Vector3 axisY, Vector3 normal, int tilesX, int tilesY,
        Vector3[] positions, Vector3[] areas, int offset)
    {
        Vector3 area = normal.normalized * ((axisX.magnitude / (tilesX * Side)) * (axisY.magnitude / (tilesY * Side)));
        for (int tile = 0; tile < tilesX * tilesY; tile++)
        {
            for (int s = 0; s < PerTile; s++)
            {
                float u = (tile % tilesX + ((s % Side) + 0.5f) / Side) / tilesX;
                float v = (tile / tilesX + ((s / Side) + 0.5f) / Side) / tilesY;
                positions[offset + tile * PerTile + s] = origin + axisX * u + axisY * v;
                areas[offset + tile * PerTile + s] = area;
            }
        }
    }

    /// <summary>
    /// The points of a mesh, in its local space. UVs 0 to 1 are the image; where triangles overlap in UV space the first
    /// one counts. Returns false when the mesh covers no part of the image.
    /// </summary>
    public static bool FromMesh(Vector3[] vertices, Vector2[] uvs, int[] triangles, int tilesX, int tilesY,
        out Vector3[] positions, out Vector3[] areas)
    {
        int columns = tilesX * Side, rows = tilesY * Side;
        int width = columns * Raster, height = rows * Raster;
        var taken = new bool[width * height];
        var sumPosition = new Vector3[columns * rows];
        var sumArea = new Vector3[columns * rows];
        var count = new int[columns * rows];
        float texel = 1f / ((float)width * height); // area of one read position in UV space
        for (int i = 0; i + 2 < triangles.Length; i += 3)
        {
            Vector2 a = uvs[triangles[i]], b = uvs[triangles[i + 1]], c = uvs[triangles[i + 2]];
            float det = Edge(a, b, c);
            if (Mathf.Abs(det) < 1e-12f)
                continue; // no area in UV space
            Vector3 pa = vertices[triangles[i]], pb = vertices[triangles[i + 1]], pc = vertices[triangles[i + 2]];
            // area vector per unit of UV area; a triangle faces the way cross(b - a, c - a) points
            Vector3 areaPerUv = Vector3.Cross(pb - pa, pc - pa) / Mathf.Abs(det);
            int x0 = Mathf.Max(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) * width - 0.5f), 0);
            int x1 = Mathf.Min(Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) * width - 0.5f), width - 1);
            int y0 = Mathf.Max(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) * height - 0.5f), 0);
            int y1 = Mathf.Min(Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) * height - 0.5f), height - 1);
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    if (taken[x + y * width])
                        continue;
                    var p = new Vector2((x + 0.5f) / width, (y + 0.5f) / height);
                    float wa = Edge(b, c, p) / det, wb = Edge(c, a, p) / det, wc = Edge(a, b, p) / det;
                    if (wa < -1e-5f || wb < -1e-5f || wc < -1e-5f)
                        continue;
                    taken[x + y * width] = true;
                    int at = x / Raster + (y / Raster) * columns;
                    sumPosition[at] += pa * wa + pb * wb + pc * wc;
                    sumArea[at] += areaPerUv * texel;
                    count[at]++;
                }
            }
        }

        positions = new Vector3[tilesX * tilesY * PerTile];
        areas = new Vector3[tilesX * tilesY * PerTile];
        Vector3 middle = Vector3.zero;
        int covered = 0;
        for (int at = 0; at < count.Length; at++)
        {
            if (count[at] == 0)
                continue;
            middle += sumPosition[at] / count[at];
            covered++;
        }
        if (covered == 0)
            return false;
        middle /= covered;
        for (int at = 0; at < count.Length; at++)
        {
            int x = at % columns, y = at / columns;
            int to = ((y / Side) * tilesX + x / Side) * PerTile + (y % Side) * Side + x % Side;
            // a point the mesh does not cover has no area: its position does not matter
            positions[to] = count[at] > 0 ? sumPosition[at] / count[at] : middle;
            areas[to] = sumArea[at];
        }
        return true;
    }

    /// <summary>Moves points from the local space of a transform to world space. An area vector keeps standing on its surface.</summary>
    public static void ToWorld(Matrix4x4 localToWorld, Vector3[] localPositions, Vector3[] localAreas,
        Vector3[] positions, Vector3[] areas, int offset)
    {
        Vector3 a = localToWorld.GetColumn(0), b = localToWorld.GetColumn(1), c = localToWorld.GetColumn(2);
        // the cofactors of the matrix carry an area vector; a mirrored transform would turn it to the back
        Vector3 bc = Vector3.Cross(b, c), ca = Vector3.Cross(c, a), ab = Vector3.Cross(a, b);
        float sign = Vector3.Dot(a, bc) < 0f ? -1f : 1f;
        for (int i = 0; i < localPositions.Length; i++)
        {
            positions[offset + i] = localToWorld.MultiplyPoint3x4(localPositions[i]);
            Vector3 area = localAreas[i];
            areas[offset + i] = (bc * area.x + ca * area.y + ab * area.z) * sign;
        }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p)
    {
        return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
    }
}
