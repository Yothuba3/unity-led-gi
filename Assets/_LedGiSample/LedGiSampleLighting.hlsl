#ifndef LEDGI_SAMPLE_LIGHTING_INCLUDED
#define LEDGI_SAMPLE_LIGHTING_INCLUDED

// Receiver side of the LED panel GI sample. Reads the volume (L1 spherical harmonics) three times and
// evaluates diffuse along the normal and specular along the reflection (both non-linear). The material BRDF sets the balance.

#define LEDGI_MODE_VOLUME 0          // the proposed method
#define LEDGI_MODE_REPRESENTATIVE 1  // comparison: one representative point, the image is read as a point
#define LEDGI_MODE_REFERENCE 2       // comparison: sum every tile per pixel (no occlusion)
#define LEDGI_MODE_OFF 3
#define LEDGI_MODE_CONST 4
#define LEDGI_MODE_SHADOWED 5        // per-panel volumes x per-panel shadow maps
#define LEDGI_MODE_PER_PANEL 6       // comparison: per-panel volumes only (no shadows)
#define LEDGI_MODE_MASK 7            // shadows read from a screen-space mask (rendered beforehand at low resolution)
#define LEDGI_MAX_PANELS 4           // maximum number of panels

TEXTURE3D(_LedGiShR);
TEXTURE3D(_LedGiShG);
TEXTURE3D(_LedGiShB);
TEXTURE3D(_LedGiGeoF);
TEXTURE2D(_LedGiVideo);
TEXTURE2D(_LedGiTiles);
SamplerState ledgi_linear_clamp_sampler;

float4 _LedGiVolMin;      // xyz: minimum corner of the volume
float4 _LedGiVolInvSize;  // xyz: 1 / size
float4 _LedGiLedOrigin;   // xyz: corner of the LED panel at UV (0,0)
float4 _LedGiLedAxisX;    // xyz: edge along U (full length)
float4 _LedGiLedAxisY;    // xyz: edge along V (full length)
float4 _LedGiLedNormal;   // xyz: normal of the emitting side
float4 _LedGiParams;      // x: intensity, y: offset along the normal, z: receiver mode
float4 _LedGiTileCount;   // xy: tile counts
float4 _LedGiVideoSize;   // xy: image size in pixels

struct LedGiLight
{
    float3 diffuse;   // irradiance / pi
    float3 specular;  // light from the reflection direction (radiance blurred by roughness)
};

float3 LedGiVolumeUVW(float3 positionWS, float3 normalWS)
{
    return (positionWS + normalWS * _LedGiParams.y - _LedGiVolMin.xyz) * _LedGiVolInvSize.xyz;
}

// Non-linear L1 reconstruction (Geomerics). Evaluated linearly, shadow edges become kinked and the
// light direction is 25% too dark. The more directional the light, the closer to a rounded cubic lobe.
// sharpen > 1 narrows the lobe (the total is preserved).
float LedGiEvalL1(float4 sh, float3 dir, float sharpen)
{
    float r0 = max(sh.w, 1e-6);
    float3 r1 = sh.xyz * 0.5;
    float lenR1 = length(r1);
    float ratio = saturate(lenR1 / r0);
    float q = saturate(0.5 * (1.0 + dot(r1, dir) / max(lenR1, 1e-6)));
    float p = (1.0 + 2.0 * ratio) * sharpen;
    float a = (1.0 - ratio) / (1.0 + ratio);
    return sh.w * (a + (1.0 - a) * (p + 1.0) * pow(max(q, 1e-4), p));
}

// Smoother surfaces narrow the reflection lobe a little. Mirror-like reflections are left to SSR, so this stays a broad light.
float LedGiSpecularSharpen(float perceptualRoughness)
{
    return lerp(2.0, 1.0, perceptualRoughness);
}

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

// ---- Per-panel shadow maps ----
TEXTURE2D_ARRAY(_LedGiShadowMaps);            // distance seen from the panel center (forward component, m)
SamplerState ledgi_shadow_point_clamp_sampler;
float4x4 _LedGiShadowVP[LEDGI_MAX_PANELS];    // world -> shadow map clip space (w is the forward distance)
float4 _LedGiShadowParams;                    // x: light size (m), y: tan(half field of view), z: depth bias (m), w: offset along the normal (m)
float4 _LedGiShadowTaps;                      // x: blocker search samples, y: filter samples, z: panels darker than this skip the shadow test
TEXTURE2D(_LedGiShadowMask);                  // rgb: visible fraction of panels 0..2 (screen space), a: forward distance of that pixel (m)
float4 _LedGiShadowMaskSize;                  // xy: mask size in pixels, zw: 1 / size
float4 _LedGiAtlasParams;                     // x: panel count, y: voxels along x of one panel
float4 _LedGiPanelPlanes[LEDGI_MAX_PANELS];   // xyz: normal of the emitting side, w: -dot(normal, point on the panel)
float4 _LedGiPanelClip;                       // x: 1 / distance over which the light fades behind the panel (m). 0 disables it

// Behind a panel, that panel gives no light.
// Voxel interpolation alone leaks the front-side light one voxel behind the panel.
float LedGiPanelFront(int panel, float3 positionWS)
{
    float d = dot(_LedGiPanelPlanes[panel].xyz, positionWS) + _LedGiPanelPlanes[panel].w;
    return _LedGiPanelClip.x > 0.0 ? saturate(d * _LedGiPanelClip.x + 1.0) : 1.0;
}

float LedGiNoise(float2 pixel)
{
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}

float2 LedGiDisk(int i, int count, float angle)
{
    float r = sqrt((i + 0.5) / count);
    float a = i * 2.39996323 + angle;
    return r * float2(cos(a), sin(a));
}

// For the fog: a hard shadow with a single lookup
float LedGiPanelShadowHard(int panel, float3 positionWS)
{
    float4 clip = mul(_LedGiShadowVP[panel], float4(positionWS, 1.0));
    if (clip.w <= 0.05)
        return 1.0;
    float2 uv = clip.xy / clip.w * 0.5 + 0.5;
    if (any(uv < 0.0) || any(uv > 1.0))
        return 1.0;
    if (_LedGiAtlasParams.z > 0.5)
        uv.y = 1.0 - uv.y;
    float blocker = SAMPLE_TEXTURE2D_ARRAY_LOD(_LedGiShadowMaps, ledgi_shadow_point_clamp_sampler, uv, panel, 0).r;
    return blocker >= clip.w - _LedGiShadowParams.z * 2.0 ? 1.0 : 0.0;
}

// For surfaces: blur by a penumbra width derived from the blocker distance (area-light look, tight at contact)
float LedGiPanelShadow(int panel, float3 positionWS, float3 N, float angle)
{
    float4 clip = mul(_LedGiShadowVP[panel], float4(positionWS + N * _LedGiShadowParams.w, 1.0));
    float zr = clip.w;
    if (zr <= 0.05)
        return 1.0;
    float2 uv = clip.xy / zr * 0.5 + 0.5;
    if (any(uv < 0.0) || any(uv > 1.0))
        return 1.0;
    if (_LedGiAtlasParams.z > 0.5)
        uv.y = 1.0 - uv.y;

    float halfLight = _LedGiShadowParams.x * 0.5;
    float invFrustum = 1.0 / (2.0 * _LedGiShadowParams.y); // uv width per meter at a distance of 1 m
    float bias = _LedGiShadowParams.z;

    // blocker search
    int searchCount = (int)_LedGiShadowTaps.x;
    float zbMin = max(0.4, zr * 0.25);
    float searchRadius = halfLight * (zr - zbMin) / zr * invFrustum / zbMin;
    float blockerSum = 0.0;
    float blockerCount = 0.0;
    [loop]
    for (int i = 0; i < searchCount; i++)
    {
        float2 o = LedGiDisk(i, searchCount, angle) * searchRadius;
        float d = SAMPLE_TEXTURE2D_ARRAY_LOD(_LedGiShadowMaps, ledgi_shadow_point_clamp_sampler, uv + o, panel, 0).r;
        if (d < zr - bias)
        {
            blockerSum += d;
            blockerCount += 1.0;
        }
    }
    if (blockerCount < 0.5)
        return 1.0;

    float zb = blockerSum / blockerCount;
    float penumbra = halfLight * (zr - zb) / max(zb, 0.05); // half width of the penumbra on the receiver (m)
    float filterRadius = max(penumbra * invFrustum / zr, 0.0006);

    int filterCount = (int)_LedGiShadowTaps.y;
    float lit = 0.0;
    [loop]
    for (int j = 0; j < filterCount; j++)
    {
        float2 o = LedGiDisk(j, filterCount, angle + 1.7) * filterRadius;
        float d = SAMPLE_TEXTURE2D_ARRAY_LOD(_LedGiShadowMaps, ledgi_shadow_point_clamp_sampler, uv + o, panel, 0).r;
        lit += d >= zr - bias ? 1.0 : 0.0;
    }
    return lit / filterCount;
}

float3 LedGiAtlasUVW(float3 uvw, int panel)
{
    float nx = _LedGiAtlasParams.y;
    float u = clamp(uvw.x, 0.5 / nx, 1.0 - 0.5 / nx);
    return float3((u + panel) / _LedGiAtlasParams.x, uvw.y, uvw.z);
}

// Weight that only mixes pixels at a similar distance, so a near object and the surface behind it do not blend.
float LedGiDepthWeight(float sampleDistance, float distance)
{
    float x = (sampleDistance - distance) / (0.05 * distance + 0.03);
    return exp(-x * x);
}

// Upsamples the low-resolution mask, preferring pixels at a similar distance (silhouettes stay clean).
float3 LedGiSampleShadowMask(float2 uv, float distance)
{
    float2 t = uv * _LedGiShadowMaskSize.xy - 0.5;
    float2 f = frac(t);
    float2 base = (floor(t) + 0.5) * _LedGiShadowMaskSize.zw;
    float3 sum = 0.0;
    float weightSum = 0.0;
    for (int j = 0; j < 2; j++)
    {
        for (int i = 0; i < 2; i++)
        {
            float4 m = SAMPLE_TEXTURE2D_LOD(_LedGiShadowMask, ledgi_shadow_point_clamp_sampler,
                                            base + float2(i, j) * _LedGiShadowMaskSize.zw, 0);
            float w = (i == 0 ? 1.0 - f.x : f.x) * (j == 0 ? 1.0 - f.y : f.y);
            w = (w + 0.01) * LedGiDepthWeight(m.a, distance) + 1e-5;
            sum += m.rgb * w;
            weightSum += w;
        }
    }
    return sum / weightSum;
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
        float vis = mask[p];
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

// Environment BRDF: same approximation as URP Lit (surface reduction x Fresnel lerp).
float3 LedGiShade(float3 positionWS, float3 N, float3 V, float3 baseColor, float metallic, float smoothness, int mode)
{
    if (mode == LEDGI_MODE_OFF)
        return 0.0;

    float perceptualRoughness = 1.0 - smoothness;
    float alpha = max(perceptualRoughness * perceptualRoughness, 0.002);
    float3 f0 = lerp(0.04, baseColor, metallic);
    float3 albedo = baseColor * (1.0 - metallic) * 0.96;
    float NoV = saturate(dot(N, V));
    float3 R = reflect(-V, N);

    LedGiLight l;
    if (mode == LEDGI_MODE_CONST)
    {
        l.diffuse = 0.1;
        l.specular = 0.1;
    }
    else if (mode == LEDGI_MODE_SHADOWED || mode == LEDGI_MODE_PER_PANEL || mode == LEDGI_MODE_MASK)
        l = LedGiSamplePanels(positionWS, N, R, perceptualRoughness, mode == LEDGI_MODE_SHADOWED ? 1 : (mode == LEDGI_MODE_MASK ? 2 : 0));
    else if (mode == LEDGI_MODE_REPRESENTATIVE)
        l = LedGiSampleRepresentative(positionWS, N, R, perceptualRoughness);
    else if (mode == LEDGI_MODE_REFERENCE)
        l = LedGiSampleReference(positionWS, N, R, perceptualRoughness);
    else
        l = LedGiSampleVolume(positionWS, N, R, perceptualRoughness);

    float reflectivity = lerp(0.04, 1.0, metallic);
    float grazing = saturate(smoothness + reflectivity);
    float fresnel = Pow4(1.0 - NoV);
    float3 specBRDF = lerp(f0, grazing, fresnel) / (alpha * alpha + 1.0);
    return albedo * l.diffuse + specBRDF * l.specular;
}

#endif // LEDGI_SAMPLE_LIGHTING_INCLUDED
