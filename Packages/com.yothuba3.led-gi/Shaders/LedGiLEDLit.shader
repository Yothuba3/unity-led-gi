Shader "LedGi/LEDLit"
{
    // A lit surface for scenes with LED Panel GI, with the maps of URP Lit (metallic workflow): shaded by the LED light
    // and by the regular URP lights with their shadows. The property names are those of URP Lit, so a material can be
    // switched over and keeps its textures.
    // From Unity 6.7 (URP 17.7) it also takes part in the screen space reflections of URP: its smoothness goes into the
    // depth normals prepass, and where a reflection was found it stands in for the LED light's own (blurry) reflection.
    // It works together with Surface Cache GI and screen space ambient occlusion as well.
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Alpha Clipping", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Render Face (Cull)", Float) = 2

        [Header(Surface)]
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.5
        [NoScaleOffset] _MetallicGlossMap ("Metallic (R) Smoothness (A), times the two above", 2D) = "white" {}
        [NoScaleOffset] [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Scale", Float) = 1
        [NoScaleOffset] _OcclusionMap ("Occlusion (G)", 2D) = "white" {}
        _OcclusionStrength ("Occlusion Strength", Range(0, 1)) = 1

        [Header(Emission)]
        [HDR] _EmissionColor ("Emission Color", Color) = (0, 0, 0, 1)
        [NoScaleOffset] _EmissionMap ("Emission Map", 2D) = "white" {}

        [Header(Light)]
        [ToggleOff(_SCREENSPACEREFLECTIONS_OFF)] _ScreenSpaceReflections ("Screen Space Reflections (Unity 6.7)", Float) = 1
        _Ambient ("Ambient", Range(0, 0.2)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        // Every map with its own sampler: a pass that does not read the base map has no sampler of it either.
        TEXTURE2D(_BaseMap);          SAMPLER(sampler_BaseMap);
        TEXTURE2D(_MetallicGlossMap); SAMPLER(sampler_MetallicGlossMap);
        TEXTURE2D(_BumpMap);          SAMPLER(sampler_BumpMap);
        TEXTURE2D(_OcclusionMap);     SAMPLER(sampler_OcclusionMap);
        TEXTURE2D(_EmissionMap);      SAMPLER(sampler_EmissionMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float4 _EmissionColor;
            float _Cutoff;
            float _Metallic;
            float _Smoothness;
            float _BumpScale;
            float _OcclusionStrength;
            float _Ambient;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float4 tangentOS  : TANGENT;
            float2 uv         : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS   : TEXCOORD1;
            float4 tangentWS  : TEXCOORD2; // w: sign of the bitangent
            float2 uv         : TEXCOORD3;
            float fogFactor   : TEXCOORD4;
            UNITY_VERTEX_INPUT_INSTANCE_ID
            UNITY_VERTEX_OUTPUT_STEREO
        };

        Varyings Vert(Attributes input)
        {
            Varyings o = (Varyings)0;
            UNITY_SETUP_INSTANCE_ID(input);
            UNITY_TRANSFER_INSTANCE_ID(input, o);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
            VertexNormalInputs normals = GetVertexNormalInputs(input.normalOS, input.tangentOS);
            o.positionCS = pos.positionCS;
            o.positionWS = pos.positionWS;
            o.normalWS = normals.normalWS;
            o.tangentWS = float4(normals.tangentWS, input.tangentOS.w * GetOddNegativeScale());
            o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            o.fogFactor = ComputeFogFactor(pos.positionCS.z);
            return o;
        }

        // Base color and alpha; clips where alpha clipping asks for it.
        float4 LedLitBase(float2 uv)
        {
            float4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
            #if defined(_ALPHATEST_ON)
            clip(base.a - _Cutoff);
            #endif
            return base;
        }

        // x: metallic, y: smoothness.
        float2 LedLitMetallicSmoothness(float2 uv)
        {
            float4 map = SAMPLE_TEXTURE2D(_MetallicGlossMap, sampler_MetallicGlossMap, uv);
            return float2(map.r * _Metallic, map.a * _Smoothness);
        }

        float3 LedLitNormal(Varyings input)
        {
            float3 n = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
            float3 vertexN = normalize(input.normalWS);
            float3 tangent = input.tangentWS.xyz;
            float3 bitangent = cross(vertexN, tangent) * input.tangentWS.w;
            return normalize(n.x * tangent + n.y * bitangent + n.z * vertexN);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            // UniversalForwardOnly: drawn by the forward renderers, and after the deferred lighting by the deferred ones.
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SCREENSPACEREFLECTIONS_OFF
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            // Set by URP while Surface Cache GI / screen space reflections are on. Only read from Unity 6.7.
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "LedGiLighting.hlsl"

            // Older versions of Unity compile the shader without what follows, with the same picture as LedGi/Surface.
            #if UNITY_VERSION >= 60070000
            #if defined(_SCREEN_SPACE_IRRADIANCE)
            #define LEDGI_SURFACE_CACHE_GI 1
            #endif
            #if !defined(_SCREENSPACEREFLECTIONS_OFF)
            #define LEDGI_SCREEN_SPACE_REFLECTIONS 1
            #endif
            #endif

            // Regular URP lights with the URP Lit BRDF. No URP ambient or reflection probes: the LED light replaces them.
            float3 ShadeUrpLights(BRDFData brdf, Varyings input, float3 N, float3 V, float2 screenUV)
            {
                // The Forward+ light loop reads the position and the screen uv from a variable named inputData.
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.normalizedScreenSpaceUV = screenUV;

                half4 shadowMask = half4(1.0, 1.0, 1.0, 1.0);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS), input.positionWS, shadowMask);
                float3 color = LightingPhysicallyBased(brdf, mainLight, N, V);

                #if defined(_ADDITIONAL_LIGHTS)
                uint lightCount = GetAdditionalLightsCount();
                #if USE_CLUSTER_LIGHT_LOOP
                // Extra directional lights are not in the clusters.
                [loop] for (uint d = 0; d < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); d++)
                {
                    Light dirLight = GetAdditionalLight(d, input.positionWS, shadowMask);
                    color += LightingPhysicallyBased(brdf, dirLight, N, V);
                }
                #endif
                LIGHT_LOOP_BEGIN(lightCount)
                    Light light = GetAdditionalLight(lightIndex, input.positionWS, shadowMask);
                    color += LightingPhysicallyBased(brdf, light, N, V);
                LIGHT_LOOP_END
                #endif
                return color;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float4 base = LedLitBase(input.uv);
                float2 metallicSmoothness = LedLitMetallicSmoothness(input.uv);
                float metallic = metallicSmoothness.x, smoothness = metallicSmoothness.y;
                float3 N = LedLitNormal(input);
                float3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);

                // The light that does not come from one direction is dimmed in creases: by the map, and by the screen
                // space ambient occlusion of URP if it is on.
                float occlusion = lerp(1.0, SAMPLE_TEXTURE2D(_OcclusionMap, sampler_OcclusionMap, input.uv).g, _OcclusionStrength);
                #if defined(_SCREEN_SPACE_OCCLUSION)
                occlusion = min(occlusion, GetScreenSpaceAmbientOcclusion(screenUV).indirectAmbientOcclusion);
                #endif

                BRDFData brdf;
                half alpha = 1.0;
                InitializeBRDFData(base.rgb, metallic, 0.0, smoothness, alpha, brdf);

                // The LED light, with the environment BRDF of URP Lit (as LedGiShade).
                float perceptualRoughness = 1.0 - smoothness;
                float roughness = max(perceptualRoughness * perceptualRoughness, 0.002);
                float3 R = reflect(-V, N);
                LedGiLight led = LedGiSampleLight(input.positionWS, N, R, perceptualRoughness, (int)_LedGiParams.z);
                float3 reflected = led.specular;
                #if defined(LEDGI_SCREEN_SPACE_REFLECTIONS)
                // What the screen shows in the mirror direction, the LEDs themselves included: sharper than the LED
                // light's own reflection, which only knows the tiles. Where nothing was found that one stays.
                half4 ssr = GetScreenSpaceReflection(screenUV, input.positionWS, perceptualRoughness);
                reflected = lerp(reflected, ssr.rgb * GetInvPreExposureMultiplier(), saturate(ssr.a));
                #endif
                float reflectivity = lerp(0.04, 1.0, metallic);
                float grazing = saturate(smoothness + reflectivity);
                float fresnel = Pow4(1.0 - saturate(dot(N, V)));
                float3 specularBRDF = lerp(brdf.specular, grazing, fresnel) / (roughness * roughness + 1.0);
                float3 color = (brdf.diffuse * led.diffuse + specularBRDF * reflected) * occlusion;

                color += ShadeUrpLights(brdf, input, N, V, screenUV);
                #if defined(LEDGI_SURFACE_CACHE_GI)
                // Indirect diffuse light of Surface Cache GI, with the diffuse colour of URP Lit.
                color += brdf.diffuse * SampleScreenSpaceGI(input.positionCS.xy, GetInvPreExposureMultiplier()) * occlusion;
                #endif
                color += base.rgb * (_Ambient * occlusion);
                color += SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb * _EmissionColor.rgb;
                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            // Shadows of the URP lights. The LED shadows do not use this pass.
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            ShadowVaryings VertShadow(Attributes input)
            {
                ShadowVaryings o;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                float3 lightDirectionWS = _LightDirection;
                #endif
                o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS)));
                o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return o;
            }

            half4 FragShadow(ShadowVaryings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                LedLitBase(input.uv);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment FragDepth
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_instancing

            half4 FragDepth(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                LedLitBase(input.uv);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            // The normals other passes of URP read (ambient occlusion, the traced shadows of LED Panel GI). From Unity 6.7
            // also the smoothness, in alpha, while the screen space reflections ask for it: they trace their rays from it.
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment FragDepthNormals
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma shader_feature_local_fragment _SCREENSPACEREFLECTIONS_OFF
            #pragma multi_compile _ _WRITE_SMOOTHNESS
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing

            half4 FragDepthNormals(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                LedLitBase(input.uv);
                float3 N = LedLitNormal(input);
                #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = saturate(PackNormalOctQuadEncode(N) * 0.5 + 0.5);
                half4 result = half4(PackFloat2To888(oct), 0.0);
                #else
                half4 result = half4(N, 0.0);
                #endif
                #if defined(_WRITE_SMOOTHNESS) && !defined(_SCREENSPACEREFLECTIONS_OFF)
                result.a = LedLitMetallicSmoothness(input.uv).y;
                #endif
                return result;
            }
            ENDHLSL
        }

        Pass
        {
            // The colour Surface Cache GI (and the lightmapper) bounces light with, same as URP Lit, and the emission.
            // The LED light on this surface is not given to Surface Cache GI.
            Name "Meta"
            Tags { "LightMode" = "Meta" }
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertMeta
            #pragma fragment FragMeta
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MetaInput.hlsl"

            struct MetaVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            MetaVaryings VertMeta(float4 positionOS : POSITION, float2 uv0 : TEXCOORD0, float2 uv1 : TEXCOORD1, float2 uv2 : TEXCOORD2)
            {
                MetaVaryings o;
                o.positionCS = UnityMetaVertexPosition(positionOS.xyz, uv1, uv2);
                o.uv = TRANSFORM_TEX(uv0, _BaseMap);
                return o;
            }

            half4 FragMeta(MetaVaryings input) : SV_Target
            {
                float4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                float2 metallicSmoothness = LedLitMetallicSmoothness(input.uv);
                BRDFData brdf;
                half alpha = 1.0;
                InitializeBRDFData(base.rgb, metallicSmoothness.x, 0.0, metallicSmoothness.y, alpha, brdf);
                MetaInput m = (MetaInput)0;
                m.Albedo = brdf.diffuse + brdf.specular * brdf.roughness * 0.5;
                m.Emission = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb * _EmissionColor.rgb;
                return UnityMetaFragment(m);
            }
            ENDHLSL
        }
    }
}
