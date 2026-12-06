// Amazing3D "curved space" (experimental): bends the flat maze onto a cylinder, sphere or torus
// centred on the player, so distant parts of the maze rise up into view.
//
// Only the picture is bent. Gameplay (movement, colliders, teleport) and lighting stay in flat
// space: the vertex shader warps positions, and the Dither 3D/Opaque receiver carries the flat
// position along to look up the custom sun shadow map, so shadows stay glued to the geometry
// and the sun never moves. The maze meshes are cut into a fine grid when curved space is on
// (A3DCurveTessellator.cs), because a vertex warp only bends a mesh at its vertices.
//
// Globals (set every frame by A3DWorldCurve.cs):
//   _A3DCurveParams.x = mode: 0 flat, 1 cylinder bending north-south (axis = world X),
//                             2 cylinder bending east-west (axis = world Z), 3 sphere,
//                             4 torus (ring bends north-south, tube bends east-west),
//                             5 torus (ring bends east-west, tube bends north-south)
//   _A3DCurveParams.y = signed radius in metres (+ = bends up around you, - = bends down like a small planet)
//   _A3DCurveParams.z = ground height the bend is measured from (the player's floor)
//   _A3DCurveParams.w = max bend angle in radians; past it the surface carries on straight
//   _A3DCurveCenter.xz = centre of the bend (the player's head)
//   _A3DCurveParams2.x = torus tube radius in metres (signed like the radius)
// Per material: _A3DCurveAmount (0 = never bend, e.g. the wrist map; 1 = bend).

#ifndef A3D_WORLD_CURVE_INCLUDED
#define A3D_WORLD_CURVE_INCLUDED

float4 _A3DCurveParams;
float4 _A3DCurveParams2;
float4 _A3DCurveCenter;

inline bool A3D_CurveActive()
{
    return _A3DCurveParams.x > 0.5 && abs(_A3DCurveParams.y) > 0.01;
}

// Rolls a signed flat distance d onto a circle of signed radius R. r is the point's own distance
// from the circle's axis (signed like R; r = R for a point on the floor). Returns
// (signed distance along the floor direction, distance below the axis). Past thetaMax the
// surface carries on along the tangent.
inline float2 A3D_Bend(float d, float R, float r, float thetaMax)
{
    float theta = d / R;
    float thetaC = clamp(theta, -thetaMax, thetaMax);
    float extra = d - thetaC * R;
    float k = r / R;
    float s, c;
    sincos(thetaC, s, c);
    return float2(r * s + extra * k * c, r * c - extra * k * s);
}

// Flat world position -> curved world position.
inline float3 A3D_CurveWorld(float3 p)
{
    if (!A3D_CurveActive()) return p;

    float mode = _A3DCurveParams.x;
    float R = _A3DCurveParams.y;
    float g = _A3DCurveParams.z;
    float thetaMax = _A3DCurveParams.w;
    float h = p.y - g;
    float2 off = p.xz - _A3DCurveCenter.xz;
    float3 q = p;

    if (mode < 1.5)
    {
        // Cylinder, axis X: z rolls up
        float2 b = A3D_Bend(off.y, R, R - h, thetaMax);
        q.z = _A3DCurveCenter.z + b.x;
        q.y = g + R - b.y;
    }
    else if (mode < 2.5)
    {
        // Cylinder, axis Z: x rolls up
        float2 b = A3D_Bend(off.x, R, R - h, thetaMax);
        q.x = _A3DCurveCenter.x + b.x;
        q.y = g + R - b.y;
    }
    else if (mode < 3.5)
    {
        // Sphere: rolls up in every direction. Far parts would meet at the point straight above you
        // (and fold over past it), so past a knee the angle eases toward thetaMax instead: the far
        // maze crowds into a cap overhead but never reaches the opposite point or overlaps.
        float d = length(off);
        if (d < 1e-5) return p;
        float theta = d / abs(R);
        float knee = thetaMax - 1.0472;  // 60 degrees before the limit
        if (theta > knee)
        {
            float span = thetaMax - knee;
            theta = knee + span * (1.0 - exp(-(theta - knee) / span));
        }
        float2 b = A3D_Bend(theta * abs(R), R, R - h, 10.0);
        q.xz = _A3DCurveCenter.xz + (off / d) * b.x;
        q.y = g + R - b.y;
    }
    else
    {
        // Torus: standing on the inside of the outer rim of a ring. The tube (radius rt) rolls
        // up across the ring; the ring itself (radius R, to the floor) rolls up along it.
        bool ringNS = mode < 4.5;
        float across = ringNS ? off.x : off.y;
        float along = ringNS ? off.y : off.x;
        float rt = _A3DCurveParams2.x;
        if (abs(rt) < 0.01) rt = R;
        float2 tb = A3D_Bend(across, rt, rt - h, thetaMax);
        float D = (R - rt) + tb.y;                  // distance from the ring's axis
        float2 rb = A3D_Bend(along, R, D, thetaMax);
        if (ringNS)
        {
            q.x = _A3DCurveCenter.x + tb.x;
            q.z = _A3DCurveCenter.z + rb.x;
        }
        else
        {
            q.z = _A3DCurveCenter.z + tb.x;
            q.x = _A3DCurveCenter.x + rb.x;
        }
        q.y = g + R - rb.y;
    }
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
