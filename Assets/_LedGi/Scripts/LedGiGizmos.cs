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
