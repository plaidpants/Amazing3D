// Amazing3D "curved space" (experimental). Bends the flat maze onto a cylinder, sphere or torus centred on
// the player, so the far parts of the maze rise up into view (the "Inception" fold).
//
// Rendering only: shaders that include A3DWorldCurve.cginc (Dither 3D/Opaque, the portal masks,
// the checkerboard ground) bend their vertices. Movement, colliders, teleport targets, the 2D map
// and the sun all stay in the flat maze, and the custom sun shadows are looked up at the flat
// position, so shadows stay glued to the bent geometry without the sun ever moving.
//
// Settings live on AmazingMazeBuilder3D (Curved Space header) and on the wrist map's Space page
// (globe button); the builder adds this component at runtime and it pushes the shader globals every frame.
using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(1000)] // after the player and rig have moved this frame
public class A3DWorldCurve : MonoBehaviour
{
    // Values are kept stable for saved scenes (2 was the old east-west cylinder).
    public enum CurveMode
    {
        Off = 0,      // flat
        Cylinder = 1, // curls up one way (north-south, or east-west with the axis setting)
        Sphere = 3,   // curls up in every direction, like standing inside a ball
        Torus = 4,    // inside the rim of a ring: curls up along the ring and, more tightly, across it
    }

    // Which way the cylinder curls / the torus ring runs. Auto = along the maze's long side.
    public enum CurveAxis { Auto = 0, NorthSouth = 1, EastWest = 2 }

    // What the shader needs: mode code, signed radius, signed torus tube radius, max bend angle.
    public struct Shape
    {
        public float code, radius, tube, thetaMax;
        public bool IsFlat => code < 0.5f;
    }

    // The maze is wrapped onto a whole cylinder / sphere / torus, and `coverageDegrees` says how much
    // of the way round it reaches: the radius is picked so the maze's long side spans that angle.
    // Slight = a big radius, a gentle 30 degrees; Wild = a small radius, 270 degrees. The maze never
    // wraps onto itself: coverage stays below a full turn; on the sphere the far maze eases into a cap
    // short of the point directly opposite (see the shader); the torus tube is kept thin enough that
    // the ring never passes through its own middle.
    public static Shape Compute(CurveMode mode, CurveAxis axis, float coverageDegrees, bool bendDown, float extentNS, float extentEW)
    {
        Shape s = default;
        float cov = Mathf.Clamp(coverageDegrees, 10f, 300f) * Mathf.Deg2Rad;
        extentNS = Mathf.Max(3f, extentNS);
        extentEW = Mathf.Max(3f, extentEW);
        bool ew = axis == CurveAxis.Auto ? extentEW > extentNS : axis == CurveAxis.EastWest;
        float along = ew ? extentEW : extentNS;  // cylinder: the side that curls; torus: along the ring
        float across = ew ? extentNS : extentEW; // torus: across the tube
        switch (mode)
        {
            case CurveMode.Cylinder:
                s.code = ew ? 2f : 1f;
                s.radius = along / cov;
                s.thetaMax = 2f * Mathf.PI;
                break;
            case CurveMode.Sphere:
                s.code = 3f;
                s.radius = Mathf.Max(extentNS, extentEW) / cov;
                s.thetaMax = 170f * Mathf.Deg2Rad; // soft limit, see A3DWorldCurve.cginc
                break;
            case CurveMode.Torus:
                // The tube must stay under 45% of the ring radius, or the inner side of the tube
                // crosses the ring's axis and the maze folds through itself. The short side may
                // reach at most 270 degrees round the tube (from wherever you stand; the rest is
                // room for walls, which lean inward toward the tube's centre), so the ring
                // grows when needed to keep a tube that big.
                const float tubeFrac = 0.45f, maxTubeTurn = 270f * Mathf.Deg2Rad;
                s.code = ew ? 5f : 4f;
                s.radius = Mathf.Max(along / cov, across / (maxTubeTurn * tubeFrac));
                s.tube = Mathf.Clamp(across / cov, across / maxTubeTurn, tubeFrac * s.radius);
                s.thetaMax = 2f * Mathf.PI;
                break;
            default:
                return s;
        }
        s.radius = Mathf.Max(3f, s.radius);
        s.tube = s.tube > 0f ? Mathf.Clamp(s.tube, 3f, s.radius) : 0f;
        if (bendDown) { s.radius = -s.radius; s.tube = -s.tube; }
        return s;
    }

    // The tightest radius in the shape (sets how finely the maze meshes are cut).
    public static float TightestRadius(Shape s)
    {
        float r = Mathf.Abs(s.radius);
        if (Mathf.Abs(s.tube) > 0.01f) r = Mathf.Min(r, Mathf.Abs(s.tube));
        return r;
    }

    public static readonly CurveMode[] CycleOrder = { CurveMode.Off, CurveMode.Cylinder, CurveMode.Sphere, CurveMode.Torus };

    // Chord error allowed between grid cuts (metres). The breadcrumbs sit 8 mm above the floor.
    const float ChordTolerance = 0.003f;

    // Grid step that keeps the floor within ChordTolerance of the true curve at this radius,
    // snapped to a whole fraction of the cell so cuts land on cell edges.
    public static float TessellationStepFor(float radius, float cellSize)
    {
        float ideal = Mathf.Sqrt(8f * Mathf.Max(2f, Mathf.Abs(radius)) * ChordTolerance);
        int n = Mathf.Clamp(Mathf.CeilToInt(cellSize / ideal), 2, 8);
        return cellSize / n;
    }

    static readonly int ID_Params = Shader.PropertyToID("_A3DCurveParams");
    static readonly int ID_Params2 = Shader.PropertyToID("_A3DCurveParams2");
    static readonly int ID_Center = Shader.PropertyToID("_A3DCurveCenter");
    const float CullExtent = 5000f;

    // True while any renderer has its culling bounds blown up; FlatWorldBounds then
    // reads mesh bounds instead of Renderer.bounds.
    public static bool BoundsOverridden { get; private set; }

    [HideInInspector] public AmazingMazeBuilder3D builder;

    float smoothedGroundY;
    bool haveGround;
    CurveMode appliedCullMode = CurveMode.Off;
    Transform appliedCullRoot;
    readonly List<MeshRenderer> scratch = new List<MeshRenderer>();

    public bool IsActive => builder != null && builder.curvedSpaceMode != CurveMode.Off;

    void OnDisable()
    {
        Shader.SetGlobalVector(ID_Params, Vector4.zero);
    }

    void LateUpdate()
    {
        if (builder == null)
        {
            Shader.SetGlobalVector(ID_Params, Vector4.zero);
            return;
        }

        CurveMode mode = builder.curvedSpaceMode;
        if (!IsActive)
        {
            Shader.SetGlobalVector(ID_Params, Vector4.zero);
        }
        else
        {
            Camera cam = Camera.main;
            Vector3 head = cam != null ? cam.transform.position : builder.transform.position;

            // Bend from the player's floor so the floor under them is exactly a cylinder/sphere of the
            // chosen radius. Smoothed so walking up a ramp eases the bend rather than popping it.
            // (Held while a new maze is being generated: the maze data no longer matches what is on screen.)
            float groundY = builder.IsGeneratingMaze && haveGround ? smoothedGroundY : builder.GetTargetPlayerFloorY(head);
            if (!haveGround) { smoothedGroundY = groundY; haveGround = true; }
            else smoothedGroundY = Mathf.Lerp(smoothedGroundY, groundY, Mathf.Clamp01(Time.deltaTime * 6f));

            Shape sh = builder.CurrentCurveShape();
            Shader.SetGlobalVector(ID_Params, new Vector4(sh.code, sh.radius, smoothedGroundY, sh.thetaMax));
            Shader.SetGlobalVector(ID_Params2, new Vector4(sh.tube, 0f, 0f, 0f));
            Shader.SetGlobalVector(ID_Center, new Vector4(head.x, head.y, head.z, 0f));
        }

        // Culling: Unity culls with the flat bounds, which would drop the maze bent up overhead
        // as soon as the flat version leaves the view. Blow the bounds up while curved.
        Transform root = builder.MazeRootTransform;
        CurveMode cullMode = IsActive ? mode : CurveMode.Off;
        if (cullMode != appliedCullMode || root != appliedCullRoot)
            RefreshCullingBounds();
    }

    // Call after the maze is (re)built so new renderers get the right bounds.
    public void RefreshCullingBounds()
    {
        if (builder == null) return;
        Transform root = builder.MazeRootTransform;
        bool enlarge = IsActive;
        appliedCullMode = enlarge ? builder.curvedSpaceMode : CurveMode.Off;
        appliedCullRoot = root;
        if (root == null) return;

        scratch.Clear();
        root.GetComponentsInChildren(true, scratch);
        foreach (MeshRenderer r in scratch)
        {
            if (r == null) continue;
            if (enlarge)
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                Vector3 c = (mf != null && mf.sharedMesh != null) ? mf.sharedMesh.bounds.center : Vector3.zero;
                r.localBounds = new Bounds(c, Vector3.one * (2f * CullExtent));
            }
            else
            {
                r.ResetLocalBounds();
            }
        }
        scratch.Clear();
        BoundsOverridden = enlarge;
    }

    // The renderer's flat-space world bounds, ignoring the culling override above.
    public static Bounds FlatWorldBounds(Renderer r)
    {
        if (!BoundsOverridden) return r.bounds;
        MeshFilter mf = r.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return r.bounds;

        Bounds lb = mf.sharedMesh.bounds;
        Matrix4x4 m = r.localToWorldMatrix;
        Vector3 c = m.MultiplyPoint3x4(lb.center);
        Vector3 e = lb.extents;
        Vector3 we = new Vector3(
            Mathf.Abs(m.m00) * e.x + Mathf.Abs(m.m01) * e.y + Mathf.Abs(m.m02) * e.z,
            Mathf.Abs(m.m10) * e.x + Mathf.Abs(m.m11) * e.y + Mathf.Abs(m.m12) * e.z,
            Mathf.Abs(m.m20) * e.x + Mathf.Abs(m.m21) * e.y + Mathf.Abs(m.m22) * e.z);
        return new Bounds(c, we * 2f);
    }
}
