#ifndef LEDGI_IMAGE_PASS_INCLUDED
#define LEDGI_IMAGE_PASS_INCLUDED

// For a shader that makes the image of a LED itself (an animated pattern, say) and is used in a Led Gi Panel Group.
// The group cannot read such an image from a texture, so the shader draws it on request, in a pass named "LedGiImage":
//
//     Pass
//     {
//         Name "LedGiImage"
//         Tags { "LightMode" = "LedGiImage" } // not drawn by the cameras
//         Cull Off ZWrite Off ZTest Always
//         HLSLPROGRAM
//         #pragma target 4.5
//         #pragma vertex LedGiImageVertex
//         #pragma fragment Frag
//         #include "Packages/com.yothuba3.led-gi/Shaders/LedGiImagePass.hlsl"
//         half4 Frag(LedGiImageVaryings input) : SV_Target
//         {
//             return LedGiImageOutput(MyColor(input.uv)); // the same color the LED shows at the UVs of its mesh
//         }
//         ENDHLSL
//     }
//
// Include URP's Core.hlsl first.

float4 _LedGiImageCell;      // where the LED's tiles are in the image of the panel (xy: corner, zw: size, 0 to 1)
float4 _LedGiImageUv;        // the part of UV space that fills them (xy: corner, zw: size)
float _LedGiImageBrightness;

struct LedGiImageVaryings
{
    float4 positionCS : SV_POSITION;
    float2 uv         : TEXCOORD0; // as on the mesh
};

LedGiImageVaryings LedGiImageVertex(uint id : SV_VertexID)
{
    const float2 corners[6] = { float2(0, 0), float2(0, 1), float2(1, 1), float2(0, 0), float2(1, 1), float2(1, 0) };
    float2 p = corners[id % 6];
    LedGiImageVaryings o;
    o.uv = _LedGiImageUv.xy + p * _LedGiImageUv.zw;
    float2 place = _LedGiImageCell.xy + p * _LedGiImageCell.zw;
    o.positionCS = float4(place * 2.0 - 1.0, 0.5, 1.0);
    #if UNITY_UV_STARTS_AT_TOP
    o.positionCS.y = -o.positionCS.y;
    #endif
    return o;
}

half4 LedGiImageOutput(float3 color)
{
    return half4(max(color, 0.0) * _LedGiImageBrightness, 1.0);
}

#endif
