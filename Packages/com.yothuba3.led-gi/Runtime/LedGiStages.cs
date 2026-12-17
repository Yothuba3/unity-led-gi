using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// The stages that light the scene together. With one active stage nothing here is used: it drives the global shader
/// properties by itself. With several, the first one (the highest priority) is the main stage and still does that; the
/// light of each of the others is written into one shared 3D texture, and the surfaces add it where they lie inside the
/// volume of that stage (LedGiSampleLight in LedGiLighting.hlsl). The light of every stage, the main one included, then
/// ends at the faces of its volume.
/// </summary>
internal static class LedGiStages
{
    public const int MaxStages = 8; // LEDGI_MAX_STAGES in the shaders
    private const int MaxAtlasSize = 2048;

    private sealed class Entry
    {
        public LedGiStage stage;
        public bool ready;
        public int priority;
        public Vector3Int resolution;
    }

    private static readonly List<Entry> entries = new List<Entry>();
    private static readonly List<LedGiBars> bars = new List<LedGiBars>();
    private static readonly List<LedGiStage> lit = new List<LedGiStage>(); // the main stage first
    private static readonly List<LedGiBars> barScratch = new List<LedGiBars>();
    private static readonly List<LedGiStage> stageScratch = new List<LedGiStage>();
    private static bool dirty;
    private static bool published;
    private static int leftOut;

    // Per stage, in the order of `lit`. See LedGiLighting.hlsl for what each holds.
    private static readonly Vector4[] boxMin = new Vector4[MaxStages];
    private static readonly Vector4[] boxMax = new Vector4[MaxStages];
    private static readonly Vector4[] fadeMin = new Vector4[MaxStages];
    private static readonly Vector4[] fadeMax = new Vector4[MaxStages];
    private static readonly Vector4[] sizes = new Vector4[MaxStages];
    private static readonly Vector4[] fronts = new Vector4[MaxStages];
    private static readonly Vector4[] behinds = new Vector4[MaxStages];
    // The flat panels of each stage, LedGiStage.MaxPanels entries per stage.
    internal static readonly Vector4[] planes = new Vector4[MaxStages * LedGiStage.MaxPanels];
    internal static readonly Vector4[] origins = new Vector4[MaxStages * LedGiStage.MaxPanels];
    internal static readonly Vector4[] axesX = new Vector4[MaxStages * LedGiStage.MaxPanels];
    internal static readonly Vector4[] axesY = new Vector4[MaxStages * LedGiStage.MaxPanels];
    internal static readonly Vector4[] margins = new Vector4[MaxStages * LedGiStage.MaxPanels];

    private static RenderTexture atlasR, atlasG, atlasB;
    private static Vector3Int atlasSize;
    private static Texture2D warps;                      // one row per stage: the voxel positions (LedGiVoxelGrid.warp)
    private static readonly int[] warpHashes = new int[MaxStages];
    private static readonly Color[] warpRow = new Color[LedGiVoxelGrid.Knots];

    private static readonly int StagesParams = Shader.PropertyToID("_LedGiStagesParams");
    private static readonly int StagesBoxMin = Shader.PropertyToID("_LedGiStagesBoxMin");
    private static readonly int StagesBoxMax = Shader.PropertyToID("_LedGiStagesBoxMax");
    private static readonly int StagesFadeMin = Shader.PropertyToID("_LedGiStagesFadeMin");
    private static readonly int StagesFadeMax = Shader.PropertyToID("_LedGiStagesFadeMax");
    private static readonly int StagesSize = Shader.PropertyToID("_LedGiStagesSize");
    private static readonly int StagesFront = Shader.PropertyToID("_LedGiStagesFront");
    private static readonly int StagesBehind = Shader.PropertyToID("_LedGiStagesBehind");
    private static readonly int StagesPlanes = Shader.PropertyToID("_LedGiStagesPlanes");
    private static readonly int StagesOrigins = Shader.PropertyToID("_LedGiStagesOrigins");
    private static readonly int StagesAxesX = Shader.PropertyToID("_LedGiStagesAxesX");
    private static readonly int StagesAxesY = Shader.PropertyToID("_LedGiStagesAxesY");
    private static readonly int StagesMargins = Shader.PropertyToID("_LedGiStagesMargins");
    private static readonly int StagesShR = Shader.PropertyToID("_LedGiStagesShR");
    private static readonly int StagesShG = Shader.PropertyToID("_LedGiStagesShG");
    private static readonly int StagesShB = Shader.PropertyToID("_LedGiStagesShB");
    private static readonly int StagesWarp = Shader.PropertyToID("_LedGiStagesWarp");

    /// <summary>The stages whose light reaches the surfaces, the main stage first.</summary>
    public static IReadOnlyList<LedGiStage> Lit => lit;
    public static LedGiStage Main => lit.Count > 0 ? lit[0] : null;
    /// <summary>Active stages whose light is not shown, because there are too many.</summary>
    public static int LeftOut => leftOut;

    /// <summary>True for the stage that sets the global shader properties: the main one, or one that is updated by a script while it is disabled.</summary>
    public static bool DrivesGlobals(LedGiStage stage)
    {
        return lit.Count == 0 || lit[0] == stage || Find(stage) == null;
    }

    private static Entry Find(LedGiStage stage)
    {
        foreach (Entry e in entries)
        {
            if (ReferenceEquals(e.stage, stage))
                return e;
        }
        return null;
    }

    public static void Add(LedGiStage stage)
    {
        if (Find(stage) == null)
            entries.Add(new Entry { stage = stage });
    }

    public static void Remove(LedGiStage stage)
    {
        Entry entry = Find(stage);
        if (entry == null)
            return;
        entries.Remove(entry);
        // While a scene is unloaded its stages go one after another: the ones left over sort it out at their next update.
        if (entries.Count == 0 || stage.gameObject.scene.isLoaded)
            Arrange(stage);
        else
            dirty = true;
    }

    /// <summary>Called by a stage at every update. Shares the light out again when something about the stage changed.</summary>
    public static void Report(LedGiStage stage, bool ready)
    {
        Entry entry = Find(stage);
        if (entry == null)
            return;
        Vector3Int resolution = ready ? stage.VoxelResolution : Vector3Int.zero;
        if (!dirty && entry.ready == ready && entry.priority == stage.priority && entry.resolution == resolution)
            return;
        entry.ready = ready;
        entry.priority = stage.priority;
        entry.resolution = resolution;
        Arrange(stage);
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

    /// <summary>The bars that are added to this stage (null: none, or their voxels differ from the stage's).</summary>
    public static LedGiBars BarsOf(LedGiStage stage)
    {
        foreach (LedGiBars b in bars)
        {
            if (b != null && b.Stage == stage && b.Ready && b.debugMode != 3 && b.FitsStage)
                return b;
        }
        return null;
    }

    /// <summary>Puts the bars of the main stage back after another stage's were read.</summary>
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

    /// <summary>False when the bars belong to an active stage other than the main one.</summary>
    public static bool AddToMain(LedGiBars component)
    {
        LedGiStage stage = component.Stage;
        return lit.Count == 0 || stage == null || stage == lit[0] || Find(stage) == null;
    }

    // ---- Who is lit, and where in the shared texture ----

    private static void Arrange(LedGiStage caller)
    {
        dirty = false;
        LedGiStage oldMain = Main;
        lit.Clear();
        foreach (Entry e in entries)
        {
            if (!e.ready || e.stage == null)
                continue;
            int at = lit.Count;
            while (at > 0 && Before(e.stage, lit[at - 1]))
                at--;
            lit.Insert(at, e.stage);
        }
        int wanted = lit.Count;
        if (lit.Count > MaxStages)
            lit.RemoveRange(MaxStages, lit.Count - MaxStages);
        PlaceBlocks();
        if (wanted - lit.Count > leftOut)
            Debug.LogWarning("LED Panel GI: " + (wanted - lit.Count) + " of " + wanted + " active stages give no light. At most "
                + MaxStages + " stages light the scene together, and their volumes have to fit into one 3D texture.");
        leftOut = wanted - lit.Count;
        if (!Cut)
            Unpublish();

        bool newMain = !ReferenceEquals(oldMain, Main);
        if (newMain && oldMain != null)
            oldMain.StopDrivingGlobals();
        // the bars may belong to the main stage now, or not any more
        barScratch.Clear();
        barScratch.AddRange(bars);
        foreach (LedGiBars b in barScratch)
        {
            if (b != null)
                b.UpdateNow();
        }
        // The caller is in the middle of its own update. The others write their light to its new place.
        stageScratch.Clear();
        stageScratch.AddRange(lit);
        for (int i = 0; i < stageScratch.Count; i++)
        {
            if (stageScratch[i] != caller && (i > 0 || newMain))
                stageScratch[i].UpdateNow();
        }
        stageScratch.Clear();
    }

    private static bool Before(LedGiStage a, LedGiStage b)
    {
        if (a.priority != b.priority)
            return a.priority > b.priority;
        return HierarchyOrder(a.transform, b.transform) < 0;
    }

    // The order of the Hierarchy window, so the same stage wins every time the scene is opened.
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

    // Two blocks per stage except the main one: its light in front of its panels, and the light behind them (see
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
            warps = new Texture2D(LedGiVoxelGrid.Knots, MaxStages, TextureFormat.RGBAFloat, false, true)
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
            name = "LedGiStages",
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

    /// <summary>Where this stage writes its light. False for the main stage, and for a stage that is left out.</summary>
    public static bool Place(LedGiStage stage, out Vector4 front, out Vector4 behind, out RenderTexture r, out RenderTexture g, out RenderTexture b)
    {
        int i = lit.IndexOf(stage);
        bool shared = i > 0 && atlasR != null;
        front = shared ? fronts[i] : Vector4.zero;
        behind = shared ? behinds[i] : Vector4.zero;
        r = atlasR;
        g = atlasG;
        b = atlasB;
        return shared;
    }

    /// <summary>Sends the box and the panels of a stage to the shaders. While only one stage is lit, its box alone and only if it asks for it.</summary>
    public static void Publish(LedGiStage stage)
    {
        int i = lit.IndexOf(stage);
        if (i < 0)
            return;
        if (!Cut)
        {
            Unpublish();
            return;
        }
        Vector3 min = stage.volumeMin, max = stage.volumeMin + stage.volumeSize;
        LedGiVoxelGrid grid = stage.Grid;
        Vector3Int n = grid.Resolution;
        boxMin[i] = new Vector4(min.x, min.y, min.z, stage.normalBias);
        boxMax[i] = new Vector4(max.x, max.y, max.z, stage.smoothVolume && stage.debugMode == 8 ? 1f : 0f); // mode 7 reads its volumes linearly
        fadeMin[i] = Inverse(stage.fadeMin, i > 0 ? stage.FillFlatPanels(i * LedGiStage.MaxPanels) : 0f);
        fadeMax[i] = Inverse(stage.fadeMax, 0f);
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
        Shader.SetGlobalVector(StagesParams, new Vector4(lit.Count, 1f / Mathf.Max(atlasSize.x, 1), 1f / Mathf.Max(atlasSize.y, 1), 1f / Mathf.Max(atlasSize.z, 1)));
        Shader.SetGlobalVectorArray(StagesBoxMin, boxMin);
        Shader.SetGlobalVectorArray(StagesBoxMax, boxMax);
        Shader.SetGlobalVectorArray(StagesFadeMin, fadeMin);
        Shader.SetGlobalVectorArray(StagesFadeMax, fadeMax);
        if (lit.Count < 2)
            return;
        Shader.SetGlobalVectorArray(StagesSize, sizes);
        Shader.SetGlobalVectorArray(StagesFront, fronts);
        Shader.SetGlobalVectorArray(StagesBehind, behinds);
        Shader.SetGlobalTexture(StagesShR, atlasR);
        Shader.SetGlobalTexture(StagesShG, atlasG);
        Shader.SetGlobalTexture(StagesShB, atlasB);
        Shader.SetGlobalTexture(StagesWarp, warps);
        if (i == 0)
            return;
        Shader.SetGlobalVectorArray(StagesPlanes, planes);
        Shader.SetGlobalVectorArray(StagesOrigins, origins);
        Shader.SetGlobalVectorArray(StagesAxesX, axesX);
        Shader.SetGlobalVectorArray(StagesAxesY, axesY);
        Shader.SetGlobalVectorArray(StagesMargins, margins);
    }

    // One stage alone is cut at its volume only when it asks for it (LedGiStage.alwaysEndAtVolume).
    private static bool Cut => lit.Count > 1 || (lit.Count == 1 && lit[0].alwaysEndAtVolume);

    private static void Unpublish()
    {
        if (published)
        {
            Shader.SetGlobalVector(StagesParams, Vector4.zero);
            Shader.SetGlobalVector("_LedGiStagesMaskParams", Vector4.zero);
        }
        published = false;
    }

    // 1 / distance. Without a fade the light ends right at the face.
    private static Vector4 Inverse(Vector3 distance, float w)
    {
        return new Vector4(1f / Mathf.Max(distance.x, 1e-4f), 1f / Mathf.Max(distance.y, 1e-4f), 1f / Mathf.Max(distance.z, 1e-4f), w);
    }

    /// <summary>The stage an object belongs to when none was chosen: a parent, else the one whose volume it lies in, else the first one.</summary>
    public static LedGiStage Nearest(Component component)
    {
        LedGiStage stage = component.GetComponentInParent<LedGiStage>();
        if (stage != null)
            return stage;
        Vector3 p = component.transform.position;
        foreach (LedGiStage s in Object.FindObjectsByType<LedGiStage>(FindObjectsSortMode.InstanceID))
        {
            if (new Bounds(s.volumeMin + s.volumeSize * 0.5f, s.volumeSize).Contains(p))
                return s;
        }
        return Object.FindFirstObjectByType<LedGiStage>();
    }
}
