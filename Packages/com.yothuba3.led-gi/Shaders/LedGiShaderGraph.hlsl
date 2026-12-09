#ifndef LEDGI_SHADER_GRAPH_INCLUDED
#define LEDGI_SHADER_GRAPH_INCLUDED

// The LED light for Shader Graph (URP), as functions for the Custom Function node (Type: File, this file).
// The sub graphs next to this file (LED Panel GI Lit, LED Panel GI Light) wrap them, and are the easy way to use them.
//
//   LedGiLit    Name: LedGiLit
//               In:  PositionWS (Vector3, Position node, Absolute World), NormalWS (Vector3), ViewDirWS (Vector3,
//                    View Direction node, World), BaseColor (Vector3), Metallic (Float), Smoothness (Float)
//               Out: Color (Vector3)   the LED light on a surface with the BRDF of URP Lit. Connect it to Emission.
//
//   LedGiLight  Name: LedGiLight
//               In:  PositionWS, NormalWS, ViewDirWS, Smoothness
//               Out: Diffuse (Vector3), Specular (Vector3)   the light alone, for a lighting model of your own:
//                    color = albedo * Diffuse + specular color * Specular.
//
// The graph's previews show no LED light: there is no stage in them.

#if !defined(SHADERGRAPH_PREVIEW)
#include "Packages/com.yothuba3.led-gi/Shaders/LedGiLighting.hlsl"
#endif

void LedGiLit_float(float3 PositionWS, float3 NormalWS, float3 ViewDirWS, float3 BaseColor, float Metallic, float Smoothness, out float3 Color)
{
#if defined(SHADERGRAPH_PREVIEW)
    Color = 0.0;
#else
    Color = LedGiShade(PositionWS, normalize(NormalWS), normalize(ViewDirWS), BaseColor, Metallic, Smoothness, (int)_LedGiParams.z);
#endif
}

void LedGiLit_half(half3 PositionWS, half3 NormalWS, half3 ViewDirWS, half3 BaseColor, half Metallic, half Smoothness, out half3 Color)
{
    float3 color;
    LedGiLit_float(PositionWS, NormalWS, ViewDirWS, BaseColor, Metallic, Smoothness, color);
    Color = color;
}

void LedGiLight_float(float3 PositionWS, float3 NormalWS, float3 ViewDirWS, float Smoothness, out float3 Diffuse, out float3 Specular)
{
#if defined(SHADERGRAPH_PREVIEW)
    Diffuse = 0.0;
    Specular = 0.0;
#else
    float3 N = normalize(NormalWS);
    float3 R = reflect(-normalize(ViewDirWS), N);
    LedGiLight l = LedGiSampleLight(PositionWS, N, R, 1.0 - Smoothness, (int)_LedGiParams.z);
    Diffuse = l.diffuse;
    Specular = l.specular;
#endif
}

void LedGiLight_half(half3 PositionWS, half3 NormalWS, half3 ViewDirWS, half Smoothness, out half3 Diffuse, out half3 Specular)
{
    float3 diffuse, specular;
    LedGiLight_float(PositionWS, NormalWS, ViewDirWS, Smoothness, diffuse, specular);
    Diffuse = diffuse;
    Specular = specular;
}

#endif
