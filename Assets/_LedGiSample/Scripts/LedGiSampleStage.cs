using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Multi-panel version of the LED panel GI sample. Each panel image is area-averaged into tile colors, packed into one
/// texture, multiplied by baked weights and written to an L1 spherical harmonics volume. Receivers only read the volume, whatever the panel count.
/// </summary>
[ExecuteAlways]
public sealed class LedGiSampleStage : MonoBehaviour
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
    }

    [Tooltip("Compute shader that generates the test pattern, the tile averages and the irradiance volume.")]
    public ComputeShader compute;
    [Tooltip("Baked transfer weights (x: tile index, y: voxel index). Must match the volume resolution and the tile counts.")]
    public Texture2D weights;
    [Tooltip("Number of voxels packed into one row of the weights texture.")]
    public int weightColumns = 16;

    [Tooltip("Minimum corner of the irradiance volume (world space).")]
    public Vector3 volumeMin;
    [Tooltip("Size of the irradiance volume (world space, meters).")]
    public Vector3 volumeSize;
    [Tooltip("Number of voxels along each axis. Changing it requires re-baking the weights.")]
    public Vector3Int volumeResolution;

    [Tooltip("LED panels. Each is placed by the corner at UV (0,0) and the edges along U and V.")]
    public List<Panel> panels = new List<Panel>();
    [Tooltip("Tiles per panel along U. Changing it requires re-baking the weights.")]
    public int tilesX = 16;
    [Tooltip("Tiles per panel along V. Changing it requires re-baking the weights.")]
    public int tilesY = 9;

    [Tooltip("Test pattern shown on the panels (one image split across all panels).")]
    public int patternMode = 5;
    [Tooltip("Time fed to the test pattern. Driven by the game time in play mode when Animate is on.")]
    public float patternTime;
    [Tooltip("Brightness of each panel's image (for checking one panel at a time).")]
    public Vector4 panelGain = Vector4.one;
    [Tooltip("Advance Pattern Time automatically in play mode.")]
    public bool animate = true;

    [Tooltip("Brightness of the LED light on receivers.")]
    public float intensity = 3f;
    [Tooltip("Offset along the surface normal when sampling the volume (in voxels). Reduces light leaking through thin walls.")]
    public float normalBias = 0.3f;
    [Tooltip("How surfaces evaluate the LED light (the fog is not affected).\n\n7: Per-Panel Volumes + Screen-Space Shadow Mask. Each panel's volume is read and multiplied by that panel's visible fraction from a low-resolution mask (the first three panels are shadowed).\n8: Merged Volume + Screen-Space Shadow Ratio. One merged volume (LED bars included) is read and multiplied by a low-resolution ratio of shadowed to unshadowed light (every panel is shadowed).\n\nThe other modes this sample used to have are kept as a memo in Legacy/LedGiSampleLegacyModes.hlsl.")]
    public int debugMode = 7;

    [Tooltip("Keep one volume and one shadow map per panel so that each panel can be shadowed separately. Both receiver modes need it, so it is always on.")]
    public bool shadowed = true;
    [Tooltip("Render the shadow maps every update. Turn off for static scenes after the first update, or to measure the cost without shadows.")]
    public bool renderShadowMaps = true;
    [Tooltip("Also draw skinned meshes into the shadow maps.")]
    public bool skinnedCasters;
    [Tooltip("Resolution of each panel's shadow map.")]
    public int shadowResolution = 2048;
    [Tooltip("Field of view of each panel's shadow map (degrees).")]
    public float shadowFov = 150f;
    [Tooltip("Size of the light used for the penumbra width (meters).")]
    public float lightSize = 3.5f;
    [Tooltip("Depth bias of the shadow test (meters).")]
    public float shadowBias = 0.03f;
    [Tooltip("Offset along the receiver normal before the shadow test (meters).")]
    public float shadowNormalOffset = 0.04f;
    [Tooltip("Flip the shadow map vertically (platform dependent; set by the sample scripts).")]
    public bool shadowFlipY;
    [Tooltip("Samples used to find the average blocker distance.")]
    public int searchTaps = 12;
    [Tooltip("Samples used to filter the shadow.")]
    public int filterTaps = 16;
    [Tooltip("Panels darker than this at the receiver skip the shadow test.")]
    public float shadowSkipThreshold;
    [Tooltip("Render the screen-space shadow mask automatically for every camera while Receiver Mode is the shadow mask mode.")]
    public bool autoShadowMask = true;
    [Tooltip("Resolution divisor of the screen-space shadow mask.")]
    public int shadowMaskDownscale = 2;
    [Tooltip("Flip the automatically rendered screen-space passes (shadow mask and fog) vertically (platform dependent).")]
    public bool shadowMaskFlipY;

    [Tooltip("Add the LED light fog automatically to every camera. Needs Per-Panel Volumes.")]
    public bool fog;
    [Tooltip("Resolution divisor of the fog buffer.")]
    public int fogDownscale = 2;
    [Tooltip("Fog density (per meter).")]
    public float fogDensity = 0.04f;
    [Tooltip("Maximum distance marched through the volume, measured from where the view ray enters it (meters). The distance from the camera to the volume does not count.")]
    public float fogMaxDistance = 40f;
    [Tooltip("Ray-march steps of the fog.")]
    public int fogSteps = 32;

    [Tooltip("Scene view gizmos for the volume, the panels and the shadow maps.")]
    public LedGiSampleGizmoSettings gizmos = new LedGiSampleGizmoSettings();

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
    private RenderTexture fogA;
    private RenderTexture fogB;
    private RenderTexture maskDepth;
    private RenderTexture maskA;
    private RenderTexture maskB;
    private Material depthMaterial;
    private Material fogMaterial;
    private readonly Matrix4x4[] shadowVP = new Matrix4x4[MaxPanels];
    private readonly Vector4[] panelPlanes = new Vector4[MaxPanels];
    public const int MaxPanels = 8; // LEDGI_MAX_PANELS in LedGiSampleLighting.hlsl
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
        public RenderTexture fogA;
        public RenderTexture fogB;
    }

    private readonly Dictionary<Camera, CameraTargets> cameraTargets = new Dictionary<Camera, CameraTargets>();
    private readonly List<Camera> deadCameras = new List<Camera>();
    private LedGiSampleFogCompositePass fogPass;

    private int PanelSlots => shadowed ? panels.Count : 1;
    private int kPattern;
    private int kDownsample;
    private int kTileAverage;
    private int kVolumeUpdate;
    private int kVolumeMerge;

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
    private readonly LedGiSampleGizmoReadback gizmoReadback = new LedGiSampleGizmoReadback();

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
        bool wantVoxels = gizmos.voxels != LedGiSampleGizmoSettings.VoxelMode.Off && gizmos.voxelIrradiance;
        if (Ready && (gizmos.tileColors || wantVoxels))
            gizmoReadback.Request(tiles, shR, shG, shB, volumeResolution, PanelSlots, wantVoxels);
        LedGiSampleGizmos.DrawVolume(volumeMin, volumeSize, volumeResolution, gizmos, Ready ? gizmoReadback.Voxels : null, intensity);
        for (int i = 0; i < panels.Count; i++)
        {
            Panel p = panels[i];
            LedGiSampleGizmos.DrawPanel(p.origin, p.axisX, p.axisY, p.normal, tilesX, tilesY, gizmos,
                Ready ? gizmoReadback.Tiles : null, gizmoReadback.TilesWidth, i * tilesX, "Panel " + i);
            if (gizmos.shadowFrustum && shadowed)
                LedGiSampleGizmos.DrawShadowFrustum(p.origin, p.axisX, p.axisY, p.normal, shadowFov, 3f);
        }
    }
#endif

    public bool Ready => compute != null && weights != null && tiles != null && targets.Count == panels.Count;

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
    private void Normalize()
    {
        shadowed = true;
        if (debugMode != 8)
            debugMode = 7;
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
        if (!AutoCameraPasses || !shadowed || !Ready || shadowMaps == null)
            return;
        if (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView)
            return;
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
        // AppendShadowMask / AppendFogMarch work on the mask* / fog* fields, so swap this camera's set in and out.
        RenderTexture keepMaskDepth = maskDepth, keepMaskA = maskA, keepMaskB = maskB;
        RenderTexture keepFogDepth = fogDepth, keepFogA = fogA, keepFogB = fogB;
        maskDepth = own.maskDepth;
        maskA = own.maskA;
        maskB = own.maskB;
        fogDepth = own.fogDepth;
        fogA = own.fogA;
        fogB = own.fogB;

        cmd.Clear();
        if (wantMask)
            AppendShadowMask(cmd, cam, width, height, Mathf.Max(shadowMaskDownscale, 1), true, shadowMaskFlipY);
        if (wantFog)
            AppendFogMarch(cmd, cam, width, height, true, shadowMaskFlipY);
        Graphics.ExecuteCommandBuffer(cmd);

        if (wantFog)
        {
            if (fogPass == null)
                fogPass = new LedGiSampleFogCompositePass();
            fogPass.Setup(fogMaterial, fogA, fogDepth);
            cam.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(fogPass);
        }

        own.maskDepth = maskDepth;
        own.maskA = maskA;
        own.maskB = maskB;
        own.fogDepth = fogDepth;
        own.fogA = fogA;
        own.fogB = fogB;
        maskDepth = keepMaskDepth;
        maskA = keepMaskA;
        maskB = keepMaskB;
        fogDepth = keepFogDepth;
        fogA = keepFogA;
        fogB = keepFogB;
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
            Destroy(ref t.fogA);
            Destroy(ref t.fogB);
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

    /// <summary>Generates the test image (in production each panel image comes here).</summary>
    public void AppendPattern(CommandBuffer c)
    {
        for (int i = 0; i < targets.Count; i++)
        {
            c.SetComputeIntParam(compute, "_PatternMode", patternMode);
            c.SetComputeFloatParam(compute, "_PatternTime", patternTime);
            c.SetComputeVectorParam(compute, "_PatternPixel", new Vector4(960f, 400f, 0.05f, 0f));
            c.SetComputeVectorParam(compute, "_PatternUv", new Vector4(i, 1f / targets.Count, 1f - (i < 4 ? panelGain[i] : 1f), 0f));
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
            c.SetComputeIntParam(compute, "_PanelAtlas", shadowed ? panels.Count : 0);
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
        if (!shadowed || debugMode != 8 || mergedR == null)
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
        Shader.SetGlobalVector("_LedGiAtlasParams", new Vector4(PanelSlots, volumeResolution.x, shadowFlipY ? 1f : 0f, mergedHasBars ? 1f : 0f));
        if (mergedR != null)
        {
            Shader.SetGlobalTexture("_LedGiMergedShR", mergedR);
            Shader.SetGlobalTexture("_LedGiMergedShG", mergedG);
            Shader.SetGlobalTexture("_LedGiMergedShB", mergedB);
        }
        // Per-panel volumes: cut each panel's light behind its own plane (voxel interpolation leaks about one voxel there).
        for (int i = 0; i < panelPlanes.Length; i++)
        {
            if (i < panels.Count)
            {
                Vector3 n = panels[i].normal.normalized;
                panelPlanes[i] = new Vector4(n.x, n.y, n.z, -Vector3.Dot(n, panels[i].origin));
            }
            else
                panelPlanes[i] = Vector4.zero;
        }
        Shader.SetGlobalVectorArray("_LedGiPanelPlaneArray", panelPlanes);
        Shader.SetGlobalVector("_LedGiPanelClip", new Vector4(shadowed ? 1f / 0.02f : 0f, 0f, 0f, 0f));
        if (shadowMaps != null)
        {
            Shader.SetGlobalTexture("_LedGiShadowMaps", shadowMaps);
            Shader.SetGlobalMatrixArray("_LedGiPanelShadowVP", shadowVP);
            Shader.SetGlobalVector("_LedGiShadowTaps", new Vector4(searchTaps, filterTaps, shadowSkipThreshold, 0f));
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

    /// <summary>Draws the forward distance seen from the center of each panel. Only needed on frames where the set moved.</summary>
    public void AppendShadowMaps(CommandBuffer c)
    {
        if (!shadowed || shadowMaps == null || !renderShadowMaps)
            return;
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGiSample/Depth")) { hideFlags = HideFlags.HideAndDontSave };
        CollectCasters(false);
        // Far enough to cover the whole volume from any panel (the map stores linear distance, so the range is free).
        Matrix4x4 proj = Matrix4x4.Perspective(shadowFov, 1f, 0.05f, Mathf.Max(80f, volumeSize.magnitude * 1.5f));
        for (int i = 0; i < panels.Count && i < shadowVP.Length; i++)
        {
            Panel panel = panels[i];
            Vector3 normal = panel.normal.normalized;
            Vector3 eye = panel.origin + panel.axisX * 0.5f + panel.axisY * 0.5f + normal * 0.01f;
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
    /// The fog is marched at reduced resolution, blurred, then added.
    /// </summary>
    public void AppendFog(CommandBuffer c, Camera cam, RenderTexture target, bool drawDepth, bool flipY)
    {
        AppendFogMarch(c, cam, target.width, target.height, drawDepth, flipY);
        c.SetGlobalVector("_LedGiFogSourceSize", new Vector4(fogA.width, fogA.height, 1f / fogA.width, 1f / fogA.height));
        c.SetRenderTarget(target);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, 2, MeshTopology.Triangles, 3, 1);
    }

    /// <summary>Marches and blurs the fog into fogA. The result is added to the camera color separately.</summary>
    private void AppendFogMarch(CommandBuffer c, Camera cam, int width, int height, bool drawDepth, bool flipY)
    {
        if (fogMaterial == null)
            fogMaterial = new Material(Shader.Find("Hidden/LedGiSample/Fog")) { hideFlags = HideFlags.HideAndDontSave };
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGiSample/Depth")) { hideFlags = HideFlags.HideAndDontSave };
        if (fogDepth == null || fogDepth.width != width || fogDepth.height != height
            || fogA.width != width / fogDownscale)
        {
            Destroy(ref fogDepth);
            Destroy(ref fogA);
            Destroy(ref fogB);
            fogDepth = new RenderTexture(width, height, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave,
            };
            fogDepth.Create();
            fogA = MakeFog(width / fogDownscale, height / fogDownscale);
            fogB = MakeFog(width / fogDownscale, height / fogDownscale);
        }

        if (drawDepth)
        {
            CollectCasters(true);
            c.SetRenderTarget(fogDepth);
            c.ClearRenderTarget(true, true, new Color(1e5f, 0f, 0f, 0f));
            c.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.projectionMatrix);
            foreach (Renderer r in casters)
                c.DrawRenderer(r, depthMaterial, 0, 0);
        }

        cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, frustumCorners);
        Transform t = cam.transform;
        c.SetGlobalVector("_LedGiFogRayBL", t.TransformVector(frustumCorners[0]));
        c.SetGlobalVector("_LedGiFogRayTL", t.TransformVector(frustumCorners[1]));
        c.SetGlobalVector("_LedGiFogRayTR", t.TransformVector(frustumCorners[2]));
        c.SetGlobalVector("_LedGiFogRayBR", t.TransformVector(frustumCorners[3]));
        c.SetGlobalVector("_LedGiFogCamPos", t.position);
        c.SetGlobalVector("_LedGiFogParams", new Vector4(fogDensity, fogMaxDistance, fogSteps, flipY ? 1f : 0f));
        c.SetGlobalTexture("_LedGiFogDepth", fogDepth);

        c.SetRenderTarget(fogA);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, 0, MeshTopology.Triangles, 3, 1);
        c.SetGlobalTexture("_LedGiFogSource", fogA);
        c.SetGlobalVector("_LedGiFogTexel", new Vector4(1.5f / fogA.width, 0f, 0f, 0f));
        c.SetRenderTarget(fogB);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, 1, MeshTopology.Triangles, 3, 1);
        c.SetGlobalTexture("_LedGiFogSource", fogB);
        c.SetGlobalVector("_LedGiFogTexel", new Vector4(0f, 1.5f / fogA.height, 0f, 0f));
        c.SetRenderTarget(fogA);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, 1, MeshTopology.Triangles, 3, 1);
        c.SetGlobalTexture("_LedGiFogSource", fogA);
    }

    /// <summary>
    /// Builds the shadow mask: draws the depth from the camera, computes the per-panel shadows at reduced resolution and blurs once.
    /// In receiver mode 7 the receivers only read this mask once.
    /// </summary>
    public void AppendShadowMask(CommandBuffer c, Camera cam, int width, int height, int downscale, bool drawDepth, bool flipY)
    {
        if (fogMaterial == null)
            fogMaterial = new Material(Shader.Find("Hidden/LedGiSample/Fog")) { hideFlags = HideFlags.HideAndDontSave };
        if (depthMaterial == null)
            depthMaterial = new Material(Shader.Find("Hidden/LedGiSample/Depth")) { hideFlags = HideFlags.HideAndDontSave };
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
                c.DrawRenderer(r, depthMaterial, 0, 0);
        }

        cam.CalculateFrustumCorners(new Rect(0f, 0f, 1f, 1f), 1f, Camera.MonoOrStereoscopicEye.Mono, frustumCorners);
        Transform t = cam.transform;
        c.SetGlobalVector("_LedGiFogRayBL", t.TransformVector(frustumCorners[0]));
        c.SetGlobalVector("_LedGiFogRayTL", t.TransformVector(frustumCorners[1]));
        c.SetGlobalVector("_LedGiFogRayTR", t.TransformVector(frustumCorners[2]));
        c.SetGlobalVector("_LedGiFogRayBR", t.TransformVector(frustumCorners[3]));
        c.SetGlobalVector("_LedGiFogCamPos", t.position);
        c.SetGlobalVector("_LedGiFogParams", new Vector4(fogDensity, fogMaxDistance, fogSteps, flipY ? 1f : 0f));
        c.SetGlobalTexture("_LedGiFogDepth", maskDepth);
        c.SetRenderTarget(maskA);
        // pass 3: visible fraction of each panel (mode 7). pass 4: ratio of shadowed to unshadowed light (mode 8)
        c.SetGlobalVector("_LedGiMaskDepthSize", new Vector4(maskDepth.width, maskDepth.height, 1f / maskDepth.width, 1f / maskDepth.height));
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, debugMode == 8 ? 4 : 3, MeshTopology.Triangles, 3, 1);
        c.SetGlobalTexture("_LedGiFogSource", maskA);
        c.SetGlobalVector("_LedGiFogTexel", new Vector4(1f / maskA.width, 0f, 0f, 0f));
        c.SetRenderTarget(maskB);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, 1, MeshTopology.Triangles, 3, 1);
        c.SetGlobalTexture("_LedGiFogSource", maskB);
        c.SetGlobalVector("_LedGiFogTexel", new Vector4(0f, 1f / maskA.height, 0f, 0f));
        c.SetRenderTarget(maskA);
        c.DrawProcedural(Matrix4x4.identity, fogMaterial, 1, MeshTopology.Triangles, 3, 1);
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
        shR = Make3D(PanelSlots);
        shG = Make3D(PanelSlots);
        shB = Make3D(PanelSlots);
        cmd = new CommandBuffer { name = "LedGiSampleStage" };
        if (shadowed)
        {
            mergedR = Make3D(1);
            mergedG = Make3D(1);
            mergedB = Make3D(1);
            shadowMaps = new RenderTexture(shadowResolution, shadowResolution, 24, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear)
            {
                dimension = TextureDimension.Tex2DArray,
                volumeDepth = panels.Count,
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
        Destroy(ref fogA);
        Destroy(ref fogB);
        Destroy(ref maskDepth);
        Destroy(ref maskA);
        Destroy(ref maskB);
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
