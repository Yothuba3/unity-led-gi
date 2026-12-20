Shader "Hidden/LedGi/TracedVoxelize"
{
    // Counts, for every voxel, the pixels the surfaces cover in it. Every triangle is seen
    // along the axis it faces the most.
    SubShader
    {
        Pass
        {
            Cull Off
            ZTest Always
            ZWrite Off
            ColorMask 0

            HLSLPROGRAM
            #pragma target 5.0
            #pragma vertex Vert
            #pragma geometry Geom
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            RWTexture3D<uint> _Count : register(u1);
            float4 _VoxMin;   // xyz: corner of the box, w: size of a voxel
            float4 _VoxCount; // xyz: voxels along each axis
            float _Target;    // pixels along the target, 4 a voxel

            struct Varyings
            {
                float4 pos   : SV_POSITION;
                float3 world : TEXCOORD0; // in voxels
            };

            float3 Vert(float4 p : POSITION) : TEXCOORD0
            {
                return (TransformObjectToWorld(p.xyz) - _VoxMin.xyz) / _VoxMin.w;
            }

            [maxvertexcount(3)]
            void Geom(triangle float3 t[3] : TEXCOORD0, inout TriangleStream<Varyings> stream)
            {
                float3 n = abs(cross(t[1] - t[0], t[2] - t[0]));
                int axis = n.x > n.y && n.x > n.z ? 0 : n.y > n.z ? 1 : 2;
                for (int i = 0; i < 3; i++)
                {
                    Varyings o;
                    o.world = t[i];
                    float2 xy = axis == 0 ? t[i].zy : axis == 1 ? t[i].xz : t[i].xy;
                    o.pos = float4(xy * 4.0 / _Target * 2.0 - 1.0, 0.5, 1.0);
                    stream.Append(o);
                }
            }

            void Frag(Varyings i)
            {
                int3 v = (int3)floor(i.world);
                if (any(v < 0) || any(v >= (int3)_VoxCount.xyz))
                    discard;
                InterlockedAdd(_Count[v], 1);
            }
            ENDHLSL
        }
    }
}
