// Amazing3D custom non-Euclidean directional shadows (receiver side).
//
// One light-view render fills _A3DShadowMap with three independent
// "nearest occluder depth" channels (see A3DNonEuclideanShadowPass.cs):
//   R = shared geometry + north-south tunnel interiors
//   G = shared geometry + east-west tunnel interiors
//   B = shared geometry only
// Each receiver material picks its channel with _A3DShadowChannel
// (one-hot: NS interiors (1,0,0), EW interiors (0,1,0), everything else (0,0,1)).

#ifndef A3D_NONEUCLIDEAN_SHADOWS_INCLUDED
#define A3D_NONEUCLIDEAN_SHADOWS_INCLUDED

// _float: Quest (GLES/Vulkan) otherwise samples this at low precision, which ruins the depth compare.
sampler2D_float _A3DShadowMap;
float4x4  _A3DWorldToShadow;   // rows: u, v, linear depth01 (all in [0,1])
float4    _A3DShadowParams;    // x = strength (0 = off), y = depth bias (depth01 units), z = normal offset (metres), w = edge fade width (uv units)
float4    _A3DShadowChannel;   // per material, one-hot channel selector
float4    _A3DShadowParams2;   // x = how much shadow also darkens ambient (0..1), y = debug: 1 = treat everything in the box as shadowed, z = edge filter (0 hard, 1 soft 2x2, 2 smooth 3x3), w = 1 / map size

// Per-maze-cell override for shared receivers, so ground just past a bridge doorway reads that
// doorway's tunnel channel: cells north/south of a bridge read NS (R), east/west read EW (G).
// Texel = one maze cell. .r = lower plane code, .g = upper plane code (0 = shared, 0.5 = NS, 1 = EW).
sampler2D_float _A3DCellChannelMap;
float4    _A3DCellMapST;       // u = x * ST.x + ST.z, v = z * ST.y + ST.w
float4    _A3DCellMapParams;   // x = enabled, y = world height splitting lower plane from upper plane

// Returns 1 = fully lit, lower = shadowed. Single tap: cheap enough for Quest.
inline half A3D_SampleShadow(float3 worldPos, float3 worldNormal)
{
    if (_A3DShadowParams.x <= 0.0)
        return 1.0;

    float3 p = worldPos + worldNormal * _A3DShadowParams.z;
    float3 sc = mul(_A3DWorldToShadow, float4(p, 1.0)).xyz;

    // Outside the shadow box: lit, with a soft fade near the border so the box edge never pops.
    float2 edge = min(sc.xy, 1.0 - sc.xy);
    float fade = saturate(min(edge.x, edge.y) / max(_A3DShadowParams.w, 1e-4));
    if (fade <= 0.0)
        return 1.0;

    float3 channel = _A3DShadowChannel.rgb;
    if (_A3DCellMapParams.x > 0.0 && channel.b > 0.5)
    {
        float2 cuv = p.xz * _A3DCellMapST.xy + _A3DCellMapST.zw;
        if (all(cuv >= 0.0) && all(cuv <= 1.0))
        {
            float2 codes = tex2Dlod(_A3DCellChannelMap, float4(cuv, 0, 0)).rg;
            float code = (worldPos.y > _A3DCellMapParams.y) ? codes.g : codes.r;
            if (code > 0.25)
                channel = (code > 0.75) ? float3(0, 1, 0) : float3(1, 0, 0);
        }
    }

    float d = sc.z - _A3DShadowParams.y;
    half lit;
    float texel = _A3DShadowParams2.w;
    if (_A3DShadowParams2.z > 1.5 && texel > 0.0)
    {
        // Smooth edges: 3x3 tent filter (two bilinear PCF taps per axis, folded into 9 compares).
        // Penumbra is 2 texels wide and smooth, which hides the texel staircase on diagonal edges.
        float2 st = sc.xy / texel - 0.5;   // texel-centre coordinates
        float2 c = floor(st + 0.5);        // nearest texel
        float2 u = st - c;                 // -0.5 .. 0.5
        float3 wx = float3(0.25 - 0.5 * u.x, 0.5, 0.25 + 0.5 * u.x);
        float3 wy = float3(0.25 - 0.5 * u.y, 0.5, 0.25 + 0.5 * u.y);
        half sum = 0.0;
        [unroll] for (int j = -1; j <= 1; j++)
        {
            [unroll] for (int i = -1; i <= 1; i++)
            {
                float2 uv = (c + float2(i, j) + 0.5) * texel;
                half s = d <= dot(tex2Dlod(_A3DShadowMap, float4(uv, 0, 0)).rgb, channel) ? 1.0 : 0.0;
                sum += s * wx[i + 1] * wy[j + 1];
            }
        }
        lit = sum;
    }
    else if (_A3DShadowParams2.z > 0.5 && texel > 0.0)
    {
        // Soft edges: 2x2 bilinear PCF. Compare the four nearest texels, then blend the results
        // by sub-texel position, so the shadow edge slides smoothly instead of stepping per texel.
        float2 st = sc.xy / texel - 0.5;
        float2 f = frac(st);
        float2 uv0 = (floor(st) + 0.5) * texel;
        half s00 = d <= dot(tex2Dlod(_A3DShadowMap, float4(uv0, 0, 0)).rgb, channel) ? 1.0 : 0.0;
        half s10 = d <= dot(tex2Dlod(_A3DShadowMap, float4(uv0 + float2(texel, 0), 0, 0)).rgb, channel) ? 1.0 : 0.0;
        half s01 = d <= dot(tex2Dlod(_A3DShadowMap, float4(uv0 + float2(0, texel), 0, 0)).rgb, channel) ? 1.0 : 0.0;
        half s11 = d <= dot(tex2Dlod(_A3DShadowMap, float4(uv0 + float2(texel, texel), 0, 0)).rgb, channel) ? 1.0 : 0.0;
        lit = lerp(lerp(s00, s10, f.x), lerp(s01, s11, f.x), f.y);
    }
    else
    {
        float occluder = dot(tex2Dlod(_A3DShadowMap, float4(sc.xy, 0, 0)).rgb, channel);
        lit = d <= occluder ? 1.0 : 0.0;
    }
    if (_A3DShadowParams2.y > 0.5) lit = 0.0; // debug: proves the receiver path works
    return lerp(1.0, lit, _A3DShadowParams.x * fade);
}

#endif
