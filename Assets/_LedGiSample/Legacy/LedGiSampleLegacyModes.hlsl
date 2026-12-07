#ifndef LEDGI_SAMPLE_LEGACY_MODES_INCLUDED
#define LEDGI_SAMPLE_LEGACY_MODES_INCLUDED

// MEMO, NOT USED. Receiver modes the sample had before it was reduced to modes 7 and 8 (see LedGiSampleLighting.hlsl).
// Nothing includes this file. The code is kept as it was, for reference:
//  mode 0  LedGiSampleVolume          one merged volume, no shadows (occlusion could be baked into the weights instead:
//                                     BakeJob.occlusion in Editor/LedGiSampleBuilder.cs, used by Legacy/LedGiSampleVolume.cs)
//  mode 1  LedGiSampleRepresentative  comparison: one representative point, the image is read as a point
//  mode 2  LedGiSampleReference       comparison: sum every tile per pixel (no occlusion)
//  mode 4  constant light             flat light used as the benchmark baseline
//  mode 5  LedGiSamplePanels(.., 1)   per-panel volumes x per-panel shadow maps, filtered per pixel (PCSS-like)
//  mode 6  LedGiSamplePanels(.., 0)   per-panel volumes only (no shadows)
//  mode 7  LedGiSamplePanels(.., 2)   per-panel volumes x screen-space shadow mask (still alive in the main file)
// To revive one, include this file after LedGiSampleLighting.hlsl and call LedGiShadeLegacyLight from LedGiShade.
// The C# side set these globals for modes 1 and 2 (Legacy/LedGiSampleVolume.cs still does).

#define LEDGI_MODE_VOLUME 0
#define LEDGI_MODE_REPRESENTATIVE 1
#define LEDGI_MODE_REFERENCE 2
#define LEDGI_MODE_CONST 4
#define LEDGI_MODE_SHADOWED 5
#define LEDGI_MODE_PER_PANEL 6

TEXTURE3D(_LedGiGeoF);
TEXTURE2D(_LedGiVideo);
TEXTURE2D(_LedGiTiles);
float4 _LedGiLedOrigin;   // xyz: corner of the LED panel at UV (0,0)
float4 _LedGiLedAxisX;    // xyz: edge along U (full length)
float4 _LedGiLedAxisY;    // xyz: edge along V (full length)
float4 _LedGiLedNormal;   // xyz: normal of the emitting side
float4 _LedGiTileCount;   // xy: tile counts
float4 _LedGiVideoSize;   // xy: image size in pixels

LedGiLight LedGiSampleVolume(float3 positionWS, float3 N, float3 R, float perceptualRoughness)
{
    float3 uvw = LedGiVolumeUVW(positionWS, N);
    float4 shR = SAMPLE_TEXTURE3D_LOD(_LedGiShR, ledgi_linear_clamp_sampler, uvw, 0);
    float4 shG = SAMPLE_TEXTURE3D_LOD(_LedGiShG, ledgi_linear_clamp_sampler, uvw, 0);
    float4 shB = SAMPLE_TEXTURE3D_LOD(_LedGiShB, ledgi_linear_clamp_sampler, uvw, 0);

    LedGiLight o;
    o.diffuse = float3(LedGiEvalL1(shR, N, 1.0), LedGiEvalL1(shG, N, 1.0), LedGiEvalL1(shB, N, 1.0));
    float sharpen = LedGiSpecularSharpen(perceptualRoughness);
    o.specular = float3(LedGiEvalL1(shR, R, sharpen), LedGiEvalL1(shG, R, sharpen), LedGiEvalL1(shB, R, sharpen));
    return o;
}

// Reads the volume of each panel and sums them, each multiplied by its visible fraction.
LedGiLight LedGiSamplePanels(float3 positionWS, float3 N, float3 R, float perceptualRoughness, int shadowMode)
{
    float3 uvw = LedGiVolumeUVW(positionWS, N);
    float sharpen = LedGiSpecularSharpen(perceptualRoughness);
    float4 cs = TransformWorldToHClip(positionWS);
    float angle = LedGiNoise((cs.xy / cs.w * 0.5 + 0.5) * _ScreenParams.xy) * 6.2831853;
    int count = (int)_LedGiAtlasParams.x;
    float3 mask = 1.0;
    [branch]
    if (shadowMode == 2)
    {
        float2 suv = cs.xy / cs.w * 0.5 + 0.5;
        if (_ProjectionParams.x < 0.0)
            suv.y = 1.0 - suv.y;
        mask = LedGiSampleShadowMask(suv, cs.w);
    }

    LedGiLight o;
    o.diffuse = 0.0;
    o.specular = 0.0;
    for (int p = 0; p < count; p++)
    {
        float3 a = LedGiAtlasUVW(uvw, p);
        float4 shR = SAMPLE_TEXTURE3D_LOD(_LedGiShR, ledgi_linear_clamp_sampler, a, 0);
        float4 shG = SAMPLE_TEXTURE3D_LOD(_LedGiShG, ledgi_linear_clamp_sampler, a, 0);
        float4 shB = SAMPLE_TEXTURE3D_LOD(_LedGiShB, ledgi_linear_clamp_sampler, a, 0);
        float3 d = float3(LedGiEvalL1(shR, N, 1.0), LedGiEvalL1(shG, N, 1.0), LedGiEvalL1(shB, N, 1.0));
        float3 s = float3(LedGiEvalL1(shR, R, sharpen), LedGiEvalL1(shG, R, sharpen), LedGiEvalL1(shB, R, sharpen));
        float front = LedGiPanelFront(p, positionWS);
        float vis = p < 3 ? mask[min(p, 2)] : 1.0; // the mask holds three panels; the others are not shadowed in mode 7
        [branch]
        if (shadowMode == 1 && front > 0.0 && max(max(d.r, d.g), max(d.b, max(s.r, max(s.g, s.b)))) > _LedGiShadowTaps.z)
            vis = LedGiPanelShadow(p, positionWS, N, angle + p * 2.1);
        vis *= front;
        o.diffuse += vis * d;
        o.specular += vis * s;
    }
    return o;
}

// Comparison. The shape term comes from the volume; only the color is read from the one pixel the representative direction hits.
LedGiLight LedGiSampleRepresentative(float3 positionWS, float3 N, float3 R, float perceptualRoughness)
{
    float3 uvw = LedGiVolumeUVW(positionWS, N);
    float4 gf = SAMPLE_TEXTURE3D_LOD(_LedGiGeoF, ledgi_linear_clamp_sampler, uvw, 0);
    float3 dir = normalize(gf.xyz + float3(0.0, 0.0, 1e-6));

    float denom = dot(dir, _LedGiLedNormal.xyz);
    float t = dot(_LedGiLedOrigin.xyz - positionWS, _LedGiLedNormal.xyz) / min(denom, -1e-4);
    float3 rel = positionWS + dir * t - _LedGiLedOrigin.xyz;
    float2 uv = float2(dot(rel, _LedGiLedAxisX.xyz) / dot(_LedGiLedAxisX.xyz, _LedGiLedAxisX.xyz),
                       dot(rel, _LedGiLedAxisY.xyz) / dot(_LedGiLedAxisY.xyz, _LedGiLedAxisY.xyz));
    int2 texel = int2(saturate(uv) * (_LedGiVideoSize.xy - 1.0) + 0.5);
    float3 c = LOAD_TEXTURE2D_LOD(_LedGiVideo, texel, 0).rgb * _LedGiParams.x;

    float4 basis = float4(gf.xyz * 0.5, gf.w * 0.25);
    LedGiLight o;
    o.diffuse = c * LedGiEvalL1(basis, N, 1.0);
    o.specular = c * LedGiEvalL1(basis, R, LedGiSpecularSharpen(perceptualRoughness));
    return o;
}

// Comparison. Sums every tile per pixel as point lights. No occlusion. Specular still uses the volume.
LedGiLight LedGiSampleReference(float3 positionWS, float3 N, float3 R, float perceptualRoughness)
{
    LedGiLight o = LedGiSampleVolume(positionWS, N, R, perceptualRoughness);

    int tx = (int)_LedGiTileCount.x;
    int ty = (int)_LedGiTileCount.y;
    float3 ax = _LedGiLedAxisX.xyz / tx;
    float3 ay = _LedGiLedAxisY.xyz / ty;
    float area = length(ax) * length(ay);
    float3 sum = 0.0;
    [loop]
    for (int j = 0; j < ty; j++)
    {
        [loop]
        for (int i = 0; i < tx; i++)
        {
            float3 center = _LedGiLedOrigin.xyz + ax * (i + 0.5) + ay * (j + 0.5);
            float3 d = center - positionWS;
            float d2 = dot(d, d);
            float3 w = d * rsqrt(d2);
            float cosL = saturate(dot(_LedGiLedNormal.xyz, -w));
            float cosR = saturate(dot(N, w));
            float3 c = LOAD_TEXTURE2D_LOD(_LedGiTiles, int2(i, j), 0).rgb;
            sum += c * (area * cosL * cosR / (PI * d2 + area));
        }
    }
    o.diffuse = sum * _LedGiParams.x;
    return o;
}

// The old dispatch inside LedGiShade.
LedGiLight LedGiShadeLegacyLight(float3 positionWS, float3 N, float3 R, float perceptualRoughness, int mode)
{
    LedGiLight l;
    if (mode == LEDGI_MODE_CONST)
    {
        l.diffuse = 0.1;
        l.specular = 0.1;
    }
    else if (mode == LEDGI_MODE_SHADOWED || mode == LEDGI_MODE_PER_PANEL || mode == LEDGI_MODE_MASK)
        l = LedGiSamplePanels(positionWS, N, R, perceptualRoughness, mode == LEDGI_MODE_SHADOWED ? 1 : (mode == LEDGI_MODE_MASK ? 2 : 0));
    else if (mode == LEDGI_MODE_RATIO)
        l = LedGiSampleMergedRatio(positionWS, N, R, perceptualRoughness);
    else if (mode == LEDGI_MODE_REPRESENTATIVE)
        l = LedGiSampleRepresentative(positionWS, N, R, perceptualRoughness);
    else if (mode == LEDGI_MODE_REFERENCE)
        l = LedGiSampleReference(positionWS, N, R, perceptualRoughness);
    else
        l = LedGiSampleVolume(positionWS, N, R, perceptualRoughness);
    return l;
}

#endif // LEDGI_SAMPLE_LEGACY_MODES_INCLUDED
