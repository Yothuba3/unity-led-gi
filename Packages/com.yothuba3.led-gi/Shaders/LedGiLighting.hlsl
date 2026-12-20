#ifndef LEDGI_SAMPLE_LIGHTING_INCLUDED
#define LEDGI_SAMPLE_LIGHTING_INCLUDED

// Receiver side of the LED panel GI sample. Two ways to light a surface are kept here:
//  mode 7: reads each panel's volume (L1 spherical harmonics, three reads per panel) and multiplies it by that panel's
//          visible fraction, taken from a screen-space shadow mask rendered beforehand at low resolution
//  mode 8: reads one merged volume (three reads, whatever the panel count) and multiplies it by a screen-space ratio
//          of shadowed to unshadowed light, also rendered beforehand at low resolution
// Diffuse is evaluated along the normal and specular along the reflection (both non-linear). The material BRDF sets the balance.
// The other receiver modes this sample used to have are kept, unused, in the demo project of the repository (Assets/_LedGi/Legacy/LedGiLegacyModes.hlsl).

#define LEDGI_MODE_OFF 3             // no LED light
#define LEDGI_MODE_MASK 7            // per-panel volumes x screen-space shadow mask
#define LEDGI_MODE_RATIO 8           // one merged volume x screen-space ratio of shadowed to unshadowed light
#define LEDGI_MAX_PANELS 16          // maximum number of panels (LedGiArea.MaxPanels)
#define LEDGI_MAX_AREAS 8           // maximum number of areas that light the scene together (LedGiArea.MaxAreas)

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

// Voxels denser near the panels (LedGiVoxelGrid): each axis is stretched on its own, so that the voxels are smaller close
// to the panels facing along it. The table holds the texture coordinate at evenly spaced positions across the volume.
#define LEDGI_WARP_KNOTS 256
float4 _LedGiWarp[LEDGI_WARP_KNOTS];  // xyz: texture coordinate at knot k of each axis
float4 _LedGiWarpParams;              // x: 1 when the voxels are denser near the panels

// Position in the volume (0 to 1 along each axis) -> texture coordinate. Outside the volume it carries on linearly.
float3 LedGiWarp(float3 t)
{
    if (_LedGiWarpParams.x < 0.5)
        return t;
    float3 c = saturate(t);
    float3 s = c * (LEDGI_WARP_KNOTS - 1);
    int3 i = min((int3)s, LEDGI_WARP_KNOTS - 2);
    float3 f = s - i;
    return float3(lerp(_LedGiWarp[i.x].x, _LedGiWarp[i.x + 1].x, f.x),
                  lerp(_LedGiWarp[i.y].y, _LedGiWarp[i.y + 1].y, f.y),
                  lerp(_LedGiWarp[i.z].z, _LedGiWarp[i.z + 1].z, f.z)) + (t - c);
}

float3 LedGiVolumeUVW(float3 positionWS, float3 normalWS)
{
    return LedGiWarp((positionWS + normalWS * _LedGiParams.y - _LedGiVolMin.xyz) * _LedGiVolInvSize.xyz);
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
float4 _LedGiShadowRects[LEDGI_MAX_PANELS];     // part of its slice each shadow map fills (xy: scale of the uv, zw: largest uv inside it); a smaller map sits in a corner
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
                                              // z: number of panel rectangles below
// Every panel's rectangle, in slot order (the panels with a shadow map first).
float4 _LedGiPanelOrigins[LEDGI_MAX_PANELS];  // xyz: corner at UV (0,0)
float4 _LedGiPanelAxesX[LEDGI_MAX_PANELS];    // xyz: direction of the edge along U, w: its length (m)
float4 _LedGiPanelAxesY[LEDGI_MAX_PANELS];

float4 _LedGiFlatParams;                      // x: number of flat panels that cast no shadows, z: 1 when the shared slot exists (some panel casts no shadows, flat or curved)
float4 _LedGiFlatMargins[LEDGI_MAX_PANELS];   // x: how far around a panel's rectangle the read position is moved (m)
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
// With voxels denser near the panels (LedGiArea.VoxelLayout) the voxels at a panel are small, so the read position is
// moved by less.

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
        // the whole rectangle and a margin around it, fading out over as much again
        float inside = saturate(2.0 - outside / max(_LedGiFlatMargins[i].x, 1e-4));
        offset += _LedGiFlatPlanes[i].xyz * ((d < 0.0 ? -1.0 : 1.0) * (depth - abs(d)) * inside);
    }
    return offset;
}

// Outside the volume a read repeats the outermost voxels: the light is the one at the nearest point of the volume.
// That is wrong only where a panel's plane passes between the two (the point is behind the panel, the nearest point of
// the volume is in front of it): there the shared light cannot be told apart and is dropped. Returns 1 everywhere else,
// so surfaces that lie on the faces of the volume (the walls and the floor of a room) keep the light of the other panels.
float LedGiFlatFront(float3 positionWS)
{
    float3 uvw = (positionWS - _LedGiVolMin.xyz) * _LedGiVolInvSize.xyz;
    if (all(uvw >= 0.0) && all(uvw <= 1.0))
        return 1.0;
    float3 nearest = _LedGiVolMin.xyz + saturate(uvw) / _LedGiVolInvSize.xyz;
    float keep = 1.0;
    int count = min((int)_LedGiFlatParams.x, LEDGI_MAX_PANELS);
    for (int i = 0; i < count; i++)
    {
        float d = dot(_LedGiFlatPlanes[i].xyz, positionWS) + _LedGiFlatPlanes[i].w;
        float dNearest = dot(_LedGiFlatPlanes[i].xyz, nearest) + _LedGiFlatPlanes[i].w;
        if (dNearest >= 0.0)
            keep *= 1.0 - saturate(-d * _LedGiPanelClip.x);
    }
    return keep;
}

// Behind a panel, that panel gives no light.
// Voxel interpolation alone leaks the front-side light one voxel behind the panel.
float LedGiPanelFront(int panel, float3 positionWS)
{
    // One return at the end: with one inside a branch the compiler warns that the result may not be set.
    float front;
    if (panel >= (int)_LedGiPanelClip.y)
    {
        front = LedGiFlatFront(positionWS); // the shared slot
    }
    else
    {
        float d = dot(_LedGiPanelPlaneArray[panel].xyz, positionWS) + _LedGiPanelPlaneArray[panel].w;
        front = _LedGiPanelClip.x > 0.0 ? saturate(d * _LedGiPanelClip.x + 1.0) : 1.0;
    }
    return front;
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

// A panel is solid: it blocks the light of the other panels. The shadow maps cannot show that (their eye is pulled
// back behind the panel, which may put it behind a neighboring panel too), so it is worked out from the rectangles:
// the line from the center of the lit panel to the point is tested against every other panel. The edge of that
// shadow is softened by the width the penumbra of a light as large as the lit panel has there.
// Returns the fraction of the light that gets through.
float LedGiPanelUnblocked(int panel, float3 positionWS)
{
    float3 source = _LedGiPanelOrigins[panel].xyz
        + (_LedGiPanelAxesX[panel].xyz * _LedGiPanelAxesX[panel].w + _LedGiPanelAxesY[panel].xyz * _LedGiPanelAxesY[panel].w) * 0.5;
    float halfLight = 0.5 * min(_LedGiPanelAxesX[panel].w, _LedGiPanelAxesY[panel].w);
    float through = 1.0;
    int count = min((int)_LedGiPanelClip.z, LEDGI_MAX_PANELS);
    for (int i = 0; i < count; i++)
    {
        if (i == panel || _LedGiPanelOrigins[i].w > 0.0) // itself, or a curved panel (not a rectangle)
            continue;
        float3 ax = _LedGiPanelAxesX[i].xyz, ay = _LedGiPanelAxesY[i].xyz;
        float3 n = cross(ax, ay);
        float ds = dot(n, source - _LedGiPanelOrigins[i].xyz);
        float dp = dot(n, positionWS - _LedGiPanelOrigins[i].xyz);
        if (ds * dp >= 0.0)
            continue; // both on the same side of that panel
        float t = ds / (ds - dp);
        float3 h = lerp(source, positionWS, t) - _LedGiPanelOrigins[i].xyz;
        float u = dot(h, ax), v = dot(h, ay);
        float inside = min(min(u, _LedGiPanelAxesX[i].w - u), min(v, _LedGiPanelAxesY[i].w - v)); // m inside the rectangle
        float width = max(halfLight * (1.0 - t), 0.02);
        through *= 1.0 - saturate(inside / width * 0.5 + 0.5);
    }
    return through;
}

// Distance stored in a panel's shadow map. uv: 0 to 1 over the map, whatever its resolution.
float LedGiShadowDistance(int panel, float2 uv)
{
    float4 rect = _LedGiShadowRects[panel];
    return SAMPLE_TEXTURE2D_ARRAY_LOD(_LedGiShadowMaps, ledgi_shadow_point_clamp_sampler, min(saturate(uv) * rect.xy, rect.zw), panel, 0).r;
}

float LedGiPanelShadowMapHard(int panel, float3 positionWS);
float LedGiPanelShadowMap(int panel, float3 positionWS, float3 N, float angle);

// For the fog: a hard shadow with a single lookup
float LedGiPanelShadowHard(int panel, float3 positionWS)
{
    if (panel >= (int)_LedGiPanelClip.y)
        return 1.0; // the shared slot: no shadow map
    float through = LedGiPanelUnblocked(panel, positionWS);
    return through > 0.0 ? through * LedGiPanelShadowMapHard(panel, positionWS) : 0.0;
}

// For surfaces: blur by a penumbra width derived from the blocker distance (area-light look, tight at contact)
float LedGiPanelShadow(int panel, float3 positionWS, float3 N, float angle)
{
    if (panel >= (int)_LedGiPanelClip.y)
        return 1.0; // the shared slot: no shadow map
    float through = LedGiPanelUnblocked(panel, positionWS);
    return through > 0.0 ? through * LedGiPanelShadowMap(panel, positionWS, N, angle) : 0.0;
}

float LedGiPanelShadowMapHard(int panel, float3 positionWS)
{
    float4 clip = mul(_LedGiPanelShadowVP[panel], float4(positionWS, 1.0));
    if (clip.w <= 0.05)
        return 1.0;
    float2 uv = clip.xy / clip.w * 0.5 + 0.5;
    if (any(uv < 0.0) || any(uv > 1.0))
        return 1.0;
    if (_LedGiAtlasParams.z > 0.5)
        uv.y = 1.0 - uv.y;
    float blocker = LedGiShadowDistance(panel, uv);
    return blocker >= clip.w - _LedGiShadowParams.z * 2.0 ? 1.0 : 0.0;
}

float LedGiPanelShadowMap(int panel, float3 positionWS, float3 N, float angle)
{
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
        float d = LedGiShadowDistance(panel, uv + o);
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
        float d = LedGiShadowDistance(panel, uv + o);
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
    return min((int)_LedGiPanelClip.y + (_LedGiFlatParams.z > 0.5 ? 1 : 0), LEDGI_MAX_PANELS);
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
float3 LedGiSampleMask(TEXTURE2D_PARAM(tex, smp), float2 uv, float distance)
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
            float4 m = SAMPLE_TEXTURE2D_LOD(tex, smp,
                                            base + float2(i, j) * _LedGiShadowMaskSize.zw, 0);
            float w = (i == 0 ? 1.0 - f.x : f.x) * (j == 0 ? 1.0 - f.y : f.y);
            w = (w + 0.01) * LedGiDepthWeight(m.a, distance) + 1e-5;
            sum += m.rgb * w;
            weightSum += w;
        }
    }
    return sum / weightSum;
}

float3 LedGiSampleShadowMask(float2 uv, float distance)
{
    return LedGiSampleMask(TEXTURE2D_ARGS(_LedGiShadowMask, ledgi_shadow_point_clamp_sampler), uv, distance);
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
    float4 value;
    [branch]
    if (_LedGiVolumeSmooth > 0.5)
        value = LedGiSampleVolumeSmooth(TEXTURE3D_ARGS(tex, smp), uvw);
    else
        value = SAMPLE_TEXTURE3D_LOD(tex, smp, uvw, 0);
    return value;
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
float4 _LedGiBarParams;      // x: 1 while a bar volume is active, y: offset along the normal, z: 1 when it uses the area's voxel positions (LedGiWarp)

LedGiLight LedGiSampleBars(float3 positionWS, float3 N, float3 R, float perceptualRoughness)
{
    float3 uvw = (positionWS + N * _LedGiBarParams.y - _LedGiBarVolMin.xyz) * _LedGiBarVolInvSize.xyz;
    if (_LedGiBarParams.z > 0.5)
        uvw = LedGiWarp(uvw);
    float4 shR = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiBarShR, ledgi_linear_clamp_sampler), uvw);
    float4 shG = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiBarShG, ledgi_linear_clamp_sampler), uvw);
    float4 shB = LedGiSampleVolume(TEXTURE3D_ARGS(_LedGiBarShB, ledgi_linear_clamp_sampler), uvw);

    LedGiLight o;
    o.diffuse = float3(LedGiEvalL1(shR, N, 1.0), LedGiEvalL1(shG, N, 1.0), LedGiEvalL1(shB, N, 1.0));
    float sharpen = LedGiSpecularSharpen(perceptualRoughness);
    o.specular = float3(LedGiEvalL1(shR, R, sharpen), LedGiEvalL1(shG, R, sharpen), LedGiEvalL1(shB, R, sharpen));
    return o;
}

// ---- Several areas at once (LedGiAreas) ----
// Everything above is the main area. The light of every other area comes from one shared 3D texture, where each has two
// blocks: its light in front of its panels, and the light behind them. Each area, the main one included, lights what lies
// inside its volume; where volumes overlap (a passage between two rooms) each can fade out over some distance.
// Entry 0 of the arrays is the main area.
float4 _LedGiAreasParams;                        // x: number of areas (0: one area or none, whose light is not cut: nothing below is used), yzw: 1 / size of the shared texture
float4 _LedGiAreasBoxMin[LEDGI_MAX_AREAS];      // xyz: minimum corner of the volume, w: offset along the normal
float4 _LedGiAreasBoxMax[LEDGI_MAX_AREAS];      // xyz: maximum corner, w: 1 to read with the smooth filter
float4 _LedGiAreasFadeMin[LEDGI_MAX_AREAS];     // xyz: 1 / distance over which the light fades at the lower faces, w: number of flat panels
float4 _LedGiAreasFadeMax[LEDGI_MAX_AREAS];     // xyz: the same for the upper faces
float4 _LedGiAreasSize[LEDGI_MAX_AREAS];        // xyz: number of voxels, w: 1 when the voxels are denser near the panels
float4 _LedGiAreasFront[LEDGI_MAX_AREAS];       // xyz: first voxel of each block
float4 _LedGiAreasBehind[LEDGI_MAX_AREAS];
#define LEDGI_AREAS_PANELS (LEDGI_MAX_AREAS * LEDGI_MAX_PANELS)
// The flat panels of each area, LEDGI_MAX_PANELS entries per area. They hold the same as _LedGiFlatPlanes and so on.
// _LedGiAreasMargins.y: 1 when the panel casts shadows (then the mask below cuts its light behind it).
float4 _LedGiAreasPlanes[LEDGI_AREAS_PANELS];
float4 _LedGiAreasOrigins[LEDGI_AREAS_PANELS];
float4 _LedGiAreasAxesX[LEDGI_AREAS_PANELS];
float4 _LedGiAreasAxesY[LEDGI_AREAS_PANELS];
float4 _LedGiAreasMargins[LEDGI_AREAS_PANELS];
TEXTURE3D(_LedGiAreasShR);
TEXTURE3D(_LedGiAreasShG);
TEXTURE3D(_LedGiAreasShB);
TEXTURE2D(_LedGiAreasWarp);                      // one row per area: the same as _LedGiWarp
// rgb: (light with shadows) / (light without) of all the areas but the main one together, a: forward distance (m).
// As large as _LedGiShadowMask.
TEXTURE2D(_LedGiAreasMask);
float4 _LedGiAreasMaskParams;                    // x: 1 while that mask is there (0: none of those areas casts shadows into the view)

// Share of an area's light at a surface: 1 inside its volume, 0 outside. The point is moved off the surface first, so a
// wall on the face between two volumes belongs to the one it faces, and the walls just outside the volume are lit too.
float LedGiAreaWeight(int area, float3 positionWS, float3 N)
{
    const float lift = 0.05, slack = 0.0002; // the slack is for the rounding along the edges of a room
    float3 p = positionWS + N * lift;
    float3 lo = p - _LedGiAreasBoxMin[area].xyz + slack;
    float3 hi = _LedGiAreasBoxMax[area].xyz - p + slack;
    float3 w = saturate(lo * _LedGiAreasFadeMin[area].xyz) * saturate(hi * _LedGiAreasFadeMax[area].xyz);
    return w.x * w.y * w.z;
}

// True when the point is behind one of the area's flat panels. Then the light is read from the block that leaves each
// panel out of the voxels behind it. offset and keep: see LedGiFlatOffset and LedGiFlatFront.
bool LedGiAreaBehind(int area, float3 positionWS, out float3 offset, out float keep)
{
    offset = 0.0;
    keep = 1.0;
    int first = area * LEDGI_MAX_PANELS;
    int end = first + min((int)_LedGiAreasFadeMin[area].w, LEDGI_MAX_PANELS);
    bool behind = false;
    [loop]
    for (int k = first; k < end; k++)
        behind = behind || dot(_LedGiAreasPlanes[k].xyz, positionWS) + _LedGiAreasPlanes[k].w < 0.0;
    [branch]
    if (behind)
    {
        float3 nearest = clamp(positionWS, _LedGiAreasBoxMin[area].xyz, _LedGiAreasBoxMax[area].xyz);
        [loop]
        for (int i = first; i < end; i++)
        {
            float4 plane = _LedGiAreasPlanes[i];
            float d = dot(plane.xyz, positionWS) + plane.w;
            bool masked = _LedGiAreasMargins[i].y > 0.5 && _LedGiAreasMaskParams.x > 0.5;
            if (!masked && dot(plane.xyz, nearest) + plane.w >= 0.0)
                keep *= 1.0 - saturate(-d * 50.0);
            float depth = _LedGiAreasOrigins[i].w;
            if (abs(d) < depth)
            {
                float3 r = positionWS - _LedGiAreasOrigins[i].xyz;
                float u = dot(r, _LedGiAreasAxesX[i].xyz);
                float v = dot(r, _LedGiAreasAxesY[i].xyz);
                float outside = max(max(-u, u - _LedGiAreasAxesX[i].w), max(-v, v - _LedGiAreasAxesY[i].w));
                float inside = saturate(2.0 - outside / max(_LedGiAreasMargins[i].x, 1e-4));
                offset += plane.xyz * ((d < 0.0 ? -1.0 : 1.0) * (depth - abs(d)) * inside);
            }
        }
    }
    return behind;
}

float LedGiAreaWarpAxis(int area, float t, int axis)
{
    float c = saturate(t);
    float s = c * (LEDGI_WARP_KNOTS - 1);
    int i = min((int)s, LEDGI_WARP_KNOTS - 2);
    float a = LOAD_TEXTURE2D_LOD(_LedGiAreasWarp, int2(i, area), 0)[axis];
    float b = LOAD_TEXTURE2D_LOD(_LedGiAreasWarp, int2(i + 1, area), 0)[axis];
    return lerp(a, b, s - i) + (t - c);
}

// Reads one block of the shared texture as if it were a texture of its own: the reads stay half a voxel inside it.
// t: position in voxels. Linear, or the cubic filter of LedGiSampleVolumeSmooth.
void LedGiReadBlock(float3 t, float3 size, float3 first, bool cubic, out float4 shR, out float4 shG, out float4 shB)
{
    float3 scale = _LedGiAreasParams.yzw;
    shR = 0.0;
    shG = 0.0;
    shB = 0.0;
    [branch]
    if (cubic)
    {
        float3 f = frac(t - 0.5);
        float3 i = floor(t - 0.5);
        float3 f2 = f * f, f3 = f2 * f;
        float3 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0;
        float3 w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0;
        float3 w3 = f3 / 6.0;
        float3 w2 = 1.0 - w0 - w1 - w3;
        float3 g0 = w0 + w1, g1 = w2 + w3;
        float3 h0 = (first + clamp(i - 0.5 + w1 / g0, 0.5, size - 0.5)) * scale;
        float3 h1 = (first + clamp(i + 1.5 + w3 / g1, 0.5, size - 0.5)) * scale;
        for (int k = 0; k < 8; k++)
        {
            bool3 hi = bool3((k & 1) != 0, (k & 2) != 0, (k & 4) != 0);
            float3 w = float3(hi.x ? g1.x : g0.x, hi.y ? g1.y : g0.y, hi.z ? g1.z : g0.z);
            float3 c = float3(hi.x ? h1.x : h0.x, hi.y ? h1.y : h0.y, hi.z ? h1.z : h0.z);
            float weight = w.x * w.y * w.z;
            shR += weight * SAMPLE_TEXTURE3D_LOD(_LedGiAreasShR, ledgi_linear_clamp_sampler, c, 0);
            shG += weight * SAMPLE_TEXTURE3D_LOD(_LedGiAreasShG, ledgi_linear_clamp_sampler, c, 0);
            shB += weight * SAMPLE_TEXTURE3D_LOD(_LedGiAreasShB, ledgi_linear_clamp_sampler, c, 0);
        }
    }
    else
    {
        float3 c = (first + clamp(t, 0.5, size - 0.5)) * scale;
        shR = SAMPLE_TEXTURE3D_LOD(_LedGiAreasShR, ledgi_linear_clamp_sampler, c, 0);
        shG = SAMPLE_TEXTURE3D_LOD(_LedGiAreasShG, ledgi_linear_clamp_sampler, c, 0);
        shB = SAMPLE_TEXTURE3D_LOD(_LedGiAreasShB, ledgi_linear_clamp_sampler, c, 0);
    }
}

// What the shared texture holds of one area at a surface. behind, keep: see LedGiAreaBehind.
void LedGiReadArea(int s, float3 positionWS, float3 N, out float4 shR, out float4 shG, out float4 shB, out bool behind, out float keep)
{
    float3 offset;
    behind = LedGiAreaBehind(s, positionWS, offset, keep);
    float3 boxMin = _LedGiAreasBoxMin[s].xyz;
    float3 t = (positionWS + offset + N * _LedGiAreasBoxMin[s].w - boxMin) / (_LedGiAreasBoxMax[s].xyz - boxMin);
    [branch]
    if (_LedGiAreasSize[s].w > 0.5)
        t = float3(LedGiAreaWarpAxis(s, t.x, 0), LedGiAreaWarpAxis(s, t.y, 1), LedGiAreaWarpAxis(s, t.z, 2));
    float3 size = _LedGiAreasSize[s].xyz;
    float3 first = behind ? _LedGiAreasBehind[s].xyz : _LedGiAreasFront[s].xyz;
    // behind a panel the cubic filter would reach across the panel's plane
    LedGiReadBlock(t * size, size, first, _LedGiAreasBoxMax[s].w > 0.5 && !behind, shR, shG, shB);
}

// The light of every area except the main one, with its shadows.
LedGiLight LedGiSampleOtherAreas(float3 positionWS, float3 N, float3 R, float perceptualRoughness)
{
    LedGiLight o;
    o.diffuse = 0.0;
    o.specular = 0.0;
    float sharpen = LedGiSpecularSharpen(perceptualRoughness);
    int count = min((int)_LedGiAreasParams.x, LEDGI_MAX_AREAS);
    [loop]
    for (int s = 1; s < count; s++)
    {
        float weight = LedGiAreaWeight(s, positionWS, N);
        [branch]
        if (weight > 0.0)
        {
            float4 shR, shG, shB;
            bool behind;
            float keep;
            LedGiReadArea(s, positionWS, N, shR, shG, shB, behind, keep);
            weight *= keep;
            o.diffuse += weight * float3(LedGiEvalL1(shR, N, 1.0), LedGiEvalL1(shG, N, 1.0), LedGiEvalL1(shB, N, 1.0));
            o.specular += weight * float3(LedGiEvalL1(shR, R, sharpen), LedGiEvalL1(shG, R, sharpen), LedGiEvalL1(shB, R, sharpen));
        }
    }
    [branch]
    if (_LedGiAreasMaskParams.x > 0.5)
    {
        float4 cs = TransformWorldToHClip(positionWS);
        float2 suv = cs.xy / cs.w * 0.5 + 0.5;
        if (_ProjectionParams.x < 0.0)
            suv.y = 1.0 - suv.y;
        float3 ratio = LedGiSampleMask(TEXTURE2D_ARGS(_LedGiAreasMask, ledgi_shadow_point_clamp_sampler), suv, cs.w);
        o.diffuse *= ratio;
        o.specular *= ratio;
    }
    return o;
}

// Shadows by rays (LedGiTracedShadows): how much of the LED light the objects it looks at let through, for every pixel
// of the camera that is rendering. On top of what the receiver mode does.
TEXTURE2D(_LedGiTraced);
float4 _LedGiTracedParams; // x: 1 while the texture above is there for this camera, yz: its size in pixels

float3 LedGiTracedOpen(float3 positionWS)
{
    float3 open = 1.0;
    [branch]
    if (_LedGiTracedParams.x > 0.5)
    {
        float4 cs = TransformWorldToHClip(positionWS);
        float2 suv = cs.xy / cs.w * 0.5 + 0.5;
        if (_ProjectionParams.x < 0.0)
            suv.y = 1.0 - suv.y;
        open = LOAD_TEXTURE2D(_LedGiTraced, clamp((int2)(suv * _LedGiTracedParams.yz), 0, (int2)_LedGiTracedParams.yz - 1)).rgb;
    }
    return open;
}

// The LED light at a surface point, with its shadows: the panels, read the way the receiver mode says, plus the LED bars
// and, when several areas are active, the light of the others.
// For a shader with a BRDF of its own. N is the normal, R the view direction reflected about it (both world space);
// pass (int)_LedGiParams.z as the mode. LedGiShade below is this light with the BRDF of URP Lit.
LedGiLight LedGiSampleLight(float3 positionWS, float3 N, float3 R, float perceptualRoughness, int mode)
{
    LedGiLight l;
    l.diffuse = 0.0;
    l.specular = 0.0;
    if (mode == LEDGI_MODE_OFF)
        return l;

    // With several areas the light of the main one, too, ends at the faces of its volume (or with one that asks for it).
    bool several = _LedGiAreasParams.x > 0.5;
    float weight = several ? LedGiAreaWeight(0, positionWS, N) : 1.0;
    [branch]
    if (weight > 0.0)
    {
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
    }
    [branch]
    if (several)
    {
        LedGiLight others = LedGiSampleOtherAreas(positionWS, N, R, perceptualRoughness);
        l.diffuse = l.diffuse * weight + others.diffuse;
        l.specular = l.specular * weight + others.specular;
    }
    float3 open = LedGiTracedOpen(positionWS);
    l.diffuse *= open;
    l.specular *= open;
    return l;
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
    LedGiLight l = LedGiSampleLight(positionWS, N, R, perceptualRoughness, mode);

    float reflectivity = lerp(0.04, 1.0, metallic);
    float grazing = saturate(smoothness + reflectivity);
    float fresnel = Pow4(1.0 - NoV);
    float3 specBRDF = lerp(f0, grazing, fresnel) / (alpha * alpha + 1.0);
    return albedo * l.diffuse + specBRDF * l.specular;
}

#endif // LEDGI_SAMPLE_LIGHTING_INCLUDED
