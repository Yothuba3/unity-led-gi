Shader "LedGi/Demo/Group Pattern"
{
    // An LED that makes its own moving image, for the panel group demo. The camera pass shows it; the LedGiImage pass
    // draws the same image for the light (see LedGiImagePass.hlsl in the package).
    Properties
    {
        [HDR] _ColorA ("Color A", Color) = (1, 0.2, 0.1, 1)
        [HDR] _ColorB ("Color B", Color) = (0.1, 0.3, 1, 1)
        _Speed ("Speed", Float) = 0.4
        _Phase ("Phase", Float) = 0
        [Enum(Sweep, 0, Breathe, 1, Blocks, 2)] _Kind ("Pattern", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _ColorA;
            float4 _ColorB;
            float _Speed;
            float _Phase;
            float _Kind;
        CBUFFER_END

        float3 Pattern(float2 uv)
        {
            float t = _Time.y * _Speed + _Phase;
            if (_Kind < 0.5) // a bar that sweeps across, changing color from pass to pass
            {
                float x = frac(t) * 1.6 - 0.3;
                float bar = saturate(1.0 - abs(uv.x - x) * 4.0);
                return lerp(_ColorA.rgb, _ColorB.rgb, fmod(floor(t), 2.0)) * (0.04 + bar * bar);
            }
            if (_Kind < 1.5) // the whole LED swells and dies away
            {
                float s = 0.5 - 0.5 * cos(t * 6.2832);
                return lerp(_ColorB.rgb, _ColorA.rgb, uv.y) * (s * s);
            }
            float2 cell = floor(uv * float2(6.0, 4.0)); // blocks that switch at random
            float n = frac(sin(dot(cell + floor(t * 3.0) * 7.31, float2(12.9898, 78.233))) * 43758.5453);
            return n > 0.72 ? _ColorA.rgb : n > 0.45 ? _ColorB.rgb * 0.5 : _ColorB.rgb * 0.01;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
            };

            Varyings Vert(float4 positionOS : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(positionOS.xyz);
                o.uv = uv;
                return o;
            }

            half4 Frag(Varyings input, bool front : SV_IsFrontFace) : SV_Target
            {
                return half4(front ? Pattern(input.uv) : float3(0.01, 0.01, 0.012), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "LedGiImage"
            Tags { "LightMode" = "LedGiImage" }
            Cull Off ZWrite Off ZTest Always

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex LedGiImageVertex
            #pragma fragment Frag
            #include "Packages/com.yothuba3.led-gi/Shaders/LedGiImagePass.hlsl"

            half4 Frag(LedGiImageVaryings input) : SV_Target
            {
                return LedGiImageOutput(Pattern(input.uv));
            }
            ENDHLSL
        }
    }
}
