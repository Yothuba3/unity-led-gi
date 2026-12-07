Shader "Hidden/LedGiSample/Depth"
{
    // Writes the forward distance (m). Used for the shadow maps seen from the panels and for the camera depth of the fog.
    SubShader
    {
        Pass
        {
            Cull Off ZWrite On ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float distance    : TEXCOORD0;
            };

            Varyings Vert(float4 positionOS : POSITION)
            {
                Varyings o;
                float3 positionWS = TransformObjectToWorld(positionOS.xyz);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.distance = -TransformWorldToView(positionWS).z;
                return o;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                return float4(i.distance, 0.0, 0.0, 1.0);
            }
            ENDHLSL
        }
    }
}
