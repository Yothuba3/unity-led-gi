using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where the voxels of a volume lie along each axis.
/// Uniform: every voxel has the same size.
/// Denser near panels: the given resolution is the base grid. Far from the panels the voxels keep the size of the base
/// grid; along each axis they get smaller close to the panels that face along that axis, which adds voxels on that axis.
/// The grid stays a box grid (each axis is stretched on its own), so a position is turned into a texture coordinate
/// with three small table reads.
/// </summary>
public sealed class LedGiVoxelGrid
{
    /// <summary>Entries of the table that maps a position along an axis to a texture coordinate (LEDGI_WARP_KNOTS in the shaders).</summary>
    public const int Knots = 256;

    /// <summary>xyz: texture coordinate (0 to 1) at knot k of each axis. The knots are spread evenly across the volume.</summary>
    public readonly Vector4[] warp = new Vector4[Knots];
    /// <summary>xyz: world position of the center of voxel i along each axis.</summary>
    public readonly Vector4[] centers = new Vector4[LedGiLimits.MaxResolution];
    /// <summary>xyz: world position of the lower face of voxel i along each axis (entry `resolution` is the upper face of the last voxel).</summary>
    public readonly Vector4[] edges = new Vector4[LedGiLimits.MaxResolution + 1];

    public bool Adaptive { get; private set; }
    /// <summary>Number of voxels along each axis (the base resolution plus the voxels added near the panels).</summary>
    public Vector3Int Resolution { get; private set; }
    /// <summary>Smallest and largest voxel size along each axis (m).</summary>
    public Vector3 MinCell { get; private set; }
    public Vector3 MaxCell { get; private set; }
    /// <summary>Identifies the voxel positions. 0 for a uniform grid, so weights baked before this existed still match.</summary>
    public int Hash { get; private set; }

    private readonly float[] table = new float[Knots];
    private readonly List<Vector2> pins = new List<Vector2>();

    public Vector3 Center(int x, int y, int z)
    {
        return new Vector3(centers[x].x, centers[y].y, centers[z].z);
    }

    public Vector3 CellSize(int x, int y, int z)
    {
        return new Vector3(edges[x + 1].x - edges[x].x, edges[y + 1].y - edges[y].y, edges[z + 1].z - edges[z].z);
    }

    /// <summary>
    /// resolution: the base grid. It sets the voxel size far from the panels.
    /// density: how many times smaller the voxels next to a panel are than the voxels of the base grid.
    /// range: distance from a panel over which the voxels grow back to the size of the base grid (m).
    /// </summary>
    public void Build(Vector3 min, Vector3 size, Vector3Int resolution, bool adaptive, IReadOnlyList<LedGiStage.Panel> panels, float density, float range)
    {
        Adaptive = adaptive;
        Vector3Int actual = resolution;
        Vector3 minCell = Vector3.zero, maxCell = Vector3.zero;
        int hash = 17;
        for (int axis = 0; axis < 3; axis++)
        {
            int n = Mathf.Clamp(resolution[axis], 1, LedGiLimits.MaxResolution);
            if (adaptive)
                n = BuildTable(axis, min[axis], size[axis], n, panels, Mathf.Max(density, 1f), Mathf.Max(range, 0.01f));
            else
            {
                for (int k = 0; k < Knots; k++)
                    table[k] = k / (float)(Knots - 1);
            }
            for (int k = 0; k < Knots; k++)
                warp[k][axis] = table[k];

            float smallest = float.MaxValue, largest = 0f;
            for (int i = 0; i <= n; i++)
            {
                float edge = adaptive ? min[axis] + size[axis] * Invert(i / (float)n) : min[axis] + size[axis] * i / n;
                edges[i][axis] = edge;
                if (i > 0)
                {
                    float cell = edge - edges[i - 1][axis];
                    smallest = Mathf.Min(smallest, cell);
                    largest = Mathf.Max(largest, cell);
                }
            }
            for (int i = 0; i < n; i++)
            {
                float center = adaptive ? min[axis] + size[axis] * Invert((i + 0.5f) / n) : min[axis] + size[axis] * (i + 0.5f) / n;
                centers[i][axis] = center;
                hash = unchecked(hash * 31 + Mathf.RoundToInt(center * 1000f));
            }
            actual[axis] = n;
            hash = unchecked(hash * 31 + n);
            minCell[axis] = smallest;
            maxCell[axis] = largest;
        }
        Resolution = actual;
        MinCell = minCell;
        MaxCell = maxCell;
        Hash = adaptive ? (hash == 0 ? 1 : hash) : 0;
    }

    // Fills `table` with the texture coordinate at each knot of one axis. Returns the number of voxels along the axis:
    // the base count times the mean density, so the voxels far from the panels keep the size of the base grid.
    private int BuildTable(int axis, float min, float size, int n, IReadOnlyList<LedGiStage.Panel> panels, float density, float range)
    {
        int count = panels != null ? Mathf.Min(panels.Count, LedGiStage.MaxPanels) : 0;
        // The texture coordinate is the running sum of the wanted voxel density.
        float sum = 0f;
        table[0] = 0f;
        for (int k = 0; k < Knots - 1; k++)
        {
            float x = min + size * (k + 0.5f) / (Knots - 1);
            float d = 1f;
            for (int i = 0; i < count; i++)
            {
                LedGiStage.Panel p = panels[i];
                if (p == null || p.voxelDetail <= 0f)
                    continue;
                // only the panels that face along this axis: the voxels get thinner in the direction the light changes fastest
                float facing = Mathf.Abs(p.normal.normalized[axis]);
                if (facing < 1e-3f)
                    continue;
                PanelSpan(p, axis, out float lo, out float hi);
                float t = Mathf.Max(Mathf.Max(lo - x, x - hi), 0f) / range;
                if (t >= 1f)
                    continue;
                float near = 1f - t * t * (3f - 2f * t);
                d = Mathf.Max(d, 1f + (density - 1f) * Mathf.Clamp01(p.voxelDetail) * facing * near);
            }
            sum += d;
            table[k + 1] = sum;
        }
        for (int k = 0; k < Knots; k++)
            table[k] /= sum;
        table[Knots - 1] = 1f;
        n = Mathf.Clamp(Mathf.RoundToInt(n * sum / (Knots - 1)), 1, LedGiLimits.MaxResolution);

        // A panel that faces straight along the axis gets a voxel face on its plane, so the voxels in front of it and the
        // voxels behind it are told apart as close to the panel as the grid allows.
        pins.Clear();
        pins.Add(Vector2.zero);
        for (int i = 0; i < count && n > 1; i++)
        {
            LedGiStage.Panel p = panels[i];
            if (p == null || p.voxelDetail <= 0f || Mathf.Abs(p.normal.normalized[axis]) < 0.999f)
                continue;
            float at = (p.origin[axis] - min) / size;
            if (at <= 0.5f / n || at >= 1f - 0.5f / n)
                continue;
            float u = Evaluate(at);
            pins.Add(new Vector2(u, Mathf.Clamp(Mathf.Round(u * n), 1f, n - 1f) / n));
        }
        if (pins.Count == 1)
            return n;
        pins.Sort((a, b) => a.x.CompareTo(b.x));
        for (int i = 1; i < pins.Count; i++)
        {
            Vector2 previous = pins[i - 1], pin = pins[i];
            if (pin.x - previous.x < 1e-4f)
            {
                pins.RemoveAt(i--); // the same plane twice
                continue;
            }
            if (pin.y <= previous.y)
                pin.y = previous.y + 1f / n;
            if (pin.y > 1f - 0.5f / n)
            {
                pins.RemoveAt(i--); // no voxel face left for it
                continue;
            }
            pins[i] = pin;
        }
        pins.Add(Vector2.one);
        int segment = 0;
        for (int k = 1; k < Knots - 1; k++)
        {
            float u = table[k];
            while (segment < pins.Count - 2 && u > pins[segment + 1].x)
                segment++;
            Vector2 a = pins[segment], b = pins[segment + 1];
            table[k] = Mathf.Lerp(a.y, b.y, Mathf.InverseLerp(a.x, b.x, u));
        }
        return n;
    }

    /// <summary>Largest voxel size along an axis among the voxels that touch [lo, hi] and their neighbors (m).</summary>
    public float MaxCellIn(int axis, float lo, float hi)
    {
        int n = Mathf.Clamp(Resolution[axis], 1, LedGiLimits.MaxResolution);
        int first = 0, last = n - 1;
        while (first < n - 1 && edges[first + 1][axis] < lo)
            first++;
        while (last > 0 && edges[last][axis] > hi)
            last--;
        first = Mathf.Max(Mathf.Min(first, last) - 1, 0);
        last = Mathf.Min(Mathf.Max(first, last) + 1, n - 1);
        float largest = 0f;
        for (int i = first; i <= last; i++)
            largest = Mathf.Max(largest, edges[i + 1][axis] - edges[i][axis]);
        return largest;
    }

    /// <summary>Lowest and highest coordinate of a panel along an axis.</summary>
    public static void PanelSpan(LedGiStage.Panel p, int axis, out float lo, out float hi)
    {
        float o = p.origin[axis], x = p.axisX[axis], y = p.axisY[axis];
        lo = o + Mathf.Min(x, 0f) + Mathf.Min(y, 0f);
        hi = o + Mathf.Max(x, 0f) + Mathf.Max(y, 0f);
    }

    // Texture coordinate at a position along the axis (both 0 to 1): what the shaders compute.
    private float Evaluate(float position)
    {
        float s = Mathf.Clamp01(position) * (Knots - 1);
        int k = Mathf.Min((int)s, Knots - 2);
        return Mathf.Lerp(table[k], table[k + 1], s - k);
    }

    // Position along the axis that has the given texture coordinate (both 0 to 1).
    private float Invert(float coordinate)
    {
        int lo = 0, hi = Knots - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (table[mid] <= coordinate)
                lo = mid;
            else
                hi = mid;
        }
        float span = table[hi] - table[lo];
        float f = span > 1e-9f ? (coordinate - table[lo]) / span : 0f;
        return (lo + Mathf.Clamp01(f)) / (Knots - 1);
    }
}
