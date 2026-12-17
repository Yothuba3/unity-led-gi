Shader "Hidden/LedGi/Fog"
{
    // Screen-space passes of the LED panel GI sample: the shadow mask / shadow ratio and their blur, and the pass that adds
    // the fog. The fog itself is computed on a froxel grid by LedGi.compute; here it is only read once per pixel.
    // Pass order (LedGiArea and LedGiFogPass use these indices): 0 Blur, 1 Mask, 2 Ratio, 3 FroxelComposite,
    // 4 SpotBeam, 5 BeamRatio, 6 BeamRatioResolve, 7 OthersLight, 8 OthersRatio.
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #define _ADDITIONAL_LIGHT_SHADOWS 1 // the beams read URP's shadow maps of the spot lights (declared by Shadows.hlsl)
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
        #include "LedGiLighting.hlsl"

        TEXTURE2D(_LedGiFogDepth);   // forward distance from the camera (m)
        TEXTURE2D(_LedGiFogSource);
        SamplerState ledgi_fog_point_clamp_sampler;
        SamplerState ledgi_fog_linear_clamp_sampler;
        float4 _LedGiFogParams;      // x: density (1/m), y: maximum distance covered inside the volume (m), w: flip vertically
        float4 _LedGiFogCamPos;
        float4 _LedGiFogRayBL;       // view ray per meter of forward distance (the four screen corners)
        float4 _LedGiFogRayBR;
        float4 _LedGiFogRayTL;
        float4 _LedGiFogRayTR;
        float4 _LedGiFogTexel;       // xy: one blur step
        #define LEDGI_FAR_DISTANCE 60000.0 // distance of empty pixels (fits in a half float)

        struct FogVaryings
        {
            float4 positionCS : SV_POSITION;
            float2 uv         : TEXCOORD0;
        };

        FogVaryings FogVert(uint vertexID : SV_VertexID)
        {
            FogVaryings o;
            o.positionCS = GetFullScreenTriangleVertexPosition(vertexID);
            o.uv = GetFullScreenTriangleTexCoord(vertexID);
            return o;
        }

        // Shadow mask: rebuilds the position from the depth and writes the visible fraction of each panel to rgb.
        float4 FragMask(FogVaryings i) : SV_Target
        {
            float2 ruv = i.uv;
            if (_LedGiFogParams.w > 0.5)
                ruv.y = 1.0 - ruv.y;
            float3 ray = lerp(lerp(_LedGiFogRayBL.xyz, _LedGiFogRayBR.xyz, ruv.x),
                              lerp(_LedGiFogRayTL.xyz, _LedGiFogRayTR.xyz, ruv.x), ruv.y);
            float sceneDistance = SAMPLE_TEXTURE2D_LOD(_LedGiFogDepth, ledgi_fog_point_clamp_sampler, i.uv, 0).r;
            if (sceneDistance > 1e4)
                return float4(1.0, 1.0, 1.0, LEDGI_FAR_DISTANCE);
            float3 p = _LedGiFogCamPos.xyz + ray * sceneDistance;
            float angle = LedGiNoise(i.positionCS.xy) * 6.2831853;
            float4 vis = 1.0;
            int panels = min((int)_LedGiPanelClip.y, 3);
            for (int k = 0; k < panels; k++)
                vis[k] = LedGiPanelShadow(k, p, float3(0.0, 0.0, 0.0), angle + k * 2.1);
            vis.a = sceneDistance;
            return vis;
        }

        float4 _LedGiMaskDepthSize; // xy: size of the depth buffer in pixels, zw: 1 / size

        float3 MaskPosition(float2 uv, out float sceneDistance)
        {
            float2 ruv = uv;
            if (_LedGiFogParams.w > 0.5)
                ruv.y = 1.0 - ruv.y;
            float3 ray = lerp(lerp(_LedGiFogRayBL.xyz, _LedGiFogRayBR.xyz, ruv.x),
                              lerp(_LedGiFogRayTL.xyz, _LedGiFogRayTR.xyz, ruv.x), ruv.y);
            sceneDistance = SAMPLE_TEXTURE2D_LOD(_LedGiFogDepth, ledgi_fog_point_clamp_sampler, uv, 0).r;
            return _LedGiFogCamPos.xyz + ray * sceneDistance;
        }

        float3 MaskLight(float4 shR, float4 shG, float4 shB, float3 n)
        {
            return float3(LedGiEvalL1(shR, n, 1.0), LedGiEvalL1(shG, n, 1.0), LedGiEvalL1(shB, n, 1.0));
        }

        // The surface in the middle of a mask pixel. False: nothing there. The normal is rebuilt from the depth.
        bool MaskSurface(float2 maskUV, out float3 p, out float3 n, out float sceneDistance)
        {
            // Snap to the center of a depth texel: the ray and the distance must belong to the same texel,
            // otherwise the rebuilt positions (and the normal) show stripes on surfaces seen at a shallow angle.
            float2 texel = _LedGiMaskDepthSize.zw;
            float2 uv = (floor(maskUV * _LedGiMaskDepthSize.xy) + 0.5) * texel;
            p = MaskPosition(uv, sceneDistance);

            // normal from the depth: on each axis use the neighbor whose distance is closer (keeps edges clean)
            float dxp, dxn, dyp, dyn;
            float3 pxp = MaskPosition(uv + float2(texel.x, 0.0), dxp);
            float3 pxn = MaskPosition(uv - float2(texel.x, 0.0), dxn);
            float3 pyp = MaskPosition(uv + float2(0.0, texel.y), dyp);
            float3 pyn = MaskPosition(uv - float2(0.0, texel.y), dyn);
            float3 ex = abs(dxp - sceneDistance) < abs(dxn - sceneDistance) ? pxp - p : p - pxn;
            float3 ey = abs(dyp - sceneDistance) < abs(dyn - sceneDistance) ? pyp - p : p - pyn;
            n = normalize(cross(ex, ey) + 1e-9);
            if (dot(n, p - _LedGiFogCamPos.xyz) > 0.0)
                n = -n;
            return sceneDistance <= 1e4;
        }

        // Experiment (mode 8). rgb: (diffuse light with shadows) / (diffuse light without shadows), the bars counted as
        // never shadowed. Receivers multiply the merged volume by it.
        float4 FragRatio(FogVaryings i) : SV_Target
        {
            float sceneDistance;
            float3 p, n;
            if (!MaskSurface(i.uv, p, n, sceneDistance))
                return float4(1.0, 1.0, 1.0, LEDGI_FAR_DISTANCE);

            float3 uvw = LedGiVolumeUVW(p, n);
            float angle = LedGiNoise(i.positionCS.xy) * 6.2831853;
            float3 lit = 0.0;
            float3 total = 0.0;
            int panels = LedGiSlotCount();
            for (int k = 0; k < panels; k++)
            {
                float3 a = LedGiAtlasUVW(uvw, k);
                float3 e = MaskLight(SAMPLE_TEXTURE3D_LOD(_LedGiShR, ledgi_linear_clamp_sampler, a, 0),
                                     SAMPLE_TEXTURE3D_LOD(_LedGiShG, ledgi_linear_clamp_sampler, a, 0),
                                     SAMPLE_TEXTURE3D_LOD(_LedGiShB, ledgi_linear_clamp_sampler, a, 0), n);
                float3 eLit = e;
                float vis = LedGiPanelFront(k, p);
                [branch]
                if (k >= (int)_LedGiPanelClip.y)
                {
                    // The shared slot. The merged volume holds its first volume; behind one of its panels the light
                    // that should arrive is what its second volume says, so the ratio takes the surface there.
                    [branch]
                    if (LedGiFlatBehind(p))
                    {
                        float3 b = LedGiSlotUVW(p, n, uvw, k);
                        eLit = MaskLight(SAMPLE_TEXTURE3D_LOD(_LedGiShR, ledgi_linear_clamp_sampler, b, 0),
                                         SAMPLE_TEXTURE3D_LOD(_LedGiShG, ledgi_linear_clamp_sampler, b, 0),
                                         SAMPLE_TEXTURE3D_LOD(_LedGiShB, ledgi_linear_clamp_sampler, b, 0), n);
                    }
                }
                else if (vis > 0.0)
                    vis *= LedGiPanelShadow(k, p, float3(0.0, 0.0, 0.0), angle + k * 2.1);
                lit += eLit * vis;
                total += e;
            }
            [branch]
            if (_LedGiAtlasParams.w > 0.5)
            {
                float3 b = (p + n * _LedGiBarParams.y - _LedGiBarVolMin.xyz) * _LedGiBarVolInvSize.xyz;
                if (_LedGiBarParams.z > 0.5)
                    b = LedGiWarp(b);
                float3 e = MaskLight(SAMPLE_TEXTURE3D_LOD(_LedGiBarShR, ledgi_linear_clamp_sampler, b, 0),
                                     SAMPLE_TEXTURE3D_LOD(_LedGiBarShG, ledgi_linear_clamp_sampler, b, 0),
                                     SAMPLE_TEXTURE3D_LOD(_LedGiBarShB, ledgi_linear_clamp_sampler, b, 0), n);
                lit += e;
                total += e;
            }
            float3 ratio = saturate((lit + 1e-6) / (total + 1e-6));
            return float4(ratio, sceneDistance);
        }

        // Several areas: the light of one area that is not the main one, with and without its shadows. Drawn once for
        // each such area, with that area's volumes and shadow maps in place of the main one's, and added up.
        // Behind a panel the surfaces read light that is cut there voxel by voxel (LedGiSampleOtherAreas). Where the
        // volume has no voxel behind the panel, some of it is left: what they read beyond the light that should arrive
        // counts as light without shadows only, so the ratio takes it away.
        float _LedGiAreasIndex; // which area (its place in the _LedGiAreas arrays)
        struct OthersLight
        {
            float4 lit  : SV_Target0;
            float4 full : SV_Target1;
        };

        OthersLight FragOthersLight(FogVaryings i)
        {
            OthersLight o;
            o.lit = 0.0;
            o.full = 0.0;
            float sceneDistance;
            float3 p, n;
            bool hit = MaskSurface(i.uv, p, n, sceneDistance);
            int area = (int)(_LedGiAreasIndex + 0.5);
            float weight = LedGiAreaWeight(area, p, n);
            [branch]
            if (hit && weight > 0.0)
            {
                float3 uvw = LedGiVolumeUVW(p, n);
                float angle = LedGiNoise(i.positionCS.xy) * 6.2831853;
                float3 lit = 0.0;
                float3 full = 0.0;
                bool cut = false; // behind a panel that casts shadows
                int panels = LedGiSlotCount();
                for (int k = 0; k < panels; k++)
                {
                    float front = LedGiPanelFront(k, p);
                    cut = cut || (front < 1.0 && k < (int)_LedGiPanelClip.y);
                    [branch]
                    if (front > 0.0)
                    {
                        float3 a = LedGiSlotUVW(p, n, uvw, k);
                        float3 e = front * MaskLight(SAMPLE_TEXTURE3D_LOD(_LedGiShR, ledgi_linear_clamp_sampler, a, 0),
                                                     SAMPLE_TEXTURE3D_LOD(_LedGiShG, ledgi_linear_clamp_sampler, a, 0),
                                                     SAMPLE_TEXTURE3D_LOD(_LedGiShB, ledgi_linear_clamp_sampler, a, 0), n);
                        full += e;
                        lit += e * LedGiPanelShadow(k, p, float3(0.0, 0.0, 0.0), angle + k * 2.1);
                    }
                }
                [branch]
                if (_LedGiAtlasParams.w > 0.5)
                {
                    float3 b = (p + n * _LedGiBarParams.y - _LedGiBarVolMin.xyz) * _LedGiBarVolInvSize.xyz;
                    if (_LedGiBarParams.z > 0.5)
                        b = LedGiWarp(b);
                    float3 e = MaskLight(SAMPLE_TEXTURE3D_LOD(_LedGiBarShR, ledgi_linear_clamp_sampler, b, 0),
                                         SAMPLE_TEXTURE3D_LOD(_LedGiBarShG, ledgi_linear_clamp_sampler, b, 0),
                                         SAMPLE_TEXTURE3D_LOD(_LedGiBarShB, ledgi_linear_clamp_sampler, b, 0), n);
                    lit += e;
                    full += e;
                }
                [branch]
                if (cut)
                {
                    float4 shR, shG, shB;
                    bool behind;
                    float keep;
                    LedGiReadArea(area, p, n, shR, shG, shB, behind, keep);
                    full = max(full, MaskLight(shR, shG, shB, n));
                }
                o.lit = float4(lit * weight, 0.0);
                o.full = float4(full * weight, 0.0);
            }
            return o;
        }

        TEXTURE2D(_LedGiAreasLit);
        TEXTURE2D(_LedGiAreasFull);

        float4 FragOthersRatio(FogVaryings i) : SV_Target
        {
            float2 uv = (floor(i.uv * _LedGiMaskDepthSize.xy) + 0.5) * _LedGiMaskDepthSize.zw;
            float sceneDistance = SAMPLE_TEXTURE2D_LOD(_LedGiFogDepth, ledgi_fog_point_clamp_sampler, uv, 0).r;
            float3 lit = SAMPLE_TEXTURE2D_LOD(_LedGiAreasLit, ledgi_fog_point_clamp_sampler, i.uv, 0).rgb;
            float3 full = SAMPLE_TEXTURE2D_LOD(_LedGiAreasFull, ledgi_fog_point_clamp_sampler, i.uv, 0).rgb;
            return float4(saturate((lit + 1e-6) / (full + 1e-6)), sceneDistance > 1e4 ? LEDGI_FAR_DISTANCE : sceneDistance);
        }

        // Blur that only mixes pixels at a similar distance. a (distance) keeps the center value.
        float4 FragBlur(FogVaryings i) : SV_Target
        {
            float4 center = SAMPLE_TEXTURE2D_LOD(_LedGiFogSource, ledgi_fog_point_clamp_sampler, i.uv, 0);
            float3 sum = center.rgb * 0.375;
            float weightSum = 0.375;
            static const float offsets[4] = { 1.0, -1.0, 2.0, -2.0 };
            static const float weights[4] = { 0.25, 0.25, 0.0625, 0.0625 };
            for (int k = 0; k < 4; k++)
            {
                float4 c = SAMPLE_TEXTURE2D_LOD(_LedGiFogSource, ledgi_fog_point_clamp_sampler, i.uv + _LedGiFogTexel.xy * offsets[k], 0);
                float w = weights[k] * LedGiDepthWeight(c.a, center.a);
                sum += c.rgb * w;
                weightSum += w;
            }
            return float4(sum / weightSum, center.a);
        }


        TEXTURE3D(_LedGiFogFroxels);     // rgb: light scattered between the camera and the far side of each slice
        float4 _LedGiFogFroxelParams;    // x: forward distance of the first slice, y: 1 / range, z: 1 / distribution exponent, w: slices

        // Froxel fog: one read of the integrated grid at the pixel's distance, then add.
        float4 FragFroxelComposite(FogVaryings i) : SV_Target
        {
            float2 ruv = i.uv;
            if (_LedGiFogParams.w > 0.5)
                ruv.y = 1.0 - ruv.y;
            float distance = SAMPLE_TEXTURE2D_LOD(_LedGiFogDepth, ledgi_fog_point_clamp_sampler, i.uv, 0).r;
            float t = pow(saturate((distance - _LedGiFogFroxelParams.x) * _LedGiFogFroxelParams.y), _LedGiFogFroxelParams.z);
            float slices = _LedGiFogFroxelParams.w;
            // Texel k holds the value at the far side of slice k, so the lookup is shifted by half a slice;
            // inside the first slice the value grows from zero.
            float3 fog = SAMPLE_TEXTURE3D_LOD(_LedGiFogFroxels, ledgi_fog_linear_clamp_sampler, float3(ruv, t - 0.5 / slices), 0).rgb;
            return float4(fog * saturate(t * slices), 0.0);
        }

        // ---- Beams of the spot lights ----
        // Each spot light is drawn as a cone (one instance per light), so only the pixels a beam covers are computed and
        // the edge of the beam is as sharp as the screen. The light along the view ray is the same quantity the fog grid
        // holds for the other lights (see FogRegularLights in LedGi.compute). It is put together from three parts:
        //   Brightness : a formula, evaluated at a few places along the ray (no texture reads).
        //   Cookie     : seen from the lamp a view ray is a straight line on the cookie image, so the light it collects is
        //                a sum of the cookie along that line. _LedGiBeamTable holds the sums along every line of the image
        //                (BeamLineTable in LedGi.compute builds it once per cookie image, whatever the light or the
        //                camera do); the difference of two entries is the sum between two places. 7 reads per pixel,
        //                and the pattern stays clean where a ray march would need many steps to resolve it.
        //   Shadows    : only the lit fraction of each ray. It is counted at reduced resolution (BeamRatio pass, from the
        //                shadow maps URP has already drawn for the lights) and multiplied in here.
        #define LEDGI_BEAM_MAX 128        // LedGiArea.MaxFogLights
        #define LEDGI_BEAM_SEGMENTS 24    // sides of the cone
        #define LEDGI_BEAM_PARTS 6        // parts a ray is cut into (SpotBeam pass)
        #define LEDGI_BEAM_RATIO_STEPS 8 // positions on a ray where the shadow is tested (BeamRatio pass)
        float4 _LedGiBeamPositions[LEDGI_BEAM_MAX];  // xyz: position, w: 1 / range^2
        float4 _LedGiBeamColors[LEDGI_BEAM_MAX];     // rgb: color x intensity, w: offset of the cone falloff
        float4 _LedGiBeamDirections[LEDGI_BEAM_MAX]; // xyz: direction the light points in, w: scale of the cone falloff
        float4 _LedGiBeamRights[LEDGI_BEAM_MAX];     // xyz: right vector of the light (u of the cookie), w: tangent of the half angle of the cone
        float4 _LedGiBeamShadows[LEDGI_BEAM_MAX];    // x: index of the light among URP's additional lights, -1: casts no shadow in the fog
        float4 _LedGiBeamParams;       // x: fog density (1/m), y: extinction of the light on its way from the lamp (1/m), z: brightness, w: first light of this draw
        // Every area with fog draws the beams of the lights that reach it, cut at its volume.
        #define LEDGI_FOG_MAX_AREAS 8 // LedGiArea.MaxAreas
        float4 _LedGiFogAreaParams;                        // x: number of areas below
        float4 _LedGiFogAreaMin[LEDGI_FOG_MAX_AREAS];      // xyz: lower corner of the volume, w: density of the fog in it (1/m)
        float4 _LedGiFogAreaMax[LEDGI_FOG_MAX_AREAS];      // xyz: upper corner
        float4 _LedGiFogAreaFadeMin[LEDGI_FOG_MAX_AREAS];  // xyz: 1 / distance over which the area fades out towards its lower faces
        float4 _LedGiFogAreaFadeMax[LEDGI_FOG_MAX_AREAS];  // xyz: the same for the upper faces
        float4 _LedGiBeamTargetSize;   // xy: 1 / size of the target in pixels
        float4 _LedGiBeamCookieParams; // x: 1 while the lights of this draw have a cookie, y: steps of the reference ray march (0: off), z: which area the beams are drawn for
        float4 _LedGiBeamCookieMask;   // channels of the cookie that make up its brightness
        float4 _LedGiBeamTableSize;    // x: places along a line, y: offsets of a line from the center, z: directions of a line
        float4 _LedGiBeamRatioParams;  // x: 1 while the lit fraction is available, yz: 1 / size of its textures in pixels
        TEXTURE2D(_LedGiBeamCookie);
        TEXTURE3D(_LedGiBeamTable);
        TEXTURE2D(_LedGiBeamRatioU);   // rgb: light of the beams at a pixel without shadows
        TEXTURE2D(_LedGiBeamRatioS);   // rgb: the same with shadows

        struct BeamVaryings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            nointerpolation uint light : TEXCOORD1;
        };

        // cosine of the half angle of the cone
        float BeamCosOuter(uint light)
        {
            return clamp(-_LedGiBeamColors[light].w / max(_LedGiBeamDirections[light].w, 1e-4), 0.02, 0.99995);
        }

        BeamVaryings BeamVert(uint vertexID : SV_VertexID, uint instanceID : SV_InstanceID)
        {
            uint light = instanceID + (uint)_LedGiBeamParams.w;
            float3 apex = _LedGiBeamPositions[light].xyz;
            float range = rsqrt(_LedGiBeamPositions[light].w);
            float3 axis = _LedGiBeamDirections[light].xyz;
            float cosOuter = BeamCosOuter(light);
            // the flat sides lie inside the round cone, so the radius is widened until they touch it from outside
            float radius = range * sqrt(1.0 - cosOuter * cosOuter) / cosOuter / cos(3.14159265 / LEDGI_BEAM_SEGMENTS);
            float3 side = normalize(cross(axis, abs(axis.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0)));
            float3 up = cross(axis, side);
            float3 center = apex + axis * range;

            uint triangleIndex = vertexID / 3;
            uint corner = vertexID % 3;
            bool cap = triangleIndex >= LEDGI_BEAM_SEGMENTS;
            uint segment = cap ? triangleIndex - LEDGI_BEAM_SEGMENTS : triangleIndex;
            float3 p = cap ? center : apex;
            if (corner > 0)
            {
                // the cap turns the other way round, so both parts face inward: the far side of the cone is what gets drawn
                float angle = (segment + ((corner == 1) == cap ? 1 : 0)) * (6.2831853 / LEDGI_BEAM_SEGMENTS);
                p = center + (cos(angle) * side + sin(angle) * up) * radius;
            }
            BeamVaryings o;
            o.positionCS = TransformWorldToHClip(p);
            o.positionWS = p;
            o.light = light;
            return o;
        }

        struct BeamRay
        {
            float3 dir;
            float3 co;      // the camera seen from the lamp
            float t0;       // the part of the ray inside the beam and in front of the scene
            float t1;
            float enter;    // where the ray enters the fog of the area
            float front;    // optical depth of the fog of the other areas before that
            float closest;  // where the ray passes the lamp
            float offset;   // how far from the lamp it passes (softened, as in the fog grid)
            float angle0;   // t0 and t1 as angles seen from the lamp
            float angle1;
        };

        // Where a view ray enters and leaves the volume of an area. The volume is cut in the middle of its fades, so that the
        // volumes of two areas which overlap in a passage meet there.
        float2 FogAreaSpan(int area, float3 origin, float3 inv)
        {
            float3 ta = (_LedGiFogAreaMin[area].xyz + 0.5 / _LedGiFogAreaFadeMin[area].xyz - origin) * inv;
            float3 tb = (_LedGiFogAreaMax[area].xyz - 0.5 / _LedGiFogAreaFadeMax[area].xyz - origin) * inv;
            float3 tn = min(ta, tb);
            float3 tf = max(ta, tb);
            return float2(max(max(tn.x, max(tn.y, tn.z)), 0.0), min(tf.x, min(tf.y, tf.z)));
        }

        // The part of a view ray that lies inside the beam of a light. uv: where the pixel is on the target.
        bool BeamRange(uint light, float3 positionWS, float2 uv, out BeamRay r)
        {
            r = (BeamRay)0;
            float3 origin = _LedGiFogCamPos.xyz;
            float3 dir = normalize(positionWS - origin);
            float3 forward = (_LedGiFogRayBL.xyz + _LedGiFogRayTR.xyz) * 0.5;

            // the part of the view ray in front of the scene, inside the range of the fog
            float sceneForward = SAMPLE_TEXTURE2D_LOD(_LedGiFogDepth, ledgi_fog_point_clamp_sampler, uv, 0).r;
            float fogEnd = _LedGiFogFroxelParams.x + 1.0 / _LedGiFogFroxelParams.y;
            float t0 = 0.0;
            float t1 = min(sceneForward, fogEnd) / max(dot(dir, forward), 1e-4);

            // ... inside the volume (the fog exists there only)
            float3 inv = 1.0 / (abs(dir) > 1e-6 ? dir : 1e-6);
            int own = (int)_LedGiBeamCookieParams.z;
            float3 ta = (_LedGiFogAreaMin[own].xyz - origin) * inv;
            float3 tb = (_LedGiFogAreaMax[own].xyz - origin) * inv;
            float3 tn = min(ta, tb);
            float3 tf = max(ta, tb);
            t0 = max(t0, max(tn.x, max(tn.y, tn.z)));
            t1 = min(t1, min(tf.x, min(tf.y, tf.z)));
            float enter = FogAreaSpan(own, origin, inv).x;

            // ... inside the range of the light
            float3 apex = _LedGiBeamPositions[light].xyz;
            float invRange2 = _LedGiBeamPositions[light].w;
            float3 axis = _LedGiBeamDirections[light].xyz;
            float3 co = origin - apex;
            float b = dot(co, dir);
            float disc = b * b - dot(co, co) + 1.0 / invRange2;
            if (disc <= 0.0)
                return false;
            float root = sqrt(disc);
            t0 = max(t0, -b - root);
            t1 = min(t1, -b + root);

            // ... inside the cone: (dot(p - apex, axis))^2 >= cos^2 x |p - apex|^2 on the side the light points to
            float cosOuter = BeamCosOuter(light);
            float c2 = cosOuter * cosOuter;
            float dd = dot(dir, axis);
            float cd = dot(co, axis);
            float qa = dd * dd - c2;
            float qb = 2.0 * (dd * cd - c2 * b);
            float qc = cd * cd - c2 * dot(co, co);
            if (abs(qa) < 1e-6)
                qa = qa < 0.0 ? -1e-6 : 1e-6;
            float qd = qb * qb - 4.0 * qa * qc;
            if (qd < 0.0)
            {
                // The ray never crosses the surface. Looking across the cone it stays outside; looking along it, it is
                // inside from the apex plane on.
                if (qa < 0.0)
                    return false;
                float tp = -cd / dd;
                if (dd > 0.0) t0 = max(t0, tp); else t1 = min(t1, tp);
            }
            else
            {
                float qr = sqrt(qd);
                float ra = (-qb - qr) / (2.0 * qa);
                float rb = (-qb + qr) / (2.0 * qa);
                float lo = min(ra, rb);
                float hi = max(ra, rb);
                if (qa < 0.0)
                {
                    // across the cone: inside between the two crossings, which may belong to the mirrored cone behind the lamp
                    if (cd + 0.5 * (lo + hi) * dd <= 0.0)
                        return false;
                    t0 = max(t0, lo);
                    t1 = min(t1, hi);
                }
                else if (dd > 0.0)
                    t0 = max(t0, hi); // along the cone, away from the lamp: inside after the second crossing
                else
                    t1 = min(t1, lo); // along the cone, toward the lamp: inside up to the first crossing
            }
            if (t1 <= t0)
                return false;

            // Places on the ray are addressed by the angle they are seen at from the lamp. Evenly spaced angles take the
            // 1 / d^2 of the light out of the sum: a few places are enough even when the ray passes close to the lamp.
            // (d^2 + 0.25 as in the fog grid: |p - apex|^2 + 0.25 = (t - closest)^2 + offset^2.)
            r.dir = dir;
            r.co = co;
            r.t0 = t0;
            r.t1 = t1;
            r.enter = enter;
            r.front = 0.0;
            int areas = min((int)_LedGiFogAreaParams.x, LEDGI_FOG_MAX_AREAS);
            [loop]
            for (int a = 0; a < areas; a++)
            {
                float2 span = FogAreaSpan(a, origin, inv);
                if (a != own)
                    r.front += _LedGiFogAreaMin[a].w * max(min(span.y, enter) - span.x, 0.0);
            }
            r.closest = -b;
            r.offset = sqrt(max(dot(co, co) - b * b, 0.0) + 0.25);
            r.angle0 = atan((t0 - r.closest) / r.offset);
            r.angle1 = atan((t1 - r.closest) / r.offset);
            return true;
        }

        // Range window x cone falloff x dimming by the fog (lamp -> place -> camera) at an angle of the ray.
        // d: the place, seen from the lamp.
        float BeamWeight(uint light, BeamRay r, float angle, out float3 d)
        {
            float t = r.closest + r.offset * tan(angle);
            d = r.co + r.dir * t;
            float d2 = dot(d, d);
            float f = d2 * _LedGiBeamPositions[light].w;
            float window = saturate(1.0 - f * f);
            float cone = saturate(dot(d, _LedGiBeamDirections[light].xyz) * rsqrt(max(d2, 1e-6)) * _LedGiBeamDirections[light].w + _LedGiBeamColors[light].w);
            // the share of the area at the place: its fog fades out with its light
            int own = (int)_LedGiBeamCookieParams.z;
            float3 p = _LedGiBeamPositions[light].xyz + d;
            float3 share = saturate((p - _LedGiFogAreaMin[own].xyz) * _LedGiFogAreaFadeMin[own].xyz)
                         * saturate((_LedGiFogAreaMax[own].xyz - p) * _LedGiFogAreaFadeMax[own].xyz);
            return window * window * cone * cone * share.x * share.y * share.z
                * exp(-_LedGiBeamParams.y * sqrt(d2) - _LedGiBeamParams.x * max(t - r.enter, 0.0) - r.front);
        }

        // Where a place (seen from the lamp) falls on the cookie image; the cone is the unit disc.
        float2 BeamCookiePoint(uint light, float3 d)
        {
            float3 axis = _LedGiBeamDirections[light].xyz;
            float3 right = _LedGiBeamRights[light].xyz;
            float3 up = cross(axis, right);
            return float2(dot(d, right), dot(d, up)) / (max(dot(d, axis), 1e-5) * _LedGiBeamRights[light].w);
        }

        float BeamCookie(float2 p)
        {
            return dot(SAMPLE_TEXTURE2D_LOD(_LedGiBeamCookie, ledgi_fog_linear_clamp_sampler, p * 0.5 + 0.5, 0), _LedGiBeamCookieMask);
        }

        // Slice of URP's additional light shadow atlas that holds the shadow map of a light, -1: none.
        int BeamShadowSlice(uint light)
        {
            int index = (int)_LedGiBeamShadows[light].x;
            return index < 0 ? -1 : (int)GetAdditionalLightShadowParams(max(index, 0)).w;
        }

        // 1: the lamp is visible from the place, 0: something is in between.
        float BeamShadow(int slice, float3 positionWS)
        {
            float4 c = mul(_AdditionalLightsWorldToShadow[slice], float4(positionWS, 1.0));
            c.xyz /= c.w;
            float lit = SAMPLE_TEXTURE2D_SHADOW(_AdditionalLightsShadowmapTexture, sampler_LinearClampCompare, c.xyz);
            return (c.z <= 0.0 || c.z >= 1.0) ? 1.0 : lit;
        }

        // Two angles inside the range of a ray where it is cut into parts: where it crosses the inner cone (the falloff of
        // the cone has a corner there). Thirds of the range where it does not cross.
        void BeamCuts(uint light, BeamRay r, out float ka, out float kb)
        {
            float third = (r.angle1 - r.angle0) / 3.0;
            ka = r.angle0 + third;
            kb = r.angle1 - third;
            float3 axis = _LedGiBeamDirections[light].xyz;
            float cosInner = (1.0 - _LedGiBeamColors[light].w) / max(_LedGiBeamDirections[light].w, 1e-4);
            float c2 = cosInner * cosInner;
            float da = dot(r.dir, axis);
            float ca = dot(r.co, axis);
            float qa = da * da - c2;
            float qb = da * ca - c2 * dot(r.dir, r.co);
            float qc = ca * ca - c2 * dot(r.co, r.co);
            float disc = qb * qb - qa * qc;
            if (disc <= 0.0 || abs(qa) < 1e-9)
                return;
            float root = sqrt(disc);
            float ta = (-qb - root) / qa;
            float tb = (-qb + root) / qa;
            float lo = min(ta, tb);
            float hi = max(ta, tb);
            float angleLo = clamp(atan((lo - r.closest) / r.offset), r.angle0, r.angle1);
            float angleHi = clamp(atan((hi - r.closest) / r.offset), r.angle0, r.angle1);
            bool frontLo = ca + da * lo > 0.0; // a crossing behind the lamp belongs to the mirrored cone
            bool frontHi = ca + da * hi > 0.0;
            if (qa < 0.0)
            {
                // across the inner cone: inside between the two crossings
                if (frontLo && frontHi)
                {
                    ka = angleLo;
                    kb = angleHi;
                }
            }
            else if (da < 0.0)
            {
                // along the cone, toward the lamp: inside up to the first crossing
                if (frontLo)
                {
                    ka = angleLo;
                    kb = 0.5 * (angleLo + r.angle1);
                }
            }
            else if (frontHi)
            {
                // along the cone, away from the lamp: inside after the second crossing
                kb = angleHi;
                ka = 0.5 * (r.angle0 + angleHi);
            }
        }

        float4 FragBeam(BeamVaryings i) : SV_Target
        {
            uint light = i.light;
            float2 uv = i.positionCS.xy * _LedGiBeamTargetSize.xy;
            BeamRay r;
            if (!BeamRange(light, i.positionWS, uv, r))
                return 0.0;
            bool cookie = _LedGiBeamCookieParams.x > 0.5;
            float sum = 0.0;
            float3 fraction = 1.0;
            int march = (int)_LedGiBeamCookieParams.y;
            [branch]
            if (march > 0)
            {
                // Reference: the usual ray march, with a read of the shadow map and of the cookie at every step.
                int slice = BeamShadowSlice(light);
                float3 apex = _LedGiBeamPositions[light].xyz;
                [loop]
                for (int s = 0; s < march; s++)
                {
                    float3 d;
                    float w = BeamWeight(light, r, lerp(r.angle0, r.angle1, (s + 0.5) / march), d);
                    if (cookie)
                        w *= BeamCookie(BeamCookiePoint(light, d));
                    if (slice >= 0)
                        w *= BeamShadow(slice, apex + d);
                    sum += w;
                }
                sum *= (r.angle1 - r.angle0) / march;
            }
            else if (!cookie)
            {
                // No cookie: the ray is cut at the inner cone into three pieces, each summed from its ends and its middle.
                float ka, kb;
                BeamCuts(light, r, ka, kb);
                float3 d;
                float w0 = BeamWeight(light, r, r.angle0, d);
                float w1 = BeamWeight(light, r, 0.5 * (r.angle0 + ka), d);
                float w2 = BeamWeight(light, r, ka, d);
                float w3 = BeamWeight(light, r, 0.5 * (ka + kb), d);
                float w4 = BeamWeight(light, r, kb, d);
                float w5 = BeamWeight(light, r, 0.5 * (kb + r.angle1), d);
                float w6 = BeamWeight(light, r, r.angle1, d);
                sum = ((w0 + 4.0 * w1 + w2) * (ka - r.angle0) + (w2 + 4.0 * w3 + w4) * (kb - ka) + (w4 + 4.0 * w5 + w6) * (r.angle1 - kb)) * (1.0 / 6.0);
            }
            else
            {
                // With a cookie each of the three pieces is cut in two once more: 6 parts between 7 places.
                float ka, kb;
                BeamCuts(light, r, ka, kb);
                float angles[LEDGI_BEAM_PARTS + 1];
                angles[0] = r.angle0;
                angles[1] = 0.5 * (r.angle0 + ka);
                angles[2] = ka;
                angles[3] = 0.5 * (ka + kb);
                angles[4] = kb;
                angles[5] = 0.5 * (kb + r.angle1);
                angles[6] = r.angle1;
                float weights[LEDGI_BEAM_PARTS + 1];
                float2 points[LEDGI_BEAM_PARTS + 1];
                int k;
                for (k = 0; k <= LEDGI_BEAM_PARTS; k++)
                {
                    float3 d;
                    weights[k] = BeamWeight(light, r, angles[k], d);
                    points[k] = BeamCookiePoint(light, d);
                }

                // The line of the cookie image the ray follows: its direction (0 .. pi), its offset from the center, and
                // the place of each of the 7 points along it. One read of the table per point.
                float along[LEDGI_BEAM_PARTS + 1];
                float sums[LEDGI_BEAM_PARTS + 1];
                float cell = 2.0 / (_LedGiBeamTableSize.x - 1.0);
                {
                    float2 e = points[LEDGI_BEAM_PARTS] - points[0];
                    float len = length(e);
                    e = len > 1e-6 ? e / len : float2(0.0, 1.0);
                    float theta = atan2(-e.x, e.y);
                    if (theta < 0.0)
                    {
                        theta += 3.14159265;
                        e = -e;
                    }
                    float2 n = float2(e.y, -e.x);
                    float3 size = _LedGiBeamTableSize.xyz;
                    float v = (saturate(dot(points[0], n) * 0.5 + 0.5) * (size.y - 1.0) + 0.5) / size.y;
                    float w = (theta * (1.0 / 3.14159265) * (size.z - 1.0) + 0.5) / size.z;
                    for (k = 0; k <= LEDGI_BEAM_PARTS; k++)
                    {
                        along[k] = dot(points[k], e);
                        float u = (saturate(along[k] * 0.5 + 0.5) * (size.x - 1.0) + 0.5) / size.x;
                        sums[k] = SAMPLE_TEXTURE3D_LOD(_LedGiBeamTable, ledgi_fog_linear_clamp_sampler, float3(u, v, w), 0).r * 2.0;
                    }
                }

                // Each part: the smooth factors (at its ends and its middle) x its width x the mean of the cookie along it.
                for (k = 0; k < LEDGI_BEAM_PARTS; k++)
                {
                    float3 d;
                    float middle = BeamWeight(light, r, 0.5 * (angles[k] + angles[k + 1]), d);
                    float mean;
                    float span = abs(along[k + 1] - along[k]);
                    // a part shorter than a cell of the table: the table cannot tell, read the cookie itself
                    [branch]
                    if (span < cell)
                        mean = BeamCookie(BeamCookiePoint(light, d));
                    else
                        mean = saturate(abs(sums[k + 1] - sums[k]) / span);
                    sum += (weights[k] + 4.0 * middle + weights[k + 1]) * (1.0 / 6.0) * (angles[k + 1] - angles[k]) * mean;
                }

            }

            // the lit fraction: light with shadows / light without, both counted by the BeamRatio pass
            [branch]
            if (_LedGiBeamRatioParams.x > 0.5 && march <= 0)
            {
                // the resolved textures hold their values at the corners of the pixels, hence the half pixel
                float2 ruv = uv + 0.5 * _LedGiBeamRatioParams.yz;
                float3 open = SAMPLE_TEXTURE2D_LOD(_LedGiBeamRatioU, ledgi_fog_linear_clamp_sampler, ruv, 0).rgb;
                float3 lit = SAMPLE_TEXTURE2D_LOD(_LedGiBeamRatioS, ledgi_fog_linear_clamp_sampler, ruv, 0).rgb;
                fraction = saturate((lit + 1e-6) / (open + 1e-6));
            }
            return float4(_LedGiBeamColors[light].rgb * fraction * (sum * _LedGiBeamParams.x * _LedGiBeamParams.z / r.offset), 0.0);
        }

        struct BeamRatioOutput
        {
            float4 open : SV_Target0;
            float4 lit  : SV_Target1;
        };

        // Lit fraction, step 1 (reduced resolution, all beams added up): the light of a ray at a few places, once without
        // and once with the shadow test. Neighboring pixels use shifted places (4 shifts in a 2x2 pattern) and the result
        // is averaged over 2x2 pixels afterwards, so the four pixels together test 4x as many places, and a shadow thinner
        // than the spacing of the places shows evenly instead of as a dotted line.
        BeamRatioOutput FragBeamRatio(BeamVaryings i)
        {
            BeamRatioOutput o;
            o.open = 0.0;
            o.lit = 0.0;
            uint light = i.light;
            BeamRay r;
            if (!BeamRange(light, i.positionWS, i.positionCS.xy * _LedGiBeamTargetSize.xy, r))
                return o;
            static const float shifts[4] = { -0.375, 0.125, 0.375, -0.125 };
            uint2 pixel = (uint2)i.positionCS.xy;
            float shift = shifts[(pixel.y & 1) * 2 + (pixel.x & 1)];
            bool cookie = _LedGiBeamCookieParams.x > 0.5;
            int slice = BeamShadowSlice(light);
            float3 apex = _LedGiBeamPositions[light].xyz;
            float open = 0.0;
            float lit = 0.0;
            for (int s = 0; s < LEDGI_BEAM_RATIO_STEPS; s++)
            {
                float3 d;
                float w = BeamWeight(light, r, lerp(r.angle0, r.angle1, (s + 0.5 + shift) / LEDGI_BEAM_RATIO_STEPS), d);
                // each place stands for the part of the range closest to it; the shift moves the two ends
                w *= s == 0 ? 1.0 + shift : (s == LEDGI_BEAM_RATIO_STEPS - 1 ? 1.0 - shift : 1.0);
                [branch]
                if (cookie)
                    w *= BeamCookie(BeamCookiePoint(light, d));
                open += w;
                [branch]
                if (slice >= 0)
                    w *= BeamShadow(slice, apex + d);
                lit += w;
            }
            float3 scale = _LedGiBeamColors[light].rgb * ((r.angle1 - r.angle0) / (r.offset * LEDGI_BEAM_RATIO_STEPS) * _LedGiBeamParams.x * _LedGiBeamParams.z);
            o.open = float4(scale * open, 0.0);
            o.lit = float4(scale * lit, 0.0);
            return o;
        }

        // Lit fraction, step 2: the average over 2x2 pixels. Read at the corner the four pixels share, one bilinear read
        // returns exactly that average; the result therefore belongs to the corner.
        BeamRatioOutput FragBeamRatioResolve(FogVaryings i)
        {
            float2 uv = (i.positionCS.xy - 0.5) * _LedGiBeamTargetSize.xy;
            BeamRatioOutput o;
            o.open = SAMPLE_TEXTURE2D_LOD(_LedGiBeamRatioU, ledgi_fog_linear_clamp_sampler, uv, 0);
            o.lit = SAMPLE_TEXTURE2D_LOD(_LedGiBeamRatioS, ledgi_fog_linear_clamp_sampler, uv, 0);
            return o;
        }
        ENDHLSL

        Pass { Name "Blur"      HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragBlur
            ENDHLSL }
        Pass { Name "Mask"      HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragMask
            ENDHLSL }
        Pass { Name "Ratio"     HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragRatio
            ENDHLSL }
        Pass { Name "FroxelComposite" Blend One One HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragFroxelComposite
            ENDHLSL }
        // The far side of each cone is drawn, so a beam is also there while the camera is inside it.
        Pass { Name "SpotBeam" Blend One One Cull Back HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex BeamVert
            #pragma fragment FragBeam
            ENDHLSL }
        Pass { Name "BeamRatio" Blend One One Cull Back HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex BeamVert
            #pragma fragment FragBeamRatio
            ENDHLSL }
        Pass { Name "BeamRatioResolve" HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragBeamRatioResolve
            ENDHLSL }
        Pass { Name "OthersLight" Blend One One HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragOthersLight
            ENDHLSL }
        Pass { Name "OthersRatio" HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragOthersRatio
            ENDHLSL }
    }
}
