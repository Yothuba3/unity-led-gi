// Shadows in the LED light without a shadow map per LED (LedGiTracedShadows.cs): every pixel sends a few rays to the
// tiles that light it the most right now. Included by LedGiTracedShadows.compute (voxels) and
// LedGiTracedShadowsHardware.compute (the ray tracing hardware).
#ifndef LEDGI_TRACED_SHADOWS_INCLUDED
#define LEDGI_TRACED_SHADOWS_INCLUDED

// ---- the moving objects as two boxes of voxels around the camera: small voxels near it, large ones further away ----
RWTexture3D<uint> _Count;
RWTexture3D<float> _Occ;
RWTexture3D<float> _OccBelow;
int3 _VoxN;
float _PerVoxel; // pixels a whole voxel covers in one view

[numthreads(8, 8, 4)]
void Clear(uint3 id : SV_DispatchThreadID) { _Count[id] = 0; }

[numthreads(8, 8, 4)]
void Resolve(uint3 id : SV_DispatchThreadID) { _Occ[id] = saturate(_Count[id] / _PerVoxel); }

// Keeps how much of the view a block covers (two cells in a row add up), not how much of its volume is filled: the
// average over the three axes.
[numthreads(4, 4, 4)]
void Mip(uint3 id : SV_DispatchThreadID)
{
    float v[8];
    for (int i = 0; i < 8; i++)
        v[i] = 1.0 - _OccBelow[id * 2 + uint3(i & 1, i >> 1 & 1, i >> 2)];
    float x = v[0] * v[1] + v[2] * v[3] + v[4] * v[5] + v[6] * v[7];
    float y = v[0] * v[2] + v[1] * v[3] + v[4] * v[6] + v[5] * v[7];
    float z = v[0] * v[4] + v[1] * v[5] + v[2] * v[6] + v[3] * v[7];
    _Occ[id] = 1.0 - (x + y + z) / 12.0;
}

// ---- screen ----
Texture2D<float> _DepthIn;
Texture2D<float4> _NormalsIn;
RWTexture2D<float4> _PosOut; // xyz: world position, w: distance along the view (0: sky)
RWTexture2D<float4> _NrmOut;
Texture2D<float4> _Pos, _Nrm;
float4x4 _InvVP, _PrevVP;
float4 _CamPos, _CamFwd;
int4 _Full;  // xy: size of the camera target, z: downscale
int2 _Half;
int _Frame;

float3 WorldAt(int2 px, float depth)
{
    float2 ndc = (px + 0.5) / _Full.xy * 2.0 - 1.0;
    float4 h = mul(_InvVP, float4(ndc, depth, 1.0)); // row 0 is the bottom of the image (URP renders into a texture)
    return h.xyz / h.w;
}

[numthreads(8, 8, 1)]
void Gather(uint3 id : SV_DispatchThreadID)
{
    if (any((int2)id.xy >= _Half))
        return;
    int2 px = min((int2)id.xy * _Full.z, _Full.xy - 1);
    float d = _DepthIn.Load(int3(px, 0));
    float3 p = WorldAt(px, d);
    float3 n = _NormalsIn.Load(int3(px, 0)).xyz;
    bool sky = d <= 0.0 || dot(n, n) < 0.1; // reversed depth
    _PosOut[id.xy] = float4(p, sky ? 0.0 : dot(p - _CamPos.xyz, _CamFwd.xyz));
    _NrmOut[id.xy] = float4(sky ? 0.0 : normalize(n), 0.0);
}

// ---- rays ----
Texture3D<float> _Occ0, _Occ1;
SamplerState sampler_LinearClamp;
float4 _OccMin0, _OccMin1;   // xyz: corner, w: size of a voxel (m)
float4 _MoverMin, _MoverMax; // box around all the moving objects
Texture2D<float4> _Weights, _Tiles;
StructuredBuffer<float4> _Samples; // 4 points a tile: position, area vector
int2 _TileN;
int _Columns, _Rays;
int _Building; // 1: the rays meet the building as well, and the LEDs in it
int3 _VolN;
float4 _VolMin, _VolMax, _FadeMin, _FadeMax; // fades: 1 / distance, as in LedGiLighting.hlsl
RWTexture2D<float4> _Blocked, _Total;

// The tiles of an area are held by every group of threads, and a large hold slows every group down: the large one is
// only compiled in for the areas that need it (LedGiTracedShadows.MaxTiles, FewTiles).
// With many tiles more pixels choose them together as well (GROUP along each side), so that a pixel reads as many
// weights as with few: LedGiTracedShadows.Group.
#if defined(LEDGI_TRACED_MOST_TILES)
#define MAX_TILES 2048
#define GROUP 8
#elif defined(LEDGI_TRACED_MANY_TILES)
#define MAX_TILES 1024
#define GROUP 8
#else
#define MAX_TILES 256
#define GROUP 4
#endif
groupshared float gs_pdf[MAX_TILES];
// Every thread of a group looks at a run of tiles, one after the other, and keeps their sum. A tile is then chosen in two
// steps, the run first and the tile in it next: nobody adds up all the tiles again, however many there are.
groupshared float gs_block[64];

// Moves on to the tile at `u` of the light summed up so far. per: tiles in a run, blocks: runs.
void PickTile(float u, int per, int blocks, int count, inout int b, inout float before, inout int j, inout float run)
{
    bool moved = false;
    while (b < blocks - 1 && before + gs_block[b] < u)
    {
        before += gs_block[b++];
        moved = true;
    }
    if (moved)
    {
        j = b * per;
        run = before + gs_pdf[j];
    }
    int last = min(b * per + per, count) - 1;
    while (j < last && run < u)
        run += gs_pdf[++j];
}

float Noise(int2 p, int k) // interleaved gradient noise, moved along every frame
{
    float2 q = p + 5.588238 * ((_Frame + k * 17) & 63);
    return frac(52.9829189 * frac(dot(q, float2(0.06711056, 0.00583715))));
}

float4 _Tune; // x: how fast voxels stop the light, y: trims the soft rim the filter adds around them, z: start off the surface (voxels)

float Opacity(float3 p, float size, out float cell)
{
    cell = _OccMin0.w;
    float3 ext0 = _VoxN * cell, u = (p - _OccMin0.xyz) / ext0;
    float3 edge = min(u, 1.0 - u) * ext0;
    if (min(edge.x, min(edge.y, edge.z)) > size)
        return _Occ0.SampleLevel(sampler_LinearClamp, u, max(log2(max(size, 1e-4) / cell), 0.0));
    cell = _OccMin1.w;
    u = (p - _OccMin1.xyz) / (_VoxN * _OccMin1.w);
    return any(u <= 0.0) || any(u >= 1.0) ? 0.0 : _Occ1.SampleLevel(sampler_LinearClamp, u, max(log2(max(size, 1e-4) / cell), 0.0));
}

#ifdef LEDGI_TRACED_HARDWARE
RaytracingAccelerationStructure _Scene; // the moving objects

// 1 if none of the moving objects is in the way. hit: how far away what stops the ray is.
float Passes(float3 from, float3 n, float3 d, float len, float slope, float jitter, out float hit)
{
    RayDesc r;
    r.Origin = from + n * 0.015;
    r.Direction = d;
    r.TMin = 0.0;
    r.TMax = len - 0.02;
    UnityRayQuery<RAY_FLAG_FORCE_OPAQUE | RAY_FLAG_ACCEPT_FIRST_HIT_AND_END_SEARCH | RAY_FLAG_SKIP_PROCEDURAL_PRIMITIVES> q;
    q.TraceRayInline(_Scene, RAY_FLAG_NONE, 0xff, r);
    q.Proceed();
    bool stopped = q.CommittedStatus() == COMMITTED_TRIANGLE_HIT;
    hit = stopped ? q.CommittedRayT() : len;
    return stopped ? 0.0 : 1.0;
}
#else
// How much of a thin cone gets past the moving objects.
float Passes(float3 from, float3 n, float3 d, float len, float slope, float jitter, out float hit) // hit: how far away what stops it is
{
    hit = len;
    float cell;
    Opacity(from, 0.0, cell);
    // A moving object must not shade itself with its own voxels. The floor and the walls are no voxels: there the ray starts
    // right at the surface, or the feet would stand without a shadow.
    float next;
    bool own = Opacity(from - n * cell, 0.0, next) > 0.02;
    from += n * cell * (own ? _Tune.z : 0.1);
    float3 inv = 1.0 / (abs(d) < 1e-5 ? 1e-5 : d);
    float3 a = (_MoverMin.xyz - from) * inv, b = (_MoverMax.xyz - from) * inv;
    float3 lo = min(a, b), hi = max(a, b);
    float t = max(max(lo.x, lo.y), max(lo.z, own ? cell : cell * 0.1)), end = min(min(hi.x, hi.y), min(hi.z, len - cell));
    float T = 1.0;
    t += jitter * cell;
    for (int i = 0; i < 64 && t < end && T > 0.02; i++)
    {
        float3 p = from + d * t;
        if (Opacity(p, cell * 16.0, cell) <= 0.0) // nothing near: jump
        {
            t += cell * 8.0;
            continue;
        }
        float size = max(slope * t, cell);
        float o = saturate((Opacity(p, size, cell) - _Tune.y) / (1.0 - 2.0 * _Tune.y));
        T *= pow(1.0 - o, _Tune.x);
        hit = o > 0.1 ? min(hit, t) : hit;
        t += max(size, cell) * 0.8;
    }
    return T;
}
#endif

float Share(float3 p, float3 n) // of this area's light at a surface (LedGiAreaWeight in LedGiLighting.hlsl)
{
    p += n * 0.05;
    float3 w = saturate((p - _VolMin.xyz + 0.0002) * _FadeMin.xyz) * saturate((_VolMax.xyz - p + 0.0002) * _FadeMax.xyz);
    return w.x * w.y * w.z;
}

int _DirectPanels, _PanelTilesX; // a bit for every panel whose light is worked out without weights (LedGiArea.IsDirect); tiles along a panel

// What the weights would hold for a tile of such a panel at a voxel: the same sum as DirectFactor in LedGi.compute.
float4 DirectWeight(int tile, int voxel)
{
    int3 v = int3(voxel % _VolN.x, voxel / _VolN.x % _VolN.y, voxel / (_VolN.x * _VolN.y));
    float3 c = _VolMin.xyz + (v + 0.5) / _VolN * (_VolMax.xyz - _VolMin.xyz), f = 0.0;
    for (int s = 0; s < 4; s++)
    {
        float3 a = _Samples[(tile * 4 + s) * 2 + 1].xyz, d = _Samples[(tile * 4 + s) * 2].xyz - c;
        float area = length(a), d2 = max(dot(d, d), 1e-8);
        float3 to = d * rsqrt(d2);
        float cosL = area > 0.0 ? dot(a / area, -to) : 0.0;
        f += cosL > 0.0 ? to * (area * cosL / (3.14159265 * d2 + area)) : 0.0;
    }
    return float4(f, length(f));
}

// One area at a time, added up. A group of 4 x 4 pixels (8 x 8 with many tiles) shares the choice of the tiles: how much
// light each of them gives here right now, read from the baked weights, so light that a wall stops is never chosen.
[numthreads(GROUP, GROUP, 1)]
void Trace(uint3 id : SV_DispatchThreadID, uint3 gid : SV_GroupID, uint gi : SV_GroupIndex)
{
    int count = min(_TileN.x * _TileN.y, MAX_TILES), per = (count + GROUP * GROUP - 1) / (GROUP * GROUP), blocks = (count + per - 1) / per;
    int voxel[4], seen[4], own[4]; // seen: the different voxels among the four, own: which of them each has
    float3 normal[4];
    int c, m, different = 0;
    bool lit = false; // of these pixels gets light from this area: most of the screen does not, with several rooms in view
    for (c = 0; c < 4; c++)
    {
#if GROUP == 4
        int2 at = min((int2)gid.xy * 4 + int2(c & 1, c >> 1) * 2 + (_Frame >> c & 1), _Half - 1);
#else
        int2 at = min((int2)gid.xy * 8 + int2(c & 1, c >> 1) * 4 + int2(_Frame >> c & 3, _Frame >> (c + 2) & 3), _Half - 1);
#endif
        float4 q = _Pos.Load(int3(at, 0));
        normal[c] = _Nrm.Load(int3(at, 0)).xyz;
        float3 u = (q.xyz + normal[c] * 0.2 - _VolMin.xyz) / (_VolMax.xyz - _VolMin.xyz);
        int3 v = clamp((int3)(u * _VolN), 0, _VolN - 1);
        voxel[c] = q.w <= 0.0 || Share(q.xyz, normal[c]) <= 0.0 ? -1 : v.x + _VolN.x * (v.y + _VolN.y * v.z);
        lit = lit || voxel[c] >= 0;
        // pixels this close to each other mostly lie in the same voxel: its weights are read once
        own[c] = -1;
        seen[c] = 0;
        for (m = 0; m < different && voxel[c] >= 0; m++)
            own[c] = seen[m] == voxel[c] ? m : own[c];
        if (voxel[c] >= 0 && own[c] < 0)
        {
            own[c] = different;
            seen[different++] = voxel[c];
        }
    }
    float mine = 0.0;
    for (int k = gi * per; lit && k < min((int)gi * per + per, count); k++)
    {
        float bright = dot(_Tiles.Load(int3(k % _TileN.x, k / _TileN.x, 0)).rgb, float3(0.3, 0.4, 0.3));
        float4 w[4] = { float4(0, 0, 0, 0), float4(0, 0, 0, 0), float4(0, 0, 0, 0), float4(0, 0, 0, 0) };
        for (m = 0; m < different && bright > 0.0; m++)
        {
            if ((_DirectPanels >> (k % _TileN.x / max(_PanelTilesX, 1)) & 1) != 0)
                w[m] = DirectWeight(k, seen[m]);
            else
                w[m] = _Weights.Load(int3(seen[m] % _Columns * count + k, seen[m] / _Columns, 0));
        }
        float sum = 0.0;
        for (c = 0; c < 4; c++)
        {
            float4 x = w[max(own[c], 0)];
            sum += own[c] < 0 ? 0.0 : max(dot(x.xyz, normal[c]), 0.0) + x.w * 0.1;
        }
        gs_pdf[k] = sum * bright;
        mine += sum * bright;
    }
    gs_block[gi] = mine;
    GroupMemoryBarrierWithGroupSync();

    if (!lit || any((int2)id.xy >= _Half))
        return;
    float4 g = _Pos.Load(int3(id.xy, 0));
    float3 n = _Nrm.Load(int3(id.xy, 0)).xyz;
    float share = g.w > 0.0 ? Share(g.xyz, n) : 0.0;
    if (share <= 0.0)
        return;
    float all = 0.0;
    int j;
    for (j = 0; j < blocks; j++)
        all += gs_block[j];
    if (all <= 0.0)
        return;
    float3 blocked = 0.0, total = 0.0;
    float stopped = 0.0, near = 0.0; // light that is stopped, and the same divided by how far away that happens
    float run = gs_pdf[0], before = 0.0;
    int b = 0;
    j = 0;
    for (int r = 0; r < _Rays; r++)
    {
        float u = (r + Noise(id.xy, r * 3)) / _Rays * all;
        PickTile(u, per, blocks, count, b, before, j, run);
        float pdf = gs_pdf[j] / all;
        if (pdf <= 0.0)
            continue;
        float u1 = Noise(id.yx + 31, r * 3 + 1), u2 = Noise(id.xy + 97, r * 3 + 2);
        int s = j * 4 + min((int)(u1 * 4.0), 3);
        float3 areaVector = _Samples[s * 2 + 1].xyz;
        float area = length(areaVector);
        if (area <= 0.0)
            continue;
        float3 ln = areaVector / area, tx = normalize(abs(ln.y) < 0.9 ? cross(ln, float3(0, 1, 0)) : cross(ln, float3(1, 0, 0)));
        float3 to = _Samples[s * 2].xyz + (tx * (frac(u1 * 4.0) - 0.5) + cross(ln, tx) * (u2 - 0.5)) * sqrt(area) - g.xyz;
        float d2 = max(dot(to, to), 1e-4), len = sqrt(d2);
        float3 d = to / len;
        float form = max(dot(n, d), 0.0) * max(-dot(ln, d), 0.0) * area * 4.0 / (3.14159 * d2 + area * 4.0);
        float3 light = _Tiles.Load(int3(j % _TileN.x, j / _TileN.x, 0)).rgb * (form * share / (pdf * _Rays));
        total += light;
        if (form > 0.0)
        {
            float hit;
            float3 b = light * (1.0 - Passes(g.xyz, n, d, _Building != 0 ? len - 0.04 / max(-dot(ln, d), 0.1) : len, 0.03, u2, hit));
            float amount = dot(b, float3(0.3, 0.4, 0.3));
            blocked += b;
            stopped += amount;
            near += amount / (hit + 0.02);
        }
    }
    _Blocked[id.xy] += float4(blocked, near);
    _Total[id.xy] += float4(total, stopped);
}

// ---- cleaning up ----
Texture2D<float4> _SrcA, _SrcB;
RWTexture2D<float4> _DstA, _DstB;
int _Step;

[numthreads(8, 8, 1)]
void Blur(uint3 id : SV_DispatchThreadID)
{
    if (any((int2)id.xy >= _Half))
        return;
    float4 g = _Pos.Load(int3(id.xy, 0));
    float3 n = _Nrm.Load(int3(id.xy, 0)).xyz;
    float4 a = 0.0, b = 0.0;
    // Something close by gives a sharp shadow: it is not smeared further than a part of that distance.
    float near = _SrcA.Load(int3(id.xy, 0)).a, stopped = _SrcB.Load(int3(id.xy, 0)).a;
    float reach = stopped > 0.0 ? 0.4 * stopped / near + 0.0015 * g.w : 1e3;
    float sum = 0.0;
    for (int y = -2; y <= 2 && g.w > 0.0; y++)
    {
        for (int x = -2; x <= 2; x++)
        {
            int2 q = (int2)id.xy + int2(x, y) * _Step;
            if (any(q < 0) || any(q >= _Half))
                continue;
            float4 h = _Pos.Load(int3(q, 0));
            if (h.w <= 0.0)
                continue;
            float off = abs(dot(h.xyz - g.xyz, n)) / (0.01 + 0.006 * g.w);
            float w = exp(-(x * x + y * y) * 0.3 - off * off) * pow(saturate(dot(n, _Nrm.Load(int3(q, 0)).xyz)), 16.0);
            float3 away = h.xyz - g.xyz;
            w *= exp(-dot(away, away) / (reach * reach));
            a += _SrcA.Load(int3(q, 0)) * w;
            b += _SrcB.Load(int3(q, 0)) * w;
            sum += w;
        }
    }
    _DstA[id.xy] = a / max(sum, 1e-6);
    _DstB[id.xy] = b / max(sum, 1e-6);
}

Texture2D<float4> _History; // rgb: blocked fraction, a: distance along the view
float _Keep;                // how much of the history is kept

[numthreads(8, 8, 1)]
void Temporal(uint3 id : SV_DispatchThreadID)
{
    if (any((int2)id.xy >= _Half))
        return;
    float4 g = _Pos.Load(int3(id.xy, 0));
    if (g.w <= 0.0)
    {
        _DstA[id.xy] = 0.0;
        return;
    }
    float3 now = 0.0, m1 = 0.0, m2 = 0.0;
    float count = 0.0;
    for (int y = -2; y <= 2; y++)
    {
        for (int x = -2; x <= 2; x++)
        {
            int2 q = clamp((int2)id.xy + int2(x, y), 0, _Half - 1);
            if (abs(_Pos.Load(int3(q, 0)).w - g.w) > 0.1 * g.w)
                continue;
            float3 all = _SrcB.Load(int3(q, 0)).rgb, f = saturate(_SrcA.Load(int3(q, 0)).rgb / max(all, 1e-6));
            if (_Building != 0)
                f = all > 1e-6 ? f : 1.0; // no LED faces this place
            if (x == 0 && y == 0)
                now = f;
            m1 += f;
            m2 += f * f;
            count += 1.0;
        }
    }
    m1 /= count;
    float3 dev = sqrt(max(m2 / count - m1 * m1, 0.0)) * 1.25 + 0.01;
    float4 h = mul(_PrevVP, float4(g.xyz, 1.0));
    float2 uv = h.xy / h.w * 0.5 + 0.5;
    float keep = 0.0;
    float3 old = now;
    if (h.w > 0.0 && all(uv > 0.0) && all(uv < 1.0))
    {
        float4 was = _History.SampleLevel(sampler_LinearClamp, uv, 0);
        if (abs(was.a - h.w) < 0.05 * h.w)
        {
            old = clamp(was.rgb, m1 - dev, m1 + dev);
            keep = _Keep;
        }
    }
    _DstA[id.xy] = float4(lerp(now, old, keep), g.w);
}

float _DirectShare; // of the light on a surface that comes straight from the LEDs: only that can be blocked

[numthreads(8, 8, 1)]
void Upsample(uint3 id : SV_DispatchThreadID)
{
    if (any((int2)id.xy >= _Full.xy))
        return;
    float d = _DepthIn.Load(int3(id.xy, 0));
    if (d <= 0.0)
    {
        _DstA[id.xy] = 1.0;
        return;
    }
    float3 p = WorldAt(id.xy, d), n = normalize(_NormalsIn.Load(int3(id.xy, 0)).xyz + 1e-5);
    float dist = dot(p - _CamPos.xyz, _CamFwd.xyz);
    float2 at = (float2)id.xy / _Full.z;
    int2 base = (int2)at;
    float2 f = at - base;
    float3 sum = 0.0;
    float weight = 0.0;
    for (int i = 0; i < 4; i++)
    {
        int2 o = int2(i & 1, i >> 1), q = min(base + o, _Half - 1);
        float4 h = _Pos.Load(int3(q, 0));
        float off = abs(dot(h.xyz - p, n)) / (0.01 + 0.004 * dist);
        float2 b = lerp(1.0 - f, f, o);
        float w = (b.x * b.y + 0.01) * (exp(-off * off) * saturate(dot(n, _Nrm.Load(int3(q, 0)).xyz)) + 1e-4) * (h.w > 0.0 ? 1.0 : 1e-3);
        sum += _SrcA.Load(int3(q, 0)).rgb * w;
        weight += w;
    }
    _DstA[id.xy] = float4(1.0 - sum / weight * _DirectShare, 1.0);
}

#endif
