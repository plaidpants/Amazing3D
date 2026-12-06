// A player in a multiplayer maze (2026-12), after SoundStage VR's NetPlayer.cs.
//
// Avatar: simple solid shapes in the player's colour, built in code (no prefab: the session
// registers a spawn handler for AssetId, so there's nothing to set up in the editor):
// a capsule body under a ball head, a dark visor on the front of the head showing where
// they look, and small cubes for the hands of VR players (desktop players have none).
//
// Poses are sent by this script ~20 times a second, unreliable: the owner sends a packet to
// the host, which passes it on to the others (the host sends straight to the others). They
// are shown carried forward to "now" by A3DPosePredictor (copied from SoundStage).
//
// Every device builds the same maze in the same place, so world positions match. The packet
// also carries the maze sub-layer the player is on: in a non-Euclidean bridge cell both
// tunnels share the same space, and the avatar takes that tunnel's stencil test so it's
// only seen where its own tunnel is seen (AmazingMazeBuilder3D.GetAvatarStencil).

using System.Collections.Generic;
using Mirror;
using UnityEngine;

public struct A3DPosePacket {
  public double time;      // sender's network time when sampled
  public Vector3 headPos;
  public uint headRot;
  public bool vr;          // false: desktop player (no hands)
  public bool leftOn, rightOn;
  public Vector3 leftPos, rightPos;
  public uint leftRot, rightRot;
  public byte layer;       // maze sub-layer (AmazingMazeData.PlayerPos.layer)
  public int mazeSeed;     // the maze the sender has on screen, and its fingerprint:
  public int mazeHash;     // the same seed must give the same maze everywhere
}

public class A3DNetPlayer : NetworkBehaviour {
  public const uint AssetId = 0xA3D00001;

  public static readonly List<A3DNetPlayer> all = new List<A3DNetPlayer>();

  static readonly Color[] palette = {
    new Color(1f, .45f, .1f), new Color(.15f, .65f, 1f), new Color(.45f, 1f, .2f), new Color(1f, .25f, .75f),
    new Color(1f, .9f, .15f), new Color(.6f, .4f, 1f), new Color(.1f, 1f, .85f), new Color(1f, .2f, .2f)
  };

  [SyncVar(hook = nameof(OnColor))] public Color color = Color.white;

  public float sendRate = 20f;

  Transform head, body, leftHand, rightHand;
  Renderer[] parts;
  Renderer[] handParts;
  Material mat, visorMat;
  float sendTimer;
  AmazingMazeBuilder3D builder;

  readonly A3DPosePredictor headPredict = new A3DPosePredictor(), leftPredict = new A3DPosePredictor(), rightPredict = new A3DPosePredictor();
  int layer;
  bool vr, leftOn, rightOn;

  public Vector3 HeadPosition { get { return head != null ? head.position : transform.position; } }
  public float HeadYaw { get { return head != null ? head.eulerAngles.y : 0f; } }
  public bool Visible { get { return !isLocalPlayer && headPredict.Has && !stale; } }

  // ---------- building the avatar ----------

  public static GameObject Build() {
    GameObject root = new GameObject("NetPlayer");
    root.SetActive(false); // NetworkIdentity collects its NetworkBehaviours when it wakes up
    root.AddComponent<NetworkIdentity>();
    A3DNetPlayer p = root.AddComponent<A3DNetPlayer>();
    p.MakeParts();
    root.SetActive(true);
    return root;
  }

  void MakeParts() {
    Shader sh = Resources.Load<Shader>("A3DNetAvatar");
    if (sh == null) { Debug.LogError("[A3DNetPlayer] Resources/A3DNetAvatar.shader missing"); sh = Shader.Find("Unlit/Color"); }
    mat = new Material(sh) { color = color };
    visorMat = new Material(sh) { color = new Color(.08f, .08f, .1f) };

    head = new GameObject("Head").transform;
    head.SetParent(transform, false);
    body = new GameObject("Body").transform;
    body.SetParent(transform, false);
    leftHand = new GameObject("LeftHand").transform;
    leftHand.SetParent(transform, false);
    rightHand = new GameObject("RightHand").transform;
    rightHand.SetParent(transform, false);

    var list = new List<Renderer>();
    list.Add(Part(head, PrimitiveType.Sphere, Vector3.zero, new Vector3(.26f, .28f, .26f), mat));
    list.Add(Part(head, PrimitiveType.Cube, new Vector3(0f, .015f, .11f), new Vector3(.2f, .075f, .07f), visorMat));
    // capsule: 0.9 m tall, top just under the chin
    list.Add(Part(body, PrimitiveType.Capsule, Vector3.zero, new Vector3(.4f, .45f, .4f), mat));
    Renderer l = Part(leftHand, PrimitiveType.Cube, Vector3.zero, new Vector3(.08f, .08f, .11f), mat);
    Renderer r = Part(rightHand, PrimitiveType.Cube, Vector3.zero, new Vector3(.08f, .08f, .11f), mat);
    list.Add(l); list.Add(r);
    parts = list.ToArray();
    handParts = new[] { l, r };
  }

  static Renderer Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material m) {
    GameObject g = GameObject.CreatePrimitive(type);
    Object.Destroy(g.GetComponent<Collider>()); // never in anyone's way
    g.transform.SetParent(parent, false);
    g.transform.localPosition = pos;
    g.transform.localScale = scale;
    Renderer rend = g.GetComponent<Renderer>();
    rend.sharedMaterial = m;
    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    rend.receiveShadows = false;
    // curved space can bend an avatar far from its flat position: never cull it on that
    rend.localBounds = new Bounds(Vector3.zero, Vector3.one * 2000f);
    return rend;
  }

  void OnDestroy() {
    if (mat != null) Destroy(mat);
    if (visorMat != null) Destroy(visorMat);
  }

  // ---------- network lifetime ----------

  void OnEnable() { all.Add(this); }
  void OnDisable() { all.Remove(this); }

  public override void OnStartServer() {
    // the first colour no other player has
    int pick = 0;
    for (int i = 0; i < palette.Length; i++) {
      bool used = false;
      foreach (A3DNetPlayer p in all) if (p != null && p != this && p.color == palette[i]) used = true;
      if (!used) { pick = i; break; }
      pick = (i + 1) % palette.Length;
    }
    color = palette[pick];
  }

  public override void OnStartClient() {
    ApplyColor();
    Show(false); // until the first pose arrives
    Debug.Log("[A3DNetPlayer] " + (isLocalPlayer ? "you" : "a player") + " joined (" + all.Count + " in session)");
  }

  public override void OnStopClient() {
    if (isLocalPlayer || !NetworkClient.isConnected) return;
    Debug.Log("[A3DNetPlayer] a player left (" + (all.Count - 1) + " in session)");
  }

  public override void OnStartLocalPlayer() {
    Show(false); // you never see your own avatar
  }

  void OnColor(Color oldColor, Color newColor) { ApplyColor(); }

  void ApplyColor() {
    if (mat != null) mat.color = color;
  }

  void Show(bool on) {
    if (parts == null) return;
    foreach (Renderer r in parts) if (r != null) r.enabled = on;
  }

  // ---------- local player: read and send ----------

  void LateUpdate() {
    if (builder == null) builder = FindObjectOfType<AmazingMazeBuilder3D>();
    if (isLocalPlayer) { LocalUpdate(); return; }
    RemoteUpdate();
  }

  void LocalUpdate() {
    Camera cam = Camera.main;
    if (cam == null) return;
    sendTimer += Time.unscaledDeltaTime;
    if (sendTimer < 1f / sendRate) return;
    sendTimer = 0;

    A3DPosePacket p = new A3DPosePacket();
    p.time = NetworkTime.time;
    p.headPos = cam.transform.position;
    p.headRot = Compression.CompressQuaternion(cam.transform.rotation);
    p.vr = UnityEngine.XR.XRSettings.isDeviceActive;
    if (p.vr) {
      // controller poses are in tracking space: the camera's parent is the tracking origin
      Transform origin = cam.transform.parent;
      p.leftOn = ReadHand(UnityEngine.XR.XRNode.LeftHand, origin, out p.leftPos, out p.leftRot);
      p.rightOn = ReadHand(UnityEngine.XR.XRNode.RightHand, origin, out p.rightPos, out p.rightRot);
    }
    if (builder != null) {
      p.layer = (byte)builder.LocalPlayerLayer;
      p.mazeSeed = builder.CurrentMazeSpec.seed;
      p.mazeHash = builder.CurrentLayoutHash;
    }

    if (isServer) RpcPose(p);
    else CmdPose(p);
  }

  static bool ReadHand(UnityEngine.XR.XRNode node, Transform origin, out Vector3 pos, out uint rot) {
    pos = Vector3.zero; rot = 0;
    var dev = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
    if (!dev.isValid) return false;
    if (dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.isTracked, out bool tracked) && !tracked) return false;
    if (!dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.devicePosition, out Vector3 lp)) return false;
    dev.TryGetFeatureValue(UnityEngine.XR.CommonUsages.deviceRotation, out Quaternion lr);
    if (origin != null) { lp = origin.TransformPoint(lp); lr = origin.rotation * lr; }
    pos = lp;
    rot = Compression.CompressQuaternion(lr);
    return true;
  }

  // ---------- network ----------

  [Command(channel = Channels.Unreliable)]
  void CmdPose(A3DPosePacket p) {
    if (!isLocalPlayer) ApplyPose(p); // the host's copy of this player
    RpcPose(p);
  }

  [ClientRpc(channel = Channels.Unreliable, includeOwner = false)]
  void RpcPose(A3DPosePacket p) {
    if (isServer && !isLocalPlayer) return; // host already applied it in CmdPose
    ApplyPose(p);
  }

  // ---------- remote player: show ----------

  // A player whose poses stop arriving (headset off, app paused) still counts as connected
  // until the 30 s timeout: hide them after a moment instead of leaving them frozen.
  const float StaleAfter = 1.5f;
  float lastPoseAt;
  bool stale;
  int warnedSeed;

  void ApplyPose(A3DPosePacket p) {
    if (isLocalPlayer) return;
    lastPoseAt = Time.realtimeSinceStartup;
    headPredict.Feed(p.headPos, Compression.DecompressQuaternion(p.headRot), p.time);
    if (p.leftOn) leftPredict.Feed(p.leftPos, Compression.DecompressQuaternion(p.leftRot), p.time);
    if (p.rightOn) rightPredict.Feed(p.rightPos, Compression.DecompressQuaternion(p.rightRot), p.time);
    vr = p.vr; leftOn = p.leftOn; rightOn = p.rightOn;
    layer = p.layer;
    CheckSameMaze(p);
  }

  void CheckSameMaze(A3DPosePacket p) {
    if (builder == null || p.mazeHash == 0 || p.mazeSeed == warnedSeed) return;
    int mine = builder.CurrentLayoutHash;
    if (mine == 0 || builder.CurrentMazeSpec.seed != p.mazeSeed || mine == p.mazeHash) return;
    warnedSeed = p.mazeSeed;
    Debug.LogWarning("[A3DNetPlayer] same seed " + p.mazeSeed + " built a different maze here (" + mine.ToString("X8") +
                     ") than on another player's device (" + p.mazeHash.ToString("X8") + "): maze generation isn't deterministic");
  }

  int lastRef = -1, lastComp = -1, lastQueue = -1;

  void RemoteUpdate() {
    if (!headPredict.Has) return;
    bool nowStale = Time.realtimeSinceStartup - lastPoseAt > StaleAfter;
    if (nowStale != stale) {
      stale = nowStale;
      if (stale) Debug.Log("[A3DNetPlayer] no poses from a player for " + StaleAfter + " s: hiding their avatar");
    }
    if (stale) { Show(false); return; }

    float dt = Time.deltaTime;
    headPredict.Apply(head, dt);
    // body hangs under the head, turned with it (yaw only)
    float yaw = head.eulerAngles.y;
    body.SetPositionAndRotation(head.position + Vector3.down * .62f, Quaternion.Euler(0f, yaw, 0f));
    if (leftOn && leftPredict.Has) leftPredict.Apply(leftHand, dt);
    if (rightOn && rightPredict.Has) rightPredict.Apply(rightHand, dt);

    // Everyone starts a maze on the same cell: an avatar standing in your own spot would fill
    // your view (and cover the wrist map). Hide it while it's that close.
    Camera cam = Camera.main;
    if (cam != null) {
      Vector3 d = head.position - cam.transform.position;
      if (Mathf.Abs(d.y) < 1.2f && new Vector2(d.x, d.z).sqrMagnitude < .5f * .5f) { Show(false); return; }
    }

    Show(true);
    handParts[0].enabled = vr && leftOn;
    handParts[1].enabled = vr && rightOn;

    // bridge cells: see only through this player's own tunnel
    int sRef = 0, sComp = 8, queue = 2000;
    if (builder != null) builder.GetAvatarStencil(head.position, layer, out sRef, out sComp, out queue);
    if (sRef != lastRef || sComp != lastComp || queue != lastQueue) {
      lastRef = sRef; lastComp = sComp; lastQueue = queue;
      foreach (Material m in new[] { mat, visorMat }) {
        m.SetInt("_StencilRef", sRef);
        m.SetInt("_StencilComp", sComp);
        m.renderQueue = queue;
      }
    }
  }
}
