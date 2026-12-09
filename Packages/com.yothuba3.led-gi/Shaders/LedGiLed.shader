Shader "LedGi/Led"
{
    // The LED panel itself. Shows the image as it is on its front, and a plain dark colour on its back (a panel
    // gives light from its front only).
    Properties
    {
        _Gain ("Display Gain", Range(0, 4)) = 1
        _BackColor ("Back Color", Color) = (0.01, 0.01, 0.012, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _Gain;
            float4 _BackColor;
        CBUFFER_END

        // Set by the stage for each panel: the panel's own image, or the target the test pattern is drawn into.
        TEXTURE2D(_LedGiVideo);
        SamplerState ledgi_linear_clamp_sampler;
        float _LedGiVideoDim; // 1 - brightness of the panel (0 for the test pattern, which is dimmed where it is drawn)

        struct Attributes
        {
            float4 positionOS : POSITION;
            float2 uv         : TEXCOORD0;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv         : TEXCOORD0;
        };

        Varyings Vert(Attributes input)
        {
            Varyings o;
            o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
            o.uv = input.uv;
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            // UniversalForwardOnly: drawn by the forward renderers, and after the deferred lighting by the deferred ones.
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input, bool front : SV_IsFrontFace) : SV_Target
            {
                if (!front)
                    return half4(_BackColor.rgb, 1.0);
                float3 c = SAMPLE_TEXTURE2D(_LedGiVideo, ledgi_linear_clamp_sampler, input.uv).rgb;
                return half4(max(c, 0.0) * (_Gain * (1.0 - _LedGiVideoDim)), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            // Shadows of the URP lights: the panel blocks them like any other object. The LED shadows do not use this pass.
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            float4 VertShadow(float4 positionOS : POSITION, float3 normalOS : NORMAL) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(normalOS);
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
            Cull Off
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
    }
}
