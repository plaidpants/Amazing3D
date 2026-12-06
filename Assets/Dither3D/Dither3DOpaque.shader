/*
 * Copyright (c) 2025 Rune Skovbo Johansen
 *
 * This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at https://mozilla.org/MPL/2.0/.
 */

Shader "Dither 3D/Opaque"
{
    Properties
    {
        _StencilRef("Stencil Ref", Int) = 0
        _StencilComp("Stencil Comparison", Int) = 8
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _EmissionMap ("Emission", 2D) = "white" {}
        _EmissionColor ("Emission Color", Color) = (0,0,0,0)
        _Glossiness ("Smoothness", Range(0,1)) = 0.5
        _Metallic ("Metallic", Range(0,1)) = 0.0

        [Header(Dither Input Brightness)]
        _InputExposure ("Exposure", Range(0,5)) = 1
        _InputOffset ("Offset", Range(-1,1)) = 0

        [Header(Dither Settings)]
        [DitherPatternProperty] _DitherMode ("Pattern", Int) = 3
        [HideInInspector] _DitherTex ("Dither 3D Texture", 3D) = "" {}
        [HideInInspector] _DitherRampTex ("Dither Ramp Texture", 2D) = "white" {}
        _Scale ("Dot Scale", Range(2,10)) = 5.0
        _SizeVariability ("Dot Size Variability", Range(0,1)) = 0
        _Contrast ("Dot Contrast", Range(0,2)) = 1
        _StretchSmoothness ("Stretch Smoothness", Range(0,2)) = 1

        [Header(Amazing3D NonEuclidean Shadows)]
        // One-hot: (1,0,0) NS tunnel interior, (0,1,0) EW tunnel interior, (0,0,1) everything else.
        _A3DShadowChannel ("Shadow Channel", Vector) = (0,0,1,0)

        [Header(Amazing3D Curved Space)]
        // 1 = bent by the curved-space warp when it is on (see A3DWorldCurve.cginc), 0 = always flat.
        _A3DCurveAmount ("Curve Amount", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 200

        Stencil
        {
            Ref[_StencilRef]
            Comp[_StencilComp]
        }

        CGPROGRAM
        #pragma surface surf StandardA3D vertex:vert finalcolor:mycolor

        #pragma target 3.5
        #pragma multi_compile_fog
        #pragma multi_compile __ DITHERCOL_GRAYSCALE DITHERCOL_RGB DITHERCOL_CMYK
        #pragma multi_compile __ INVERSE_DOTS
        #pragma multi_compile __ RADIAL_COMPENSATION
        #pragma multi_compile __ QUANTIZE_LAYERS
        #pragma multi_compile __ DEBUG_FRACTAL

        #include "Dither3DInclude.cginc"
        #include "UnityPBSLighting.cginc"
        #include "Assets/Scripts/NonEuclideanShadows/A3DNonEuclideanShadows.cginc"
        #include "Assets/Scripts/CurvedSpace/A3DWorldCurve.cginc"

        // Standard's output plus the vertex's flat (un-curved) world position, so the custom
        // shadow map is looked up where the surface really is in the flat maze.
        struct SurfaceOutputA3D
        {
            fixed3 Albedo;
            float3 Normal;
            half3 Emission;
            half Metallic;
            half Smoothness;
            half Occlusion;
            fixed Alpha;
            float3 FlatWorldPos;
        };

        inline SurfaceOutputStandard A3D_ToStandard(SurfaceOutputA3D s)
        {
            SurfaceOutputStandard o;
            o.Albedo = s.Albedo;
            o.Normal = s.Normal;
            o.Emission = s.Emission;
            o.Metallic = s.Metallic;
            o.Smoothness = s.Smoothness;
            o.Occlusion = s.Occlusion;
            o.Alpha = s.Alpha;
            return o;
        }

        // Amazing3D: Standard lighting, but the main directional light (ForwardBase only)
        // is attenuated by our custom non-Euclidean shadow map instead of Unity's.
        // Curved space: lighting uses flat-space normals, so the sun stays fixed in the flat maze.
        inline half4 LightingStandardA3D(SurfaceOutputA3D s, float3 viewDir, UnityGI gi)
        {
            return LightingStandard(A3D_ToStandard(s), viewDir, gi);
        }

        inline void LightingStandardA3D_GI(SurfaceOutputA3D s, UnityGIInput data, inout UnityGI gi)
        {
            LightingStandard_GI(A3D_ToStandard(s), data, gi);
            half a3dShadow = A3D_SampleShadow(s.FlatWorldPos, s.Normal);
            gi.light.color *= a3dShadow;
            // Bright sky ambient alone can saturate the 1-bit dither, hiding the shadow; optionally darken ambient too.
            gi.indirect.diffuse *= lerp(1.0, a3dShadow, _A3DShadowParams2.x);
        }

        sampler2D _MainTex;
        sampler2D _BumpMap;
        sampler2D _EmissionMap;

        struct Input
        {
            float2 uv_MainTex;
            float2 uv_BumpMap;
            float2 uv_EmissionMap;
            float2 uv_DitherTex;
            float4 screenPos;
            float3 a3dFlatWorldPos;
            UNITY_FOG_COORDS(4)
        };

        half _Glossiness;
        half _Metallic;
        float _A3DCurveAmount;
        fixed4 _Color;
        fixed4 _EmissionColor;

        void vert(inout appdata_full v, out Input o) {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.a3dFlatWorldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
            v.vertex.xyz = A3D_CurveObjectVertex(v.vertex.xyz, _A3DCurveAmount);
            float4 clipPos = UnityObjectToClipPos(v.vertex);
            UNITY_TRANSFER_FOG(o, clipPos);
        }

        void surf (Input IN, inout SurfaceOutputA3D o)
        {
            fixed4 c = tex2D (_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Normal = UnpackNormal (tex2D (_BumpMap, IN.uv_BumpMap));
            o.Emission = tex2D (_EmissionMap, IN.uv_EmissionMap) * _EmissionColor;

            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = c.a;
            o.Occlusion = 1.0;
            o.FlatWorldPos = IN.a3dFlatWorldPos;
        }

        void mycolor (Input IN, SurfaceOutputA3D o, inout fixed4 color)
        {
            UNITY_APPLY_FOG(IN.fogCoord, color);
            color = GetDither3DColor(IN.uv_DitherTex, IN.screenPos, color);
        }
        ENDCG
    }
    FallBack "Diffuse"
}