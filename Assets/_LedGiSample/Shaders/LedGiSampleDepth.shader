Shader "Hidden/LedGiSample/Depth"
{
    // Writes the forward distance (m). Used for the shadow maps seen from the panels and for the camera depth of the fog.
    SubShader
    {
        HLSLINCLUDE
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

        Pass
        {
            // Pass 0: both faces, for the shadow maps seen from the panels.
            Name "Shadow"
            Cull Off ZWrite On ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }

        Pass
        {
            // Pass 1: front faces only, for the depth seen from the camera. It must match what the camera shows:
            // with both faces, a camera behind a one-sided wall would get the wall's distance instead of the scene's.
            Name "Camera"
            Cull Back ZWrite On ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            ENDHLSL
        }
    }
}
