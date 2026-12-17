using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// The areas that light the scene together. With one active area nothing here is used: it drives the global shader
/// properties by itself. With several, the first one (the highest priority) is the main area and still does that; the
/// light of each of the others is written into one shared 3D texture, and the surfaces add it where they lie inside the
/// volume of that area (LedGiSampleLight in LedGiLighting.hlsl). The light of every area, the main one included, then
/// ends at the faces of its volume.
/// </summary>
internal static class LedGiAreas
{
    public const int MaxAreas = 8; // LEDGI_MAX_AREAS in the shaders
    private const int MaxAtlasSize = 2048;

    private sealed class Entry
    {
        public LedGiArea area;
        public bool ready;
        public int priority;
        public Vector3Int resolution;
    }

    private static readonly List<Entry> entries = new List<Entry>();
    private static readonly List<LedGiBars> bars = new List<LedGiBars>();
    private static readonly List<LedGiArea> lit = new List<LedGiArea>(); // the main area first
    private static readonly List<LedGiBars> barScratch = new List<LedGiBars>();
    private static readonly List<LedGiArea> areaScratch = new List<LedGiArea>();
    private static bool dirty;
    private static bool published;
    private static int leftOut;

    // Per area, in the order of `lit`. See LedGiLighting.hlsl for what each holds.
    private static readonly Vector4[] boxMin = new Vector4[MaxAreas];
    private static readonly Vector4[] boxMax = new Vector4[MaxAreas];
    private static readonly Vector4[] fadeMin = new Vector4[MaxAreas];
    private static readonly Vector4[] fadeMax = new Vector4[MaxAreas];
    private static readonly Vector4[] sizes = new Vector4[MaxAreas];
    private static readonly Vector4[] fronts = new Vector4[MaxAreas];
    private static readonly Vector4[] behinds = new Vector4[MaxAreas];
    // The flat panels of each area, LedGiArea.MaxPanels entries per area.
    internal static readonly Vector4[] planes = new Vector4[MaxAreas * LedGiArea.MaxPanels];
    internal static readonly Vector4[] origins = new Vector4[MaxAreas * LedGiArea.MaxPanels];
    internal static readonly Vector4[] axesX = new Vector4[MaxAreas * LedGiArea.MaxPanels];
    internal static readonly Vector4[] axesY = new Vector4[MaxAreas * LedGiArea.MaxPanels];
    internal static readonly Vector4[] margins = new Vector4[MaxAreas * LedGiArea.MaxPanels];

    private static RenderTexture atlasR, atlasG, atlasB;
    private static Vector3Int atlasSize;
    private static Texture2D warps;                      // one row per area: the voxel positions (LedGiVoxelGrid.warp)
    private static readonly int[] warpHashes = new int[MaxAreas];
    private static readonly Color[] warpRow = new Color[LedGiVoxelGrid.Knots];

    private static readonly int AreasParams = Shader.PropertyToID("_LedGiAreasParams");
    private static readonly int AreasBoxMin = Shader.PropertyToID("_LedGiAreasBoxMin");
    private static readonly int AreasBoxMax = Shader.PropertyToID("_LedGiAreasBoxMax");
    private static readonly int AreasFadeMin = Shader.PropertyToID("_LedGiAreasFadeMin");
    private static readonly int AreasFadeMax = Shader.PropertyToID("_LedGiAreasFadeMax");
    private static readonly int AreasSize = Shader.PropertyToID("_LedGiAreasSize");
    private static readonly int AreasFront = Shader.PropertyToID("_LedGiAreasFront");
    private static readonly int AreasBehind = Shader.PropertyToID("_LedGiAreasBehind");
    private static readonly int AreasPlanes = Shader.PropertyToID("_LedGiAreasPlanes");
    private static readonly int AreasOrigins = Shader.PropertyToID("_LedGiAreasOrigins");
    private static readonly int AreasAxesX = Shader.PropertyToID("_LedGiAreasAxesX");
    private static readonly int AreasAxesY = Shader.PropertyToID("_LedGiAreasAxesY");
    private static readonly int AreasMargins = Shader.PropertyToID("_LedGiAreasMargins");
    private static readonly int AreasShR = Shader.PropertyToID("_LedGiAreasShR");
    private static readonly int AreasShG = Shader.PropertyToID("_LedGiAreasShG");
    private static readonly int AreasShB = Shader.PropertyToID("_LedGiAreasShB");
    private static readonly int AreasWarp = Shader.PropertyToID("_LedGiAreasWarp");

    /// <summary>The areas whose light reaches the surfaces, the main area first.</summary>
    public static IReadOnlyList<LedGiArea> Lit => lit;
    public static LedGiArea Main => lit.Count > 0 ? lit[0] : null;
    /// <summary>Active areas whose light is not shown, because there are too many.</summary>
    public static int LeftOut => leftOut;

    /// <summary>True for the area that sets the global shader properties: the main one, or one that is updated by a script while it is disabled.</summary>
    public static bool DrivesGlobals(LedGiArea area)
    {
        return lit.Count == 0 || lit[0] == area || Find(area) == null;
    }

    private static Entry Find(LedGiArea area)
    {
        foreach (Entry e in entries)
        {
            if (ReferenceEquals(e.area, area))
                return e;
        }
        return null;
    }

    public static void Add(LedGiArea area)
    {
        if (Find(area) == null)
            entries.Add(new Entry { area = area });
    }

    public static void Remove(LedGiArea area)
    {
        Entry entry = Find(area);
        if (entry == null)
            return;
        entries.Remove(entry);
        // While a scene is unloaded its areas go one after another: the ones left over sort it out at their next update.
        if (entries.Count == 0 || area.gameObject.scene.isLoaded)
            Arrange(area);
        else
            dirty = true;
    }

    /// <summary>Called by an area at every update. Shares the light out again when something about the area changed.</summary>
    public static void Report(LedGiArea area, bool ready)
    {
        Entry entry = Find(area);
        if (entry == null)
            return;
        Vector3Int resolution = ready ? area.VoxelResolution : Vector3Int.zero;
        if (!dirty && entry.ready == ready && entry.priority == area.priority && entry.resolution == resolution)
            return;
        entry.ready = ready;
        entry.priority = area.priority;
        entry.resolution = resolution;
        Arrange(area);
    }

    // ---- LED bars ----

    public static void Add(LedGiBars component)
    {
        if (!bars.Contains(component))
            bars.Add(component);
    }

    public static void Remove(LedGiBars component)
    {
        bars.Remove(component);
    }

    /// <summary>More than one bars component is active: their meshes cannot share the global color texture.</summary>
    public static bool SeveralBars => bars.Count > 1;

    /// <summary>The bars that are added to this area (null: none, or their voxels differ from the area's).</summary>
    public static LedGiBars BarsOf(LedGiArea area)
    {
        foreach (LedGiBars b in bars)
        {
            if (b != null && b.Area == area && b.Ready && b.debugMode != 3 && b.FitsArea)
                return b;
        }
        return null;
    }

    /// <summary>Puts the bars of the main area back after another area's were read.</summary>
    public static void RestoreBars(CommandBuffer c)
    {
        LedGiBars main = null;
        foreach (LedGiBars b in bars)
        {
            if (b != null && b.DrivesGlobals)
                main = b;
        }
        if (main != null)
            main.WriteGlobals(c);
        else
            c.SetGlobalVector("_LedGiBarParams", Vector4.zero);
    }

    /// <summary>False when the bars belong to an active area other than the main one.</summary>
    public static bool AddToMain(LedGiBars component)
    {
        LedGiArea area = component.Area;
        return lit.Count == 0 || area == null || area == lit[0] || Find(area) == null;
    }

    // ---- Who is lit, and where in the shared texture ----

    private static void Arrange(LedGiArea caller)
    {
        dirty = false;
        LedGiArea oldMain = Main;
        lit.Clear();
        foreach (Entry e in entries)
        {
            if (!e.ready || e.area == null)
                continue;
            int at = lit.Count;
            while (at > 0 && Before(e.area, lit[at - 1]))
                at--;
            lit.Insert(at, e.area);
        }
        int wanted = lit.Count;
        if (lit.Count > MaxAreas)
            lit.RemoveRange(MaxAreas, lit.Count - MaxAreas);
        PlaceBlocks();
        if (wanted - lit.Count > leftOut)
            Debug.LogWarning("LED Panel GI: " + (wanted - lit.Count) + " of " + wanted + " active areas give no light. At most "
                + MaxAreas + " areas light the scene together, and their volumes have to fit into one 3D texture.");
        leftOut = wanted - lit.Count;
        if (!Cut)
            Unpublish();

        bool newMain = !ReferenceEquals(oldMain, Main);
        if (newMain && oldMain != null)
            oldMain.StopDrivingGlobals();
        // the bars may belong to the main area now, or not any more
        barScratch.Clear();
        barScratch.AddRange(bars);
        foreach (LedGiBars b in barScratch)
        {
            if (b != null)
                b.UpdateNow();
        }
        // The caller is in the middle of its own update. The others write their light to its new place.
        areaScratch.Clear();
        areaScratch.AddRange(lit);
        for (int i = 0; i < areaScratch.Count; i++)
        {
            if (areaScratch[i] != caller && (i > 0 || newMain))
                areaScratch[i].UpdateNow();
        }
        areaScratch.Clear();
    }

    private static bool Before(LedGiArea a, LedGiArea b)
    {
        if (a.priority != b.priority)
            return a.priority > b.priority;
        return HierarchyOrder(a.transform, b.transform) < 0;
    }

    // The order of the Hierarchy window, so the same area wins every time the scene is opened.
    private static int HierarchyOrder(Transform a, Transform b)
    {
        Scene sceneA = a.gameObject.scene, sceneB = b.gameObject.scene;
        if (sceneA != sceneB)
            return SceneOrder(sceneA).CompareTo(SceneOrder(sceneB));
        int depthA = Depth(a), depthB = Depth(b);
        int deeper = depthA.CompareTo(depthB);
        for (; depthA > depthB; depthA--)
            a = a.parent;
        for (; depthB > depthA; depthB--)
            b = b.parent;
        if (a == b)
            return deeper; // one is inside the other
        while (a.parent != b.parent)
        {
            a = a.parent;
            b = b.parent;
        }
        return a.GetSiblingIndex().CompareTo(b.GetSiblingIndex());
    }

    private static int SceneOrder(Scene scene)
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            if (SceneManager.GetSceneAt(i) == scene)
                return i;
        }
        return SceneManager.sceneCount; // Don't Destroy On Load
    }

    private static int Depth(Transform t)
    {
        int depth = 0;
        for (; t.parent != null; t = t.parent)
            depth++;
        return depth;
    }

    // Two blocks per area except the main one: its light in front of its panels, and the light behind them (see
    // VolumeShare in LedGi.compute). They are stacked along z, and in further columns along x when that is full.
    private static void PlaceBlocks()
    {
        if (lit.Count < 2)
        {
            ReleaseAtlas();
            return;
        }
        int limit = Mathf.Min(SystemInfo.maxTexture3DSize, MaxAtlasSize);
        int x = 0, z = 0, columnWidth = 0;
        Vector3Int size = Vector3Int.one;
        for (int i = 1; i < lit.Count; i++)
        {
            Vector3Int n = lit[i].VoxelResolution;
            for (int k = 0; k < 2; k++)
            {
                if (z + n.z > limit)
                {
                    x += columnWidth;
                    z = columnWidth = 0;
                }
                if (x + n.x > limit)
                {
                    lit.RemoveRange(i, lit.Count - i); // no room
                    break;
                }
                (k == 0 ? fronts : behinds)[i] = new Vector4(x, 0f, z, 0f);
                z += n.z;
                columnWidth = Mathf.Max(columnWidth, n.x);
                size = Vector3Int.Max(size, new Vector3Int(x + columnWidth, n.y, z));
            }
        }
        if (lit.Count < 2)
        {
            ReleaseAtlas();
            return;
        }
        if (atlasR == null || atlasSize != size)
        {
            ReleaseAtlas();
            atlasSize = size;
            atlasR = MakeAtlas(size);
            atlasG = MakeAtlas(size);
            atlasB = MakeAtlas(size);
        }
        if (warps == null)
        {
            warps = new Texture2D(LedGiVoxelGrid.Knots, MaxAreas, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
        }
        System.Array.Clear(warpHashes, 0, warpHashes.Length);
    }

    private static RenderTexture MakeAtlas(Vector3Int size)
    {
        var rt = new RenderTexture(size.x, size.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D,
            volumeDepth = size.z,
            enableRandomWrite = true,
            useMipMap = false,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
            name = "LedGiAreas",
        };
        rt.Create();
        return rt;
    }

    private static void ReleaseAtlas()
    {
        Destroy(atlasR);
        Destroy(atlasG);
        Destroy(atlasB);
        Destroy(warps);
        atlasR = atlasG = atlasB = null;
        warps = null;
        atlasSize = Vector3Int.zero;
    }

    private static void Destroy(Object o)
    {
        if (o == null)
            return;
        if (o is RenderTexture rt)
            rt.Release();
        if (Application.isPlaying)
            Object.Destroy(o);
        else
            Object.DestroyImmediate(o);
    }

    // ---- What the surfaces read ----

    /// <summary>Where this area writes its light. False for the main area, and for an area that is left out.</summary>
    public static bool Place(LedGiArea area, out Vector4 front, out Vector4 behind, out RenderTexture r, out RenderTexture g, out RenderTexture b)
    {
        int i = lit.IndexOf(area);
        bool shared = i > 0 && atlasR != null;
        front = shared ? fronts[i] : Vector4.zero;
        behind = shared ? behinds[i] : Vector4.zero;
        r = atlasR;
        g = atlasG;
        b = atlasB;
        return shared;
    }

    /// <summary>Sends the box and the panels of an area to the shaders. While only one area is lit, its box alone and only if it asks for it.</summary>
    public static void Publish(LedGiArea area)
    {
        int i = lit.IndexOf(area);
        if (i < 0)
            return;
        if (!Cut)
        {
            Unpublish();
            return;
        }
        Vector3 min = area.volumeMin, max = area.volumeMin + area.volumeSize;
        LedGiVoxelGrid grid = area.Grid;
        Vector3Int n = grid.Resolution;
        boxMin[i] = new Vector4(min.x, min.y, min.z, area.normalBias);
        boxMax[i] = new Vector4(max.x, max.y, max.z, area.smoothVolume && area.debugMode == 8 ? 1f : 0f); // mode 7 reads its volumes linearly
        fadeMin[i] = Inverse(area.fadeMin, i > 0 ? area.FillFlatPanels(i * LedGiArea.MaxPanels) : 0f);
        fadeMax[i] = Inverse(area.fadeMax, 0f);
        sizes[i] = new Vector4(n.x, n.y, n.z, grid.Adaptive ? 1f : 0f);
        if (i > 0 && grid.Adaptive && warpHashes[i] != grid.Hash)
        {
            warpHashes[i] = grid.Hash;
            for (int k = 0; k < warpRow.Length; k++)
                warpRow[k] = grid.warp[k];
            warps.SetPixels(0, i, warpRow.Length, 1, warpRow);
            warps.Apply(false, false);
        }

        published = true;
        Shader.SetGlobalVector(AreasParams, new Vector4(lit.Count, 1f / Mathf.Max(atlasSize.x, 1), 1f / Mathf.Max(atlasSize.y, 1), 1f / Mathf.Max(atlasSize.z, 1)));
        Shader.SetGlobalVectorArray(AreasBoxMin, boxMin);
        Shader.SetGlobalVectorArray(AreasBoxMax, boxMax);
        Shader.SetGlobalVectorArray(AreasFadeMin, fadeMin);
        Shader.SetGlobalVectorArray(AreasFadeMax, fadeMax);
        if (lit.Count < 2)
            return;
        Shader.SetGlobalVectorArray(AreasSize, sizes);
        Shader.SetGlobalVectorArray(AreasFront, fronts);
        Shader.SetGlobalVectorArray(AreasBehind, behinds);
        Shader.SetGlobalTexture(AreasShR, atlasR);
        Shader.SetGlobalTexture(AreasShG, atlasG);
        Shader.SetGlobalTexture(AreasShB, atlasB);
        Shader.SetGlobalTexture(AreasWarp, warps);
        if (i == 0)
            return;
        Shader.SetGlobalVectorArray(AreasPlanes, planes);
        Shader.SetGlobalVectorArray(AreasOrigins, origins);
        Shader.SetGlobalVectorArray(AreasAxesX, axesX);
        Shader.SetGlobalVectorArray(AreasAxesY, axesY);
        Shader.SetGlobalVectorArray(AreasMargins, margins);
    }

    // One area alone is cut at its volume only when it asks for it (LedGiArea.alwaysEndAtVolume).
    internal static bool Cut => lit.Count > 1 || (lit.Count == 1 && lit[0].alwaysEndAtVolume);

    private static void Unpublish()
    {
        if (published)
        {
            Shader.SetGlobalVector(AreasParams, Vector4.zero);
            Shader.SetGlobalVector("_LedGiAreasMaskParams", Vector4.zero);
        }
        published = false;
    }

    // 1 / distance. Without a fade the light ends right at the face.
    internal static Vector4 Inverse(Vector3 distance, float w)
    {
        return new Vector4(1f / Mathf.Max(distance.x, 1e-4f), 1f / Mathf.Max(distance.y, 1e-4f), 1f / Mathf.Max(distance.z, 1e-4f), w);
    }

    /// <summary>The area an object belongs to when none was chosen: a parent, else the one whose volume it lies in, else the first one.</summary>
    public static LedGiArea Nearest(Component component)
    {
        LedGiArea area = component.GetComponentInParent<LedGiArea>();
        if (area != null)
            return area;
        Vector3 p = component.transform.position;
        foreach (LedGiArea s in Object.FindObjectsByType<LedGiArea>(FindObjectsSortMode.InstanceID))
        {
            if (new Bounds(s.volumeMin + s.volumeSize * 0.5f, s.volumeSize).Contains(p))
                return s;
        }
        return Object.FindFirstObjectByType<LedGiArea>();
    }
}
