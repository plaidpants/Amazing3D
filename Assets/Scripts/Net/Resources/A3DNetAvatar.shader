// Multiplayer avatars (2026-12): solid bright colour with soft fixed shading so the shape reads.
// Bends with curved space like the maze, and takes a stencil test so an avatar inside one tunnel
// of a non-Euclidean bridge cell shows only where that tunnel is visible (A3DNetPlayer sets it).
Shader "Amazing3D/NetAvatar"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _StencilRef ("Stencil Ref", Int) = 0
        _StencilComp ("Stencil Comparison", Int) = 8
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        LOD 100
        Cull Back
        ZWrite On

        Stencil
        {
            Ref [_StencilRef]
            Comp [_StencilComp]
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "Assets/Scripts/CurvedSpace/A3DWorldCurve.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 n : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                v.vertex.xyz = A3D_CurveObjectVertex(v.vertex.xyz, 1.0);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.n = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float3 n = normalize(i.n);
                float lit = 0.62 + 0.38 * saturate(dot(n, normalize(float3(0.35, 0.85, 0.4))));
                return fixed4(_Color.rgb * lit, 1.0);
            }
            ENDCG
        }
    }
}
