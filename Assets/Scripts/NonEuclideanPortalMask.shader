Shader "Custom/NonEuclideanPortalMask"
{
    Properties
    {
        _StencilRef("Stencil Ref ID", Int) = 1
        _A3DCurveAmount("Curve Amount", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry+5" }
        ColorMask 0
        ZWrite Off
        ZTest LEqual
        Cull Back

        Stencil
        {
            Ref[_StencilRef]
            Comp Always
            Pass Replace
        }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "Assets/Scripts/CurvedSpace/A3DWorldCurve.cginc"

            float _A3DCurveAmount;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Curved space: portals bend exactly like the tunnel walls they gate.
                v.vertex.xyz = A3D_CurveObjectVertex(v.vertex.xyz, _A3DCurveAmount);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return fixed4(0, 0, 0, 0);
            }
            ENDCG
        }
    }
}