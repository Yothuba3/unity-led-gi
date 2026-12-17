using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Serialization;

/// <summary>
/// Experiment: the same volume driven by LED bars instead of panels. Each bar is a row of segments, every segment is
/// one "tile". No shadows: segment colors x baked weights are summed into one merged L1 volume.
/// An optional LED screen is added to the same volume: its tile averages are packed next to the segment colors,
/// so one volume update covers the bars and the screen together.
/// </summary>
[ExecuteAlways]
[DefaultExecutionOrder(-10)] // before LedGiArea, which may merge the bar volume into its own
public sealed class LedGiBars : MonoBehaviour
{
    [Serializable]
    public struct Bar
    {
        [Tooltip("One end of the bar (world space).")]
        public Vector3 start;
        [Tooltip("The other end of the bar (world space).")]
        public Vector3 end;
    }

    private static readonly int[] PatternModes = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
    private static readonly int[] ScreenPatterns = { 0, 1, 4, 5, 6 };

    [Tooltip("Compute shader with the VolumeUpdate kernel.")]
    public ComputeShader compute;
    [Tooltip("Baked transfer weights (x: segment index, y: voxel index).")]
    public Texture2D weights;
    [Tooltip("Number of voxels packed into one row of the weights texture.")]
    [Min(1)] public int weightColumns = 1;

    [Tooltip("Minimum corner of the volume (world space).")]
    public Vector3 volumeMin;
    [Tooltip("Size of the volume (world space, meters).")]
    public Vector3 volumeSize = Vector3.one;
    [Tooltip("Number of voxels along each axis. Changing it requires re-baking the weights.")]
    public Vector3Int volumeResolution = new Vector3Int(8, 8, 8);
    // Voxel positions the weights were baked for (LedGiVoxelGrid.Hash; 0: uniform).
    [SerializeField, HideInInspector] private int bakedGridHash;

    /// <summary>Voxel positions the active bar volume that is added to an area was baked for (0: uniform). The area merges the bars only when it matches its own.</summary>
    public static int AreaGridHash { get; private set; }

    /// <summary>
    /// The area's voxel positions, when the bars are added to an area whose voxels are denser near the panels and the
    /// two volumes cover the same box with the same resolution. The bars are then baked for those positions, so that
    /// their volume lines up with the area's. Null: uniform voxels.
    /// </summary>
    public LedGiVoxelGrid AreaGrid()
    {
        if (!addToArea)
            return null;
        LedGiArea area = Area;
        if (area == null || area.voxelLayout != LedGiArea.VoxelLayout.DenserNearPanels || area.volumeMin != volumeMin
            || area.volumeSize != volumeSize || area.volumeResolution != volumeResolution)
            return null;
        return area.Grid;
    }

    /// <summary>
    /// The area the bars are added to: a parent, else the one whose volume is the same box, else the first one of the
    /// scene. Null: there is none, or the bars light the scene by themselves.
    /// </summary>
    public LedGiArea Area
    {
        get
        {
            if (!addToArea)
                return null;
            if (linkedArea == null && !areaSearched)
            {
                linkedArea = GetComponentInParent<LedGiArea>();
                if (linkedArea == null)
                {
                    foreach (LedGiArea s in FindObjectsByType<LedGiArea>(FindObjectsSortMode.InstanceID))
                    {
                        if (s.volumeMin == volumeMin && s.volumeSize == volumeSize)
                        {
                            linkedArea = s;
                            break;
                        }
                    }
                }
                if (linkedArea == null)
                    linkedArea = FindFirstObjectByType<LedGiArea>();
                areaSearched = true;
            }
            return linkedArea;
        }
    }

    /// <summary>The voxels of the bars are the area's voxels, so an area that is not the main one can add their light to its own.</summary>
    public bool FitsArea
    {
        get
        {
            LedGiArea area = Area;
            return area != null && area.volumeMin == volumeMin && area.volumeSize == volumeSize
                && area.VoxelResolution == VoxelResolution && area.Grid.Hash == bakedGridHash;
        }
    }

    internal bool DrivesGlobals => globalsOwner == this;

    /// <summary>The bar volume as the shadow ratio of an area that is not the main one reads it (see LedGiArea.AppendOtherAreas).</summary>
    internal void WriteGlobals(CommandBuffer c)
    {
        c.SetGlobalTexture("_LedGiBarShR", shR);
        c.SetGlobalTexture("_LedGiBarShG", shG);
        c.SetGlobalTexture("_LedGiBarShB", shB);
        c.SetGlobalVector("_LedGiBarVolMin", volumeMin);
        c.SetGlobalVector("_LedGiBarVolInvSize", new Vector4(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z, 0f));
        c.SetGlobalVector("_LedGiBarParams", new Vector4(debugMode == 3 ? 0f : 1f, normalBias, bakedGridHash != 0 ? 1f : 0f, 0f));
    }

    internal bool UsesAreaGrid => bakedGridHash != 0;
    internal RenderTexture VolumeR => shR;
    internal RenderTexture VolumeG => shG;
    internal RenderTexture VolumeB => shB;

    private static LedGiBars globalsOwner; // the component that wrote the _LedGiBar properties last
    private readonly List<Renderer> ownRenderers = new List<Renderer>(); // the tube meshes under this component
    private MaterialPropertyBlock ownBlock; // set while each component gives its meshes its own colors

    [System.NonSerialized] private LedGiArea linkedArea;
    [System.NonSerialized] private bool areaSearched;

    /// <summary>Number of voxels along each axis: the area's when the bars use its voxel positions (see AreaGrid), volumeResolution otherwise.</summary>
    public Vector3Int VoxelResolution
    {
        get
        {
            LedGiVoxelGrid grid = AreaGrid();
            return grid != null ? grid.Resolution : volumeResolution;
        }
    }

    /// <summary>False when the voxels have moved since the weights were baked.</summary>
    public bool GridMatchesBake
    {
        get
        {
            LedGiVoxelGrid grid = AreaGrid();
            return (grid != null ? grid.Hash : 0) == bakedGridHash;
        }
    }

    /// <summary>Records that the weights now match the current voxel positions. Called by the bake.</summary>
    public void MarkGridBaked()
    {
        LedGiVoxelGrid grid = AreaGrid();
        bakedGridHash = grid != null ? grid.Hash : 0;
    }

    [Tooltip("Bars (world space end points). Changing them requires re-baking the weights.")]
    public List<Bar> bars = new List<Bar>();
    [Tooltip("Segments per bar. Each segment has its own color.")]
    [Min(1)] public int segmentsPerBar = 4;
    [Tooltip("Radius of the glowing tube (meters). Used by the bake.")]
    [Min(0.001f)] public float barRadius = 0.02f;

    [Tooltip("0: white, 1: rainbow drift, 2: pulses running down the corridor, 3: random bars switching, 4: one bar at a time, 5: a strobing band that sweeps from the near end to the far end, 6: strobe, 7: red, 8: failing neon, 9: show (6, 7, 8, 5 in sequence).")]
    public int patternMode = 1;
    [Tooltip("Seconds the Strobe Sweep band takes to travel from the near end to the far end.")]
    [Min(0.05f)] public float sweepSeconds = 0.7f;
    [Tooltip("Brightness of the full Strobe pattern.")]
    [Range(0f, 1f)] public float strobeBrightness = 0.3f;
    [Tooltip("Time fed to the pattern. Driven by the game time in play mode when Animate is on.")]
    public float patternTime;
    [Tooltip("Advance Pattern Time automatically in play mode.")]
    public bool animate = true;

    [Tooltip("Add an LED screen to the same volume. Changing it requires re-baking the weights.")]
    public bool screen;
    [Tooltip("Corner of the screen at UV (0,0).")]
    public Vector3 screenOrigin;
    [Tooltip("Edge of the screen along U.")]
    public Vector3 screenAxisX = Vector3.right;
    [Tooltip("Edge of the screen along V.")]
    public Vector3 screenAxisY = Vector3.up;
    [Tooltip("Emitting direction of the screen.")]
    public Vector3 screenNormal = Vector3.back;
    [Tooltip("Screen tiles along U. Changing it requires re-baking the weights.")]
    [Min(1)] public int screenTilesX = 16;
    [Tooltip("Screen tiles along V. Changing it requires re-baking the weights.")]
    [Min(1)] public int screenTilesY = 9;
    [Tooltip("Test pattern shown on the screen. 0: red / blue, 1: white, 4: plasma, 5: waves, 6: black.")]
    public int screenPattern = 5;
    [Tooltip("Brightness of the screen light on receivers.")]
    [Min(0f)] public float screenIntensity = 3f;

    [Tooltip("Write to a separate bar volume that receivers and the fog add on top of an LedGiArea, instead of driving the main volume.")]
    [FormerlySerializedAs("addToStage")] public bool addToArea;
    [Tooltip("How far the room surfaces lie inside the volume, in cells. The bake keeps its sample points inside the room.")]
    [Min(0f)] public float surfaceInsetCells = 0.5f;

    [Tooltip("Brightness of the bar light on receivers.")]
    [Min(0f)] public float intensity = 30f;
    [Tooltip("Offset along the surface normal when sampling the volume (in voxels).")]
    [Min(0f)] public float normalBias = 0.3f;
    [Tooltip("0: lit by the volume, 3: off.")]
    public int debugMode;

    [Tooltip("Scene view gizmos for the volume and the bars.")]
    public LedGiGizmoSettings gizmos = new LedGiGizmoSettings();

    private Texture2D colors;
    private Color[] colorData;
    private Texture2D packed;       // segment colors wrapped into TileRows rows (only with the screen)
    private Color[] packedData;
    private RenderTexture video;
    private RenderTexture down1;
    private RenderTexture down2;
    private RenderTexture down3;
    private RenderTexture screenTiles;
    private RenderTexture tiles;    // segment colors and screen tiles side by side (only with the screen)
    private RenderTexture shR;
    private RenderTexture shG;
    private RenderTexture shB;
    private CommandBuffer cmd;
    private int kPattern;
    private int kDownsample;
    private int kTileAverage;
    private int kVolumeUpdate;
    private bool allocatedScreen;
    private Vector2Int allocatedScreenTiles;

    private const int VideoWidth = 1920, VideoHeight = 1080;

    public int SegmentCount => bars.Count * Mathf.Max(segmentsPerBar, 1);
    // Tile layout: without the screen one row of segments. With the screen the segments are wrapped into as many rows
    // as the screen has, and the screen tiles follow on the right.
    public int TileRows => screen ? Mathf.Max(screenTilesY, 1) : 1;
    public int BarColumns => (SegmentCount + TileRows - 1) / TileRows;
    public int TileColumns => BarColumns + (screen ? Mathf.Max(screenTilesX, 1) : 0);
    public int TileCount => TileColumns * TileRows;
    public bool Ready => compute != null && weights != null && colors != null && colorData.Length == SegmentCount
        && shR != null && shR.width == VoxelResolution.x && WeightsMatch;
    /// <summary>False when the bars, the segment count or the volume resolution changed since the bake.</summary>
    public bool WeightsMatch
    {
        get
        {
            int columns = Mathf.Max(weightColumns, 1);
            int voxels = VoxelResolution.x * VoxelResolution.y * VoxelResolution.z;
            return weights != null && weights.width == TileCount * columns && weights.height == (voxels + columns - 1) / columns;
        }
    }

#if UNITY_EDITOR
    private readonly LedGiGizmoReadback gizmoReadback = new LedGiGizmoReadback();

    private void OnDrawGizmos()
    {
        if (!gizmos.onlyWhenSelected)
            DrawGizmos();
    }

    private void OnDrawGizmosSelected()
    {
        if (gizmos.onlyWhenSelected)
            DrawGizmos();
    }

    private void DrawGizmos()
    {
        bool wantVoxels = gizmos.voxels != LedGiGizmoSettings.VoxelMode.Off && gizmos.voxelIrradiance;
        if (Ready && wantVoxels)
            gizmoReadback.Request(screen ? (Texture)tiles : colors, shR, shG, shB, VoxelResolution, 1, true);
        else if (Ready && screen && gizmos.tileColors)
            gizmoReadback.Request(tiles, shR, shG, shB, VoxelResolution, 1, false);
        LedGiGizmos.DrawVolume(volumeMin, volumeSize, VoxelResolution, gizmos, Ready ? gizmoReadback.Voxels : null);
        int segments = Mathf.Max(segmentsPerBar, 1);
        bool haveColors = colorData != null && colorData.Length == SegmentCount;
        for (int i = 0; i < bars.Count; i++)
            LedGiGizmos.DrawBar(bars[i].start, bars[i].end, segments, barRadius, gizmos, haveColors ? colorData : null, i * segments, "Bar " + i);
        if (screen)
            LedGiGizmos.DrawPanel(screenOrigin, screenAxisX, screenAxisY, screenNormal, screenTilesX, screenTilesY, gizmos,
                Ready ? gizmoReadback.Tiles : null, gizmoReadback.TilesWidth, BarColumns, "Screen");
    }
#endif

    private void OnEnable()
    {
        LedGiAreas.Add(this);
        Allocate();
        UpdateNow();
    }

    private void OnDisable()
    {
        LedGiAreas.Remove(this);
        if (addToArea)
            ClearGlobals();
        if (ownBlock != null)
        {
            foreach (Renderer r in ownRenderers)
            {
                if (r != null)
                    r.SetPropertyBlock(null);
            }
        }
        ownBlock = null;
        Release();
#if UNITY_EDITOR
        gizmoReadback.Clear();
#endif
    }

    private void OnValidate()
    {
        Normalize();
        if (isActiveAndEnabled)
            UpdateNow();
    }

#if UNITY_EDITOR
    // Add Component, and Reset in the component's menu: the package's compute shader.
    private void Reset()
    {
        compute = LedGiPackage.LoadCompute();
    }
#endif

    // Keeps every value in its valid range, whichever way it was set (inspector, debug inspector, script, hand-edited scene).
    private void Normalize()
    {
        weightColumns = Mathf.Max(weightColumns, 1);
        volumeMin = LedGiLimits.Finite(volumeMin);
        volumeSize = LedGiLimits.Size(volumeSize);
        volumeResolution = LedGiLimits.Resolution(volumeResolution);
        segmentsPerBar = Mathf.Clamp(segmentsPerBar, 1, LedGiLimits.MaxTiles);
        barRadius = LedGiLimits.AtLeast(barRadius, 0.001f, 0.02f);

        patternMode = LedGiLimits.OneOf(patternMode, PatternModes, 1);
        sweepSeconds = LedGiLimits.AtLeast(sweepSeconds, 0.05f, 0.7f);
        strobeBrightness = Mathf.Clamp01(LedGiLimits.Finite(strobeBrightness, 0.3f));
        patternTime = LedGiLimits.Finite(patternTime, 0f);

        screenTilesX = Mathf.Clamp(screenTilesX, 1, LedGiLimits.MaxTiles);
        screenTilesY = Mathf.Clamp(screenTilesY, 1, LedGiLimits.MaxTiles);
        screenPattern = LedGiLimits.OneOf(screenPattern, ScreenPatterns, 5);
        screenIntensity = LedGiLimits.AtLeast(screenIntensity, 0f, 0f);

        surfaceInsetCells = LedGiLimits.AtLeast(surfaceInsetCells, 0f, 0.5f);
        intensity = LedGiLimits.AtLeast(intensity, 0f, 0f);
        normalBias = LedGiLimits.AtLeast(normalBias, 0f, 0f);
        if (debugMode != 3)
            debugMode = 0;
    }

    private void Update()
    {
        if (animate && Application.isPlaying)
            patternTime = Time.time;
        UpdateNow();
    }

    public void Rebuild()
    {
        areaSearched = false;
        Release();
        Allocate();
        UpdateNow();
    }

    public void UpdateNow()
    {
        // Re-create the buffers when the bars, the segment count or the resolution changed.
        if (colors == null || colorData.Length != SegmentCount || (shR != null && (shR.width != VoxelResolution.x
            || shR.height != VoxelResolution.y || shR.volumeDepth != VoxelResolution.z))
            || allocatedScreen != screen || (screen && allocatedScreenTiles != new Vector2Int(screenTilesX, screenTilesY)))
            Allocate();
        if (colors == null)
            return;
        FillPattern();
        colors.SetPixels(colorData);
        colors.Apply(false, false);
        Shader.SetGlobalTexture("_LedGiBarColors", colors);
        SetOwnColors();
        if (!Ready)
        {
            // The weights do not fit the current settings: turn the light off instead of showing a stale volume.
            if (addToArea)
                ClearGlobals();
            else
                Shader.SetGlobalVector("_LedGiParams", new Vector4(intensity, normalBias, 3f, 0f));
            return;
        }

        cmd.Clear();
        Texture tileSource = colors;
        float ledIntensity = intensity;
        if (screen)
        {
            // The screen tiles come from the GPU, so the two brightness settings are folded into the segment colors.
            ledIntensity = Mathf.Max(screenIntensity, 1e-4f);
            float barScale = intensity / ledIntensity;
            int barColumns = BarColumns;
            for (int i = 0; i < packedData.Length; i++)
                packedData[i] = i < colorData.Length ? colorData[i] * barScale : Color.clear;
            packed.SetPixels(packedData);
            packed.Apply(false, false);

            cmd.SetComputeIntParam(compute, "_PatternMode", screenPattern);
            cmd.SetComputeFloatParam(compute, "_PatternTime", patternTime);
            cmd.SetComputeVectorParam(compute, "_PatternPixel", Vector4.zero);
            // 6 is "Black" here: the pattern is multiplied by zero
            cmd.SetComputeVectorParam(compute, "_PatternUv", new Vector4(0f, 1f, screenPattern == 6 ? 1f : 0f, 0f));
            cmd.SetComputeTextureParam(compute, kPattern, "_Dst", video);
            cmd.DispatchCompute(compute, kPattern, (VideoWidth + 7) / 8, (VideoHeight + 7) / 8, 1);
            AppendDownsample(video, down1);
            AppendDownsample(down1, down2);
            AppendDownsample(down2, down3);
            cmd.SetComputeIntParam(compute, "_TileBlock", down3.width / screenTilesX);
            cmd.SetComputeIntParam(compute, "_TileOffsetX", 0);
            cmd.SetComputeTextureParam(compute, kTileAverage, "_Src", down3);
            cmd.SetComputeTextureParam(compute, kTileAverage, "_Dst", screenTiles);
            cmd.DispatchCompute(compute, kTileAverage, (screenTilesX + 7) / 8, (screenTilesY + 7) / 8, 1);
            cmd.CopyTexture(packed, 0, 0, 0, 0, barColumns, TileRows, tiles, 0, 0, 0, 0);
            cmd.CopyTexture(screenTiles, 0, 0, 0, 0, screenTilesX, screenTilesY, tiles, 0, 0, barColumns, 0);
            tileSource = tiles;
        }
        cmd.SetComputeIntParam(compute, "_VolSizeX", VoxelResolution.x);
        cmd.SetComputeIntParam(compute, "_VolSizeY", VoxelResolution.y);
        cmd.SetComputeIntParam(compute, "_VolSizeZ", VoxelResolution.z);
        cmd.SetComputeIntParam(compute, "_TileCountX", TileColumns);
        cmd.SetComputeIntParam(compute, "_TileCountY", TileRows);
        cmd.SetComputeIntParam(compute, "_WeightColumns", Mathf.Max(weightColumns, 1));
        cmd.SetComputeIntParam(compute, "_PanelAtlas", 0);
        cmd.SetComputeFloatParam(compute, "_LedIntensity", ledIntensity);
        cmd.SetComputeTextureParam(compute, kVolumeUpdate, "_Weights", weights);
        cmd.SetComputeTextureParam(compute, kVolumeUpdate, "_Tiles", tileSource);
        cmd.SetComputeTextureParam(compute, kVolumeUpdate, "_ShR", shR);
        cmd.SetComputeTextureParam(compute, kVolumeUpdate, "_ShG", shG);
        cmd.SetComputeTextureParam(compute, kVolumeUpdate, "_ShB", shB);
        cmd.DispatchCompute(compute, kVolumeUpdate, Groups(VoxelResolution.x), Groups(VoxelResolution.y), Groups(VoxelResolution.z));
        Graphics.ExecuteCommandBuffer(cmd);

        if (addToArea && !LedGiAreas.AddToMain(this))
        {
            ClearGlobals(); // their area adds them to its own light (LedGiArea.AppendShare)
            return;
        }
        if (addToArea)
        {
            // The area owns the main volume; the bars go to their own volume, which receivers and the fog add on top.
            Shader.SetGlobalTexture("_LedGiBarShR", shR);
            Shader.SetGlobalTexture("_LedGiBarShG", shG);
            Shader.SetGlobalTexture("_LedGiBarShB", shB);
            Shader.SetGlobalVector("_LedGiBarVolMin", volumeMin);
            Shader.SetGlobalVector("_LedGiBarVolInvSize", new Vector4(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z, 0f));
            // z: the bar volume uses the area's voxel positions (denser near the panels)
            Shader.SetGlobalVector("_LedGiBarParams", new Vector4(debugMode == 3 ? 0f : 1f, normalBias, bakedGridHash != 0 ? 1f : 0f, 0f));
            AreaGridHash = bakedGridHash;
            globalsOwner = this;
            return;
        }
        // Without an area the bars drive receiver mode 8 by themselves: their volume is the merged volume and the
        // shadow ratio is 1 everywhere (bars cast no shadows).
        Shader.SetGlobalTexture("_LedGiMergedShR", shR);
        Shader.SetGlobalTexture("_LedGiMergedShG", shG);
        Shader.SetGlobalTexture("_LedGiMergedShB", shB);
        Shader.SetGlobalTexture("_LedGiShadowMask", Texture2D.whiteTexture);
        Shader.SetGlobalVector("_LedGiShadowMaskSize", new Vector4(1f, 1f, 1f, 1f));
        Shader.SetGlobalVector("_LedGiAtlasParams", new Vector4(1f, VoxelResolution.x, 0f, 1f));
        Shader.SetGlobalVector("_LedGiBarParams", Vector4.zero);
        if (screen)
            Shader.SetGlobalTexture("_LedGiVideo", video);
        Shader.SetGlobalVector("_LedGiVolMin", volumeMin);
        Shader.SetGlobalVector("_LedGiVolInvSize", new Vector4(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z, 0f));
        Shader.SetGlobalVector("_LedGiParams", new Vector4(intensity, normalBias, debugMode == 3 ? 3f : 8f, 0f));
    }

    // The bars were added to the main area and are not any more.
    private void ClearGlobals()
    {
        if (!ReferenceEquals(globalsOwner, this))
            return;
        Shader.SetGlobalVector("_LedGiBarParams", Vector4.zero);
        globalsOwner = null;
    }

    // With several bars components the mesh of each needs its own colors.
    private void SetOwnColors()
    {
        if (!LedGiAreas.SeveralBars && ownBlock == null)
            return;
        if (ownBlock == null)
        {
            ownBlock = new MaterialPropertyBlock();
            GetComponentsInChildren(true, ownRenderers);
            ownRenderers.RemoveAll(r => r.sharedMaterial == null || r.sharedMaterial.shader.name != "LedGi/Bar");
        }
        foreach (Renderer r in ownRenderers)
        {
            if (r == null)
                continue;
            r.GetPropertyBlock(ownBlock);
            ownBlock.SetTexture("_LedGiBarColors", colors);
            r.SetPropertyBlock(ownBlock);
        }
    }

    private void AppendDownsample(RenderTexture src, RenderTexture dst)
    {
        cmd.SetComputeTextureParam(compute, kDownsample, "_Src", src);
        cmd.SetComputeTextureParam(compute, kDownsample, "_Dst", dst);
        cmd.DispatchCompute(compute, kDownsample, (dst.width + 7) / 8, (dst.height + 7) / 8, 1);
    }

    private void FillPattern()
    {
        int segments = Mathf.Max(segmentsPerBar, 1);
        for (int b = 0; b < bars.Count; b++)
        {
            Vector3 a = bars[b].start;
            Vector3 d = bars[b].end - a;
            float seed = Hash(b, 1f);
            for (int s = 0; s < segments; s++)
            {
                Vector3 p = a + d * ((s + 0.5f) / segments);
                Color c = PatternColor(patternMode, patternTime, b, s, p, seed).linear;
                c.a = 1f;
                colorData[b * segments + s] = c;
            }
        }
    }

    private static float Hash(float a, float b)
    {
        return Mathf.Repeat(Mathf.Sin(a * 12.9898f + b * 78.233f) * 43758.5453f, 1f);
    }

    private static float Strobe(float t, float hz = 7.5f)
    {
        // the small phase offset keeps the edges away from the frame times of a 30 or 60 fps capture
        return Mathf.Repeat(t * hz + 0.125f, 1f) < 0.5f ? 1f : 0f;
    }

    private Color PatternColor(int mode, float t, int b, int s, Vector3 p, float seed)
    {
        switch (mode)
        {
            case 0:
                return Color.white;
            case 1:
            {
                Color c = Color.HSVToRGB(Mathf.Repeat(p.z * 0.045f + seed * 0.15f - t * 0.08f, 1f), 0.85f, 1f);
                return c * (0.55f + 0.45f * Mathf.Sin(t * 1.3f + seed * 6.283f + s * 0.9f));
            }
            case 2:
            {
                float pulse = Mathf.Exp(-Mathf.Repeat(p.z * 0.12f - t * 0.9f, 1f) * 6f);
                return Color.HSVToRGB(Mathf.Repeat(0.55f + 0.12f * Mathf.Sin(t * 0.3f) + seed * 0.08f, 1f), 0.8f, 1f) * (0.03f + pulse);
            }
            case 3:
            {
                float step = Mathf.Floor(t * 1.5f + seed * 7f);
                float r = Hash(b + 1, step * 0.4823f);
                float fade = Mathf.Exp(-Mathf.Repeat(t * 1.5f + seed * 7f, 1f) * 2.5f);
                return r > 0.6f ? Color.HSVToRGB(Mathf.Repeat(r * 3.7f, 1f), 0.75f, 1f) * fade : Color.black;
            }
            case 5:
            {
                // a band of light travels along +Z through the volume while everything in it strobes
                float band = Mathf.Max(volumeSize.z * 0.1f, 0.5f);
                float center = volumeMin.z - band * 1.2f + Mathf.Repeat(t / Mathf.Max(sweepSeconds, 0.05f), 1f) * (volumeSize.z + band * 2.4f);
                float x = (p.z - center) / band;
                return new Color(0.85f, 0.93f, 1f) * (Mathf.Exp(-x * x) * Strobe(t + Mathf.Floor(seed * 4f) / 4f / 7.5f));
            }
            case 6:
                // each bar strobes at its own phase (in steps, so the edges stay off the frame times)
                return Color.white * (Strobe(t + Mathf.Floor(seed * 6f) / 6f / 5f, 5f) * strobeBrightness);
            case 7:
                return new Color(1f, 0.02f, 0.01f);
            case 8:
            {
                // Failing neon tubes, red and blue. Most tubes burn steadily; what sells the look is that the faults
                // come as events: a tube stutters for a moment and then recovers, or barely glows and strikes now and then.
                float health = Hash(b, 3f);
                float shimmer = Hash(b, Mathf.Floor(t * 30f) * 0.513f);
                float level;
                if (health > 0.45f)
                {
                    // steady, with a rare short blink
                    float slot = t / 2.5f + seed * 4f;
                    bool blink = Hash(b, Mathf.Floor(slot) * 1.31f) > 0.75f && Mathf.Repeat(slot, 1f) * 2.5f < 0.1f;
                    level = blink ? 0.08f : 0.94f + 0.06f * shimmer;
                }
                else if (health > 0.15f)
                {
                    // stutters on and off for a moment, then comes back dim and warms up again
                    float slot = t / 1.6f + seed * 3f;
                    float e = Mathf.Floor(slot), ph = Mathf.Repeat(slot, 1f) * 1.6f;
                    float duration = 0.3f + 0.5f * Hash(b, e * 2.17f);
                    if (Hash(b, e * 0.77f) < 0.35f)
                        level = 0.95f;
                    else if (ph < duration)
                        level = Hash(b, Mathf.Floor(t * 18f) * 0.37f + e) > 0.5f ? 1f : 0.03f;
                    else
                        level = Mathf.Lerp(0.3f, 0.95f, Mathf.Clamp01((ph - duration) / 0.5f));
                }
                else
                {
                    // nearly dead: a faint unstable glow, with a short strike to full brightness now and then
                    float slot = t / 0.9f + seed * 5f;
                    float e = Mathf.Floor(slot), ph = Mathf.Repeat(slot, 1f) * 0.9f;
                    bool strike = Hash(b, e * 3.3f) > 0.55f && ph < 0.06f + 0.22f * Hash(b, e * 1.9f);
                    level = strike ? 0.75f + 0.25f * shimmer : 0.04f + 0.05f * shimmer;
                }
                // a worn end: the first quarter of some tubes is darker and less stable
                if (Hash(b, 9f) > 0.6f && s * 4 < Mathf.Max(segmentsPerBar, 1))
                    level *= 0.2f + 0.25f * shimmer;
                return (Hash(b, 5f) < 0.5f ? new Color(1f, 0.03f, 0.03f) : new Color(0.04f, 0.16f, 1f)) * level;
            }
            case 9:
            {
                // show: strobe 5 s, all red 1 s, failing neon 6 s, strobing sweep 10 laps
                float lap = Mathf.Max(sweepSeconds, 0.05f);
                float u = Mathf.Repeat(t, 12f + lap * 10f);
                if (u < 5f) return PatternColor(6, u, b, s, p, seed);
                if (u < 6f) return PatternColor(7, u, b, s, p, seed);
                if (u < 12f) return PatternColor(8, u - 6f, b, s, p, seed);
                return PatternColor(5, u - 12f, b, s, p, seed);
            }
            default:
            {
                int lit = (int)Mathf.Repeat(Mathf.Floor(t * 0.5f), Mathf.Max(bars.Count, 1));
                return b == lit ? Color.white : Color.black;
            }
        }
    }

    private static int Groups(int size)
    {
        return (size + 3) / 4;
    }

    private void Allocate()
    {
        Release();
        int count = SegmentCount;
        if (count == 0)
            return;
        colors = new Texture2D(count, 1, TextureFormat.RGBAHalf, false, true)
        {
            filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
        };
        colorData = new Color[count];
        if (compute == null)
            return;
        kPattern = compute.FindKernel("Pattern");
        kDownsample = compute.FindKernel("Downsample");
        kTileAverage = compute.FindKernel("TileAverage");
        kVolumeUpdate = compute.FindKernel("VolumeUpdate");
        allocatedScreen = screen;
        allocatedScreenTiles = new Vector2Int(screenTilesX, screenTilesY);
        if (screen)
        {
            packed = new Texture2D(BarColumns, TileRows, TextureFormat.RGBAHalf, false, true)
            {
                filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            };
            packedData = new Color[BarColumns * TileRows];
            video = Make2D(VideoWidth, VideoHeight, FilterMode.Bilinear, true);
            down1 = Make2D(VideoWidth / 2, VideoHeight / 2, FilterMode.Point, true);
            down2 = Make2D(VideoWidth / 4, VideoHeight / 4, FilterMode.Point, true);
            down3 = Make2D(VideoWidth / 8, VideoHeight / 8, FilterMode.Point, true);
            screenTiles = Make2D(screenTilesX, screenTilesY, FilterMode.Point, true);
            tiles = Make2D(TileColumns, TileRows, FilterMode.Point, false);
        }
        shR = Make3D();
        shG = Make3D();
        shB = Make3D();
        cmd = new CommandBuffer { name = "LedGiBars" };
    }

    private void Release()
    {
        DestroyObject(colors);
        colors = null;
        colorData = Array.Empty<Color>();
        DestroyObject(packed);
        packed = null;
        packedData = Array.Empty<Color>();
        DestroyTexture(ref video);
        DestroyTexture(ref down1);
        DestroyTexture(ref down2);
        DestroyTexture(ref down3);
        DestroyTexture(ref screenTiles);
        DestroyTexture(ref tiles);
        DestroyTexture(ref shR);
        DestroyTexture(ref shG);
        DestroyTexture(ref shB);
        if (cmd != null)
        {
            cmd.Release();
            cmd = null;
        }
    }

    private static void DestroyTexture(ref RenderTexture rt)
    {
        if (rt == null)
            return;
        rt.Release();
        DestroyObject(rt);
        rt = null;
    }

    private static new void DestroyObject(UnityEngine.Object o)
    {
        if (o == null)
            return;
        if (Application.isPlaying)
            Destroy(o);
        else
            DestroyImmediate(o);
    }

    private static RenderTexture Make2D(int width, int height, FilterMode filter, bool randomWrite)
    {
        var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            enableRandomWrite = randomWrite,
            useMipMap = false,
            filterMode = filter,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }

    private RenderTexture Make3D()
    {
        var rt = new RenderTexture(VoxelResolution.x, VoxelResolution.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D,
            volumeDepth = VoxelResolution.z,
            enableRandomWrite = true,
            useMipMap = false,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }
}
