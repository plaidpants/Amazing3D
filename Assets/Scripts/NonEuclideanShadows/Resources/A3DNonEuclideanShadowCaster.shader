// Amazing3D: writes light-space linear depth into the channels given by _A3DCastMask.
// Drawn only by A3DNonEuclideanShadowPass via a CommandBuffer into an ARGBHalf target
// cleared to 1. BlendOp Min keeps the nearest occluder per channel, so a single pass
// over all casters builds all three depth maps at once, without a depth buffer.
Shader "Hidden/Amazing3D/NonEuclideanShadowCaster"
{
    Properties
    {
        _A3DCastMask ("Cast Mask (R=NS, G=EW, B=Shared-only)", Vector) = (1,1,1,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            ZTest Always
            ZWrite Off
            Cull Off
            BlendOp Min
            Blend One One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4x4 _A3DShadowCasterVP;   // GPU-adjusted light view-projection (render-into-texture)
            float4x4 _A3DWorldToShadow;    // row 2 = linear depth01, shared with receivers
            float4   _A3DCastMask;

            struct v2f
            {
                float4 pos   : SV_POSITION;
                float  depth : TEXCOORD0;
            };

            v2f vert(float4 vertex : POSITION)
            {
                v2f o;
                float4 wp = mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0));
                o.pos = mul(_A3DShadowCasterVP, wp);
                o.depth = dot(_A3DWorldToShadow[2], wp);
                return o;
            }

            float4 frag(v2f i) : SV_Target
            {
                float d = saturate(i.depth);
                return float4(lerp(float3(1, 1, 1), d.xxx, _A3DCastMask.rgb), 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
