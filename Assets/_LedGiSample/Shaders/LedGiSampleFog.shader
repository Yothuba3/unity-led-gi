Shader "Hidden/LedGiSample/Fog"
{
    // Fog lit by the LED panels. Marches the view ray and reads the per-panel volume (mean radiance) and shadow map at each step.
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "LedGiSampleLighting.hlsl"

        TEXTURE2D(_LedGiFogDepth);   // forward distance from the camera (m)
        TEXTURE2D(_LedGiFogSource);
        SamplerState ledgi_fog_point_clamp_sampler;
        SamplerState ledgi_fog_linear_clamp_sampler;
        float4 _LedGiFogParams;      // x: density (1/m), y: maximum distance marched inside the volume (m), z: steps, w: flip vertically
        float4 _LedGiFogCamPos;
        float4 _LedGiFogRayBL;       // view ray per meter of forward distance (the four screen corners)
        float4 _LedGiFogRayBR;
        float4 _LedGiFogRayTL;
        float4 _LedGiFogRayTR;
        float4 _LedGiFogTexel;       // xy: one blur step
        float4 _LedGiFogSourceSize;  // xy: size of _LedGiFogSource in pixels, zw: 1 / size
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
            int panels = min((int)_LedGiAtlasParams.x, 3);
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

        // Experiment (mode 8). rgb: (diffuse light with shadows) / (diffuse light without shadows), the bars counted as
        // never shadowed. Receivers multiply the merged volume by it. The normal is rebuilt from the depth.
        float4 FragRatio(FogVaryings i) : SV_Target
        {
            // Snap to the center of a depth texel: the ray and the distance must belong to the same texel,
            // otherwise the rebuilt positions (and the normal) show stripes on surfaces seen at a shallow angle.
            float2 texel = _LedGiMaskDepthSize.zw;
            float2 uv = (floor(i.uv * _LedGiMaskDepthSize.xy) + 0.5) * texel;
            float sceneDistance;
            float3 p = MaskPosition(uv, sceneDistance);
            if (sceneDistance > 1e4)
                return float4(1.0, 1.0, 1.0, LEDGI_FAR_DISTANCE);

            // normal from the depth: on each axis use the neighbor whose distance is closer (keeps edges clean)
            float dxp, dxn, dyp, dyn;
            float3 pxp = MaskPosition(uv + float2(texel.x, 0.0), dxp);
            float3 pxn = MaskPosition(uv - float2(texel.x, 0.0), dxn);
            float3 pyp = MaskPosition(uv + float2(0.0, texel.y), dyp);
            float3 pyn = MaskPosition(uv - float2(0.0, texel.y), dyn);
            float3 ex = abs(dxp - sceneDistance) < abs(dxn - sceneDistance) ? pxp - p : p - pxn;
            float3 ey = abs(dyp - sceneDistance) < abs(dyn - sceneDistance) ? pyp - p : p - pyn;
            float3 n = normalize(cross(ex, ey) + 1e-9);
            if (dot(n, p - _LedGiFogCamPos.xyz) > 0.0)
                n = -n;

            float3 uvw = LedGiVolumeUVW(p, n);
            float angle = LedGiNoise(i.positionCS.xy) * 6.2831853;
            float3 lit = 0.0;
            float3 total = 0.0;
            int panels = min((int)_LedGiAtlasParams.x, LEDGI_MAX_PANELS);
            for (int k = 0; k < panels; k++)
            {
                float3 a = LedGiAtlasUVW(uvw, k);
                float3 e = MaskLight(SAMPLE_TEXTURE3D_LOD(_LedGiShR, ledgi_linear_clamp_sampler, a, 0),
                                     SAMPLE_TEXTURE3D_LOD(_LedGiShG, ledgi_linear_clamp_sampler, a, 0),
                                     SAMPLE_TEXTURE3D_LOD(_LedGiShB, ledgi_linear_clamp_sampler, a, 0), n);
                float vis = LedGiPanelFront(k, p);
                [branch]
                if (vis > 0.0)
                    vis *= LedGiPanelShadow(k, p, float3(0.0, 0.0, 0.0), angle + k * 2.1);
                lit += e * vis;
                total += e;
            }
            [branch]
            if (_LedGiAtlasParams.w > 0.5)
            {
                float3 b = (p + n * _LedGiBarParams.y - _LedGiBarVolMin.xyz) * _LedGiBarVolInvSize.xyz;
                float3 e = MaskLight(SAMPLE_TEXTURE3D_LOD(_LedGiBarShR, ledgi_linear_clamp_sampler, b, 0),
                                     SAMPLE_TEXTURE3D_LOD(_LedGiBarShG, ledgi_linear_clamp_sampler, b, 0),
                                     SAMPLE_TEXTURE3D_LOD(_LedGiBarShB, ledgi_linear_clamp_sampler, b, 0), n);
                lit += e;
                total += e;
            }
            float3 ratio = saturate((lit + 1e-6) / (total + 1e-6));
            return float4(ratio, sceneDistance);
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
        ENDHLSL

        Pass { Name "March"     HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragMarch
            ENDHLSL }
        Pass { Name "Blur"      HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragBlur
            ENDHLSL }
        Pass { Name "Composite" Blend One One HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex FogVert
            #pragma fragment FragComposite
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
    }
}
