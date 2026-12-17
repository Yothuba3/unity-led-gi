using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// The spot lights whose beams are drawn as cones. Each LedGiArea with fog fills its own for the camera that is about to render.
/// The arrays hold LedGiArea.MaxFogLights entries each.
/// </summary>
public sealed class LedGiBeams
{
    /// <summary>Lights that share a cookie (or have none) are drawn in one call.</summary>
    public struct Group
    {
        public int first;
        public int count;
        public Texture cookie; // null: no cookie
        public Texture table;  // the cookie added up along every line (BeamLineTable in LedGi.compute)
        public Vector4 mask;   // channels of the cookie that make up its brightness
    }

    public int count;
    public int area; // which of the areas with fog (_LedGiFogArea... in LedGiFog.shader)
    public readonly Light[] lights = new Light[LedGiArea.MaxFogLights];
    public readonly Vector4[] positions = new Vector4[LedGiArea.MaxFogLights];  // xyz: position, w: 1 / range^2
    public readonly Vector4[] colors = new Vector4[LedGiArea.MaxFogLights];     // rgb: color x intensity, w: offset of the cone falloff
    public readonly Vector4[] directions = new Vector4[LedGiArea.MaxFogLights]; // xyz: direction, w: scale of the cone falloff
    public readonly Vector4[] rights = new Vector4[LedGiArea.MaxFogLights];     // xyz: right vector, w: tangent of the half angle
    public readonly Vector4[] shadows = new Vector4[LedGiArea.MaxFogLights];    // x: index among URP's additional lights, -1: no shadow (set by the pass)
    public readonly List<Group> groups = new List<Group>();
    public Vector4 parameters;  // x: fog density, y: extinction of the light on its way from the lamp, z: brightness
    public Vector4 tableSize;   // size of a cookie table: places along a line, offsets, directions
    public bool castShadows;    // the beams show the shadows of the scene
    public int shadowDownscale; // resolution divisor of the lit fraction
    public int referenceSteps;  // > 0: draw the beams with the usual ray march instead (for comparisons)
}

/// <summary>
/// Adds the fog to the camera color. LedGiArea fills the froxel grid before the camera starts and enqueues this pass
/// per camera, so no renderer feature has to be set up. Each pixel reads the grid once, at its own distance.
/// The beams of the spot lights are drawn on top as cones (one instance per light), computed per pixel. Their shadows come
/// from two small passes before that, which count at reduced resolution how much of each view ray is lit.
/// </summary>
public sealed class LedGiFogCompositePass : ScriptableRenderPass
{
    private static readonly int DepthId = Shader.PropertyToID("_LedGiFogDepth");
    private static readonly int FroxelsId = Shader.PropertyToID("_LedGiFogFroxels");
    private static readonly int FroxelParamsId = Shader.PropertyToID("_LedGiFogFroxelParams");
    private static readonly int BeamPositionsId = Shader.PropertyToID("_LedGiBeamPositions");
    private static readonly int BeamColorsId = Shader.PropertyToID("_LedGiBeamColors");
    private static readonly int BeamDirectionsId = Shader.PropertyToID("_LedGiBeamDirections");
    private static readonly int BeamRightsId = Shader.PropertyToID("_LedGiBeamRights");
    private static readonly int BeamShadowsId = Shader.PropertyToID("_LedGiBeamShadows");
    private static readonly int BeamParamsId = Shader.PropertyToID("_LedGiBeamParams");
    private static readonly int BeamTargetSizeId = Shader.PropertyToID("_LedGiBeamTargetSize");
    private static readonly int BeamCookieParamsId = Shader.PropertyToID("_LedGiBeamCookieParams");
    private static readonly int BeamCookieMaskId = Shader.PropertyToID("_LedGiBeamCookieMask");
    private static readonly int BeamTableSizeId = Shader.PropertyToID("_LedGiBeamTableSize");
    private static readonly int BeamCookieId = Shader.PropertyToID("_LedGiBeamCookie");
    private static readonly int BeamTableId = Shader.PropertyToID("_LedGiBeamTable");
    private static readonly int BeamRatioParamsId = Shader.PropertyToID("_LedGiBeamRatioParams");
    private static readonly int BeamRatioUId = Shader.PropertyToID("_LedGiBeamRatioU");
    private static readonly int BeamRatioSId = Shader.PropertyToID("_LedGiBeamRatioS");
    private static readonly int ShadowMapId = Shader.PropertyToID("_AdditionalLightsShadowmapTexture");
    private const int BeamSegments = 24;                   // LEDGI_BEAM_SEGMENTS in LedGiFog.shader
    private const int BeamVertices = BeamSegments * 2 * 3; // the side and the cap of a cone

    private Material material;
    private RenderTexture depth;
    private RenderTexture froxels;
    private Vector4 froxelParams;
    private readonly List<LedGiBeams> beams = new List<LedGiBeams>(); // one per area with beams
    private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

    private sealed class PassData
    {
        public Material material;
        public MaterialPropertyBlock block;
        public RenderTexture depth;
        public RenderTexture froxels;
        public Vector4 froxelParams;
        public List<LedGiBeams> beams;
        public Vector4 targetSize;     // xy: 1 / size of the target of the pass
        public Vector4 ratioParams;    // x: 1 while the lit fraction is used, yz: 1 / size of its textures
        public TextureHandle shadowMap;
        public TextureHandle ratioOpen;
        public TextureHandle ratioLit;
    }

    public LedGiFogCompositePass()
    {
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
    }

    /// <summary>integrated: the froxel grid accumulated along the view direction. fogDepth: forward distance of the scene.</summary>
    public void Setup(Material fogMaterial, RenderTexture integrated, Vector4 parameters, RenderTexture fogDepth)
    {
        material = fogMaterial;
        depth = fogDepth;
        froxels = integrated;
        froxelParams = parameters;
    }

    /// <summary>Spot lights whose beams are drawn as cones, one entry per area. The fog without beams: none.</summary>
    public void SetupBeams(IReadOnlyList<LedGiBeams> spotBeams)
    {
        beams.Clear();
        for (int i = 0; i < spotBeams.Count; i++)
        {
            if (spotBeams[i].count > 0)
                beams.Add(spotBeams[i]);
        }
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        if (material == null || depth == null || froxels == null)
            return;
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        RenderTextureDescriptor target = frameData.Get<UniversalCameraData>().cameraTargetDescriptor;

        // Shadows of the beams: URP has drawn a shadow map for every spot light that casts shadows. Find each light among
        // URP's additional lights; the shader looks its shadow map up from that index.
        TextureHandle shadowMap = TextureHandle.nullHandle;
        bool anyShadow = false;
        if (beams.Count > 0)
        {
            bool castShadows = false;
            foreach (LedGiBeams drawn in beams)
            {
                for (int i = 0; i < drawn.count; i++)
                    drawn.shadows[i] = new Vector4(-1f, 0f, 0f, 0f);
                castShadows |= drawn.castShadows;
            }
            shadowMap = resources.additionalShadowsTexture;
            if (castShadows && shadowMap.IsValid())
            {
                UniversalLightData lightData = frameData.Get<UniversalLightData>();
                NativeArray<VisibleLight> visible = lightData.visibleLights;
                int index = 0;
                for (int v = 0; v < visible.Length; v++)
                {
                    if (v == lightData.mainLightIndex)
                        continue;
                    Light light = visible[v].light;
                    if (light != null && light.shadows != LightShadows.None)
                        foreach (LedGiBeams drawn in beams)
                            for (int i = 0; i < drawn.count && drawn.castShadows; i++)
                                if (ReferenceEquals(drawn.lights[i], light))
                                {
                                    drawn.shadows[i].x = index;
                                    anyShadow = true;
                                }
                    index++;
                }
            }
        }

        // The lit fraction of each view ray, at reduced resolution. (The reference ray march tests the shadow per step itself.)
        bool ratio = anyShadow && beams[0].referenceSteps <= 0; // the same for all of them
        TextureHandle ratioOpen = TextureHandle.nullHandle, ratioLit = TextureHandle.nullHandle;
        Vector4 ratioParams = Vector4.zero;
        if (ratio)
        {
            int down = Mathf.Clamp(beams[0].shadowDownscale, 1, 8);
            int width = Mathf.Max((target.width + down - 1) / down, 1), height = Mathf.Max((target.height + down - 1) / down, 1);
            var desc = new TextureDesc(width, height)
            {
                colorFormat = GraphicsFormat.R16G16B16A16_SFloat, clearBuffer = true, clearColor = Color.clear,
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "LedGi Beam Open",
            };
            TextureHandle rawOpen = renderGraph.CreateTexture(desc);
            desc.name = "LedGi Beam Lit";
            TextureHandle rawLit = renderGraph.CreateTexture(desc);
            desc.clearBuffer = false;
            desc.name = "LedGi Beam Open Resolved";
            ratioOpen = renderGraph.CreateTexture(desc);
            desc.name = "LedGi Beam Lit Resolved";
            ratioLit = renderGraph.CreateTexture(desc);
            var size = new Vector4(1f / width, 1f / height, 0f, 0f);
            ratioParams = new Vector4(1f, size.x, size.y, 0f);

            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass("LedGi Beam Ratio", out PassData data))
            {
                Fill(data, size);
                data.shadowMap = shadowMap;
                builder.UseTexture(shadowMap);
                builder.SetRenderAttachment(rawOpen, 0);
                builder.SetRenderAttachment(rawLit, 1);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
                {
                    d.block.Clear(); // the block outlives the frame, the textures of the render graph do not
                    d.block.SetTexture(DepthId, d.depth);
                    d.block.SetVector(FroxelParamsId, d.froxelParams);
                    d.block.SetTexture(ShadowMapId, d.shadowMap);
                    DrawBeams(ctx.cmd, d, LedGiArea.BeamRatioPass);
                });
            }
            using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass("LedGi Beam Ratio Resolve", out PassData data))
            {
                Fill(data, size);
                data.ratioOpen = rawOpen;
                data.ratioLit = rawLit;
                builder.UseTexture(rawOpen);
                builder.UseTexture(rawLit);
                builder.SetRenderAttachment(ratioOpen, 0);
                builder.SetRenderAttachment(ratioLit, 1);
                builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
                {
                    d.block.Clear();
                    d.block.SetTexture(BeamRatioUId, d.ratioOpen);
                    d.block.SetTexture(BeamRatioSId, d.ratioLit);
                    d.block.SetVector(BeamTargetSizeId, d.targetSize);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, LedGiArea.BeamRatioResolvePass, MeshTopology.Triangles, 3, 1, d.block);
                });
            }
        }

        using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass("LedGi Fog", out PassData data))
        {
            Fill(data, new Vector4(1f / target.width, 1f / target.height, 0f, 0f));
            data.ratioParams = ratioParams;
            data.ratioOpen = ratioOpen;
            data.ratioLit = ratioLit;
            data.shadowMap = shadowMap;
            if (ratio)
            {
                builder.UseTexture(ratioOpen);
                builder.UseTexture(ratioLit);
            }
            else if (anyShadow)
                builder.UseTexture(shadowMap); // the reference ray march reads the shadow maps here
            builder.SetRenderAttachment(resources.activeColorTexture, 0);
            builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
            {
                d.block.Clear();
                d.block.SetTexture(DepthId, d.depth);
                d.block.SetTexture(FroxelsId, d.froxels);
                d.block.SetVector(FroxelParamsId, d.froxelParams);
                ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, LedGiArea.FroxelCompositePass, MeshTopology.Triangles, 3, 1, d.block);
                if (d.beams.Count == 0)
                    return;
                d.block.SetVector(BeamRatioParamsId, d.ratioParams);
                if (d.ratioParams.x > 0.5f)
                {
                    d.block.SetTexture(BeamRatioUId, d.ratioOpen);
                    d.block.SetTexture(BeamRatioSId, d.ratioLit);
                }
                else if (d.shadowMap.IsValid() && d.beams[0].referenceSteps > 0)
                    d.block.SetTexture(ShadowMapId, d.shadowMap);
                DrawBeams(ctx.cmd, d, LedGiArea.SpotBeamPass);
            });
        }
    }

    private void Fill(PassData data, Vector4 targetSize)
    {
        data.material = material;
        data.block = block;
        data.depth = depth;
        data.froxels = froxels;
        data.froxelParams = froxelParams;
        data.beams = beams;
        data.targetSize = targetSize;
        data.ratioParams = Vector4.zero;
        data.shadowMap = TextureHandle.nullHandle;
        data.ratioOpen = TextureHandle.nullHandle;
        data.ratioLit = TextureHandle.nullHandle;
    }

    /// <summary>One draw call per group of lights (a cone per light). The block is copied by each call, so it is reused.</summary>
    private static void DrawBeams(RasterCommandBuffer cmd, PassData d, int pass)
    {
        foreach (LedGiBeams b in d.beams)
            DrawBeams(cmd, d, b, pass);
    }

    private static void DrawBeams(RasterCommandBuffer cmd, PassData d, LedGiBeams b, int pass)
    {
        MaterialPropertyBlock block = d.block;
        block.SetVectorArray(BeamPositionsId, b.positions);
        block.SetVectorArray(BeamColorsId, b.colors);
        block.SetVectorArray(BeamDirectionsId, b.directions);
        block.SetVectorArray(BeamRightsId, b.rights);
        block.SetVectorArray(BeamShadowsId, b.shadows);
        block.SetVector(BeamTargetSizeId, d.targetSize);
        block.SetVector(BeamTableSizeId, b.tableSize);
        foreach (LedGiBeams.Group group in b.groups)
        {
            bool cookie = group.cookie != null && group.table != null;
            block.SetVector(BeamParamsId, new Vector4(b.parameters.x, b.parameters.y, b.parameters.z, group.first));
            block.SetVector(BeamCookieParamsId, new Vector4(cookie ? 1f : 0f, b.referenceSteps, b.area, 0f));
            if (cookie)
            {
                block.SetTexture(BeamCookieId, group.cookie);
                block.SetTexture(BeamTableId, group.table);
                block.SetVector(BeamCookieMaskId, group.mask);
            }
            cmd.DrawProcedural(Matrix4x4.identity, d.material, pass, MeshTopology.Triangles, BeamVertices, group.count, block);
        }
    }
}
