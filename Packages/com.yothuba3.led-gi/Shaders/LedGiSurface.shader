Shader "LedGi/Surface"
{
    // Receiver surface of the LED panel GI sample. Shaded by the LED light, plus the regular URP lights
    // (main light and additional lights such as point and spot lights, with their shadows).
    // From Unity 6.7 (URP 17.7) it also works together with Surface Cache GI: the LED light still comes from
    // LED Panel GI, and Surface Cache GI adds the bounced light of the other lights.
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.5, 0.5, 0.5, 1)
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.3
        _Ambient ("Ambient", Range(0, 0.2)) = 0.004
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float _Metallic;
            float _Smoothness;
            float _Ambient;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS   : TEXCOORD1;
        };

        Varyings Vert(Attributes input)
        {
            Varyings o;
            VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
            o.positionCS = pos.positionCS;
            o.positionWS = pos.positionWS;
            o.normalWS = TransformObjectToWorldNormal(input.normalOS);
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            // UniversalForwardOnly: drawn by the forward renderers, and after the deferred lighting by the deferred ones.
            Tags { "LightMode" = "UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            // Set by URP while Surface Cache GI is on. Only read from Unity 6.7 (see LEDGI_SURFACE_CACHE_GI).
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "LedGiLighting.hlsl"

            // Surface Cache GI is read from Unity 6.7 (URP 17.7) on. Older versions compile the shader as before.
            #if defined(_SCREEN_SPACE_IRRADIANCE) && UNITY_VERSION >= 60070000
            #define LEDGI_SURFACE_CACHE_GI 1
            #endif

            // Regular URP lights with the URP Lit BRDF. No URP ambient or reflection probes: the LED light replaces them.
            float3 ShadeUrpLights(Varyings input, float3 N, float3 V)
            {
                // The Forward+ light loop reads the position and the screen uv from a variable named inputData.
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                BRDFData brdf;
                half alpha = 1.0;
                InitializeBRDFData(_BaseColor.rgb, _Metallic, 0.0, _Smoothness, alpha, brdf);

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
                float3 N = normalize(input.normalWS);
                float3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                float3 color = LedGiShade(input.positionWS, N, V, _BaseColor.rgb, _Metallic, _Smoothness,
                                          (int)_LedGiParams.z);
                color += ShadeUrpLights(input, N, V);
                #if defined(LEDGI_SURFACE_CACHE_GI)
                // Indirect diffuse light of Surface Cache GI, with the diffuse colour of URP Lit.
                BRDFData brdf;
                half alpha = 1.0;
                InitializeBRDFData(_BaseColor.rgb, _Metallic, 0.0, _Smoothness, alpha, brdf);
                color += brdf.diffuse * SampleScreenSpaceGI(input.positionCS.xy, GetInvPreExposureMultiplier());
                #endif
                color += _BaseColor.rgb * _Ambient;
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

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            float4 VertShadow(Attributes input) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                float3 lightDirectionWS = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                return ApplyShadowClamping(positionCS);
            }

            half4 FragShadow() : SV_Target
            {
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

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment FragDepth

            half4 FragDepth(Varyings input) : SV_Target
            {
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment FragDepthNormals

            half4 FragDepthNormals(Varyings input) : SV_Target
            {
                return half4(normalize(input.normalWS), 0.0);
            }
            ENDHLSL
        }

        Pass
        {
            // The colour Surface Cache GI (and the lightmapper) bounces light with, same as URP Lit. Surface Cache GI
            // leaves materials without this pass out of its ray tracing. No emission: the LED light on this surface
            // is not given to Surface Cache GI.
            Name "Meta"
            Tags { "LightMode" = "Meta" }
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertMeta
            #pragma fragment FragMeta
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MetaInput.hlsl"

            float4 VertMeta(float4 positionOS : POSITION, float2 uv1 : TEXCOORD1, float2 uv2 : TEXCOORD2) : SV_POSITION
            {
                return UnityMetaVertexPosition(positionOS.xyz, uv1, uv2);
            }

            half4 FragMeta() : SV_Target
            {
                BRDFData brdf;
                half alpha = 1.0;
                InitializeBRDFData(_BaseColor.rgb, _Metallic, 0.0, _Smoothness, alpha, brdf);
                MetaInput m = (MetaInput)0;
                m.Albedo = brdf.diffuse + brdf.specular * brdf.roughness * 0.5;
                m.Emission = 0.0;
                return UnityMetaFragment(m);
            }
            ENDHLSL
        }
    }
}
