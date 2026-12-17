using System;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Scene view gizmo options shared by the LED GI sample components.</summary>
[Serializable]
public sealed class LedGiGizmoSettings
{
    public enum VoxelMode
    {
        Off,
        Slice,
        All,
    }

    public enum Axis
    {
        X,
        Y,
        Z,
    }

    [Tooltip("Draw gizmos only while this object is selected.")]
    public bool onlyWhenSelected = true;

    [Tooltip("Outline of the irradiance volume, with its resolution and voxel size.")]
    public bool volumeBounds = true;
    [Tooltip("Off: no voxels. Slice: one layer of voxels. All: every voxel (can be slow on large volumes).")]
    public VoxelMode voxels = VoxelMode.Slice;
    [Tooltip("Axis perpendicular to the displayed slice.")]
    public Axis sliceAxis = Axis.Y;
    [Tooltip("Index of the displayed slice along the slice axis.")]
    [Min(0)] public int sliceIndex;
    [Tooltip("Size of each voxel marker relative to the voxel cell.")]
    [Range(0.05f, 1f)] public float voxelSize = 0.3f;
    [Tooltip("Color each voxel by the irradiance currently stored in the volume.")]
    public bool voxelIrradiance = true;
    [Tooltip("Brightness multiplier for the voxel and tile colors.")]
    [Min(0f)] public float exposure = 1f;

    [Tooltip("Outline of each LED panel.")]
    public bool panelOutline = true;
    [Tooltip("Grid of the tiles each panel is averaged into.")]
    public bool tileGrid = true;
    [Tooltip("Fill each tile with its current average color.")]
    public bool tileColors = true;
    [Tooltip("Arrow showing the emitting side of each panel.")]
    public bool panelNormal = true;
    [Tooltip("Frustum of each panel's shadow map (only when shadows are enabled).")]
    public bool shadowFrustum;
}

#if UNITY_EDITOR
/// <summary>Reads the tile colors and the volume back from the GPU for the gizmos (editor only, throttled, asynchronous).</summary>
public sealed class LedGiGizmoReadback
{
    public Color[] Tiles { get; private set; }
    public int TilesWidth { get; private set; }
    public Vector3[] Voxels { get; private set; }

    private const float Interval = 0.2f;
    private float lastRequest = -10f;
    private int pending;
    private Vector3[] building;

    public void Clear()
    {
        Tiles = null;
        Voxels = null;
        building = null;
    }

    /// <summary>slots: number of per-panel volumes packed side by side along X (1 when merged).</summary>
    public void Request(Texture tiles, RenderTexture shR, RenderTexture shG, RenderTexture shB, Vector3Int res, int slots, bool wantVoxels)
    {
        float now = Time.realtimeSinceStartup;
        if (pending > 0 || now - lastRequest < Interval || tiles == null)
            return;
        lastRequest = now;

        pending++;
        AsyncGPUReadback.Request(tiles, 0, TextureFormat.RGBAFloat, r =>
        {
            pending--;
            if (r.hasError)
                return;
            bool first = Tiles == null;
            Unity.Collections.NativeArray<Color> data = r.GetData<Color>();
            if (Tiles == null || Tiles.Length != data.Length)
                Tiles = new Color[data.Length];
            data.CopyTo(Tiles);
            TilesWidth = r.width;
            if (first)
                UnityEditor.SceneView.RepaintAll();
        });

        if (!wantVoxels || shR == null || shG == null || shB == null)
            return;
        int count = res.x * res.y * res.z;
        var target = new Vector3[count];
        building = target;
        RenderTexture[] sh = { shR, shG, shB };
        int remaining = 3;
        for (int channel = 0; channel < 3; channel++)
        {
            int ch = channel;
            pending++;
            AsyncGPUReadback.Request(sh[ch], 0, 0, sh[ch].width, 0, sh[ch].height, 0, sh[ch].volumeDepth, TextureFormat.RGBAFloat, r =>
            {
                pending--;
                remaining--;
                if (r.hasError || building != target || r.layerCount < res.z)
                    return;
                for (int z = 0; z < res.z; z++)
                {
                    Unity.Collections.NativeArray<Color> layer = r.GetData<Color>(z);
                    for (int y = 0; y < res.y; y++)
                    {
                        for (int x = 0; x < res.x; x++)
                        {
                            float sum = 0f;
                            for (int s = 0; s < slots; s++)
                                sum += layer[s * res.x + x + y * r.width].a;
                            int i = x + y * res.x + z * res.x * res.y;
                            Vector3 v = target[i];
                            v[ch] = sum;
                            target[i] = v;
                        }
                    }
                }
                if (remaining == 0)
                {
                    bool first = Voxels == null;
                    Voxels = target;
                    if (first)
                        UnityEditor.SceneView.RepaintAll();
                }
            });
        }
    }
}

/// <summary>Gizmo drawing shared by the LED GI sample components (editor only).</summary>
public static class LedGiGizmos
{
    private static readonly Color BoundsColor = new Color(0.35f, 0.85f, 1f, 0.9f);
    private static readonly Color VoxelColor = new Color(0.6f, 0.6f, 0.6f, 0.8f);
    private static readonly Color PanelColor = new Color(1f, 0.75f, 0.2f, 1f);
    private static readonly Color GridColor = new Color(1f, 0.75f, 0.2f, 0.35f);
    private static readonly Color FrustumColor = new Color(1f, 0.4f, 0.8f, 0.6f);

    private static Color Display(Vector3 linear, float exposure, float alpha)
    {
        Vector3 v = linear * exposure;
        v = new Vector3(v.x / (1f + v.x), v.y / (1f + v.y), v.z / (1f + v.z));
        Color c = new Color(v.x, v.y, v.z, 1f).gamma;
        c.a = alpha;
        return c;
    }

    /// <summary>The part of the volume where the light of the stage has its full strength (several stages at once).</summary>
    public static void DrawFade(Vector3 min, Vector3 size, Vector3 fadeMin, Vector3 fadeMax)
    {
        Vector3 inner = Vector3.Max(size - fadeMin - fadeMax, Vector3.zero);
        Gizmos.matrix = Matrix4x4.identity;
        Gizmos.color = new Color(BoundsColor.r, BoundsColor.g, BoundsColor.b, BoundsColor.a * 0.4f);
        Gizmos.DrawWireCube(min + fadeMin + inner * 0.5f, inner);
    }

    public static void DrawVolume(Vector3 min, Vector3 size, Vector3Int res, LedGiGizmoSettings s, Vector3[] voxels, float voxelScale = 1f,
        LedGiVoxelGrid grid = null)
    {
        if (grid != null && (!grid.Adaptive || grid.Resolution != res))
            grid = null; // uniform voxels
        if (res.x <= 0 || res.y <= 0 || res.z <= 0)
            return;
        Gizmos.matrix = Matrix4x4.identity;
        Vector3 cell = new Vector3(size.x / res.x, size.y / res.y, size.z / res.z);
        if (s.volumeBounds)
        {
            Gizmos.color = BoundsColor;
            Gizmos.DrawWireCube(min + size * 0.5f, size);
            UnityEditor.Handles.color = BoundsColor;
            UnityEditor.Handles.Label(min + new Vector3(0f, size.y, 0f),
                "Volume " + res.x + " x " + res.y + " x " + res.z + "  (" + (res.x * res.y * res.z) + " voxels, cell "
                + (grid != null
                    ? CellRange(grid, 0) + " x " + CellRange(grid, 1) + " x " + CellRange(grid, 2)
                    : cell.x.ToString("0.00") + " x " + cell.y.ToString("0.00") + " x " + cell.z.ToString("0.00")) + " m)");
        }
        if (s.voxels == LedGiGizmoSettings.VoxelMode.Off)
            return;

        bool slice = s.voxels == LedGiGizmoSettings.VoxelMode.Slice;
        int axis = (int)s.sliceAxis;
        int index = Mathf.Clamp(s.sliceIndex, 0, res[axis] - 1);
        bool colored = s.voxelIrradiance && voxels != null && voxels.Length == res.x * res.y * res.z;
        Vector3 marker = cell * s.voxelSize;

        if (slice)
        {
            // outline of the displayed layer
            Vector3 layerMin = min, layerSize = size;
            layerMin[axis] = grid != null ? grid.edges[index][axis] : min[axis] + cell[axis] * index;
            layerSize[axis] = grid != null ? grid.edges[index + 1][axis] - grid.edges[index][axis] : cell[axis];
            Gizmos.color = new Color(BoundsColor.r, BoundsColor.g, BoundsColor.b, 0.45f);
            Gizmos.DrawWireCube(layerMin + layerSize * 0.5f, layerSize);
        }

        for (int z = 0; z < res.z; z++)
        {
            if (slice && axis == 2 && z != index)
                continue;
            for (int y = 0; y < res.y; y++)
            {
                if (slice && axis == 1 && y != index)
                    continue;
                for (int x = 0; x < res.x; x++)
                {
                    if (slice && axis == 0 && x != index)
                        continue;
                    Vector3 p = grid != null ? grid.Center(x, y, z) : min + new Vector3((x + 0.5f) * cell.x, (y + 0.5f) * cell.y, (z + 0.5f) * cell.z);
                    Gizmos.color = colored ? Display(voxels[x + y * res.x + z * res.x * res.y] * voxelScale, s.exposure, 0.95f) : VoxelColor;
                    Gizmos.DrawCube(p, grid != null ? grid.CellSize(x, y, z) * s.voxelSize : marker);
                }
            }
        }
    }

    private static string CellRange(LedGiVoxelGrid grid, int axis)
    {
        return grid.MinCell[axis].ToString("0.00") + "-" + grid.MaxCell[axis].ToString("0.00");
    }

    /// <summary>One LED bar: its axis, the segment boundaries and the current color of each segment (colors may be null).</summary>
    public static void DrawBar(Vector3 start, Vector3 end, int segments, float radius, LedGiGizmoSettings s,
        Color[] colors, int colorOffset, string label)
    {
        Vector3 d = end - start;
        if (segments <= 0 || d.sqrMagnitude < 1e-8f)
            return;
        Gizmos.matrix = Matrix4x4.identity;
        Vector3 axis = d.normalized;
        Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        float tick = Mathf.Max(radius * 3f, 0.04f);
        if (s.tileColors && colors != null)
        {
            Gizmos.matrix = Matrix4x4.TRS(start, Quaternion.LookRotation(axis, u), Vector3.one);
            float length = d.magnitude / segments;
            for (int i = 0; i < segments && colorOffset + i < colors.Length; i++)
            {
                Color c = colors[colorOffset + i];
                Gizmos.color = Display(new Vector3(c.r, c.g, c.b), s.exposure, 1f);
                Gizmos.DrawCube(new Vector3(0f, 0f, (i + 0.5f) * length), new Vector3(tick, tick, length * 0.82f));
            }
            Gizmos.matrix = Matrix4x4.identity;
        }
        if (s.tileGrid)
        {
            Gizmos.color = GridColor;
            for (int i = 0; i <= segments; i++)
            {
                Vector3 p = start + d * (i / (float)segments);
                Gizmos.DrawLine(p - u * tick, p + u * tick);
            }
        }
        if (s.panelOutline)
        {
            Gizmos.color = PanelColor;
            Gizmos.DrawLine(start, end);
            UnityEditor.Handles.color = PanelColor;
            UnityEditor.Handles.Label(end, label);
        }
    }

    /// <summary>tiles: tile colors of all panels side by side (may be null). tileOffsetX: first tile column of this panel.</summary>
    /// <summary>
    /// A panel whose points were read from its mesh (LedGiPanelSamples, world space): the same as DrawPanel, laid on the
    /// surface. Each tile is drawn as the flat piece through its points; a tile the mesh covers only partly is drawn
    /// point by point.
    /// </summary>
    public static void DrawMeshPanel(Vector3[] positions, Vector3[] areas, int tilesX, int tilesY,
        LedGiGizmoSettings s, Color[] tiles, int tilesWidth, int tileOffsetX, string label)
    {
        const int Per = LedGiPanelSamples.PerTile;
        if (tilesX <= 0 || tilesY <= 0 || positions == null || areas == null || positions.Length < tilesX * tilesY * Per || areas.Length < tilesX * tilesY * Per)
            return;
        Gizmos.matrix = Matrix4x4.identity;
        bool colors = s.tileColors && tiles != null && tilesWidth > 0;
        float total = 0f;
        int middle = -1;
        float middleDistance = float.MaxValue;
        Vector3 labelAt = Vector3.zero;
        bool labelFound = false;
        for (int tile = 0; tile < tilesX * tilesY; tile++)
        {
            int x = tile % tilesX, y = tile / tilesX, at = tile * Per;
            Vector3 p0 = positions[at], p1 = positions[at + 1], p2 = positions[at + 2], p3 = positions[at + 3];
            int covered = 0;
            Vector3 area = Vector3.zero;
            for (int k = 0; k < Per; k++)
            {
                covered += areas[at + k].sqrMagnitude > 0f ? 1 : 0;
                area += areas[at + k];
                total += areas[at + k].magnitude;
            }
            if (covered == 0 || area.sqrMagnitude < 1e-16f)
                continue;
            Vector3 n = area.normalized;
            Color color = Color.black;
            if (colors)
            {
                int i = tileOffsetX + x + y * tilesWidth;
                Color c = i < tiles.Length ? tiles[i] : Color.black;
                color = Display(new Vector3(c.r, c.g, c.b), s.exposure, 1f);
            }
            if (covered < Per)
            {
                // partly covered: a small square for each point the mesh covers
                if (!colors)
                    continue;
                Gizmos.color = color;
                for (int k = 0; k < Per; k++)
                {
                    float a = areas[at + k].magnitude;
                    if (a <= 0f)
                        continue;
                    Vector3 facing = areas[at + k] / a;
                    Gizmos.matrix = Matrix4x4.TRS(positions[at + k] + facing * 0.03f, Quaternion.LookRotation(facing), Vector3.one);
                    Gizmos.DrawCube(Vector3.zero, new Vector3(Mathf.Sqrt(a) * 0.82f, Mathf.Sqrt(a) * 0.82f, 0.002f));
                }
                Gizmos.matrix = Matrix4x4.identity;
                continue;
            }
            // the points lie a quarter of the tile in from its edges
            Vector3 center = (p0 + p1 + p2 + p3) * 0.25f;
            Vector3 edgeU = p1 + p3 - p0 - p2, edgeV = p2 + p3 - p0 - p1;
            if (colors)
            {
                Gizmos.matrix = new Matrix4x4(edgeU, edgeV, n, new Vector4(center.x, center.y, center.z, 1f));
                Gizmos.color = color;
                Gizmos.DrawCube(new Vector3(0f, 0f, 0.03f), new Vector3(0.82f, 0.82f, 0.002f));
                Gizmos.matrix = Matrix4x4.identity;
            }
            Vector3 lift = n * 0.02f;
            Vector3 a00 = center - edgeU * 0.5f - edgeV * 0.5f + lift, a10 = a00 + edgeU, a01 = a00 + edgeV, a11 = a10 + edgeV;
            // an edge of the tile with no (whole) tile beyond it is the outline of the panel
            bool left = x == 0 || !Whole(areas, tile - 1), right = x == tilesX - 1 || !Whole(areas, tile + 1);
            bool below = y == 0 || !Whole(areas, tile - tilesX), above = y == tilesY - 1 || !Whole(areas, tile + tilesX);
            Edge(a00, a01, left, s);
            Edge(a00, a10, below, s);
            if (right)
                Edge(a10, a11, true, s);
            if (above)
                Edge(a01, a11, true, s);
            if (!labelFound || (left && above))
            {
                labelFound = true;
                labelAt = a01;
            }
            float distance = new Vector2(x + 0.5f - tilesX * 0.5f, y + 0.5f - tilesY * 0.5f).sqrMagnitude;
            if (distance < middleDistance)
            {
                middleDistance = distance;
                middle = tile;
            }
        }
        if (s.panelOutline && labelFound)
        {
            UnityEditor.Handles.color = PanelColor;
            UnityEditor.Handles.Label(labelAt, label + "  " + tilesX + " x " + tilesY + " tiles");
        }
        if (s.panelNormal && middle >= 0)
        {
            int at = middle * Per;
            Vector3 center = (positions[at] + positions[at + 1] + positions[at + 2] + positions[at + 3]) * 0.25f;
            Vector3 n = (areas[at] + areas[at + 1] + areas[at + 2] + areas[at + 3]).normalized;
            float length = Mathf.Sqrt(total) * 0.15f;
            Gizmos.color = PanelColor;
            Gizmos.DrawLine(center, center + n * length);
            UnityEditor.Handles.color = PanelColor;
            UnityEditor.Handles.ConeHandleCap(0, center + n * length, Quaternion.LookRotation(n), length * 0.15f, EventType.Repaint);
        }
    }

    private static bool Whole(Vector3[] areas, int tile)
    {
        for (int k = 0; k < LedGiPanelSamples.PerTile; k++)
        {
            if (areas[tile * LedGiPanelSamples.PerTile + k].sqrMagnitude <= 0f)
                return false;
        }
        return true;
    }

    private static void Edge(Vector3 a, Vector3 b, bool outline, LedGiGizmoSettings s)
    {
        if (outline ? !s.panelOutline : !s.tileGrid)
            return;
        Gizmos.color = outline ? PanelColor : GridColor;
        Gizmos.DrawLine(a, b);
    }

    public static void DrawPanel(Vector3 origin, Vector3 axisX, Vector3 axisY, Vector3 normal, int tilesX, int tilesY,
        LedGiGizmoSettings s, Color[] tiles, int tilesWidth, int tileOffsetX, string label)
    {
        if (tilesX <= 0 || tilesY <= 0 || axisX.sqrMagnitude < 1e-8f || axisY.sqrMagnitude < 1e-8f)
            return;
        Vector3 n = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.Cross(axisX, axisY).normalized;
        Gizmos.matrix = Matrix4x4.identity;

        if (s.tileColors && tiles != null && tilesWidth > 0)
        {
            // unit square of the panel -> world; z is the emitting side
            Gizmos.matrix = new Matrix4x4(axisX, axisY, n, new Vector4(origin.x, origin.y, origin.z, 1f));
            var size = new Vector3(0.82f / tilesX, 0.82f / tilesY, 0.002f);
            for (int y = 0; y < tilesY; y++)
            {
                for (int x = 0; x < tilesX; x++)
                {
                    int i = tileOffsetX + x + y * tilesWidth;
                    if (i >= tiles.Length)
                        continue;
                    Color c = tiles[i];
                    Gizmos.color = Display(new Vector3(c.r, c.g, c.b), s.exposure, 1f);
                    Gizmos.DrawCube(new Vector3((x + 0.5f) / tilesX, (y + 0.5f) / tilesY, 0.03f), size);
                }
            }
            Gizmos.matrix = Matrix4x4.identity;
        }

        Vector3 lift = n * 0.02f;
        if (s.tileGrid)
        {
            Gizmos.color = GridColor;
            for (int x = 1; x < tilesX; x++)
            {
                Vector3 a = origin + axisX * ((float)x / tilesX) + lift;
                Gizmos.DrawLine(a, a + axisY);
            }
            for (int y = 1; y < tilesY; y++)
            {
                Vector3 a = origin + axisY * ((float)y / tilesY) + lift;
                Gizmos.DrawLine(a, a + axisX);
            }
        }
        if (s.panelOutline)
        {
            Gizmos.color = PanelColor;
            Vector3 a = origin + lift, b = a + axisX, c = b + axisY, d = a + axisY;
            Gizmos.DrawLine(a, b);
            Gizmos.DrawLine(b, c);
            Gizmos.DrawLine(c, d);
            Gizmos.DrawLine(d, a);
            UnityEditor.Handles.color = PanelColor;
            UnityEditor.Handles.Label(d, label + "  " + tilesX + " x " + tilesY + " tiles");
        }
        if (s.panelNormal)
        {
            Vector3 center = origin + (axisX + axisY) * 0.5f;
            float length = Mathf.Min(axisX.magnitude, axisY.magnitude) * 0.25f;
            Gizmos.color = PanelColor;
            Gizmos.DrawLine(center, center + n * length);
            UnityEditor.Handles.color = PanelColor;
            UnityEditor.Handles.ConeHandleCap(0, center + n * length, Quaternion.LookRotation(n), length * 0.15f, EventType.Repaint);
        }
    }

    public static void DrawShadowFrustum(Vector3 origin, Vector3 axisX, Vector3 axisY, Vector3 normal, float fov, float length, float pullBack)
    {
        Vector3 n = normal.normalized;
        Vector3 eye = origin + (axisX + axisY) * 0.5f + n * (0.01f - pullBack);
        Gizmos.matrix = Matrix4x4.TRS(eye, Quaternion.LookRotation(n, axisY.normalized), Vector3.one);
        Gizmos.color = FrustumColor;
        Gizmos.DrawFrustum(Vector3.zero, Mathf.Min(fov, 179f), pullBack + length, pullBack + 0.05f, 1f);
        Gizmos.matrix = Matrix4x4.identity;
    }
}
#endif
