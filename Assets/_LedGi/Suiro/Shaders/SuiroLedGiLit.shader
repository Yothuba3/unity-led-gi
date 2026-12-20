Shader "Suiro/LED GI Lit"
{
    // Receiver surface of the Suiro gallery: the maps of the URP Lit materials, lit by LED Panel GI only.
    Properties
    {
        [MainTexture] _BaseMap ("Base Map", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        [Normal] _BumpMap ("Normal Map", 2D) = "bump" {}
        _Metallic ("Metallic", Range(0, 1)) = 0
        _Smoothness ("Smoothness", Range(0, 1)) = 0.3
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float _Metallic;
            float _Smoothness;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float4 tangentOS  : TANGENT;
            float2 uv         : TEXCOORD0;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS   : TEXCOORD1;
            float4 tangentWS  : TEXCOORD2;
            float2 uv         : TEXCOORD3;
        };

        Varyings Vert(Attributes input)
        {
            Varyings o;
            o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.normalWS = TransformObjectToWorldNormal(input.normalOS);
            o.tangentWS = float4(TransformObjectToWorldDir(input.tangentOS.xyz), input.tangentOS.w * GetOddNegativeScale());
            o.uv = TRANSFORM_TEX(input.uv, _BaseMap);
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.yothuba3.led-gi/Shaders/LedGiLighting.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            float _SuiroTracedLook; // how the shadows of the moving objects are shown (SuiroShadowControls): 0 as they are, 1 darker, 2 only the shadows

            float4 Frag(Varyings input) : SV_Target
            {
                float3 vertexN = normalize(input.normalWS);
                float3 bitangent = cross(vertexN, input.tangentWS.xyz) * input.tangentWS.w;
                float3 tangentN = UnpackNormal(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv));
                float3 N = normalize(tangentN.x * input.tangentWS.xyz + tangentN.y * bitangent + tangentN.z * vertexN);
                float3 V = normalize(GetWorldSpaceViewDir(input.positionWS));
                float3 baseColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb * _BaseColor.rgb;

                float3 light = LedGiShade(input.positionWS, N, V, baseColor, _Metallic, _Smoothness, (int)_LedGiParams.z);
                // LedGiShade has the shadows of the moving objects in it already (LedGiTracedShadows)
                float3 open = _SuiroTracedLook > 0.5 ? LedGiTracedOpen(input.positionWS) : 1.0;
                if (_SuiroTracedLook > 1.5)
                    return float4(pow(open, 1.5) * 0.6, 1.0);
                return float4(light * (_SuiroTracedLook > 0.5 ? pow(open, 1.5) : 1.0), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings input) : SV_Target { return input.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings input) : SV_Target { return float4(normalize(input.normalWS), 0.0); }
            ENDHLSL
        }
    }
}
