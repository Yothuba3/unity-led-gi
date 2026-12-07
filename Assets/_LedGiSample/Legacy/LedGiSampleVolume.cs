using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// MEMO, NOT USED. The receiver modes this component drove (one merged volume with occlusion baked into the weights,
/// and the two comparison modes) were moved to Legacy/LedGiSampleLegacyModes.hlsl, so it no longer lights a scene.
/// The sample scenes use LedGiSampleStage (receiver modes 7 and 8) instead.
/// Single-panel version of the LED panel GI sample. Every frame the image is area-averaged into tile colors,
/// multiplied by baked weights, written to an L1 spherical harmonics volume and passed to shaders as globals.
/// </summary>
[ExecuteAlways]
public sealed class LedGiSampleVolume : MonoBehaviour
{
    public const int VideoWidth = 1920;
    public const int VideoHeight = 1080;

    [Tooltip("Compute shader that generates the test pattern, the tile averages and the irradiance volume.")]
    public ComputeShader compute;
    [Tooltip("Baked transfer weights (x: tile index, y: voxel index). Must match the volume resolution and the tile counts.")]
    public Texture2D weights;
    [Tooltip("Number of voxels packed into one row of the weights texture.")]
    public int weightColumns = 1;
    [Tooltip("Form factor used by the representative-point comparison mode.")]
    public Texture3D geometricF;

    [Tooltip("Minimum corner of the irradiance volume (world space).")]
    public Vector3 volumeMin = new Vector3(-6f, 0f, -4f);
    [Tooltip("Size of the irradiance volume (world space, meters).")]
    public Vector3 volumeSize = new Vector3(12f, 6f, 8f);
    [Tooltip("Number of voxels along each axis. Changing it requires re-baking the weights.")]
    public Vector3Int volumeResolution = new Vector3Int(24, 12, 16);

    [Tooltip("Corner of the LED panel at UV (0,0).")]
    public Vector3 ledOrigin = new Vector3(-4f, 0.5f, 4f);
    [Tooltip("Edge of the LED panel along U.")]
    public Vector3 ledAxisX = new Vector3(8f, 0f, 0f);
    [Tooltip("Edge of the LED panel along V.")]
    public Vector3 ledAxisY = new Vector3(0f, 4.5f, 0f);
    [Tooltip("Emitting direction of the LED panel.")]
    public Vector3 ledNormal = new Vector3(0f, 0f, -1f);
    [Tooltip("Tiles along U. Changing it requires re-baking the weights.")]
    public int tilesX = 16;
    [Tooltip("Tiles along V. Changing it requires re-baking the weights.")]
    public int tilesY = 9;

    [Tooltip("Test pattern shown on the panel.")]
    public int patternMode = 4;
    [Tooltip("Pixel lit by the Single Pixel pattern.")]
    public Vector2Int litPixel = new Vector2Int(960, 400);
    [Tooltip("Density of the Sparse Dots pattern.")]
    [Range(0f, 0.2f)] public float starDensity = 0.05f;
    [Tooltip("Time fed to the test pattern. Driven by the game time in play mode when Animate is on.")]
    public float patternTime;
    [Tooltip("Advance Pattern Time automatically in play mode.")]
    public bool animate = true;

    [Tooltip("Brightness of the LED light on receivers.")]
    public float intensity = 3f;
    [Tooltip("Offset along the surface normal when sampling the volume (in voxels).")]
    public float normalBias = 0.3f;
    [Tooltip("How receivers evaluate the LED light. 0: volume, 1: representative point, 2: all tiles per pixel (no occlusion), 3: off.")]
    public int debugMode;

    [Tooltip("Scene view gizmos for the volume and the panel.")]
    public LedGiSampleGizmoSettings gizmos = new LedGiSampleGizmoSettings();

    private RenderTexture video;
    private RenderTexture down1;
    private RenderTexture down2;
    private RenderTexture down3;
    private RenderTexture tiles;
    private RenderTexture shR;
    private RenderTexture shG;
    private RenderTexture shB;
    private CommandBuffer cmd;
    private int kPattern;
    private int kDownsample;
    private int kTileAverage;
    private int kVolumeUpdate;

    public RenderTexture Video => video;
    public RenderTexture Tiles => tiles;
    public bool Ready => compute != null && weights != null && video != null;

    /// <summary>Releases and re-creates all GPU resources. Call after changing the resolution or the tile counts.</summary>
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
            gizmoReadback.Request(tiles, shR, shG, shB, volumeResolution, 1, wantVoxels);
        LedGiSampleGizmos.DrawVolume(volumeMin, volumeSize, volumeResolution, gizmos, Ready ? gizmoReadback.Voxels : null, intensity);
        LedGiSampleGizmos.DrawPanel(ledOrigin, ledAxisX, ledAxisY, ledNormal, tilesX, tilesY, gizmos,
            Ready ? gizmoReadback.Tiles : null, gizmoReadback.TilesWidth, 0, "Panel");
    }
#endif

    private void OnEnable()
    {
        Allocate();
        UpdateNow();
    }

    private void OnDisable()
    {
        Release();
#if UNITY_EDITOR
        gizmoReadback.Clear();
#endif
    }

    private void OnValidate()
    {
        if (isActiveAndEnabled && video != null)
            UpdateNow();
    }

    private void Update()
    {
        if (animate && Application.isPlaying)
            patternTime = Time.time;
        UpdateNow();
    }

    /// <summary>Runs everything from the test image to the volume update right now.</summary>
    public void UpdateNow()
    {
        if (!Ready)
            return;
        cmd.Clear();
        AppendPattern(cmd);
        AppendUpdate(cmd, true, true);
        Graphics.ExecuteCommandBuffer(cmd);
        SetGlobals();
    }

    /// <summary>Generates the test image (in production the LED image comes here).</summary>
    public void AppendPattern(CommandBuffer c)
    {
        c.SetComputeIntParam(compute, "_PatternMode", patternMode);
        c.SetComputeFloatParam(compute, "_PatternTime", patternTime);
        c.SetComputeVectorParam(compute, "_PatternPixel", new Vector4(litPixel.x, litPixel.y, starDensity, 0f));
        c.SetComputeVectorParam(compute, "_PatternUv", new Vector4(0f, 1f, 0f, 0f));
        c.SetComputeTextureParam(compute, kPattern, "_Dst", video);
        c.DispatchCompute(compute, kPattern, Groups(VideoWidth, 8), Groups(VideoHeight, 8), 1);
    }

    /// <summary>Per-frame update. The downsample (area average) and the volume update can be appended separately.</summary>
    public void AppendUpdate(CommandBuffer c, bool downsample, bool volume)
    {
        if (downsample)
        {
            AppendDownsample(c, video, down1);
            AppendDownsample(c, down1, down2);
            AppendDownsample(c, down2, down3);
            c.SetComputeIntParam(compute, "_TileBlock", down3.width / tilesX);
            c.SetComputeIntParam(compute, "_TileOffsetX", 0);
            c.SetComputeTextureParam(compute, kTileAverage, "_Src", down3);
            c.SetComputeTextureParam(compute, kTileAverage, "_Dst", tiles);
            c.DispatchCompute(compute, kTileAverage, Groups(tilesX, 8), Groups(tilesY, 8), 1);
        }

        if (volume)
        {
            c.SetComputeIntParam(compute, "_VolSizeX", volumeResolution.x);
            c.SetComputeIntParam(compute, "_VolSizeY", volumeResolution.y);
            c.SetComputeIntParam(compute, "_VolSizeZ", volumeResolution.z);
            c.SetComputeIntParam(compute, "_TileCountX", tilesX);
            c.SetComputeIntParam(compute, "_TileCountY", tilesY);
            c.SetComputeIntParam(compute, "_WeightColumns", Mathf.Max(weightColumns, 1));
            c.SetComputeIntParam(compute, "_PanelAtlas", 0);
            c.SetComputeFloatParam(compute, "_LedIntensity", intensity);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_Weights", weights);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_Tiles", tiles);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_ShR", shR);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_ShG", shG);
            c.SetComputeTextureParam(compute, kVolumeUpdate, "_ShB", shB);
            c.DispatchCompute(compute, kVolumeUpdate, Groups(volumeResolution.x, 4), Groups(volumeResolution.y, 4),
                Groups(volumeResolution.z, 4));
        }
    }

    public void SetGlobals()
    {
        Shader.SetGlobalTexture("_LedGiShR", shR);
        Shader.SetGlobalTexture("_LedGiShG", shG);
        Shader.SetGlobalTexture("_LedGiShB", shB);
        Shader.SetGlobalTexture("_LedGiVideo", video);
        Shader.SetGlobalTexture("_LedGiTiles", tiles);
        if (geometricF != null)
            Shader.SetGlobalTexture("_LedGiGeoF", geometricF);
        Shader.SetGlobalVector("_LedGiVolMin", volumeMin);
        Shader.SetGlobalVector("_LedGiVolInvSize",
            new Vector4(1f / volumeSize.x, 1f / volumeSize.y, 1f / volumeSize.z, 0f));
        Shader.SetGlobalVector("_LedGiLedOrigin", ledOrigin);
        Shader.SetGlobalVector("_LedGiLedAxisX", ledAxisX);
        Shader.SetGlobalVector("_LedGiLedAxisY", ledAxisY);
        Shader.SetGlobalVector("_LedGiLedNormal", ledNormal.normalized);
        Shader.SetGlobalVector("_LedGiParams", new Vector4(intensity, normalBias, debugMode, 0f));
        Shader.SetGlobalVector("_LedGiTileCount", new Vector4(tilesX, tilesY, 0f, 0f));
        Shader.SetGlobalVector("_LedGiVideoSize", new Vector4(VideoWidth, VideoHeight, 0f, 0f));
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
        if (compute == null)
            return;
        Release();
        kPattern = compute.FindKernel("Pattern");
        kDownsample = compute.FindKernel("Downsample");
        kTileAverage = compute.FindKernel("TileAverage");
        kVolumeUpdate = compute.FindKernel("VolumeUpdate");

        // Average in linear floating point (with 8 bits the contribution of a single pixel is rounded away).
        video = Make2D(VideoWidth, VideoHeight, FilterMode.Bilinear);
        down1 = Make2D(VideoWidth / 2, VideoHeight / 2, FilterMode.Point);
        down2 = Make2D(VideoWidth / 4, VideoHeight / 4, FilterMode.Point);
        down3 = Make2D(VideoWidth / 8, VideoHeight / 8, FilterMode.Point);
        tiles = Make2D(tilesX, tilesY, FilterMode.Point);
        shR = Make3D();
        shG = Make3D();
        shB = Make3D();
        cmd = new CommandBuffer { name = "LedGiSample" };
    }

    private void Release()
    {
        Destroy(ref video);
        Destroy(ref down1);
        Destroy(ref down2);
        Destroy(ref down3);
        Destroy(ref tiles);
        Destroy(ref shR);
        Destroy(ref shG);
        Destroy(ref shB);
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
            Object.Destroy(rt);
        else
            Object.DestroyImmediate(rt);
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

    private RenderTexture Make3D()
    {
        var rt = new RenderTexture(volumeResolution.x, volumeResolution.y, 0, RenderTextureFormat.ARGBHalf,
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
