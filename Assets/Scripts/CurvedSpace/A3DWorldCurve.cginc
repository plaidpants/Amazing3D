// Amazing3D "curved space" (experimental): bends the flat maze onto a cylinder or sphere
// centred on the player, so distant parts of the maze rise up into view.
//
// Only the picture is bent. Gameplay (movement, colliders, teleport) and lighting stay in flat
// space: the vertex shader warps positions, and the Dither 3D/Opaque receiver carries the flat
// position along to look up the custom sun shadow map, so shadows stay glued to the geometry
// and the sun never moves.
//
// Globals (set every frame by A3DWorldCurve.cs):
//   _A3DCurveParams.x = mode: 0 off, 1 cylinder bending north-south (axis = world X),
//                             2 cylinder bending east-west (axis = world Z), 3 sphere
//   _A3DCurveParams.y = signed radius in metres (+ = bends up around you, - = bends down like a small planet)
//   _A3DCurveParams.z = ground height the bend is measured from (the player's floor)
//   _A3DCurveParams.w = max bend angle in radians; past it the surface carries on straight
//   _A3DCurveCenter.xz = centre of the bend (the player's head)
// Per material: _A3DCurveAmount (0 = never bend, e.g. the wrist map; 1 = bend).

#ifndef A3D_WORLD_CURVE_INCLUDED
#define A3D_WORLD_CURVE_INCLUDED

float4 _A3DCurveParams;
float4 _A3DCurveCenter;

inline bool A3D_CurveActive()
{
    return _A3DCurveParams.x > 0.5 && abs(_A3DCurveParams.y) > 0.01;
}

// Horizontal offset from the bend centre along the bending direction(s) only.
inline float2 A3D_CurveOffset(float3 p)
{
    float2 off = p.xz - _A3DCurveCenter.xz;
    float mode = _A3DCurveParams.x;
    if (mode < 1.5)      off.x = 0.0;   // cylinder, axis X: only z bends
    else if (mode < 2.5) off.y = 0.0;   // cylinder, axis Z: only x bends
    return off;
}

// Flat world position -> curved world position.
inline float3 A3D_CurveWorld(float3 p)
{
    if (!A3D_CurveActive()) return p;

    float R = _A3DCurveParams.y;
    float h = p.y - _A3DCurveParams.z;
    float2 off = A3D_CurveOffset(p);
    float d = length(off);
    if (d < 1e-5) return p;
    float2 dir = off / d;

    float r = R - h;                       // distance from the bend axis (signed like R)
    float theta = d / R;                   // signed, same sign as R
    float thetaMax = _A3DCurveParams.w;
    float thetaC = clamp(theta, -thetaMax, thetaMax);
    float extra = d - thetaC * R;          // > 0 only past the max bend: continue along the tangent
    float k = r / R;

    float s, c;
    sincos(thetaC, s, c);
    float along = r * s + extra * k * c;
    float vert  = r * c - extra * k * s;   // distance below the bend axis

    float3 q;
    q.xz = p.xz - off + dir * along;
    q.y = _A3DCurveParams.z + R - vert;
    return q;
}

// Object-space vertex -> object-space vertex, bent by `amount` (0 or 1).
inline float3 A3D_CurveObjectVertex(float3 objPos, float amount)
{
    if (amount < 0.5 || !A3D_CurveActive()) return objPos;
    float3 w = mul(unity_ObjectToWorld, float4(objPos, 1.0)).xyz;
    w = A3D_CurveWorld(w);
    return mul(unity_WorldToObject, float4(w, 1.0)).xyz;
}

#endif
