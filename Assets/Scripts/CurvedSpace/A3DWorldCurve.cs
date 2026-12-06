// Amazing3D "curved space" (experimental). Bends the flat maze onto a cylinder or sphere centred on
// the player, so the far parts of the maze rise up into view (the "Inception" fold).
//
// Rendering only: shaders that include A3DWorldCurve.cginc (Dither 3D/Opaque, the portal masks,
// the checkerboard ground) bend their vertices. Movement, colliders, teleport targets, the 2D map
// and the sun all stay in the flat maze, and the custom sun shadows are looked up at the flat
// position, so shadows stay glued to the bent geometry without the sun ever moving.
//
// Settings live on AmazingMazeBuilder3D (Curved Space header) so they are saved with the scene;
// the builder adds this component at runtime and it pushes the shader globals every frame.
using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(1000)] // after the player and rig have moved this frame
public class A3DWorldCurve : MonoBehaviour
{
    public enum CurveMode
    {
        Off = 0,
        CylinderNorthSouth = 1, // axis runs east-west; the maze curls up ahead and behind (north/south)
        CylinderEastWest = 2,   // axis runs north-south; the maze curls up left and right (east/west)
        Sphere = 3,             // curls up in every direction, like standing inside a ball
    }

    static readonly int ID_Params = Shader.PropertyToID("_A3DCurveParams");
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

    public bool IsActive => builder != null && builder.curvedSpaceMode != CurveMode.Off && Mathf.Abs(builder.curvedSpaceRadius) > 0.01f;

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

            float radius = Mathf.Max(2f, Mathf.Abs(builder.curvedSpaceRadius)) * (builder.curvedSpaceBendDown ? -1f : 1f);
            float maxBend = Mathf.Clamp(builder.curvedSpaceMaxBendDegrees, 10f, 175f) * Mathf.Deg2Rad;
            Shader.SetGlobalVector(ID_Params, new Vector4((float)mode, radius, smoothedGroundY, maxBend));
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
