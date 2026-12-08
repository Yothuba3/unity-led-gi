using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Multi-panel version of the LED panel GI sample. Each panel image is area-averaged into tile colors, packed into one
/// texture, multiplied by baked weights and written to an L1 spherical harmonics volume. Receivers only read the volume, whatever the panel count.
/// </summary>
[ExecuteAlways]
public sealed class LedGiStage : MonoBehaviour
{
    public const int VideoWidth = 1920;
    public const int VideoHeight = 1080;

    /// <summary>One LED panel, placed by the corner at UV (0,0) and the edges along U and V.</summary>
    [Serializable]
    public sealed class Panel
    {
        [Tooltip("Corner of the panel at UV (0,0) (world space).")]
        public Vector3 origin;
        [Tooltip("Edge of the panel along U (world space, length = panel width in meters).")]
        public Vector3 axisX;
        [Tooltip("Edge of the panel along V (world space, length = panel height in meters).")]
        public Vector3 axisY;
        [Tooltip("Emitting direction of the panel.")]
        public Vector3 normal;
        [Tooltip("Renderer that shows the panel image. Also used to detect that the panel has been moved since the bake.")]
        public Renderer renderer;
        [Tooltip("Brightness of this panel's image (0 to 1, for checking one panel at a time).")]
        [HideInInspector, Range(0f, 1f)] public float brightness = 1f;
        [Tooltip("Objects block this panel's light (on surfaces and in the fog). Costs one volume and one shadow map. Off: no shadow map, and the panel shares one volume with every other panel without shadows, so it adds no cost per frame beyond its tiles. Its light is still cut off behind it.")]
        [HideInInspector] public bool castShadows = true;
    }

    [Tooltip("Compute shader that generates the test pattern, the tile averages and the irradiance volume.")]
    public ComputeShader compute;
    [Tooltip("Baked transfer weights (x: tile index, y: voxel index). Must match the volume resolution and the tile counts.")]
    public Texture2D weights;
    [Tooltip("Number of voxels packed into one row of the weights texture.")]
    [Min(1)] public int weightColumns = 16;

    [Tooltip("Minimum corner of the irradiance volume (world space).")]
    public Vector3 volumeMin;
    [Tooltip("Size of the irradiance volume (world space, meters).")]
    public Vector3 volumeSize;
    [Tooltip("Number of voxels along each axis. Changing it requires re-baking the weights.")]
    public Vector3Int volumeResolution;

    [Tooltip("LED panels. Each is placed by the corner at UV (0,0) and the edges along U and V.")]
    public List<Panel> panels = new List<Panel>();
    [Tooltip("Tiles per panel along U. Changing it requires re-baking the weights.")]
    [Min(1)] public int tilesX = 16;
    [Tooltip("Tiles per panel along V. Changing it requires re-baking the weights.")]
    [Min(1)] public int tilesY = 9;

    [Tooltip("Test pattern shown on the panels (one image split across all panels).")]
    public int patternMode = 5;
    [Tooltip("Time fed to the test pattern. Driven by the game time in play mode when Animate is on.")]
    public float patternTime;
    [Tooltip("Advance Pattern Time automatically in play mode.")]
    public bool animate = true;

    [Tooltip("Brightness of the LED light on receivers.")]
    [Min(0f)] public float intensity = 3f;
    [Tooltip("Offset along the surface normal when sampling the volume (in voxels). Reduces light leaking through thin walls.")]
    [Min(0f)] public float normalBias = 0.3f;
    [Tooltip("Read the light volume with a smooth (cubic) filter instead of a linear one. Hides the cell-shaped creases next to LED bars. Costs 8 reads instead of 1 per volume.")]
    public bool smoothVolume = true;
    [Tooltip("How surfaces evaluate the LED light (the fog is not affected).\n\n7: Per-Panel Volumes + Screen-Space Shadow Mask. Each volume is read and multiplied by that panel's visible fraction from a low-resolution mask (only the first three panels that cast shadows are shadowed).\n8: Merged Volume + Screen-Space Shadow Ratio. One merged volume (LED bars included) is read and multiplied by a low-resolution ratio of shadowed to unshadowed light (every panel that casts shadows is shadowed).\n\nThe other modes this sample used to have are kept as a memo in Legacy/LedGiLegacyModes.hlsl.")]
    public int debugMode = 7;

    [Tooltip("Always on (kept for old scenes). Whether a panel has its own volume and shadow map is set per panel: see Panel.castShadows.")]
    [HideInInspector] public bool shadowed = true;
    [Tooltip("Render the shadow maps every update. Turn off for static scenes after the first update, or to measure the cost without shadows.")]
    public bool renderShadowMaps = true;
    [Tooltip("Also draw skinned meshes into the shadow maps.")]
    public bool skinnedCasters;
    [Tooltip("Resolution of each panel's shadow map.")]
    public int shadowResolution = 2048;
    [Tooltip("Field of view of each panel's shadow map (degrees).")]
    [Range(60f, 175f)] public float shadowFov = 150f;
    [Tooltip("How far behind the panel its shadow map is drawn from (meters).\n\n0: from the center of the panel. The shadow of an object close to the panel spreads out sharply.\nLarger: the shadows spread less, towards parallel light. Whatever is behind the panel is still left out.")]
    [Min(0f)] public float shadowPullBack;
    [Tooltip("Size of the light used for the penumbra width (meters).")]
    [Min(0f)] public float lightSize = 3.5f;
    [Tooltip("Depth bias of the shadow test (meters).")]
    [Min(0f)] public float shadowBias = 0.03f;
    [Tooltip("Offset along the receiver normal before the shadow test (meters).")]
    [Min(0f)] public float shadowNormalOffset = 0.04f;
    [Tooltip("Flip the shadow map vertically (platform dependent; set by the sample scripts).")]
    public bool shadowFlipY;
    [Tooltip("Samples used to find the average blocker distance.")]
    [Range(1, 32)] public int searchTaps = 12;
    [Tooltip("Samples used to filter the shadow.")]
    [Range(1, 64)] public int filterTaps = 16;
    [Tooltip("Panels darker than this at the receiver skip the shadow test.")]
    [Min(0f)] public float shadowSkipThreshold;
    [Tooltip("Render the screen-space shadow mask automatically for every camera while Receiver Mode is the shadow mask mode.")]
    public bool autoShadowMask = true;
    [Tooltip("Resolution divisor of the screen-space shadow mask.")]
    [Range(1, 4)] public int shadowMaskDownscale = 2;
    [Tooltip("Blur rounds applied to the screen-space shadow mask. Each round doubles the reach, so the grain of the shadow sampling is smoothed out; shadow edges get a little softer.")]
    [Range(1, 3)] public int shadowMaskBlurRounds = 2;
    [Tooltip("Flip the automatically rendered screen-space passes (shadow mask and fog) vertically (platform dependent).")]
    public bool shadowMaskFlipY;

    [Tooltip("Add the LED light fog automatically to every camera. Needs Per-Panel Volumes.")]
    public bool fog;
    [Tooltip("Size of the camera-aligned grid (froxels) the fog is computed on: cells across, cells down, slices in depth. The cost of the fog depends on this, not on the screen resolution.")]
    public Vector3Int fogFroxelResolution = new Vector3Int(160, 90, 96);
    [Tooltip("Fog density (per meter).")]
    [Min(0f)] public float fogDensity = 0.04f;
    [Tooltip("The fog also dims the light on its way from a panel to the fog (by the distance to the panel), so each part of the fog is lit mostly by the panels near it. Off: a panel lights the fog at any distance as if the air were clear. Surfaces and the LED bars are not affected.")]
    public bool fogAttenuatesLight = true;
    [Tooltip("Maximum distance covered inside the volume, measured from where the view enters it (meters). The distance from the camera to the volume does not count.")]
    [Min(0.1f)] public float fogMaxDistance = 40f;
    [Tooltip("The point and spot lights of the scene light the fog too (at most 128 of them). They cast no shadows in the fog: their light passes through objects. Directional lights are not included.")]
    public bool fogRegularLights = true;
    [Tooltip("Brightness of the point and spot lights in the fog. 1 matches the light they give to surfaces.")]
    [Min(0f)] public float fogRegularLightIntensity = 1f;
    [Tooltip("Draw the beam of each spot light as a cone and compute its light per screen pixel, so the beam has a clean edge. The cost depends on how much of the screen the beams cover, not on the number of lights. Off: the spot lights go through the fog grid like the point lights (soft, stepped edges).")]
    public bool fogSharpSpotBeams = true;
    [Tooltip("The beams show the shadows of the scene: objects cut dark shafts into them. Only how much of each view ray is lit is counted, at reduced resolution, and multiplied onto the beam. Uses the shadow maps URP draws for the lights, so the light needs shadows enabled and must lie within the shadow distance of the URP asset.")]
    public bool fogBeamShadows = true;
    [Tooltip("Resolution divisor of the pass that counts the lit part of each view ray. 2 is a good default; 4 is cheaper but thin shadows get blocky; 1 is as sharp as the screen.")]
    [Range(1, 4)] public int fogBeamShadowDownscale = 2;
    [Tooltip("The beams show the cookie (gobo) of their light. The cookie is added up along every line of the image once, into a table; a pixel then reads the table 7 times, whatever the light or the camera do. The cookie counts as a grayscale image here. At most 8 different cookies.")]
    public bool fogBeamCookies = true;
    [Tooltip("For comparisons only: draw the beams with a plain ray march of this many steps (shadow map and cookie read at every step) instead. 0: off.")]
    [Range(0, 128)] public int fogBeamReferenceSteps;

    [Tooltip("Scene view gizmos for the volume, the panels and the shadow maps.")]
    public LedGiGizmoSettings gizmos = new LedGiGizmoSettings();

    private sealed class PanelTargets
    {
        public RenderTexture video;
        public RenderTexture down1;
        public RenderTexture down2;
        public RenderTexture down3;
    }

    private readonly List<PanelTargets> targets = new List<PanelTargets>();
    private RenderTexture tiles;
    private RenderTexture shR;
    private RenderTexture shG;
    private RenderTexture shB;
    private RenderTexture mergedR;  // experiment (receiver mode 8): all panels and the bars in one volume
    private RenderTexture mergedG;
    private RenderTexture mergedB;
    private bool mergedHasBars;
    private CommandBuffer cmd;
    private MaterialPropertyBlock block;
    private RenderTexture shadowMaps;
    private RenderTexture fogDepth;
    private RenderTexture froxelScatter;    // froxel fog: scattered light and extinction per cell
    private RenderTexture froxelIntegrated; // froxel fog: accumulated along the view direction
    private Vector4 froxelParams;
    private const float FroxelExponent = 1.5f; // slice distribution: thinner slices near the camera
    // pass indices of Hidden/LedGi/Fog
    private const int BlurPass = 0;
    private const int MaskPass = 1;
    private const int RatioPass = 2;
    public const int FroxelCompositePass = 3;
    public const int SpotBeamPass = 4;
    public const int BeamRatioPass = 5;
    public const int BeamRatioResolvePass = 6;
    private RenderTexture maskDepth;
    private RenderTexture maskA;
    private RenderTexture maskB;
    private Material depthMaterial;
    private Material fogMaterial;
    private readonly Matrix4x4[] shadowVP = new Matrix4x4[MaxPanels];
    private readonly Vector4[] panelPlanes = new Vector4[MaxPanels];
    private readonly Vector4[] fogPanelOrigins = new Vector4[MaxPanels];
    private readonly Vector4[] fogPanelAxesX = new Vector4[MaxPanels];
    private readonly Vector4[] fogPanelAxesY = new Vector4[MaxPanels];
    public const int MaxFogLights = 128; // FOG_MAX_LIGHTS in LedGi.compute
    private readonly Vector4[] fogLightPositions = new Vector4[MaxFogLights];
    private readonly Vector4[] fogLightColors = new Vector4[MaxFogLights];
    private readonly Vector4[] fogLightDirections = new Vector4[MaxFogLights];
    private readonly LedGiBeams beams = new LedGiBeams(); // spot lights drawn as cones
    private readonly Texture[] beamCookies = new Texture[MaxFogLights];
    private readonly Dictionary<Texture, RenderTexture> beamTables = new Dictionary<Texture, RenderTexture>(); // per cookie image
    private readonly List<Texture> deadCookies = new List<Texture>();
    private const int MaxBeamTables = 8;
    // size of a cookie table: places along a line, offsets of a line from the center, directions of a line (0 .. pi, both ends)
    private const int BeamTablePlaces = 128, BeamTableOffsets = 128, BeamTableDirections = 257;
    private Light[] sceneLights = Array.Empty<Light>();
    private float sceneLightsTime = float.MinValue;
    public const int MaxPanels = 16; // LEDGI_MAX_PANELS in LedGiLighting.hlsl, FOG_MAX_PANELS in LedGi.compute
    // Volume slots. Each panel that casts shadows has a slot of its own (a volume and a shadow map). Every other panel
    // is summed into the one slot after them, without a shadow map. slotOrder lists the panels slot by slot (the entries).
    // The light of a shared panel is cut off behind it in two steps, since one volume cannot hold a cut per panel:
    // the volume update leaves the panel out of every voxel behind it except one layer right behind its rectangle, and
    // the receivers darken the shared volume in the thin band behind the rectangle where voxel interpolation still leaks.
    private readonly int[] slotOrder = new int[MaxPanels];
    private readonly Vector4[] panelSlots = new Vector4[MaxPanels]; // x: slot of each panel
    private readonly Vector4[] slotRanges = new Vector4[MaxPanels]; // x: first entry of each slot, y: one past its last
    private int shadowSlots;
    private int volumeSlots = 1;
    private int slotSignature = -1;
    private static readonly int[] scratchOrder = new int[MaxPanels];
    private static readonly Vector4[] scratchSlots = new Vector4[MaxPanels];
    private static readonly Vector4[] scratchRanges = new Vector4[MaxPanels];
    private readonly Vector4[] updatePlanes = new Vector4[MaxPanels];  // per panel: plane (volume update)
    private readonly Vector4[] updateOrigins = new Vector4[MaxPanels]; // per panel: corner at UV (0,0)
    private readonly Vector4[] updateAxesX = new Vector4[MaxPanels];   // per panel. xyz: direction of the edge along U, w: its length
    private readonly Vector4[] updateAxesY = new Vector4[MaxPanels];
    private readonly Vector4[] flatPlanes = new Vector4[MaxPanels];    // per shared panel: plane
    private readonly Vector4[] flatOrigins = new Vector4[MaxPanels];   // xyz: corner at UV (0,0), w: depth of the band behind the panel (m)
    private readonly Vector4[] flatAxesX = new Vector4[MaxPanels];     // xyz: direction of the edge along U, w: its length
    private readonly Vector4[] flatAxesY = new Vector4[MaxPanels];
    private int flatCount;
    private float flatMargin;
    private readonly List<Renderer> casters = new List<Renderer>();
    private readonly Vector3[] frustumCorners = new Vector3[4];

    /// <summary>
    /// Set to false while a script renders the shadow mask and the fog by itself
    /// (RenderShadowMask / RenderFog), so the automatic per-camera passes do not run twice.
    /// </summary>
    public static bool AutoCameraPasses = true;

    // Screen-space targets rendered automatically, one set per camera (the game view and the scene view differ in size).
    private sealed class CameraTargets
    {
        public RenderTexture maskDepth;
        public RenderTexture maskA;
        public RenderTexture maskB;
        public RenderTexture fogDepth;
        public RenderTexture froxelScatter;
        public RenderTexture froxelIntegrated;
    }

    private readonly Dictionary<Camera, CameraTargets> cameraTargets = new Dictionary<Camera, CameraTargets>();
    private readonly List<Camera> deadCameras = new List<Camera>();
    private LedGiFogCompositePass fogPass;

    private int PanelSlots => volumeSlots;
    /// <summary>Number of panels that cast shadows (each has a volume and a shadow map of its own).</summary>
    public int ShadowSlots => shadowSlots;

    /// <summary>Number of volumes the current panels need: one per panel that casts shadows, plus one shared by all the others.</summary>
    public int CountVolumeSlots()
    {
        return BuildSlots(scratchOrder, scratchSlots, scratchRanges, out _);
    }

    // Changes whenever the slots have to be assigned again: a panel added, removed, moved or switched between casting and not.
    private int SlotSignature()
    {
        int hash = panels.Count;
        for (int i = 0; i < panels.Count && i < MaxPanels; i++)
        {
            Panel p = panels[i];
            hash = unchecked(hash * 31 + (p.castShadows ? 1 : 0));
            hash = unchecked(hash * 31 + p.origin.GetHashCode());
            hash = unchecked(hash * 31 + p.normal.GetHashCode());
        }
        return hash;
    }

    private int BuildSlots(int[] order, Vector4[] slotOf, Vector4[] ranges, out int shadowCount)
    {
        int count = Mathf.Min(panels.Count, MaxPanels);
        int slots = 0, entries = 0;
        for (int i = 0; i < count; i++)
        {
            if (!panels[i].castShadows)
                continue;
            slotOf[i] = new Vector4(slots, 0f, 0f, 0f);
            ranges[slots++] = new Vector4(entries, entries + 1, 0f, 0f);
            order[entries++] = i;
        }
        shadowCount = slots;
        int firstShared = entries;
        for (int i = 0; i < count; i++)
        {
            if (panels[i].castShadows)
                continue;
            slotOf[i] = new Vector4(slots, 0f, 0f, 0f);
            order[entries++] = i;
        }
        if (entries > firstShared)
            ranges[slots++] = new Vector4(firstShared, entries, 0f, 0f);
        for (int i = slots; i < MaxPanels; i++)
            ranges[i] = Vector4.zero;
        return Mathf.Max(slots, 1);
    }

    private void AssignSlots()
    {
        volumeSlots = BuildSlots(slotOrder, panelSlots, slotRanges, out shadowSlots);
        slotSignature = SlotSignature();
    }

    // Size of one voxel measured along a direction (m).
    private float CellExtent(Vector3 n)
    {
        Vector3 cell = new Vector3(volumeSize.x / volumeResolution.x, volumeSize.y / volumeResolution.y, volumeSize.z / volumeResolution.z);
        return Mathf.Abs(n.x) * cell.x + Mathf.Abs(n.y) * cell.y + Mathf.Abs(n.z) * cell.z;
    }

    // The planes and the rectangles used to cut the light of the shared panels off behind them.
    private void UpdateFlatPanels()
    {
        int count = Mathf.Min(panels.Count, MaxPanels);
        flatCount = 0;
        flatMargin = Mathf.Max(volumeSize.x / volumeResolution.x, volumeSize.y / volumeResolution.y, volumeSize.z / volumeResolution.z);
        for (int i = 0; i < MaxPanels; i++)
        {
            updatePlanes[i] = Vector4.zero;
            if (i < count)
                panelSlots[i].y = 0f;
        }
        for (int i = 0; i < count; i++)
        {
            Panel p = panels[i];
            if (p.castShadows)
                continue;
            Vector3 n = p.normal.normalized;
            float extent = CellExtent(n);
            var plane = new Vector4(n.x, n.y, n.z, -Vector3.Dot(n, p.origin));
            updatePlanes[i] = plane;
            panelSlots[i].y = extent; // the volume update keeps the voxels up to this far behind the panel
            Vector3 dirX = p.axisX.normalized, dirY = p.axisY.normalized;
            updateOrigins[i] = p.origin;
            updateAxesX[i] = new Vector4(dirX.x, dirX.y, dirX.z, p.axisX.magnitude);
            updateAxesY[i] = new Vector4(dirY.x, dirY.y, dirY.z, p.axisY.magnitude);
            flatPlanes[flatCount] = plane;
            flatOrigins[flatCount] = new Vector4(p.origin.x, p.origin.y, p.origin.z, extent * 2f);
            flatAxesX[flatCount] = new Vector4(dirX.x, dirX.y, dirX.z, p.axisX.magnitude);
            flatAxesY[flatCount] = new Vector4(dirY.x, dirY.y, dirY.z, p.axisY.magnitude);
            flatCount++;
        }
    }
    private int kPattern;
    private int kDownsample;
    private int kTileAverage;
    private int kVolumeUpdate;
    private int kVolumeMerge;
    private int kFogInject;
    private int kFogIntegrate;
    private int kBeamLineTable;

    public RenderTexture Tiles => tiles;
    public RenderTexture ShadowMaps => shadowMaps;
    public int VolumeSlots => PanelSlots;

    /// <summary>Releases and re-creates all GPU resources. Call after changing the resolution, the tile counts, the panels or the shadow settings.</summary>
    public void Rebuild()
    {
        Release();
        Allocate();
        UpdateNow();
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
        if (Ready && (gizmos.tileColors || wantVoxels))
            gizmoReadback.Request(tiles, shR, shG, shB, volumeResolution, PanelSlots, wantVoxels);
        LedGiGizmos.DrawVolume(volumeMin, volumeSize, volumeResolution, gizmos, Ready ? gizmoReadback.Voxels : null, intensity);
        for (int i = 0; i < panels.Count; i++)
        {
            Panel p = panels[i];
            LedGiGizmos.DrawPanel(p.origin, p.axisX, p.axisY, p.normal, tilesX, tilesY, gizmos,
                Ready ? gizmoReadback.Tiles : null, gizmoReadback.TilesWidth, i * tilesX, "Panel " + i);
            if (gizmos.shadowFrustum && p.castShadows)
                LedGiGizmos.DrawShadowFrustum(p.origin, p.axisX, p.axisY, p.normal, shadowFov, 3f, Mathf.Max(shadowPullBack, 0f));
        }
    }
#endif

    public bool Ready => compute != null && weights != null && tiles != null && targets.Count == panels.Count && panels.Count <= MaxPanels && WeightsMatch;
    public int TileCount => tilesX * tilesY * panels.Count;
    /// <summary>False when the panels, the tile counts or the volume resolution changed since the bake.</summary>
    public bool WeightsMatch
    {
        get
        {
            int columns = Mathf.Max(weightColumns, 1);
            int voxels = volumeResolution.x * volumeResolution.y * volumeResolution.z;
            return weights != null && weights.width == TileCount * columns && weights.height == (voxels + columns - 1) / columns;
        }
    }

    private void OnEnable()
    {
        Normalize();
        Allocate();
        UpdateNow();
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        Release();
#if UNITY_EDITOR
        gizmoReadback.Clear();
#endif
    }

    private void Update()
    {
        if (animate && Application.isPlaying)
            patternTime = Time.time;
        UpdateNow();
    }

    // Only receiver modes 7 and 8 are left, and both need per-panel volumes.
    // Also keeps every value in its valid range, whichever way it was set (inspector, debug inspector, script, hand-edited scene).
    private void Normalize()
    {
        shadowed = true;
        if (debugMode != 8)
            debugMode = 7;

        weightColumns = Mathf.Max(weightColumns, 1);
        volumeMin = LedGiLimits.Finite(volumeMin);
        volumeSize = LedGiLimits.Size(volumeSize);
        volumeResolution = LedGiLimits.Resolution(volumeResolution);
        tilesX = Mathf.Clamp(tilesX, 1, LedGiLimits.MaxTiles);
        tilesY = Mathf.Clamp(tilesY, 1, LedGiLimits.MaxTiles);

        patternMode = Mathf.Clamp(patternMode, 0, 6);
        patternTime = LedGiLimits.Finite(patternTime, 0f);
        foreach (Panel panel in panels)
        {
            if (panel != null)
                panel.brightness = Mathf.Clamp01(LedGiLimits.Finite(panel.brightness, 1f));
        }
        intensity = LedGiLimits.AtLeast(intensity, 0f, 0f);
        normalBias = LedGiLimits.AtLeast(normalBias, 0f, 0f);

        shadowResolution = Mathf.Clamp(Mathf.ClosestPowerOfTwo(Mathf.Max(shadowResolution, 1)), 512, 4096);
        shadowFov = Mathf.Clamp(LedGiLimits.Finite(shadowFov, 150f), 60f, 175f);
        shadowPullBack = LedGiLimits.AtLeast(shadowPullBack, 0f, 0f);
        lightSize = LedGiLimits.AtLeast(lightSize, 0f, 0f);
        shadowBias = LedGiLimits.AtLeast(shadowBias, 0f, 0f);
        shadowNormalOffset = LedGiLimits.AtLeast(shadowNormalOffset, 0f, 0f);
        searchTaps = Mathf.Clamp(searchTaps, 1, 32);
        filterTaps = Mathf.Clamp(filterTaps, 1, 64);
        shadowSkipThreshold = LedGiLimits.AtLeast(shadowSkipThreshold, 0f, 0f);
        shadowMaskDownscale = Mathf.Clamp(shadowMaskDownscale, 1, 4);
        shadowMaskBlurRounds = Mathf.Clamp(shadowMaskBlurRounds, 1, 3);

        fogFroxelResolution = LedGiLimits.Clamp(fogFroxelResolution, 8, 512);
        fogDensity = LedGiLimits.AtLeast(fogDensity, 0f, 0f);
        fogMaxDistance = LedGiLimits.AtLeast(fogMaxDistance, 0.1f, 40f);
        fogRegularLightIntensity = LedGiLimits.AtLeast(fogRegularLightIntensity, 0f, 1f);
        fogBeamShadowDownscale = Mathf.Clamp(fogBeamShadowDownscale, 1, 4);
        fogBeamReferenceSteps = Mathf.Clamp(fogBeamReferenceSteps, 0, 128);
    }

    private void OnValidate()
    {
        Normalize();
    }

    /// <summary>
    /// Renders the screen-space shadow mask (Receiver Mode 7) and marches the fog for the camera that is about to render.
    /// Both only need the scene depth, so they run before the camera; the fog is added to the camera color by a render pass.
    /// </summary>
    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (!AutoCameraPasses || !Ready || shadowMaps == null)
            return;
        if (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView)
            return;
        // Needed without shadows too: in mode 8 the mask is also what cuts each panel's light behind the panel.
        bool wantMask = autoShadowMask && (debugMode == 7 || debugMode == 8);
        bool wantFog = fog;
        int width = cam.pixelWidth, height = cam.pixelHeight;
        if ((!wantMask && !wantFog) || width < 8 || height < 8)
            return;

        if (!cameraTargets.TryGetValue(cam, out CameraTargets own))
        {
            PurgeCameraTargets(false);
            own = new CameraTargets();
            cameraTargets.Add(cam, own);
        }
        // AppendShadowMask / AppendFogFroxels work on the mask* / fog* / froxel* fields, so swap this camera's set in and out.
        RenderTexture keepMaskDepth = maskDepth, keepMaskA = maskA, keepMaskB = maskB;
        RenderTexture keepFogDepth = fogDepth;
        maskDepth = own.maskDepth;
        maskA = own.maskA;
        maskB = own.maskB;
        fogDepth = own.fogDepth;
        RenderTexture keepFroxelScatter = froxelScatter, keepFroxelIntegrated = froxelIntegrated;
        froxelScatter = own.froxelScatter;
        froxelIntegrated = own.froxelIntegrated;

        cmd.Clear();
        if (wantMask)
            AppendShadowMask(cmd, cam, width, height, Mathf.Max(shadowMaskDownscale, 1), true, shadowMaskFlipY);
        RenderTexture compositeDepth = null;
        if (wantFog)
        {
            // The shadow mask has just drawn the same depth, so the fog does not draw it again.
            compositeDepth = wantMask ? maskDepth : null;
            wantFog = AppendFogFroxels(cmd, cam, width, height, ref compositeDepth, shadowMaskFlipY, fogSharpSpotBeams);
        }
        Graphics.ExecuteCommandBuffer(cmd);

        if (wantFog)
        {
            if (fogPass == null)
                fogPass = new LedGiFogCompositePass();
            fogPass.Setup(fogMaterial, froxelIntegrated, froxelParams, compositeDepth);
            float density = Mathf.Max(fogDensity, 0f);
            GroupBeams();
            beams.parameters = new Vector4(density, fogAttenuatesLight ? density : 0f, 0.25f * Mathf.Max(fogRegularLightIntensity, 0f), 0f);
            beams.tableSize = new Vector4(BeamTablePlaces, BeamTableOffsets, BeamTableDirections, 0f);
            beams.castShadows = fogBeamShadows;
            beams.shadowDownscale = fogBeamShadowDownscale;
            beams.referenceSteps = Mathf.Clamp(fogBeamReferenceSteps, 0, 256);
            fogPass.SetupBeams(beams);
            cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(fogPass);
        }
        own.froxelScatter = froxelScatter;
        own.froxelIntegrated = froxelIntegrated;
        froxelScatter = keepFroxelScatter;
        froxelIntegrated = keepFroxelIntegrated;

        own.maskDepth = maskDepth;
        own.maskA = maskA;
        own.maskB = maskB;
        own.fogDepth = fogDepth;
        maskDepth = keepMaskDepth;
        maskA = keepMaskA;
        maskB = keepMaskB;
        fogDepth = keepFogDepth;
    }

    private void PurgeCameraTargets(bool all)
    {
        deadCameras.Clear();
        foreach (KeyValuePair<Camera, CameraTargets> pair in cameraTargets)
        {
            if (!all && pair.Key != null)
                continue;
            CameraTargets t = pair.Value;
            Destroy(ref t.maskDepth);
            Destroy(ref t.maskA);
            Destroy(ref t.maskB);
            Destroy(ref t.fogDepth);
            Destroy(ref t.froxelScatter);
            Destroy(ref t.froxelIntegrated);
            deadCameras.Add(pair.Key);
        }
        if (all)
            cameraTargets.Clear();
        else
            foreach (Camera c in deadCameras)
                cameraTargets.Remove(c);
    }

    /// <summary>True when every panel's stored layout matches the transform of its renderer (a unit quad).</summary>
    public bool PanelsMatchRenderers()
    {
        foreach (Panel panel in panels)
        {
            if (panel.renderer == null)
                continue;
            PanelFromQuad(panel.renderer.transform, out Vector3 origin, out Vector3 axisX, out Vector3 axisY, out Vector3 normal);
            if ((origin - panel.origin).sqrMagnitude > 1e-6f || (axisX - panel.axisX).sqrMagnitude > 1e-6f
                || (axisY - panel.axisY).sqrMagnitude > 1e-6f || (normal - panel.normal.normalized).sqrMagnitude > 1e-6f)
                return false;
        }
        return true;
    }

    /// <summary>Copies each panel's layout from the transform of its renderer. The weights must be re-baked afterwards.</summary>
    public void SyncPanelsFromRenderers()
    {
        foreach (Panel panel in panels)
        {
            if (panel.renderer != null)
                PanelFromQuad(panel.renderer.transform, out panel.origin, out panel.axisX, out panel.axisY, out panel.normal);
        }
    }

    // A panel renderer is a unit quad: it spans right x up, is centred on the transform and emits towards -forward.
    private static void PanelFromQuad(Transform t, out Vector3 origin, out Vector3 axisX, out Vector3 axisY, out Vector3 normal)
    {
        Vector3 scale = t.lossyScale;
        axisX = t.right * scale.x;
        axisY = t.up * scale.y;
        normal = -t.forward;
        origin = t.position - axisX * 0.5f - axisY * 0.5f;
    }

    /// <summary>Runs everything from the test image to the volume update right now.</summary>
    public void UpdateNow()
    {
        // A panel was switched between casting and not casting shadows (or added, or removed): the slots changed.
        if (tiles != null && slotSignature != SlotSignature())
            Allocate();
        if (!Ready)
            return;
        if (debugMode != 8)
            debugMode = 7;
        cmd.Clear();
        AppendPattern(cmd);
        AppendUpdate(cmd, true, true);
        AppendShadowMaps(cmd);
        Graphics.ExecuteCommandBuffer(cmd);
        SetGlobals();
    }

    /// <summary>Brightness of one panel's image (0 to 1).</summary>
    public float GetPanelGain(int panel)
    {
        return panel >= 0 && panel < panels.Count ? panels[panel].brightness : 1f;
    }

    public void SetPanelGain(int panel, float gain)
    {
        if (panel >= 0 && panel < panels.Count)
            panels[panel].brightness = Mathf.Clamp01(gain);
    }

    /// <summary>Brightness of panels 0 to 3 as one value (kept for scripts written before the brightness moved into the panels).</summary>
    public Vector4 panelGain
    {
        get => new Vector4(GetPanelGain(0), GetPanelGain(1), GetPanelGain(2), GetPanelGain(3));
        set
        {
            for (int i = 0; i < 4; i++)
                SetPanelGain(i, value[i]);
        }
    }

    /// <summary>Copies the brightness of every panel into gains (resized when needed) and returns it.</summary>
    public float[] GetPanelGains(float[] gains = null)
    {
        if (gains == null || gains.Length != panels.Count)
            gains = new float[panels.Count];
        for (int i = 0; i < gains.Length; i++)
            gains[i] = panels[i].brightness;
        return gains;
    }

    public void SetPanelGains(float[] gains)
    {
        for (int i = 0; gains != null && i < gains.Length; i++)
            SetPanelGain(i, gains[i]);
    }

    public void SetAllPanelGains(float gain)
    {
        for (int i = 0; i < panels.Count; i++)
            SetPanelGain(i, gain);
    }

    /// <summary>Generates the test image (in production each panel image comes here).</summary>
    public void AppendPattern(CommandBuffer c)
    {
        for (int i = 0; i < targets.Count; i++)
        {
            c.SetComputeIntParam(compute, "_PatternMode", patternMode);
            c.SetComputeFloatParam(compute, "_PatternTime", patternTime);
            c.SetComputeVectorParam(compute, "_PatternPixel", new Vector4(960f, 400f, 0.05f, 0f));
            c.SetComputeVectorParam(compute, "_PatternUv", new Vector4(i, 1f / targets.Count, 1f - GetPanelGain(i), 0f));
            c.SetComputeTextureParam(compute, kPattern, "_Dst", targets[i].video);
            c.DispatchCompute(compute, kPattern, Groups(VideoWidth, 8), Groups(VideoHeight, 8), 1);
        }
    }

    /// <summary>Per-frame update. The downsample (area average) and the volume update can be appended separately.</summary>
    public void AppendUpdate(CommandBuffer c, bool downsample, bool volume)
    {
        if (downsample)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                PanelTargets t = targets[i];
                AppendDownsample(c, t.video, t.down1);
                AppendDownsample(c, t.down1, t.down2);
                AppendDownsample(c, t.down2, t.down3);
                c.SetComputeIntParam(compute, "_TileBlock", t.down3.width / tilesX);
                c.SetComputeIntParam(compute, "_TileOffsetX", i * tilesX);
                c.SetComputeTextureParam(compute, kTileAverage, "_Src", t.down3);
                c.SetComputeTextureParam(compute, kTileAverage, "_Dst", tiles);
                c.DispatchCompute(compute, kTileAverage, Groups(tilesX, 8), Groups(tilesY, 8), 1);
            }
        }

        if (volume)
        {
            c.SetComputeIntParam(compute, "_VolSizeX", volumeResolution.x);
            c.SetComputeIntParam(compute, "_VolSizeY", volumeResolution.y);
            c.SetComputeIntParam(compute, "_VolSizeZ", volumeResolution.z);
            c.SetComputeIntParam(compute, "_TileCountX", tilesX * panels.Count);
            c.SetComputeIntParam(compute, "_TileCountY", tilesY);
            c.SetComputeIntParam(compute, "_WeightColumns", Mathf.Max(weightColumns, 1));
            c.SetComputeIntParam(compute, "_PanelAtlas", volumeSlots);
            c.SetComputeIntParam(compute, "_PanelCount", panels.Count);
            UpdateFlatPanels();
            c.SetComputeVectorArrayParam(compute, "_PanelSlots", panelSlots);
            c.SetComputeVectorArrayParam(compute, "_PanelPlanes", updatePlanes);
            c.SetComputeVectorParam(compute, "_UpdateVolMin", volumeMin);
            c.SetComputeVectorArrayParam(compute, "_PanelOrigins", updateOrigins);
            c.SetComputeVectorArrayParam(compute, "_PanelAxesX", updateAxesX);
            c.SetComputeVectorArrayParam(compute, "_PanelAxesY", updateAxesY);
            c.SetComputeVectorParam(compute, "_UpdateVolCell", new Vector4(volumeSize.x / volumeResolution.x, volumeSize.y / volumeResolution.y, volumeSize.z / volumeResolution.z, flatMargin));
            c.SetComputeFloatParam(compute, "_LedIntensity", intensity);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_Weights", weights);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_Tiles", tiles);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_ShR", shR);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_ShG", shG);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_ShB", shB);
            c.DispatchCompute(compute, kVolumeUpdate, Groups(volumeResolution.x * PanelSlots, 4), Groups(volumeResolution.y, 4),
                Groups(volumeResolution.z, 4));
            AppendMerge(c);
        }
    }

    // Experiment (receiver mode 8): one merged volume = every panel's volume + the bar volume, if one with the same
    // resolution is active. Receivers read only this one; the shadows come from the screen-space ratio.
    private void AppendMerge(CommandBuffer c)
    {
        mergedHasBars = false;
        if (debugMode != 8 || mergedR == null)
            return;
        Texture barR = Shader.GetGlobalTexture("_LedGiBarShR");
        Texture barG = Shader.GetGlobalTexture("_LedGiBarShG");
        Texture barB = Shader.GetGlobalTexture("_LedGiBarShB");
        var barVolume = barR as RenderTexture;
        mergedHasBars = Shader.GetGlobalVector("_LedGiBarParams").x > 0.5f && barVolume != null && barG != null && barB != null
            && barVolume.width == volumeResolution.x && barVolume.height == volumeResolution.y && barVolume.volumeDepth == volumeResolution.z
            && (Vector3)Shader.GetGlobalVector("_LedGiBarVolMin") == volumeMin;
        c.SetComputeIntParam(compute, "_MergeBars", mergedHasBars ? 1 : 0);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_AtlasR", shR);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_AtlasG", shG);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_AtlasB", shB);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_BarR", mergedHasBars ? barR : shR);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_BarG", mergedHasBars ? barG : shG);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_BarB", mergedHasBars ? barB : shB);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_ShR", mergedR);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_ShG", mergedG);
        c.SetComputeTextureParam(compute, kVolumeMerge, "_ShB", mergedB);
        c.DispatchCompute(compute, kVolumeMerge, Groups(volumeResolution.x, 4), Groups(volumeResolution.y, 4), Groups(volumeResolution.z, 4));
    }

    public void SetGlobals()
    {
        Shader.SetGlobalTexture("_LedGiShR", shR);
        Shader.SetGlobalTexture("_LedGiShG", shG);
        Shader.SetGlobalTexture("_LedGiShB", shB);
        Shader.SetGlobalTexture("_LedGiTiles", tiles);
        Shader.SetGlobalVector("_LedGiVolMin", volumeMin);
        Shader.SetGlobalVector("_LedGiVolInvSize",
            new Vector4(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z, 0f));
        Shader.SetGlobalVector("_LedGiParams", new Vector4(intensity, normalBias, debugMode, 0f));
        Shader.SetGlobalFloat("_LedGiVolumeSmooth", smoothVolume ? 1f : 0f);
        Shader.SetGlobalVector("_LedGiAtlasParams", new Vector4(PanelSlots, volumeResolution.x, shadowFlipY ? 1f : 0f, mergedHasBars ? 1f : 0f));
        if (mergedR != null)
        {
            Shader.SetGlobalTexture("_LedGiMergedShR", mergedR);
            Shader.SetGlobalTexture("_LedGiMergedShG", mergedG);
            Shader.SetGlobalTexture("_LedGiMergedShB", mergedB);
        }
        // Volumes of one panel: cut the light behind the panel's plane (voxel interpolation leaks about one voxel there).
        // Indexed by slot. The shared slot has no single plane: see UpdateFlatPanels.
        for (int i = 0; i < panelPlanes.Length; i++)
        {
            if (i < shadowSlots)
            {
                Panel panel = panels[slotOrder[i]];
                Vector3 n = panel.normal.normalized;
                panelPlanes[i] = new Vector4(n.x, n.y, n.z, -Vector3.Dot(n, panel.origin));
            }
            else
                panelPlanes[i] = Vector4.zero;
        }
        Shader.SetGlobalVectorArray("_LedGiPanelPlaneArray", panelPlanes);
        Shader.SetGlobalVector("_LedGiPanelClip", new Vector4(1f / 0.02f, shadowSlots, 0f, 0f));
        UpdateFlatPanels();
        Shader.SetGlobalVector("_LedGiFlatParams", new Vector4(flatCount, flatMargin, 0f, 0f));
        Shader.SetGlobalVectorArray("_LedGiFlatPlanes", flatPlanes);
        Shader.SetGlobalVectorArray("_LedGiFlatOrigins", flatOrigins);
        Shader.SetGlobalVectorArray("_LedGiFlatAxesX", flatAxesX);
        Shader.SetGlobalVectorArray("_LedGiFlatAxesY", flatAxesY);

        if (shadowMaps != null)
        {
            Shader.SetGlobalTexture("_LedGiShadowMaps", shadowMaps);
            Shader.SetGlobalMatrixArray("_LedGiPanelShadowVP", shadowVP);
            Shader.SetGlobalVector("_LedGiShadowTaps", new Vector4(searchTaps, filterTaps, shadowSkipThreshold, Mathf.Max(shadowPullBack, 0f)));
            Shader.SetGlobalVector("_LedGiShadowParams", new Vector4(lightSize,
                Mathf.Tan(shadowFov * 0.5f * Mathf.Deg2Rad), shadowBias, shadowNormalOffset));
        }

        if (block == null)
            block = new MaterialPropertyBlock();
        for (int i = 0; i < panels.Count && i < targets.Count; i++)
        {
            if (panels[i].renderer == null)
                continue;
            block.SetTexture("_LedGiVideo", targets[i].video);
            panels[i].renderer.SetPropertyBlock(block);
        }
    }

    private void CollectCasters(bool includePanels)
    {
        casters.Clear();
        foreach (MeshRenderer r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy)
                continue;
            bool isPanel = false;
            foreach (Panel panel in panels)
                isPanel |= panel.renderer == r;
            if (!isPanel || includePanels)
                casters.Add(r);
        }
        if (skinnedCasters)
        {
            foreach (SkinnedMeshRenderer r in FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None))
            {
                if (r.enabled && r.gameObject.activeInHierarchy)
                    casters.Add(r);
            }
        }
    }

    /// <summary>
    /// Draws the forward distance seen from the center of each panel, or from shadowPullBack meters behind it.
    /// Only needed on frames where the set moved.
    /// </summary>
    public void AppendShadowMaps(CommandBuffer c)
    {
        if (shadowSlots == 0 || shadowMaps == null || !renderShadowMaps)
            return;
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGi/Depth")) { hideFlags = HideFlags.HideAndDontSave };
        CollectCasters(false);
        // Far enough to cover the whole volume from any panel (the map stores linear distance, so the range is free).
        // With a pull-back the near plane stays just in front of the panel, so nothing behind the panel casts a shadow.
        float back = Mathf.Max(shadowPullBack, 0f);
        Matrix4x4 proj = Matrix4x4.Perspective(shadowFov, 1f, back + 0.05f, back + Mathf.Max(80f, volumeSize.magnitude * 1.5f));
        for (int i = 0; i < shadowSlots; i++)
        {
            Panel panel = panels[slotOrder[i]];
            Vector3 normal = panel.normal.normalized;
            Vector3 eye = panel.origin + panel.axisX * 0.5f + panel.axisY * 0.5f + normal * (0.01f - back);
            Matrix4x4 view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f))
                * Matrix4x4.TRS(eye, Quaternion.LookRotation(normal, panel.axisY.normalized), Vector3.one).inverse;
            shadowVP[i] = proj * view;
            c.SetRenderTarget(shadowMaps, 0, CubemapFace.Unknown, i);
            c.ClearRenderTarget(true, true, new Color(1e5f, 0f, 0f, 0f));
            c.SetViewProjectionMatrices(view, proj);
            foreach (Renderer r in casters)
                c.DrawRenderer(r, depthMaterial, 0, 0);
        }
    }

    public void RenderShadowMaps()
    {
        if (!Ready)
            return;
        cmd.Clear();
        AppendShadowMaps(cmd);
        Graphics.ExecuteCommandBuffer(cmd);
        SetGlobals();
    }

    /// <summary>
    /// Adds the LED fog to target. Call it after the camera has rendered (with cam.targetTexture set to target).
    /// drawDepth: draw the scene depth for the fog here; pass false to reuse the depth of the previous call.
    /// </summary>
    public void AppendFog(CommandBuffer c, Camera cam, RenderTexture target, bool drawDepth, bool flipY)
    {
        RenderTexture depth = drawDepth ? null : fogDepth;
        // Here the spot lights always go through the grid: the beam cones are drawn by the automatic per-camera pass only.
        if (!AppendFogFroxels(c, cam, target.width, target.height, ref depth, flipY, false))
            return;
        c.SetGlobalTexture("_LedGiFogDepth", depth);
        c.SetGlobalTexture("_LedGiFogFroxels", froxelIntegrated);
        c.SetGlobalVector("_LedGiFogFroxelParams", froxelParams);
        c.SetRenderTarget(target);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, FroxelCompositePass, MeshTopology.Triangles, 3, 1);
    }

    /// <summary>
    /// Froxel fog: fills a camera-aligned grid with the light scattered in each cell (per-panel volumes x shadow maps) and
    /// accumulates it along the view direction. The result is added to the camera color separately, with one read per pixel.
    /// depth: forward distance of the scene seen from the camera; pass null to have it drawn here.
    /// spotBeams: leave the spot lights out of the grid (the caller draws their beams as cones, see beams).
    /// Returns false when the volume is not in front of the camera (nothing to add).
    /// </summary>
    private bool AppendFogFroxels(CommandBuffer c, Camera cam, int width, int height, ref RenderTexture depth, bool flipY, bool spotBeams)
    {
        beams.count = 0;
        if (fogMaterial == null)
            fogMaterial = new Material(Shader.Find("Hidden/LedGi/Fog")) { hideFlags = HideFlags.HideAndDontSave };
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGi/Depth")) { hideFlags = HideFlags.HideAndDontSave };

        // The fog exists inside the volume only, so the slices cover just the depth range the volume occupies.
        Transform t = cam.transform;
        float nearest = float.MaxValue, farthest = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = volumeMin + Vector3.Scale(volumeSize, new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1));
            float forward = Vector3.Dot(corner - t.position, t.forward);
            nearest = Mathf.Min(nearest, forward);
            farthest = Mathf.Max(farthest, forward);
        }
        float start = Mathf.Max(nearest, cam.nearClipPlane);
        float end = Mathf.Min(Mathf.Min(farthest, cam.farClipPlane), start + Mathf.Max(fogMaxDistance, 0.01f));
        if (end <= start + 0.01f)
            return false;

        Vector3Int size = new Vector3Int(Mathf.Clamp(fogFroxelResolution.x, 8, 512), Mathf.Clamp(fogFroxelResolution.y, 8, 512),
            Mathf.Clamp(fogFroxelResolution.z, 8, 512));
        if (froxelScatter == null || froxelScatter.width != size.x || froxelScatter.height != size.y || froxelScatter.volumeDepth != size.z)
        {
            Destroy(ref froxelScatter);
            Destroy(ref froxelIntegrated);
            froxelScatter = MakeFroxels(size);
            froxelIntegrated = MakeFroxels(size);
        }

        if (depth == null)
        {
            if (fogDepth == null || fogDepth.width != width || fogDepth.height != height)
            {
                Destroy(ref fogDepth);
                fogDepth = new RenderTexture(width, height, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
                {
                    filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave,
                };
                fogDepth.Create();
            }
            CollectCasters(true);
            c.SetRenderTarget(fogDepth);
            c.ClearRenderTarget(true, true, new Color(1e5f, 0f, 0f, 0f));
            c.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
            foreach (Renderer r in casters)
                c.DrawRenderer(r, depthMaterial, 0, 1);
            depth = fogDepth;
        }

        cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, frustumCorners);
        Vector4 rayBL = t.TransformVector(frustumCorners[0]), rayTL = t.TransformVector(frustumCorners[1]);
        Vector4 rayTR = t.TransformVector(frustumCorners[2]), rayBR = t.TransformVector(frustumCorners[3]);
        c.SetGlobalVector("_LedGiFogRayBL", rayBL);
        c.SetGlobalVector("_LedGiFogRayTL", rayTL);
        c.SetGlobalVector("_LedGiFogRayTR", rayTR);
        c.SetGlobalVector("_LedGiFogRayBR", rayBR);
        c.SetGlobalVector("_LedGiFogCamPos", t.position);
        c.SetGlobalVector("_LedGiFogParams", new Vector4(fogDensity, fogMaxDistance, 0f, flipY ? 1f : 0f));
        froxelParams = new Vector4(start, 1f / (end - start), 1f / FroxelExponent, size.z);

        Texture barR = Shader.GetGlobalTexture("_LedGiBarShR");
        Texture barG = Shader.GetGlobalTexture("_LedGiBarShG");
        Texture barB = Shader.GetGlobalTexture("_LedGiBarShB");
        bool bars = Shader.GetGlobalVector("_LedGiBarParams").x > 0.5f && barR != null && barG != null && barB != null;

        int fogPanels = Mathf.Min(panels.Count, MaxPanels);
        c.SetComputeVectorParam(compute, "_FogSize", new Vector4(size.x, size.y, size.z, fogPanels));
        c.SetComputeVectorParam(compute, "_FogCamPos", t.position);
        c.SetComputeVectorParam(compute, "_FogRayBL", rayBL);
        c.SetComputeVectorParam(compute, "_FogRayTL", rayTL);
        c.SetComputeVectorParam(compute, "_FogRayTR", rayTR);
        c.SetComputeVectorParam(compute, "_FogRayBR", rayBR);
        c.SetComputeVectorParam(compute, "_FogRange", new Vector4(start, end - start, FroxelExponent, fogDensity));
        c.SetComputeVectorParam(compute, "_FogVolMin", volumeMin);
        c.SetComputeVectorParam(compute, "_FogVolInvSize", new Vector4(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z, 0f));
        c.SetComputeVectorParam(compute, "_FogAtlas", new Vector4(PanelSlots, volumeResolution.x, shadowFlipY ? 1f : 0f, bars ? 1f : 0f));
        // in slot order: the panels that cast shadows first (one slot each), then the panels of the shared slot
        for (int i = 0; i < MaxPanels; i++)
        {
            bool used = i < fogPanels;
            Panel panel = used ? panels[slotOrder[i]] : null;
            Vector3 axisX = used ? panel.axisX : Vector3.right, axisY = used ? panel.axisY : Vector3.up;
            Vector3 dirX = axisX.normalized, dirY = axisY.normalized;
            fogPanelOrigins[i] = used ? panel.origin : Vector3.zero;
            fogPanelAxesX[i] = new Vector4(dirX.x, dirX.y, dirX.z, axisX.magnitude);
            fogPanelAxesY[i] = new Vector4(dirY.x, dirY.y, dirY.z, axisY.magnitude);
        }
        c.SetComputeVectorParam(compute, "_FogShadow", new Vector4(shadowBias, 1f / 0.02f, fogAttenuatesLight ? Mathf.Max(fogDensity, 0f) : 0f, shadowSlots));
        c.SetComputeMatrixArrayParam(compute, "_FogShadowVP", shadowVP);
        c.SetComputeVectorArrayParam(compute, "_FogPanelPlanes", panelPlanes);
        c.SetComputeVectorArrayParam(compute, "_FogSlotRanges", slotRanges);
        c.SetComputeVectorParam(compute, "_FogFlatParams", new Vector4(flatCount, flatMargin, 0f, 0f));
        c.SetComputeVectorArrayParam(compute, "_FogFlatPlanes", flatPlanes);
        c.SetComputeVectorArrayParam(compute, "_FogFlatOrigins", flatOrigins);
        c.SetComputeVectorArrayParam(compute, "_FogFlatAxesX", flatAxesX);
        c.SetComputeVectorArrayParam(compute, "_FogFlatAxesY", flatAxesY);
        c.SetComputeVectorArrayParam(compute, "_FogPanelOrigins", fogPanelOrigins);
        c.SetComputeVectorArrayParam(compute, "_FogPanelAxesX", fogPanelAxesX);
        c.SetComputeVectorArrayParam(compute, "_FogPanelAxesY", fogPanelAxesY);
        c.SetComputeVectorParam(compute, "_FogLights", new Vector4(fogRegularLights ? CollectFogLights(spotBeams) : 0, Mathf.Max(fogRegularLightIntensity, 0f), 0f, 0f));
        c.SetComputeVectorArrayParam(compute, "_FogLightPositions", fogLightPositions);
        c.SetComputeVectorArrayParam(compute, "_FogLightColors", fogLightColors);
        c.SetComputeVectorArrayParam(compute, "_FogLightDirections", fogLightDirections);
        c.SetComputeVectorParam(compute, "_FogBarVolMin", bars ? Shader.GetGlobalVector("_LedGiBarVolMin") : Vector4.zero);
        c.SetComputeVectorParam(compute, "_FogBarVolInvSize", bars ? Shader.GetGlobalVector("_LedGiBarVolInvSize") : Vector4.one);
        c.SetComputeTextureParam(compute, kFogInject, "_FogShadowMaps", shadowMaps);
        c.SetComputeTextureParam(compute, kFogInject, "_AtlasR", shR);
        c.SetComputeTextureParam(compute, kFogInject, "_AtlasG", shG);
        c.SetComputeTextureParam(compute, kFogInject, "_AtlasB", shB);
        c.SetComputeTextureParam(compute, kFogInject, "_BarR", bars ? barR : shR);
        c.SetComputeTextureParam(compute, kFogInject, "_BarG", bars ? barG : shG);
        c.SetComputeTextureParam(compute, kFogInject, "_BarB", bars ? barB : shB);
        c.SetComputeTextureParam(compute, kFogInject, "_FogDst", froxelScatter);
        c.DispatchCompute(compute, kFogInject, Groups(size.x, 4), Groups(size.y, 4), Groups(size.z, 4));
        c.SetComputeTextureParam(compute, kFogIntegrate, "_FogSrc", froxelScatter);
        c.SetComputeTextureParam(compute, kFogIntegrate, "_FogDst", froxelIntegrated);
        c.DispatchCompute(compute, kFogIntegrate, Groups(size.x, 8), Groups(size.y, 8), 1);
        return true;
    }

    /// <summary>
    /// Fills the fog light arrays with the point and spot lights that reach the volume and returns how many there are.
    /// spotBeams: the spot lights go to the beam arrays (beams) instead.
    /// </summary>
    private int CollectFogLights(bool spotBeams)
    {
        // Looking the lights up allocates, so it is not done every frame; a light that appears is picked up within half a second.
        float now = Time.realtimeSinceStartup;
        if (now - sceneLightsTime > 0.5f || now < sceneLightsTime)
        {
            sceneLights = FindObjectsByType<Light>(FindObjectsSortMode.None);
            sceneLightsTime = now;
        }

        var volume = new Bounds(volumeMin + volumeSize * 0.5f, volumeSize);
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        int count = 0;
        foreach (Light light in sceneLights)
        {
            if (light == null || !light.isActiveAndEnabled || light.intensity <= 0f || light.range <= 0f)
                continue;
            if (light.type != LightType.Point && light.type != LightType.Spot)
                continue;
            Transform lt = light.transform;
            Vector3 position = lt.position;
            if (volume.SqrDistance(position) >= light.range * light.range)
                continue; // does not reach the volume

            Color color = (linear ? light.color.linear : light.color) * light.intensity;
            if (light.useColorTemperature)
                color *= Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature);
            // cone falloff of a spot light, as URP computes it: saturate(cos x scale + offset)^2
            float scale = 0f, offset = 1f;
            if (light.type == LightType.Spot)
            {
                float cosOuter = Mathf.Cos(Mathf.Deg2Rad * light.spotAngle * 0.5f);
                float cosInner = Mathf.Cos(Mathf.Deg2Rad * Mathf.Min(light.innerSpotAngle, light.spotAngle) * 0.5f);
                scale = 1f / Mathf.Max(cosInner - cosOuter, 0.001f);
                offset = -cosOuter * scale;
            }
            Vector3 forward = lt.forward;
            var positionRange = new Vector4(position.x, position.y, position.z, 1f / (light.range * light.range));
            var colorOffset = new Vector4(color.r, color.g, color.b, offset);
            var directionScale = new Vector4(forward.x, forward.y, forward.z, scale);
            if (spotBeams && light.type == LightType.Spot)
            {
                if (beams.count >= MaxFogLights)
                    continue;
                Vector3 right = lt.right;
                beams.lights[beams.count] = light;
                beams.positions[beams.count] = positionRange;
                beams.colors[beams.count] = colorOffset;
                beams.directions[beams.count] = directionScale;
                beams.rights[beams.count] = new Vector4(right.x, right.y, right.z, Mathf.Tan(Mathf.Deg2Rad * light.spotAngle * 0.5f));
                beams.count++;
            }
            else
            {
                if (count >= MaxFogLights)
                    continue;
                fogLightPositions[count] = positionRange;
                fogLightColors[count] = colorOffset;
                fogLightDirections[count] = directionScale;
                count++;
            }
        }
        return count;
    }

    /// <summary>
    /// Orders the beams so that lights with the same cookie follow each other (one draw call per cookie) and makes sure
    /// each cookie has its table.
    /// </summary>
    private void GroupBeams()
    {
        beams.groups.Clear();
        int count = beams.count;
        for (int i = 0; i < count; i++)
        {
            Texture cookie = fogBeamCookies ? beams.lights[i].cookie : null;
            beamCookies[i] = cookie != null && cookie.dimension == TextureDimension.Tex2D ? cookie : null;
        }
        int placed = 0;
        while (placed < count)
        {
            Texture cookie = beamCookies[placed];
            var group = new LedGiBeams.Group { first = placed };
            for (int i = placed; i < count; i++)
            {
                if (!ReferenceEquals(beamCookies[i], cookie))
                    continue;
                SwapBeams(i, placed);
                placed++;
            }
            group.count = placed - group.first;
            if (cookie != null)
            {
                group.table = BeamTable(cookie);
                group.cookie = group.table != null ? cookie : null;
                group.mask = CookieMask(cookie);
            }
            beams.groups.Add(group);
        }
        for (int i = 0; i < count; i++)
            beamCookies[i] = null;
    }

    private void SwapBeams(int a, int b)
    {
        if (a == b)
            return;
        (beams.lights[a], beams.lights[b]) = (beams.lights[b], beams.lights[a]);
        (beams.positions[a], beams.positions[b]) = (beams.positions[b], beams.positions[a]);
        (beams.colors[a], beams.colors[b]) = (beams.colors[b], beams.colors[a]);
        (beams.directions[a], beams.directions[b]) = (beams.directions[b], beams.directions[a]);
        (beams.rights[a], beams.rights[b]) = (beams.rights[b], beams.rights[a]);
        (beamCookies[a], beamCookies[b]) = (beamCookies[b], beamCookies[a]);
    }

    /// <summary>
    /// The table of a cookie image: the cookie added up along every line of the image (see BeamLineTable in
    /// LedGi.compute). Built the first time the image is seen; it does not depend on the light or the camera.
    /// Returns null when there are already too many tables (the cookie is then left out of the fog).
    /// </summary>
    private RenderTexture BeamTable(Texture cookie)
    {
        if (beamTables.TryGetValue(cookie, out RenderTexture table) && table != null)
            return table;
        if (beamTables.Count >= MaxBeamTables)
        {
            // drop the tables of cookies that no longer exist
            deadCookies.Clear();
            foreach (KeyValuePair<Texture, RenderTexture> pair in beamTables)
                if (pair.Key == null)
                    deadCookies.Add(pair.Key);
            foreach (Texture dead in deadCookies)
            {
                RenderTexture old = beamTables[dead];
                Destroy(ref old);
                beamTables.Remove(dead);
            }
            if (beamTables.Count >= MaxBeamTables)
                return null;
        }
        table = new RenderTexture(BeamTablePlaces, BeamTableOffsets, 0, GraphicsFormat.R16_UNorm)
        {
            dimension = TextureDimension.Tex3D, volumeDepth = BeamTableDirections, enableRandomWrite = true,
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
            name = "LedGi Beam Table",
        };
        table.Create();
        compute.SetTexture(kBeamLineTable, "_BeamCookie", cookie);
        compute.SetTexture(kBeamLineTable, "_BeamTable", table);
        compute.SetVector("_BeamTableSize", new Vector4(BeamTablePlaces, BeamTableOffsets, BeamTableDirections, 8f));
        compute.SetVector("_BeamCookieMask", CookieMask(cookie));
        compute.Dispatch(kBeamLineTable, Groups(BeamTableOffsets, 8), Groups(BeamTableDirections, 8), 1);
        beamTables[cookie] = table;
        return table;
    }

    /// <summary>Channels of a cookie that make up its brightness (the fog treats a cookie as a grayscale image).</summary>
    private static Vector4 CookieMask(Texture cookie)
    {
        GraphicsFormat format = cookie.graphicsFormat;
        if (GraphicsFormatUtility.IsAlphaOnlyFormat(format))
            return new Vector4(0f, 0f, 0f, 1f);
        if (GraphicsFormatUtility.GetComponentCount(format) == 1)
            return new Vector4(1f, 0f, 0f, 0f);
        return new Vector4(1f / 3f, 1f / 3f, 1f / 3f, 0f);
    }

    private static RenderTexture MakeFroxels(Vector3Int size)
    {
        var rt = new RenderTexture(size.x, size.y, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D, volumeDepth = size.z, enableRandomWrite = true,
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }

    /// <summary>
    /// Builds the shadow mask: draws the depth from the camera, computes the per-panel shadows at reduced resolution and blurs once.
    /// In receiver mode 7 the receivers only read this mask once.
    /// </summary>
    public void AppendShadowMask(CommandBuffer c, Camera cam, int width, int height, int downscale, bool drawDepth, bool flipY)
    {
        if (fogMaterial == null)
            fogMaterial = new Material(Shader.Find("Hidden/LedGi/Fog")) { hideFlags = HideFlags.HideAndDontSave };
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGi/Depth")) { hideFlags = HideFlags.HideAndDontSave };
        if (maskDepth == null || maskDepth.width != width || maskDepth.height != height || maskA.width != width / downscale)
        {
            Destroy(ref maskDepth);
            Destroy(ref maskA);
            Destroy(ref maskB);
            maskDepth = new RenderTexture(width, height, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave,
            };
            maskDepth.Create();
            maskA = MakeFog(width / downscale, height / downscale);
            maskB = MakeFog(width / downscale, height / downscale);
        }

        if (drawDepth)
        {
            CollectCasters(true);
            c.SetRenderTarget(maskDepth);
            c.ClearRenderTarget(true, true, new Color(1e5f, 0f, 0f, 0f));
            c.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
            foreach (Renderer r in casters)
                c.DrawRenderer(r, depthMaterial, 0, 1);
        }

        cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, frustumCorners);
        Transform t = cam.transform;
        c.SetGlobalVector("_LedGiFogRayBL", t.TransformVector(frustumCorners[0]));
        c.SetGlobalVector("_LedGiFogRayTL", t.TransformVector(frustumCorners[1]));
        c.SetGlobalVector("_LedGiFogRayTR", t.TransformVector(frustumCorners[2]));
        c.SetGlobalVector("_LedGiFogRayBR", t.TransformVector(frustumCorners[3]));
        c.SetGlobalVector("_LedGiFogCamPos", t.position);
        c.SetGlobalVector("_LedGiFogParams", new Vector4(fogDensity, fogMaxDistance, 0f, flipY ? 1f : 0f));
        c.SetGlobalTexture("_LedGiFogDepth", maskDepth);
        c.SetRenderTarget(maskA);
        // Mask: visible fraction of each panel (mode 7). Ratio: ratio of shadowed to unshadowed light (mode 8)
        c.SetGlobalVector("_LedGiMaskDepthSize", new Vector4(maskDepth.width, maskDepth.height, 1f / maskDepth.width, 1f / maskDepth.height));
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, debugMode == 8 ? RatioPass : MaskPass, MeshTopology.Triangles, 3, 1);
        // Each round reads twice as far as the one before (the same 5 taps), so a few rounds cover a wide area cheaply.
        int rounds = Mathf.Clamp(shadowMaskBlurRounds, 1, 3);
        for (int round = 0; round < rounds; round++)
        {
            float step = 1 << round;
            c.SetGlobalTexture("_LedGiFogSource", maskA);
            c.SetGlobalVector("_LedGiFogTexel", new Vector4(step / maskA.width, 0f, 0f, 0f));
            c.SetRenderTarget(maskB);
            c.DrawProcedural(Matrix4x4.identity, fogMaterial, BlurPass, MeshTopology.Triangles, 3, 1);
            c.SetGlobalTexture("_LedGiFogSource", maskB);
            c.SetGlobalVector("_LedGiFogTexel", new Vector4(0f, step / maskA.height, 0f, 0f));
            c.SetRenderTarget(maskA);
            c.DrawProcedural(Matrix4x4.identity, fogMaterial, BlurPass, MeshTopology.Triangles, 3, 1);
        }
        c.SetGlobalTexture("_LedGiShadowMask", maskA);
        c.SetGlobalVector("_LedGiShadowMaskSize", new Vector4(maskA.width, maskA.height, 1f / maskA.width, 1f / maskA.height));
    }

    public void RenderShadowMask(Camera cam, int width, int height, int downscale, bool flipY)
    {
        cmd.Clear();
        AppendShadowMask(cmd, cam, width, height, downscale, true, flipY);
        Graphics.ExecuteCommandBuffer(cmd);
    }

    public void RenderFog(Camera cam, RenderTexture target, bool flipY)
    {
        cmd.Clear();
        AppendFog(cmd, cam, target, true, flipY);
        Graphics.ExecuteCommandBuffer(cmd);
    }

    private static RenderTexture MakeFog(int width, int height)
    {
        var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }

    private void AppendDownsample(CommandBuffer c, RenderTexture src, RenderTexture dst)
    {
        c.SetComputeTextureParam(compute, kDownsample, "_Src", src);
        c.SetComputeTextureParam(compute, kDownsample, "_Dst", dst);
        c.DispatchCompute(compute, kDownsample, Groups(dst.width, 8), Groups(dst.height, 8), 1);
    }

    private static int Groups(int size, int threads)
    {
        return (size + threads - 1) / threads;
    }

    private void Allocate()
    {
        if (compute == null || panels.Count == 0)
            return;
        Release();
        kPattern = compute.FindKernel("Pattern");
        kDownsample = compute.FindKernel("Downsample");
        kTileAverage = compute.FindKernel("TileAverage");
        kVolumeUpdate = compute.FindKernel("VolumeUpdate");
        kVolumeMerge = compute.FindKernel("VolumeMerge");
        kFogInject = compute.FindKernel("FogInject");
        kFogIntegrate = compute.FindKernel("FogIntegrate");
        kBeamLineTable = compute.FindKernel("BeamLineTable");

        for (int i = 0; i < panels.Count; i++)
        {
            targets.Add(new PanelTargets
            {
                video = Make2D(VideoWidth, VideoHeight, FilterMode.Bilinear),
                down1 = Make2D(VideoWidth / 2, VideoHeight / 2, FilterMode.Point),
                down2 = Make2D(VideoWidth / 4, VideoHeight / 4, FilterMode.Point),
                down3 = Make2D(VideoWidth / 8, VideoHeight / 8, FilterMode.Point),
            });
        }
        tiles = Make2D(tilesX * panels.Count, tilesY, FilterMode.Point);
        AssignSlots();
        shR = Make3D(PanelSlots);
        shG = Make3D(PanelSlots);
        shB = Make3D(PanelSlots);
        cmd = new CommandBuffer { name = "LedGiStage" };
        {
            mergedR = Make3D(1);
            mergedG = Make3D(1);
            mergedB = Make3D(1);
            // one slice per panel that casts shadows (a small placeholder when none does, so the shaders have something bound)
            int shadowSize = shadowSlots > 0 ? shadowResolution : 4;
            shadowMaps = new RenderTexture(shadowSize, shadowSize, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                dimension = TextureDimension.Tex2DArray,
                volumeDepth = Mathf.Max(shadowSlots, 1),
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            shadowMaps.Create();
        }
    }

    private void Release()
    {
        foreach (PanelTargets t in targets)
        {
            Destroy(ref t.video);
            Destroy(ref t.down1);
            Destroy(ref t.down2);
            Destroy(ref t.down3);
        }
        targets.Clear();
        Destroy(ref tiles);
        Destroy(ref shR);
        Destroy(ref shG);
        Destroy(ref shB);
        Destroy(ref mergedR);
        Destroy(ref mergedG);
        Destroy(ref mergedB);
        Destroy(ref shadowMaps);
        Destroy(ref fogDepth);
        Destroy(ref froxelScatter);
        Destroy(ref froxelIntegrated);
        Destroy(ref maskDepth);
        Destroy(ref maskA);
        Destroy(ref maskB);
        foreach (KeyValuePair<Texture, RenderTexture> pair in beamTables)
        {
            RenderTexture table = pair.Value;
            Destroy(ref table);
        }
        beamTables.Clear();
        PurgeCameraTargets(true);
        if (cmd != null)
        {
            cmd.Release();
            cmd = null;
        }
    }

    private static void Destroy(ref RenderTexture rt)
    {
        if (rt == null)
            return;
        rt.Release();
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(rt);
        else
            UnityEngine.Object.DestroyImmediate(rt);
        rt = null;
    }

    private static RenderTexture Make2D(int width, int height, FilterMode filter)
    {
        var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
        {
            enableRandomWrite = true,
            useMipMap = false,
            filterMode = filter,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        return rt;
    }

    private RenderTexture Make3D(int slots)
    {
        var rt = new RenderTexture(volumeResolution.x * slots, volumeResolution.y, 0, RenderTextureFormat.ARGBHalf,
            RenderTextureReadWrite.Linear)
        {
            dimension = TextureDimension.Tex3D,
            volumeDepth = volumeResolution.z,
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
