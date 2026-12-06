using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Custom directional shadow pass for Amazing3D's non-Euclidean bridge cells.
///
/// Unity's built-in shadow map ignores stencil, so both overlapping tunnel interiors of a
/// bridge cell would shadow each other. Instead we render the light's view ourselves, once,
/// into a single ARGBHalf texture holding three independent nearest-depth maps:
///   R = shared geometry + north-south tunnel interiors
///   G = shared geometry + east-west tunnel interiors
///   B = shared geometry + both tunnels' walls (bridge cells look solid from outside)
/// Casters write their light-space depth into the channels they belong to and 1.0 elsewhere;
/// BlendOp Min keeps the nearest occluder per channel. Receivers (Dither 3D/Opaque) pick a
/// channel via _A3DShadowChannel.
///
/// Cost model (Quest): the maze and the sun are static, so the map is only re-rendered when
/// casters change, the light rotates, or the player walks far enough that the shadow box
/// needs re-centring. Every other frame costs one texture tap per lit pixel and nothing else.
/// </summary>
[DisallowMultipleComponent]
public class A3DNonEuclideanShadowPass : MonoBehaviour
{
    public enum CastChannel
    {
        Shared,      // walls, roofs, pillars, floors: into all three channels
        NorthSouth,  // NS tunnel interior: R and B
        EastWest     // EW tunnel interior: G and B
    }

    [Tooltip("Directional light to shadow. Empty = RenderSettings.sun, else the first directional light.")]
    public Light sun;

    [Tooltip("Centre of the shadow box (player head). Empty = fit the whole maze.")]
    public Transform followTarget;

    [Tooltip("Half-size of the square shadow box around the follow target, in metres. <= 0 fits the whole maze.")]
    public float coverageRadius = 24f;

    [Tooltip("Re-render when the follow target moves this fraction of coverageRadius from the last centre.")]
    [Range(0.05f, 0.75f)] public float recenterFraction = 0.3f;

    [Tooltip("Shadow map size. 1024 is ~4.7 cm texels at the default 24 m radius (8 MB). 2048 = 32 MB.")]
    public int resolution = 1024;

    [Range(0f, 1f)] public float strength = 0.8f;
    [Tooltip("Depth bias in metres along the light direction.")]
    public float depthBias = 0.05f;
    [Tooltip("Receiver position is pushed this many metres along its normal before lookup.")]
    public float normalBias = 0.04f;
    [Tooltip("Fade width at the edge of the shadow box, as a fraction of its size.")]
    [Range(0f, 0.5f)] public float edgeFade = 0.1f;
    [Tooltip("How much a shadow also darkens ambient (sky) light. 0 = like Unity: shadowed surfaces match the brightness (and dither pattern) of faces turned away from the sun. Higher = darker shadows that dither differently.")]
    [Range(0f, 1f)] public float ambientShadowing = 0f;

    public enum EdgeFilter { Hard = 0, Soft = 1, Smooth = 2 }
    [Tooltip("Shadow edge filtering. Hard = 1 tap (blocky). Soft = 2x2 bilinear (4 taps). Smooth = 3x3 tent (9 taps, widest and smoothest).")]
    public EdgeFilter edgeFilter = EdgeFilter.Smooth;

    [Header("Debug")]
    [Tooltip("Treat every receiver inside the shadow box as shadowed. If floors and walls don't darken, the receiver shader isn't updated or isn't being used.")]
    public bool debugForceShadowed = false;
    [Tooltip("Read-only: the live 3-channel shadow map. Double-click to preview it (R = NS, G = EW, B = shared).")]
    public RenderTexture debugShadowMap;
    [Tooltip("Log every shadow map render and the startup capability check to the Console / logcat.")]
    public bool verboseLogging = false;
    [Tooltip("Read-only: how many casters the last render drew.")]
    public int debugCasterCount;

    static readonly int ID_ShadowMap = Shader.PropertyToID("_A3DShadowMap");
    static readonly int ID_WorldToShadow = Shader.PropertyToID("_A3DWorldToShadow");
    static readonly int ID_CasterVP = Shader.PropertyToID("_A3DShadowCasterVP");
    static readonly int ID_Params = Shader.PropertyToID("_A3DShadowParams");
    static readonly int ID_Params2 = Shader.PropertyToID("_A3DShadowParams2");
    static readonly int ID_CastMask = Shader.PropertyToID("_A3DCastMask");
    public static readonly int ID_ShadowChannel = Shader.PropertyToID("_A3DShadowChannel");
    static readonly int ID_CellMap = Shader.PropertyToID("_A3DCellChannelMap");
    static readonly int ID_CellMapST = Shader.PropertyToID("_A3DCellMapST");
    static readonly int ID_CellMapParams = Shader.PropertyToID("_A3DCellMapParams");

    // Codes stored in the cell channel map (one texel per maze cell; R = lower plane, G = upper plane).
    public const byte CellShared = 0, CellNS = 128, CellEW = 255;

    public static readonly Vector4 ReceiveNS = new Vector4(1, 0, 0, 0);
    public static readonly Vector4 ReceiveEW = new Vector4(0, 1, 0, 0);
    public static readonly Vector4 ReceiveShared = new Vector4(0, 0, 1, 0);

    struct Caster { public Renderer renderer; public CastChannel channel; }

    readonly List<Caster> casters = new List<Caster>(256);
    RenderTexture shadowRT;
    CommandBuffer cmd;
    Material casterShared, casterNS, casterEW;
    Bounds casterBounds;
    bool hasBounds;
    bool dirty = true;
    Quaternion lastSunRot = Quaternion.identity;
    Vector3 lastCenter = new Vector3(float.MaxValue, 0, 0);
    bool supported = true;
    float lastRange = 1f;
    bool warnedNoCasters, warnedNoSun;
    int lastActiveCasterCount = -1;

    // ---------------------------------------------------------------- public API

    public void ClearCasters()
    {
        casters.Clear();
        hasBounds = false;
        dirty = true;
    }

    public void AddCaster(Renderer r, CastChannel channel)
    {
        if (r == null) return;
        casters.Add(new Caster { renderer = r, channel = channel });
        // Flat bounds: curved space blows Renderer.bounds up for culling.
        Bounds b = A3DWorldCurve.FlatWorldBounds(r);
        if (hasBounds) casterBounds.Encapsulate(b);
        else { casterBounds = b; hasBounds = true; }
        dirty = true;
    }

    public void MarkDirty() => dirty = true;

    Texture2D cellMap;
    float cellPlaneSplitY;

    /// <summary>
    /// Shared receivers in a marked cell read the NS or EW channel instead of the shared one.
    /// worldToUV maps world (x, z) to the map's uv: u = x * st.x + st.z, v = z * st.y + st.w.
    /// The pass takes ownership of the texture.
    /// </summary>
    public void SetCellChannelMap(Texture2D map, Vector4 st, float planeSplitY)
    {
        if (cellMap != null && cellMap != map) Destroy(cellMap);
        cellMap = map;
        cellPlaneSplitY = planeSplitY;
        if (map == null) { Shader.SetGlobalVector(ID_CellMapParams, Vector4.zero); return; }
        Shader.SetGlobalTexture(ID_CellMap, map);
        Shader.SetGlobalVector(ID_CellMapST, st);
        Shader.SetGlobalVector(ID_CellMapParams, new Vector4(enabled ? 1f : 0f, planeSplitY, 0f, 0f));
    }

    public static void SetReceiverChannel(Material m, Vector4 channel)
    {
        if (m != null && m.HasProperty(ID_ShadowChannel)) m.SetVector(ID_ShadowChannel, channel);
    }

    // ---------------------------------------------------------------- lifecycle

    void OnEnable()
    {
        // The shader lives in a Resources folder so player builds always include it,
        // even if Graphics Settings > Always Included Shaders didn't pick it up.
        Shader casterShader = Shader.Find("Hidden/Amazing3D/NonEuclideanShadowCaster");
        if (casterShader == null) casterShader = Resources.Load<Shader>("A3DNonEuclideanShadowCaster");
        if (casterShader == null || !casterShader.isSupported)
        {
            Debug.LogWarning("[A3DShadows] Caster shader missing or unsupported; custom shadows disabled. " +
                             "Make sure it is in Graphics Settings > Always Included Shaders.");
            supported = false;
        }
        else if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) ||
                 !SystemInfo.SupportsBlendingOnRenderTextureFormat(RenderTextureFormat.ARGBHalf))
        {
            Debug.LogWarning("[A3DShadows] ARGBHalf render target with blending unsupported; custom shadows disabled.");
            supported = false;
        }

        if (supported)
        {
            casterShared = MakeCasterMat(casterShader, new Vector4(1, 1, 1, 0), "A3DCaster_Shared");
            // Tunnel walls also cast into B, so ground away from the bridge sees the cell as solid
            // (the union of both tunnels) instead of an open roof on pillars with light passing under it.
            casterNS = MakeCasterMat(casterShader, new Vector4(1, 0, 1, 0), "A3DCaster_NS");
            casterEW = MakeCasterMat(casterShader, new Vector4(0, 1, 1, 0), "A3DCaster_EW");
            cmd = new CommandBuffer { name = "A3D NonEuclidean Shadows" };
        }

        if (verboseLogging || !supported)
            Debug.Log($"[A3DShadows] OnEnable: api {SystemInfo.graphicsDeviceType}, caster shader {(casterShader == null ? "MISSING" : casterShader.isSupported ? "ok" : "UNSUPPORTED")}, " +
                  $"ARGBHalf RT {SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)}, blend {SystemInfo.SupportsBlendingOnRenderTextureFormat(RenderTextureFormat.ARGBHalf)}, " +
                  $"receiver shader {(Shader.Find("Dither 3D/Opaque") != null ? "ok" : "MISSING")}, supported {supported}.");

        dirty = true;
        Shader.SetGlobalVector(ID_Params, Vector4.zero); // off until the first render
        if (cellMap != null) Shader.SetGlobalVector(ID_CellMapParams, new Vector4(1f, cellPlaneSplitY, 0f, 0f));
    }

    void OnDisable()
    {
        Shader.SetGlobalVector(ID_Params, Vector4.zero);
        Shader.SetGlobalVector(ID_CellMapParams, Vector4.zero);
        if (shadowRT != null) { shadowRT.Release(); Destroy(shadowRT); shadowRT = null; }
        cmd?.Release(); cmd = null;
        if (casterShared) Destroy(casterShared);
        if (casterNS) Destroy(casterNS);
        if (casterEW) Destroy(casterEW);
    }

    void OnDestroy()
    {
        if (cellMap != null) Destroy(cellMap);
    }

    static Material MakeCasterMat(Shader s, Vector4 mask, string name)
    {
        var m = new Material(s) { name = name, hideFlags = HideFlags.DontSave };
        m.SetVector(ID_CastMask, mask);
        return m;
    }

    Light ResolveSun()
    {
        if (sun != null && sun.isActiveAndEnabled) return sun;
        if (RenderSettings.sun != null && RenderSettings.sun.isActiveAndEnabled) return sun = RenderSettings.sun;
        foreach (Light l in FindObjectsOfType<Light>())
            if (l.type == LightType.Directional && l.isActiveAndEnabled) return sun = l;
        return null;
    }

    void LateUpdate()
    {
        if (!supported || casters.Count == 0)
        {
            if (supported && !warnedNoCasters) { warnedNoCasters = true; Debug.LogWarning("[A3DShadows] No shadow casters registered yet; shadows off."); }
            Shader.SetGlobalVector(ID_Params, Vector4.zero);
            return;
        }

        Light l = ResolveSun();
        if (l == null)
        {
            if (!warnedNoSun) { warnedNoSun = true; Debug.LogWarning("[A3DShadows] No active directional light found; shadows off."); }
            Shader.SetGlobalVector(ID_Params, Vector4.zero);
            return;
        }

        if (Quaternion.Angle(l.transform.rotation, lastSunRot) > 0.01f) dirty = true;

        // Casters that move (the maze rising after a background build) or switch on/off
        // (a hidden maze root being activated) invalidate the map and the cached bounds.
        int activeCount = 0;
        for (int i = 0; i < casters.Count; i++)
        {
            Renderer r = casters[i].renderer;
            if (r == null) continue;
            if (r.transform.hasChanged) { dirty = true; r.transform.hasChanged = false; }
            if (r.enabled && r.gameObject.activeInHierarchy) activeCount++;
        }
        if (activeCount != lastActiveCasterCount) { dirty = true; lastActiveCasterCount = activeCount; }

        bool follow = followTarget != null && coverageRadius > 0f;
        if (follow)
        {
            Vector3 d = followTarget.position - lastCenter;
            d.y = 0f;
            if (d.magnitude > coverageRadius * recenterFraction) dirty = true;
        }

        if (dirty && !Render(l, follow))
        {
            Shader.SetGlobalVector(ID_Params, Vector4.zero);
            return;
        }

        // Cheap per-frame so inspector tweaks to strength / bias apply live.
        Shader.SetGlobalVector(ID_Params, new Vector4(strength, depthBias / lastRange, normalBias, Mathf.Max(edgeFade, 1e-4f)));
        Shader.SetGlobalVector(ID_Params2, new Vector4(ambientShadowing, debugForceShadowed ? 1f : 0f, (float)edgeFilter, shadowRT != null ? 1f / shadowRT.width : 0f));
    }

    // ---------------------------------------------------------------- the pass

    // Returns false (and stays dirty) when no caster is active yet.
    bool Render(Light l, bool follow)
    {
        // Bounds from the casters as they are now, not as they were when registered
        // (a background-built maze is registered while hidden and lowered).
        hasBounds = false;
        for (int i = 0; i < casters.Count; i++)
        {
            Renderer r = casters[i].renderer;
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            Bounds b = A3DWorldCurve.FlatWorldBounds(r);
            if (hasBounds) casterBounds.Encapsulate(b);
            else { casterBounds = b; hasBounds = true; }
        }
        if (!hasBounds) return false;

        dirty = false;
        lastSunRot = l.transform.rotation;

        int res = Mathf.Clamp(Mathf.NextPowerOfTwo(resolution), 256, 4096);
        if (shadowRT == null || shadowRT.width != res)
        {
            if (shadowRT != null) { shadowRT.Release(); Destroy(shadowRT); }
            shadowRT = new RenderTexture(res, res, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "A3D_NonEuclideanShadowMap",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false,
                hideFlags = HideFlags.DontSave
            };
            shadowRT.Create();
        }

        // Light basis. Light shines along its +Z.
        Quaternion rot = l.transform.rotation;
        Vector3 right = rot * Vector3.right;
        Vector3 up = rot * Vector3.up;
        Vector3 fwd = rot * Vector3.forward;

        // Depth range: caster corners, so nothing above the box can be clipped away.
        // In follow mode, only casters near the box can matter: clamp the bounds horizontally to the box
        // plus the furthest a caster of this maze's height can throw a shadow at this sun angle.
        // A tighter range gives the half-float depth more precision.
        Vector3 bmin = casterBounds.min, bmax = casterBounds.max;
        if (follow)
        {
            float height = bmax.y - bmin.y;
            float sinElev = Mathf.Max(Mathf.Abs(fwd.y), 0.1f);
            float reach = coverageRadius * 1.5f + height * Mathf.Sqrt(1f - sinElev * sinElev) / sinElev;
            Vector3 p = followTarget.position;
            bmin.x = Mathf.Max(bmin.x, p.x - reach); bmax.x = Mathf.Min(bmax.x, p.x + reach);
            bmin.z = Mathf.Max(bmin.z, p.z - reach); bmax.z = Mathf.Min(bmax.z, p.z + reach);
            if (bmin.x > bmax.x || bmin.z > bmax.z) { bmin = casterBounds.min; bmax = casterBounds.max; }
        }
        float dMin = float.MaxValue, dMax = float.MinValue;
        float xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue, yMax = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            Vector3 c = new Vector3((i & 1) != 0 ? bmax.x : bmin.x, (i & 2) != 0 ? bmax.y : bmin.y, (i & 4) != 0 ? bmax.z : bmin.z);
            float d = Vector3.Dot(c, fwd), x = Vector3.Dot(c, right), y = Vector3.Dot(c, up);
            dMin = Mathf.Min(dMin, d); dMax = Mathf.Max(dMax, d);
            xMin = Mathf.Min(xMin, x); xMax = Mathf.Max(xMax, x);
            yMin = Mathf.Min(yMin, y); yMax = Mathf.Max(yMax, y);
        }
        dMin -= 0.5f; dMax += 0.5f;
        float range = Mathf.Max(dMax - dMin, 0.01f);

        float halfSize, cx, cy;
        if (follow)
        {
            Vector3 centre = followTarget.position;
            lastCenter = centre;
            halfSize = coverageRadius;
            float texel = 2f * halfSize / res;
            // Snap to whole texels so re-centring never makes edges crawl.
            cx = Mathf.Round(Vector3.Dot(centre, right) / texel) * texel;
            cy = Mathf.Round(Vector3.Dot(centre, up) / texel) * texel;
        }
        else
        {
            halfSize = Mathf.Max(xMax - xMin, yMax - yMin) * 0.5f + 0.5f;
            cx = (xMin + xMax) * 0.5f;
            cy = (yMin + yMax) * 0.5f;
        }

        // View: world -> light space, camera convention (looks down -Z).
        Matrix4x4 view = Matrix4x4.identity;
        view.SetRow(0, new Vector4(right.x, right.y, right.z, -cx));
        view.SetRow(1, new Vector4(up.x, up.y, up.z, -cy));
        view.SetRow(2, new Vector4(-fwd.x, -fwd.y, -fwd.z, 0f));
        view.SetRow(3, new Vector4(0, 0, 0, 1));
        Matrix4x4 proj = Matrix4x4.Ortho(-halfSize, halfSize, -halfSize, halfSize, dMin, dMax);
        Matrix4x4 casterVP = GL.GetGPUProjectionMatrix(proj, true) * view;

        // Receiver lookup: u, v in [0,1] (OpenGL-style uv, matching a render-into-texture GPU projection),
        // and linear depth01 along the light. Built directly so it is identical on every graphics API.
        float inv = 0.5f / halfSize;
        Matrix4x4 w2s = Matrix4x4.identity;
        w2s.SetRow(0, new Vector4(right.x * inv, right.y * inv, right.z * inv, 0.5f - cx * inv));
        w2s.SetRow(1, new Vector4(up.x * inv, up.y * inv, up.z * inv, 0.5f - cy * inv));
        w2s.SetRow(2, new Vector4(fwd.x / range, fwd.y / range, fwd.z / range, -dMin / range));
        w2s.SetRow(3, new Vector4(0, 0, 0, 1));

        Shader.SetGlobalMatrix(ID_WorldToShadow, w2s);
        Shader.SetGlobalMatrix(ID_CasterVP, casterVP);

        cmd.Clear();
        cmd.SetRenderTarget(shadowRT);
        cmd.ClearRenderTarget(false, true, Color.white);
        for (int i = 0; i < casters.Count; i++)
        {
            Caster c = casters[i];
            Renderer r = c.renderer;
            if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
            Material m = c.channel == CastChannel.NorthSouth ? casterNS : c.channel == CastChannel.EastWest ? casterEW : casterShared;
            int subs = 1;
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) subs = Mathf.Max(1, mf.sharedMesh.subMeshCount);
            for (int s = 0; s < subs; s++) cmd.DrawRenderer(r, m, s, 0);
        }
        Graphics.ExecuteCommandBuffer(cmd);

        Shader.SetGlobalTexture(ID_ShadowMap, shadowRT);
        debugShadowMap = shadowRT;
        int drawn = 0;
        for (int i = 0; i < casters.Count; i++)
            if (casters[i].renderer != null && casters[i].renderer.enabled && casters[i].renderer.gameObject.activeInHierarchy) drawn++;
        debugCasterCount = drawn;
        if (verboseLogging)
            Debug.Log($"[A3DShadows] Rendered {res}x{res} map: {drawn} casters, sun '{l.name}' fwd {fwd}, box half-size {halfSize:0.0} m, depth range {range:0.0} m.");
        lastRange = range;
        return true;
    }
}
