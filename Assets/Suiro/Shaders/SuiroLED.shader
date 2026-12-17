Shader "Suiro/LED"
{
    Properties
    {
        [MainTexture] _BaseMap ("Media", 2D) = "white" {}
        [HDR] _EmissionColor ("Emission tint", Color) = (1,1,1,1)
        _Gain ("Linear gain", Float) = 1
        // 0 Steady, 1 Tide, 2 Blossom, 3 Cascade, 4 Horizon,
        // 5 Pond, 6 Medusa, 7 Maple, 8 Sun, 9 Orbit.
        [IntRange] _Mode ("Motion", Range(0,9)) = 0
        _Scroll ("Scroll (UV per second)", Vector) = (0,0,0,0)
        _Pitch ("Pixel pitch (m, 0 disables dots)", Float) = 0.0039
        _Cabinet ("Cabinet (width, height, joint in metres)", Vector) = (0.5,0.5,0.0008,0)
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Source blend", Float) = 1
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Destination blend", Float) = 0
        [Enum(Off,0,On,1)] _ZWrite ("Depth write", Float) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseMap_TexelSize;
            float4 _EmissionColor;
            float4 _Scroll;
            float4 _Cabinet;
            float _Gain;
            float _Mode;
            float _Pitch;
            float _DstBlend;
        CBUFFER_END

        float4 _SuiroPlayback;
        float _SuiroTimeOffset;

        // Show (SuiroShow.cs): recolors and dims the artwork over time. Off while no SuiroShow runs.
        float4 _SuiroShowMix;     // share of each effect. x: color, y: wave, z: pulse, w: clock (s)
        float4 _SuiroShowMap;     // per surface. xy: canvas -> place along the exhibit, z: offset
        float4 _SuiroShowKind;    // per surface. x: 0 not part of the show, 1 linear, 2 rings around the middle of the canvas

        float3 ShowHue(float h)
        {
            float3 c = saturate(abs(frac(h + float3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0) - 1.0);
            return lerp(1.0, c, 0.88);
        }

        float3 SuiroShow(float2 canvas, float3 media)
        {
            float3 mix = _SuiroShowMix.xyz;
            float total = mix.x + mix.y + mix.z;
            if (_SuiroShowKind.x < 0.5 || total < 1e-4) return media;
            float clock = _SuiroShowMix.w;
            float s = dot(canvas, _SuiroShowMap.xy) + _SuiroShowMap.z;
            if (_SuiroShowKind.x > 1.5) s = 2.0 * length(canvas - 0.5);
            // The artwork keeps its drawing, the light takes the color of the show.
            float light = dot(media, float3(0.35, 0.45, 0.20)) * 1.5;

            float3 color = light * ShowHue(s * 0.6 - clock * 0.14);

            // A crest with a long tail, every time in another color.
            float travel = s - clock * 0.22;
            float p = frac(travel);
            float crest = p * p * p * (1.0 - smoothstep(0.93, 1.0, p));
            float3 wave = light * ShowHue(floor(travel) * 0.381966) * (0.02 + 2.4 * crest);

            // One soft beat every 1.5 s.
            float beat = clock / 1.5;
            float f = frac(beat);
            float envelope = smoothstep(0.0, 0.10, f) * exp(-3.2 * f);
            float3 pulse = light * ShowHue(floor(beat) * 0.381966 + s * 0.22) * (0.04 + 2.2 * envelope);

            return media * saturate(1.0 - total) + color * mix.x + wave * mix.y + pulse * mix.z;
        }

        // Shared by the mesh pass and the optional full media canvas pass.
        // Coordinates are the artwork UVs before tiling and offset.
        float3 MediaFrame(float2 canvas)
        {
            if (_SuiroPlayback.x > 0.5) return 0.0;
            float t = lerp(_Time.y - _SuiroTimeOffset, _SuiroPlayback.w, _SuiroPlayback.z);
            float2 uv = canvas * _BaseMap_ST.xy + _BaseMap_ST.zw;
            float brightness = 1.0;
            float highlights = 0.0;
            float2 scroll = frac(_Scroll.xy * t);
            if (_Mode > 0.5 && _Mode < 1.5)
            {
                float2 edge = saturate(uv * (1.0 - uv) * 8.0);
                float a = uv.x * 19.0 - t * 0.92 + 2.1 * uv.y;
                float b = uv.x * 7.0 + 3.0 * uv.y + t * 0.56;
                uv += edge * float2(0.005 * sin(b), 0.021 * sin(a) + 0.032 * cos(b));
                brightness += 0.085 * sin(a + 5.0 * uv.y);
            }
            else if (_Mode >= 1.5 && _Mode < 2.5)
            {
                // Both axis phases line up across the trunk/crown join and around the seam.
                float p = 6.2831853 * uv.x;
                float q = 6.2831853 * uv.y;
                float wave = sin(2.0 * q - 1.13 * t + 1.75 * sin(3.0 * p + 0.21 * t));
                brightness += 0.075 * wave + 0.045 * sin(17.0 * p + q + 1.7 * t);
            }
            else if (_Mode >= 2.5 && _Mode < 3.5)
            {
                // Source repeats in both directions. Positive V speed moves the image down.
                float p = 6.2831853 * uv.x;
                float q = 6.2831853 * uv.y;
                uv.x += 0.0018 * sin(2.0 * q + t * 2.1 + 3.0 * p);
                uv.y += 0.008 * sin(5.0 * p + 0.51 * t);
                brightness += 0.055 * sin(11.0 * p + 2.0 * q + t * 2.3);
            }
            else if (_Mode >= 3.5 && _Mode < 4.5)
            {
                brightness += 0.026 * sin(uv.x * 11.0 - 0.39 * t + 1.9 * uv.y);
            }
            else if (_Mode >= 4.5 && _Mode < 5.5)
            {
                // The koi pool is a disc inscribed in the canvas. Keep the stone rim still.
                scroll = 0.0;
                float2 d = uv - 0.5;
                float r = length(d);
                float water = 1.0 - smoothstep(0.415, 0.498, r);
                float a = 63.0 * r - 1.7 * t + 0.64 * sin(18.0 * d.x + t * 0.8);
                float b = 94.0 * length(d - float2(0.16, -0.13)) - 2.2 * t;
                float c = 47.0 * d.y + 31.0 * d.x + 1.2 * t;
                uv += water * (0.0023 * sin(a) * d / max(r, 0.036)
                             + 0.0011 * float2(cos(b + c), sin(b - c)));
                float crest = sin(a + sin(b)) + 0.58 * cos(b + sin(c));
                float resolved = 1.0 - smoothstep(0.002, 0.009, max(fwidth(d.x), fwidth(d.y)));
                float caustic = 1.0 - smoothstep(0.025, 0.31, abs(crest));
                brightness += water * (0.036 * cos(a) + resolved * 0.14 * (caustic - 0.14));
            }
            else if (_Mode >= 5.5 && _Mode < 6.5)
            {
                // Three independent 1:2 jellyfish panels, side by side in one atlas.
                // Different phases, with most lateral movement below the bell.
                scroll = 0.0;
                float2 atlas = saturate(uv) * float2(3.0, 1.0);
                float strip = min(floor(atlas.x), 2.0);
                float2 st = float2(atlas.x - strip, atlas.y);
                float phase = (0.57 + strip * 0.065) * t + strip * 2.0943951;
                float2 edge = smoothstep(0.0, 0.09, min(st, 1.0 - st));
                float veil = 1.0 - smoothstep(0.15, 0.74, st.y);
                float wave = sin(13.0 * st.y - 2.3 * phase + 0.6 * sin(phase));
                st.x += edge.x * (0.002 * sin(phase) + 0.009 * veil * wave);
                st.y += edge.y * (0.016 * sin(phase) + 0.003 * sin(2.0 * phase + st.y * 5.0));
                // Reserve at least half a texel per side, increasing for filtered minification.
                float2 texel = abs(_BaseMap_TexelSize.xy) * float2(3.0, 1.0);
                float2 inset = min(0.045, max(0.5 * texel, 1.25 * fwidth(atlas)));
                st = clamp(st, inset, 1.0 - inset);
                uv = float2((strip + st.x) / 3.0, st.y);
                brightness += 0.052 * cos(2.0 * phase - 1.3 * st.y);
            }
            else if (_Mode >= 6.5 && _Mode < 7.5)
            {
                // Integer angular harmonics keep both ends of the autumn panorama continuous.
                scroll.y = 0.0;
                float p = 6.2831853 * (uv.x + scroll.x);
                float q = 7.0 * uv.y;
                highlights = 0.12 * sin(5.0 * p + 0.64 * t + sin(q))
                           + 0.07 * sin(13.0 * p - 1.07 * t - 2.0 * q);
            }
            else if (_Mode >= 7.5 && _Mode < 8.5)
            {
                // Keep the orb fixed, including at the poles.
                scroll = 0.0;
                brightness += 0.037 * sin(0.56 * t);
            }
            else if (_Mode >= 8.5)
            {
                scroll.y = 0.0;
                float p = 6.2831853 * (uv.x + scroll.x);
                highlights = 0.075 * sin(3.0 * p - 0.67 * t + 2.0 * uv.y);
            }
            uv += scroll;
            float3 media = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
            brightness += highlights * saturate(dot(media, float3(1.0, 0.64, 0.24)));
            return SuiroShow(canvas, media * _EmissionColor.rgb * max(0.0, _Gain) * brightness);
        }
        ENDHLSL

        Pass
        {
            Name "Display"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Blend [_SrcBlend] [_DstBlend]
            Cull [_Cull] ZWrite [_ZWrite] ZTest LEqual

            HLSLPROGRAM
            #pragma vertex DisplayVert
            #pragma fragment DisplayFrag
            #pragma target 3.5
            #pragma multi_compile_instancing

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 metres : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 metres : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            Varyings DisplayVert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.uv = v.uv;
                o.metres = v.metres;
                return o;
            }
            float PanelMask(float2 metres)
            {
                // Differentiate the continuous metric surface, never the repeating mask.
                float2 footprint = max(fwidth(metres), 1e-7);
                float dotGain = 1.0;
                if (_Pitch > 0.0)
                {
                    float pitch = max(_Pitch, 1e-6);
                    float pixel = max(footprint.x, footprint.y) / pitch;
                    float r = length(frac(metres / pitch) - 0.5);
                    const float radius = 0.37;
                    float w = clamp(pixel, 0.001, 0.26);
                    float lens = saturate((radius - r) / w + 0.5);
                    // Mean of a circular aperture with a linear edge of width w.
                    float duty = 3.14159265 * (radius * radius + w * w / 12.0);
                    float resolved = 1.0 - smoothstep(0.18, 0.58, pixel);
                    dotGain += resolved * 0.94 * (lens / duty - 1.0);
                }
                float2 period = max(_Cabinet.xy, 1e-6);
                float2 dist = abs(frac(metres / period + 0.5) - 0.5) * period;
                float halfGap = 0.5 * max(0.0, _Cabinet.z);
                // Box-filter each narrow joint, including at grazing incidence.
                float2 coverage = saturate((halfGap - dist) / footprint + 0.5)
                                - saturate((-halfGap - dist) / footprint + 0.5);
                coverage *= step(1e-6, _Cabinet.xy) * (1.0 - smoothstep(0.2, 0.6, footprint / period));
                return lerp(dotGain * (1.0 - 0.72 * max(coverage.x, coverage.y)), 1.0, _SuiroPlayback.y);
            }
            float4 DisplayFrag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                // Additive displays contribute light without adding to destination alpha.
                float alpha = _DstBlend == 1.0 ? 0.0 : 1.0;
                return float4(MediaFrame(i.uv) * PanelMask(i.metres), alpha);
            }
            ENDHLSL
        }

        // Only drawn on request by SuiroDisplay.BlitFrame. Never selected by URP.
        Pass
        {
            Name "MediaCanvas"
            Tags { "LightMode"="SuiroMediaCanvas" }
            Cull Off ZWrite Off ZTest Always

            HLSLPROGRAM
            #pragma vertex CanvasVert
            #pragma fragment CanvasFrag
            #pragma target 3.5
            struct CanvasVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };
            CanvasVaryings CanvasVert(float4 positionOS : POSITION, float2 uv : TEXCOORD0)
            {
                CanvasVaryings o;
                o.positionCS = TransformObjectToHClip(positionOS.xyz);
                o.uv = uv;
                return o;
            }
            float4 CanvasFrag(CanvasVaryings i) : SV_Target
            {
                return float4(MediaFrame(i.uv), 1.0);
            }
            ENDHLSL
        }

        // The image LED Panel GI takes the light from (LedGiPanelGroup). Never selected by URP.
        Pass
        {
            Name "LedGiImage"
            Tags { "LightMode"="LedGiImage" }
            Cull Off ZWrite Off ZTest Always

            HLSLPROGRAM
            #pragma vertex LedGiImageVertex
            #pragma fragment ImageFrag
            #pragma target 4.5
            #include "Packages/com.yothuba3.led-gi/Shaders/LedGiImagePass.hlsl"
            half4 ImageFrag(LedGiImageVaryings i) : SV_Target
            {
                return LedGiImageOutput(MediaFrame(i.uv));
            }
            ENDHLSL
        }
    }
    FallBack Off
}
