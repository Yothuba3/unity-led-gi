#ifndef LEDGI_SAMPLE_LIGHTING_INCLUDED
#define LEDGI_SAMPLE_LIGHTING_INCLUDED

// Receiver side of the LED panel GI sample. Two ways to light a surface are kept here:
//  mode 7: reads each panel's volume (L1 spherical harmonics, three reads per panel) and multiplies it by that panel's
//          visible fraction, taken from a screen-space shadow mask rendered beforehand at low resolution
//  mode 8: reads one merged volume (three reads, whatever the panel count) and multiplies it by a screen-space ratio
//          of shadowed to unshadowed light, also rendered beforehand at low resolution
// Diffuse is evaluated along the normal and specular along the reflection (both non-linear). The material BRDF sets the balance.
// The other receiver modes this sample used to have are kept, unused, in Legacy/LedGiLegacyModes.hlsl.

#define LEDGI_MODE_OFF 3             // no LED light
#define LEDGI_MODE_MASK 7            // per-panel volumes x screen-space shadow mask
#define LEDGI_MODE_RATIO 8           // one merged volume x screen-space ratio of shadowed to unshadowed light
#define LEDGI_MAX_PANELS 16          // maximum number of panels (LedGiStage.MaxPanels)

TEXTURE3D(_LedGiShR);
TEXTURE3D(_LedGiShG);
TEXTURE3D(_LedGiShB);
SamplerState ledgi_linear_clamp_sampler;

float4 _LedGiVolMin;      // xyz: minimum corner of the volume
float4 _LedGiVolInvSize;  // xyz: 1 / size
float4 _LedGiParams;      // x: intensity, y: offset along the normal, z: receiver mode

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

// ---- Per-panel shadow maps ----
TEXTURE2D_ARRAY(_LedGiShadowMaps);            // distance seen from the panel center (forward component, m)
SamplerState ledgi_shadow_point_clamp_sampler;
float4x4 _LedGiPanelShadowVP[LEDGI_MAX_PANELS];    // world -> shadow map clip space (w is the forward distance)
float4 _LedGiShadowParams;                    // x: light size (m), y: tan(half field of view), z: depth bias (m), w: offset along the normal (m)
float4 _LedGiShadowTaps;                      // x: blocker search samples, y: filter samples, z: panels darker than this skip the shadow test, w: pull-back of the shadow map's eye behind the panel (m)
TEXTURE2D(_LedGiShadowMask);                  // rgb: visible fraction of panels 0..2 (screen space), a: forward distance of that pixel (m)
float4 _LedGiShadowMaskSize;                  // xy: mask size in pixels, zw: 1 / size
float4 _LedGiAtlasParams;                     // x: number of volumes packed side by side, y: voxels along x of one volume, z: flip the shadow maps, w: 1 when the merged volume holds the bars
TEXTURE3D(_LedGiMergedShR);                   // mode 8: every panel and the bars in one volume
TEXTURE3D(_LedGiMergedShG);
TEXTURE3D(_LedGiMergedShB);
float4 _LedGiPanelPlaneArray[LEDGI_MAX_PANELS];   // xyz: normal of the emitting side, w: -dot(normal, point on the panel)
float4 _LedGiPanelClip;                       // x: 1 / distance over which the light fades behind the panel (m). 0 disables it
                                              // y: number of slots with a shadow map. After them come, if any panel casts no shadows, the two shared volumes

float4 _LedGiFlatParams;                      // x: number of panels that cast no shadows, y: width of the soft edge around their rectangles (m)
float4 _LedGiFlatPlanes[LEDGI_MAX_PANELS];    // xyz: normal of the emitting side, w: -dot(normal, point on the panel)
float4 _LedGiFlatOrigins[LEDGI_MAX_PANELS];   // xyz: corner at UV (0,0), w: how close to the panel's plane the read position is moved (m)
float4 _LedGiFlatAxesX[LEDGI_MAX_PANELS];     // xyz: direction of the edge along U, w: its length (m)
float4 _LedGiFlatAxesY[LEDGI_MAX_PANELS];

// Panels that cast no shadows share volumes, so their light cannot be cut off behind each of them by a plane.
// Two shared volumes are kept instead. The first holds every such panel on both of its sides (the bake mirrors the
// light behind a panel), which is right wherever the point is in front of all of them. The second leaves each panel out
// of the voxels behind it, and is used wherever the point is behind one of them. Next to a panel the second volume
// changes within one cell, so there the read position is moved away from the panel's plane until every voxel it
// touches lies on the point's own side: the cut is then exactly at the panel, and the other panels' light is kept.

// True when the point is behind one of the panels that cast no shadows.
bool LedGiFlatBehind(float3 positionWS)
{
    int count = min((int)_LedGiFlatParams.x, LEDGI_MAX_PANELS);
    for (int i = 0; i < count; i++)
    {
        if (dot(_LedGiFlatPlanes[i].xyz, positionWS) + _LedGiFlatPlanes[i].w < 0.0)
            return true;
    }
    return false;
}

// How far to move the read position for the second shared volume (world space).
float3 LedGiFlatOffset(float3 positionWS)
{
    float3 offset = 0.0;
    int count = min((int)_LedGiFlatParams.x, LEDGI_MAX_PANELS);
    for (int i = 0; i < count; i++)
    {
        float d = dot(_LedGiFlatPlanes[i].xyz, positionWS) + _LedGiFlatPlanes[i].w;
        float depth = _LedGiFlatOrigins[i].w;
        if (abs(d) >= depth)
            continue;
        float3 r = positionWS - _LedGiFlatOrigins[i].xyz;
        float u = dot(r, _LedGiFlatAxesX[i].xyz);
        float v = dot(r, _LedGiFlatAxesY[i].xyz);
        float outside = max(max(-u, u - _LedGiFlatAxesX[i].w), max(-v, v - _LedGiFlatAxesY[i].w));
        // the whole rectangle and one cell around it, fading out over the next cell
        float inside = saturate(2.0 - outside / max(_LedGiFlatParams.y, 1e-4));
        offset += _LedGiFlatPlanes[i].xyz * ((d < 0.0 ? -1.0 : 1.0) * (depth - abs(d)) * inside);
    }
    return offset;
}

// Outside the volume a read repeats the outermost voxels, so behind a panel that lies on that side the shared light
// cannot be told apart: it is dropped there. Returns 1 everywhere else.
float LedGiFlatFront(float3 positionWS)
{
    float3 uvw = (positionWS - _LedGiVolMin.xyz) * _LedGiVolInvSize.xyz;
    if (all(uvw >= 0.0) && all(uvw <= 1.0))
        return 1.0;
    float keep = 1.0;
    int count = min((int)_LedGiFlatParams.x, LEDGI_MAX_PANELS);
    for (int i = 0; i < count; i++)
    {
        float d = dot(_LedGiFlatPlanes[i].xyz, positionWS) + _LedGiFlatPlanes[i].w;
        keep *= 1.0 - saturate(-d * _LedGiPanelClip.x);
    }
    return keep;
}

// Behind a panel, that panel gives no light.
// Voxel interpolation alone leaks the front-side light one voxel behind the panel.
float LedGiPanelFront(int panel, float3 positionWS)
{
    if (panel >= (int)_LedGiPanelClip.y)
        return LedGiFlatFront(positionWS); // the shared slot
    float d = dot(_LedGiPanelPlaneArray[panel].xyz, positionWS) + _LedGiPanelPlaneArray[panel].w;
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
    if (panel >= (int)_LedGiPanelClip.y)
        return 1.0; // the shared slot: no shadow map
    float4 clip = mul(_LedGiPanelShadowVP[panel], float4(positionWS, 1.0));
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
    if (panel >= (int)_LedGiPanelClip.y)
        return 1.0; // the shared slot: no shadow map
    float4 clip = mul(_LedGiPanelShadowVP[panel], float4(positionWS + N * _LedGiShadowParams.w, 1.0));
    float zr = clip.w;
    // The map is drawn from pullBack meters behind the panel: distances in the map are measured from there, while
    // the width of the penumbra depends on the distances from the panel itself.
    float pullBack = _LedGiShadowTaps.w;
    float zrPanel = zr - pullBack;
    if (zrPanel <= 0.05)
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
    float zbMin = max(0.4, zrPanel * 0.25);
    float searchRadius = halfLight * (zrPanel - zbMin) / zrPanel * invFrustum / (zbMin + pullBack);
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
    float penumbra = halfLight * (zr - zb) / max(zb - pullBack, 0.05); // half width of the penumbra on the receiver (m)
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

// Number of light sources the volumes are read as: the panels that cast shadows, plus one for all the others.
int LedGiSlotCount()
{
    return min((int)_LedGiPanelClip.y + (_LedGiFlatParams.x > 0.5 ? 1 : 0), LEDGI_MAX_PANELS);
}

// Where to read slot `slot`: its place in the packed volumes. The shared slot reads one of its two volumes (see LedGiFlatBehind).
float3 LedGiSlotUVW(float3 positionWS, float3 normalWS, float3 uvw, int slot)
{
    if (slot < (int)_LedGiPanelClip.y)
        return LedGiAtlasUVW(uvw, slot);
    if (!LedGiFlatBehind(positionWS))
        return LedGiAtlasUVW(uvw, slot);
    return LedGiAtlasUVW(LedGiVolumeUVW(positionWS + LedGiFlatOffset(positionWS), normalWS), slot + 1);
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

// Mode 7: reads the volume of each panel and sums them, each multiplied by its visible fraction from the shadow mask.
LedGiLight LedGiSamplePanelsMasked(float3 positionWS, float3 N, float3 R, float perceptualRoughness)
{
    float3 uvw = LedGiVolumeUVW(positionWS, N);
    float sharpen = LedGiSpecularSharpen(perceptualRoughness);
    float4 cs = TransformWorldToHClip(positionWS);
    int count = LedGiSlotCount();
    float2 suv = cs.xy / cs.w * 0.5 + 0.5;
    if (_ProjectionParams.x < 0.0)
        suv.y = 1.0 - suv.y;
    float3 mask = LedGiSampleShadowMask(suv, cs.w);

    LedGiLight o;
    o.diffuse = 0.0;
    o.specular = 0.0;
    for (int p = 0; p < count; p++)
    {
        float3 a = LedGiSlotUVW(positionWS, N, uvw, p);
        float4 shR = SAMPLE_TEXTURE3D_LOD(_LedGiShR, ledgi_linear_clamp_sampler, a, 0);
        float4 shG = SAMPLE_TEXTURE3D_LOD(_LedGiShG, ledgi_linear_clamp_sampler, a, 0);
        float4 shB = SAMPLE_TEXTURE3D_LOD(_LedGiShB, ledgi_linear_clamp_sampler, a, 0);
        float3 d = float3(LedGiEvalL1(shR, N, 1.0), LedGiEvalL1(shG, N, 1.0), LedGiEvalL1(shB, N, 1.0));
        float3 s = float3(LedGiEvalL1(shR, R, sharpen), LedGiEvalL1(shG, R, sharpen), LedGiEvalL1(shB, R, sharpen));
        // the mask holds three panels; the others are not shadowed in this mode
        float vis = (p < 3 ? mask[min(p, 2)] : 1.0) * LedGiPanelFront(p, positionWS);
        o.diffuse += vis * d;
        o.specular += vis * s;
    }
    return o;
}

// Smooth (cubic B-spline) read of a volume with 8 linear taps. A linear read shows the cells as creases where the
// light changes a lot inside one cell, e.g. on a ceiling right next to an LED bar.
float _LedGiVolumeSmooth; // 1: use the smooth read for the merged volume and the bar volume

float4 LedGiSampleVolumeSmooth(TEXTURE3D_PARAM(tex, smp), float3 uvw)
{
    float3 size;
    tex.GetDimensions(size.x, size.y, size.z);
    float3 t = uvw * size - 0.5;
    float3 f = frac(t);
    float3 i = floor(t);
    float3 f2 = f * f, f3 = f2 * f;
    float3 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0;
    float3 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
    float3 w3 = f3 / 6.0;
    float3 w2 = 1.0 - w0 - w1 - w3;
    float3 g0 = w0 + w1, g1 = w2 + w3;
    float3 h0 = (i - 0.5 + w1 / g0) / size;
    float3 h1 = (i + 1.5 + w3 / g1) / size;
    float4 r = 0.0;
    for (int k = 0; k < 8; k++)
    {
        bool3 hi = bool3((k & 1) != 0, (k & 2) != 0, (k & 4) != 0);
        float3 w = float3(hi.x ? g1.x : g0.x, hi.y ? g1.y : g0.y, hi.z ? g1.z : g0.z);
        float3 c = float3(hi.x ? h1.x : h0.x, hi.y ? h1.y : h0.y, hi.z ? h1.z : h0.z);
        r += w.x * w.y * w.z * SAMPLE_TEXTURE3D_LOD(tex, smp, c, 0);
    }
    return r;
}

float4 LedGiSampleVolume(TEXTURE3D_PARAM(tex, smp), float3 uvw)
{
    [branch]
    if (_LedGiVolumeSmooth > 0.5)
        return LedGiSampleVolumeSmooth(TEXTURE3D_ARGS(tex, smp), uvw);
    return SAMPLE_TEXTURE3D_LOD(tex, smp, uvw, 0);
}

// Mode 8: three reads of the merged volume, whatever the panel count, times the screen-space ratio.
// The mask holds (light with shadows) / (light without shadows) per color channel, computed at low resolution.
LedGiLight LedGiSampleMergedRatio(float3 positionWS, float3 N, float3 R, float perceptualRoughness)
{
    float3 uvw = LedGiVolumeUVW(positionWS, N);
    float4 shR = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiMergedShR, ledgi_linear_clamp_sampler), uvw);
    float4 shG = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiMergedShG, ledgi_linear_clamp_sampler), uvw);
    float4 shB = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiMergedShB, ledgi_linear_clamp_sampler), uvw);
    float4 cs = TransformWorldToHClip(positionWS);
    float2 suv = cs.xy / cs.w * 0.5 + 0.5;
    if (_ProjectionParams.x < 0.0)
        suv.y = 1.0 - suv.y;
    float3 ratio = LedGiSampleShadowMask(suv, cs.w);

    LedGiLight o;
    o.diffuse = ratio * float3(LedGiEvalL1(shR, N, 1.0), LedGiEvalL1(shG, N, 1.0), LedGiEvalL1(shB, N, 1.0));
    float sharpen = LedGiSpecularSharpen(perceptualRoughness);
    o.specular = ratio * float3(LedGiEvalL1(shR, R, sharpen), LedGiEvalL1(shG, R, sharpen), LedGiEvalL1(shB, R, sharpen));
    return o;
}

// ---- LED bars (experiment): a second merged volume, added on top of whatever the panels give. No shadows. ----
TEXTURE3D(_LedGiBarShR);
TEXTURE3D(_LedGiBarShG);
TEXTURE3D(_LedGiBarShB);
float4 _LedGiBarVolMin;      // xyz: minimum corner of the bar volume
float4 _LedGiBarVolInvSize;  // xyz: 1 / size
float4 _LedGiBarParams;      // x: 1 while a bar volume is active, y: offset along the normal

LedGiLight LedGiSampleBars(float3 positionWS, float3 N, float3 R, float perceptualRoughness)
{
    float3 uvw = (positionWS + N * _LedGiBarParams.y - _LedGiBarVolMin.xyz) * _LedGiBarVolInvSize.xyz;
    float4 shR = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiBarShR, ledgi_linear_clamp_sampler), uvw);
    float4 shG = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiBarShG, ledgi_linear_clamp_sampler), uvw);
    float4 shB = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiBarShB, ledgi_linear_clamp_sampler), uvw);

    LedGiLight o;
    o.diffuse = float3(LedGiEvalL1(shR, N, 1.0), LedGiEvalL1(shG, N, 1.0), LedGiEvalL1(shB, N, 1.0));
    float sharpen = LedGiSpecularSharpen(perceptualRoughness);
    o.specular = float3(LedGiEvalL1(shR, R, sharpen), LedGiEvalL1(shG, R, sharpen), LedGiEvalL1(shB, R, sharpen));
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
    if (mode == LEDGI_MODE_RATIO)
        l = LedGiSampleMergedRatio(positionWS, N, R, perceptualRoughness);
    else
        l = LedGiSamplePanelsMasked(positionWS, N, R, perceptualRoughness);

    // In mode 8 the bars are already inside the merged volume.
    [branch]
    if (_LedGiBarParams.x > 0.5 && !(mode == LEDGI_MODE_RATIO && _LedGiAtlasParams.w > 0.5))
    {
        LedGiLight bars = LedGiSampleBars(positionWS, N, R, perceptualRoughness);
        l.diffuse += bars.diffuse;
        l.specular += bars.specular;
    }

    float reflectivity = lerp(0.04, 1.0, metallic);
    float grazing = saturate(smoothness + reflectivity);
    float fresnel = Pow4(1.0 - NoV);
    float3 specBRDF = lerp(f0, grazing, fresnel) / (alpha * alpha + 1.0);
    return albedo * l.diffuse + specBRDF * l.specular;
}

#endif // LEDGI_SAMPLE_LIGHTING_INCLUDED
