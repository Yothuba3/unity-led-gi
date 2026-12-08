// MEMO, NOT USED. The earlier fog of the LED panel GI sample: a ray march per screen pixel.
// Nothing includes this file. It is kept to document the method that the froxel fog replaced
// (LedGiSample.compute: FogInject / FogIntegrate, LedGiSampleFog.shader: FroxelComposite).
//
// How it worked
//   1. The scene depth was drawn once more from the camera (forward distance, LedGiSampleDepth.shader).
//   2. FragMarch ran at reduced resolution (fogDownscale, 2 by default). For every pixel it marched the part of the view
//      ray inside the volume in fogSteps steps (32 to 48); at each step and for each panel it read one hard shadow-map
//      sample and the constant SH term of that panel's volume (three 3D texture reads, one per color channel).
//   3. Two passes of the depth-aware blur (FragBlur, still in LedGiSampleFog.shader).
//   4. FragComposite upsampled the result with depth-aware weights and added it to the camera color.
//
// Why it was replaced
//   At 3840 x 2160 with 48 steps and 3 panels this is about 100 million samples (1.5 billion texture reads) per frame:
//   about 4.3 ms on an RTX 5070 Ti, against about 0.35 ms for the froxel fog, with almost the same picture.
//   The march resolves light shafts thinner than a froxel, which is the one thing the froxel fog loses.
//
// To revive it: paste the two functions back into LedGiSampleFog.shader (they use _LedGiFogSource, _LedGiFogSourceSize and
// the helpers of LedGiSampleLighting.hlsl), add a pass for each, and restore the C# driver at the end of this file.

#ifndef LEDGI_SAMPLE_LEGACY_FOG_INCLUDED
#define LEDGI_SAMPLE_LEGACY_FOG_INCLUDED

float4 _LedGiFogSourceSize;  // xy: size of _LedGiFogSource in pixels, zw: 1 / size
// _LedGiFogParams.z was the number of steps.

float4 FragMarch(FogVaryings i) : SV_Target
{
    float2 ruv = i.uv;
    if (_LedGiFogParams.w > 0.5)
        ruv.y = 1.0 - ruv.y;
    float3 ray = lerp(lerp(_LedGiFogRayBL.xyz, _LedGiFogRayBR.xyz, ruv.x),
                      lerp(_LedGiFogRayTL.xyz, _LedGiFogRayTR.xyz, ruv.x), ruv.y);
    float sceneDistance = SAMPLE_TEXTURE2D_LOD(_LedGiFogDepth, ledgi_fog_point_clamp_sampler, i.uv, 0).r;
    // The fog exists only inside the volume, so march only the part of the ray that crosses it.
    // Steps and extinction are not spent on the empty space between the camera and the volume.
    float3 safeRay = float3(abs(ray.x) < 1e-6 ? 1e-6 : ray.x, abs(ray.y) < 1e-6 ? 1e-6 : ray.y, abs(ray.z) < 1e-6 ? 1e-6 : ray.z);
    float3 tA = (_LedGiVolMin.xyz - _LedGiFogCamPos.xyz) / safeRay;
    float3 tB = (_LedGiVolMin.xyz + 1.0 / _LedGiVolInvSize.xyz - _LedGiFogCamPos.xyz) / safeRay;
    float3 tLow = min(tA, tB);
    float3 tHigh = max(tA, tB);
    float tStart = max(max(tLow.x, max(tLow.y, tLow.z)), 0.0);
    float tEnd = min(min(tHigh.x, min(tHigh.y, tHigh.z)), min(sceneDistance, tStart + _LedGiFogParams.y));
    if (tEnd <= tStart)
        return float4(0.0, 0.0, 0.0, min(sceneDistance, LEDGI_FAR_DISTANCE));
    int steps = (int)_LedGiFogParams.z;
    float dt = (tEnd - tStart) / steps;
    float stepLength = dt * length(ray);
    float sigma = _LedGiFogParams.x;
    float jitter = LedGiNoise(i.positionCS.xy);
    int panels = (int)_LedGiAtlasParams.x;

    float3 sum = 0.0;
    float transmittance = 1.0;
    for (int s = 0; s < steps; s++)
    {
        float3 p = _LedGiFogCamPos.xyz + ray * (tStart + (s + jitter) * dt);
        float3 uvw = saturate((p - _LedGiVolMin.xyz) * _LedGiVolInvSize.xyz);
        {
            float3 light = 0.0;
            for (int k = 0; k < panels; k++)
            {
                float vis = LedGiPanelShadowHard(k, p) * LedGiPanelFront(k, p);
                if (vis > 0.0)
                {
                    float3 a = LedGiAtlasUVW(uvw, k);
                    // isotropic scattering, so only the mean radiance over all directions (the constant term) is used
                    light += float3(SAMPLE_TEXTURE3D_LOD(_LedGiShR, ledgi_linear_clamp_sampler, a, 0).w,
                                    SAMPLE_TEXTURE3D_LOD(_LedGiShG, ledgi_linear_clamp_sampler, a, 0).w,
                                    SAMPLE_TEXTURE3D_LOD(_LedGiShB, ledgi_linear_clamp_sampler, a, 0).w);
                }
            }
            // LED bars (experiment): their own merged volume, no shadows
            [branch]
            if (_LedGiBarParams.x > 0.5)
            {
                float3 b = (p - _LedGiBarVolMin.xyz) * _LedGiBarVolInvSize.xyz;
                if (all(b >= 0.0) && all(b <= 1.0))
                    light += float3(SAMPLE_TEXTURE3D_LOD(_LedGiBarShR, ledgi_linear_clamp_sampler, b, 0).w,
                                    SAMPLE_TEXTURE3D_LOD(_LedGiBarShG, ledgi_linear_clamp_sampler, b, 0).w,
                                    SAMPLE_TEXTURE3D_LOD(_LedGiBarShB, ledgi_linear_clamp_sampler, b, 0).w);
            }
            sum += transmittance * light * sigma * stepLength;
        }
        transmittance *= exp(-sigma * stepLength);
    }
    // a holds the distance (the blur and the upsample only mix pixels at a similar distance)
    return float4(sum, min(sceneDistance, LEDGI_FAR_DISTANCE));
}


// Upsamples the low-resolution fog, preferring pixels at a similar distance, then adds it.
float4 FragComposite(FogVaryings i) : SV_Target
{
    float distance = min(SAMPLE_TEXTURE2D_LOD(_LedGiFogDepth, ledgi_fog_point_clamp_sampler, i.uv, 0).r, LEDGI_FAR_DISTANCE);
    float2 t = i.uv * _LedGiFogSourceSize.xy - 0.5;
    float2 f = frac(t);
    float2 base = (floor(t) + 0.5) * _LedGiFogSourceSize.zw;
    float3 sum = 0.0;
    float weightSum = 0.0;
    for (int y = 0; y < 2; y++)
    {
        for (int x = 0; x < 2; x++)
        {
            float4 c = SAMPLE_TEXTURE2D_LOD(_LedGiFogSource, ledgi_fog_point_clamp_sampler, base + float2(x, y) * _LedGiFogSourceSize.zw, 0);
            float w = (x == 0 ? 1.0 - f.x : f.x) * (y == 0 ? 1.0 - f.y : f.y);
            w = (w + 0.01) * LedGiDepthWeight(c.a, distance) + 1e-5;
            sum += c.rgb * w;
            weightSum += w;
        }
    }
    return float4(sum / weightSum, 0.0);
}

#endif // LEDGI_SAMPLE_LEGACY_FOG_INCLUDED

/* C# driver (was LedGiSampleStage.AppendFogMarch; fields: public int fogDownscale = 2, public int fogSteps = 32,
   private RenderTexture fogA, fogB). The composite pass then added fogA to the camera color.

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
*/
