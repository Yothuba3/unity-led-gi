using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Adds the fog that LedGiSampleStage marched before the camera started to the camera color.
/// LedGiSampleStage enqueues it per camera, so no renderer feature has to be set up.
/// </summary>
public sealed class LedGiSampleFogCompositePass : ScriptableRenderPass
{
    private const int CompositePass = 2;
    private static readonly int SourceId = Shader.PropertyToID("_LedGiFogSource");
    private static readonly int SourceSizeId = Shader.PropertyToID("_LedGiFogSourceSize");
    private static readonly int DepthId = Shader.PropertyToID("_LedGiFogDepth");

    private Material material;
    private RenderTexture source;
    private RenderTexture depth;
    private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();

    private sealed class PassData
    {
        public Material material;
        public MaterialPropertyBlock block;
    }

    public LedGiSampleFogCompositePass()
    {
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
    }

    public void Setup(Material fogMaterial, RenderTexture fog, RenderTexture fogDepth)
    {
        material = fogMaterial;
        source = fog;
        depth = fogDepth;
    }

    public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
    {
        if (material == null || source == null || depth == null)
            return;
        UniversalResourceData resources = frameData.Get<UniversalResourceData>();
        using (IRasterRenderGraphBuilder builder = renderGraph.AddRasterRenderPass("LedGiSample Fog", out PassData data))
        {
            block.SetTexture(SourceId, source);
            block.SetTexture(DepthId, depth);
            block.SetVector(SourceSizeId, new Vector4(source.width, source.height, 1f / source.width, 1f / source.height));
            data.material = material;
            data.block = block;
            builder.SetRenderAttachment(resources.activeColorTexture, 0);
            builder.SetRenderFunc((PassData d, RasterGraphContext ctx) =>
                ctx.cmd.DrawProcedural(Matrix4x4.identity, d.material, CompositePass, MeshTopology.Triangles, 3, 1, d.block));
        }
    }
}
