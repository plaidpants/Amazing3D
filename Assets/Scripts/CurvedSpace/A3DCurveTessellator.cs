// Amazing3D curved space: cuts meshes along a world-aligned grid of vertical planes
// (x = k * step and z = k * step) so the vertex-shader bend has vertices to bend.
//
// Without this, a 3 m floor slab is a single flat quad: bent only at its corners, its middle
// stays a straight chord that bulges several centimetres above the true curve and hides the
// 8 mm-high breadcrumbs. Cutting on one shared world grid keeps neighbouring meshes crack-free
// (every mesh is cut at the same x / z values). No horizontal cuts: the bend is linear in height.
using System.Collections.Generic;
using UnityEngine;

public static class A3DCurveTessellator
{
    struct V
    {
        public Vector3 p;   // mesh-local position
        public float wx, wz; // world x / z (decides the cuts)
        public Vector3 n;
        public Vector4 t;
        public Vector2 uv0, uv1;
        public Color c;
    }

    static V Lerp(in V a, in V b, float f)
    {
        return new V
        {
            p = Vector3.LerpUnclamped(a.p, b.p, f),
            wx = a.wx + (b.wx - a.wx) * f,
            wz = a.wz + (b.wz - a.wz) * f,
            n = Vector3.LerpUnclamped(a.n, b.n, f),
            t = Vector4.LerpUnclamped(a.t, b.t, f),
            uv0 = Vector2.LerpUnclamped(a.uv0, b.uv0, f),
            uv1 = Vector2.LerpUnclamped(a.uv1, b.uv1, f),
            c = Color.LerpUnclamped(a.c, b.c, f),
        };
    }

    static float Axis(in V v, bool zAxis) => zAxis ? v.wz : v.wx;

    // Sutherland-Hodgman split of a convex polygon by the plane axis = value (keeps winding).
    static void Split(List<V> poly, bool zAxis, float value, List<V> below, List<V> above)
    {
        below.Clear(); above.Clear();
        int n = poly.Count;
        for (int i = 0; i < n; i++)
        {
            V a = poly[i];
            V b = poly[(i + 1) % n];
            float da = Axis(a, zAxis) - value;
            float db = Axis(b, zAxis) - value;
            if (da <= 0f) below.Add(a);
            if (da >= 0f) above.Add(a);
            if ((da < 0f && db > 0f) || (da > 0f && db < 0f))
            {
                V m = Lerp(a, b, da / (da - db));
                below.Add(m);
                above.Add(m);
            }
        }
    }

    // True when the renderer's flat bounds span more than one grid step (worth cutting).
    public static bool NeedsCut(Bounds flatWorldBounds, float step)
    {
        return flatWorldBounds.size.x > step * 0.999f || flatWorldBounds.size.z > step * 0.999f;
    }

    // Returns a new mesh cut along the world grid, or null if nothing needed cutting.
    public static Mesh Cut(Mesh src, Matrix4x4 localToWorld, float step)
    {
        if (src == null || step <= 0.01f || !src.isReadable) return null;
        for (int s = 0; s < src.subMeshCount; s++)
            if (src.GetTopology(s) != MeshTopology.Triangles) return null;

        Vector3[] pos = src.vertices;
        Vector3[] nrm = src.normals;
        Vector4[] tan = src.tangents;
        var uv0 = new List<Vector2>(); src.GetUVs(0, uv0);
        var uv1 = new List<Vector2>(); src.GetUVs(1, uv1);
        Color[] col = src.colors;
        bool hasN = nrm != null && nrm.Length == pos.Length;
        bool hasT = tan != null && tan.Length == pos.Length;
        bool hasUv0 = uv0.Count == pos.Length;
        bool hasUv1 = uv1.Count == pos.Length;
        bool hasC = col != null && col.Length == pos.Length;

        var src3 = new V[pos.Length];
        for (int i = 0; i < pos.Length; i++)
        {
            Vector3 w = localToWorld.MultiplyPoint3x4(pos[i]);
            src3[i] = new V
            {
                p = pos[i], wx = w.x, wz = w.z,
                n = hasN ? nrm[i] : Vector3.up,
                t = hasT ? tan[i] : new Vector4(1, 0, 0, 1),
                uv0 = hasUv0 ? uv0[i] : Vector2.zero,
                uv1 = hasUv1 ? uv1[i] : Vector2.zero,
                c = hasC ? col[i] : Color.white,
            };
        }

        var outV = new List<V>(pos.Length * 4);
        var lookup = new Dictionary<long, int>(); // dedupes original vertices
        var subTris = new List<int>[src.subMeshCount];
        bool anyCut = false;

        var poly = new List<V>(8);
        var below = new List<V>(8);
        var above = new List<V>(8);
        var slabs = new List<List<V>>();
        var pieces = new List<List<V>>();

        for (int s = 0; s < src.subMeshCount; s++)
        {
            int[] tris = src.GetTriangles(s);
            var outTris = new List<int>(tris.Length * 2);
            subTris[s] = outTris;

            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                V a = src3[i0], b = src3[i1], c = src3[i2];
                float minX = Mathf.Min(a.wx, Mathf.Min(b.wx, c.wx)), maxX = Mathf.Max(a.wx, Mathf.Max(b.wx, c.wx));
                float minZ = Mathf.Min(a.wz, Mathf.Min(b.wz, c.wz)), maxZ = Mathf.Max(a.wz, Mathf.Max(b.wz, c.wz));
                int kx0 = Mathf.FloorToInt(minX / step + 1e-4f) + 1, kx1 = Mathf.CeilToInt(maxX / step - 1e-4f) - 1;
                int kz0 = Mathf.FloorToInt(minZ / step + 1e-4f) + 1, kz1 = Mathf.CeilToInt(maxZ / step - 1e-4f) - 1;

                if (kx0 > kx1 && kz0 > kz1)
                {
                    // Untouched: keep the original vertices (shared with neighbouring triangles)
                    outTris.Add(Keep(i0)); outTris.Add(Keep(i1)); outTris.Add(Keep(i2));
                    continue;
                }
                anyCut = true;

                // Slice into x slabs, then each slab into z pieces
                slabs.Clear();
                var rest = new List<V>(3) { a, b, c };
                for (int k = kx0; k <= kx1; k++)
                {
                    Split(rest, false, k * step, below, above);
                    if (below.Count >= 3) slabs.Add(new List<V>(below));
                    rest = new List<V>(above);
                    if (rest.Count < 3) break;
                }
                if (rest.Count >= 3) slabs.Add(rest);

                pieces.Clear();
                foreach (List<V> slab in slabs)
                {
                    List<V> r2 = slab;
                    for (int k = kz0; k <= kz1; k++)
                    {
                        Split(r2, true, k * step, below, above);
                        if (below.Count >= 3) pieces.Add(new List<V>(below));
                        r2 = new List<V>(above);
                        if (r2.Count < 3) break;
                    }
                    if (r2.Count >= 3) pieces.Add(r2);
                }

                // Fan-triangulate each convex piece (fresh vertices; pieces are small)
                foreach (List<V> piece in pieces)
                {
                    int baseIdx = outV.Count;
                    foreach (V v in piece)
                    {
                        V vv = v;
                        if (vv.n.sqrMagnitude > 1e-8f) vv.n.Normalize();
                        outV.Add(vv);
                    }
                    for (int f = 1; f + 1 < piece.Count; f++)
                    {
                        outTris.Add(baseIdx);
                        outTris.Add(baseIdx + f);
                        outTris.Add(baseIdx + f + 1);
                    }
                }
            }
        }

        if (!anyCut) return null;

        var m = new Mesh
        {
            name = src.name + "_Curved",
            indexFormat = outV.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16
        };
        var vp = new Vector3[outV.Count];
        var vn = hasN ? new Vector3[outV.Count] : null;
        var vt = hasT ? new Vector4[outV.Count] : null;
        var vu0 = hasUv0 ? new Vector2[outV.Count] : null;
        var vu1 = hasUv1 ? new Vector2[outV.Count] : null;
        var vc = hasC ? new Color[outV.Count] : null;
        for (int i = 0; i < outV.Count; i++)
        {
            V v = outV[i];
            vp[i] = v.p;
            if (hasN) vn[i] = v.n;
            if (hasT) vt[i] = v.t;
            if (hasUv0) vu0[i] = v.uv0;
            if (hasUv1) vu1[i] = v.uv1;
            if (hasC) vc[i] = v.c;
        }
        m.vertices = vp;
        if (hasN) m.normals = vn;
        if (hasT) m.tangents = vt;
        if (hasUv0) m.uv = vu0;
        if (hasUv1) m.uv2 = vu1;
        if (hasC) m.colors = vc;
        m.subMeshCount = subTris.Length;
        for (int s = 0; s < subTris.Length; s++) m.SetTriangles(subTris[s], s, false);
        m.RecalculateBounds();
        return m;

        int Keep(int idx)
        {
            if (lookup.TryGetValue(idx, out int o)) return o;
            o = outV.Count;
            outV.Add(src3[idx]);
            lookup[idx] = o;
            return o;
        }
    }
}
