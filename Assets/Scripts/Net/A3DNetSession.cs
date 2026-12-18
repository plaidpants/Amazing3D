// Zero-setup local multiplayer for Amazing3D (2026-12), after SoundStage VR's NetSession.cs.
//
// Every device on the same Wi-Fi with multiplayer on (the default) listens for an Amazing3D
// host for a few seconds, joins the first one it finds, and otherwise becomes the host itself.
// Mirror (Assets/Mirror, with SoundStage's two NetworkDiscoveryBase patches) does the
// networking over KCP; the Mirror objects are created in code on an inactive GameObject so
// their fields are set before Awake runs. Nothing to put in the scene.
//
// Kept from SoundStage, quirks included:
// - a random 2-5 s listen before hosting, so two devices started together don't both host;
// - a lone host looks for other hosts every 6 s with a second discovery object (one
//   NetworkDiscovery can't advertise and search at once) and the two merge: a host with
//   players wins, a PC beats a headset (it never sleeps), otherwise the lower server ID wins;
// - a network version built from every network message's fields, so builds whose messages
//   differ don't see each other at all instead of failing on the first message;
// - 30 s KCP timeout (taking a headset off pauses the app), a host that pauses with players
//   stops hosting so the others take over at once, and a host waking up alone advertises on
//   a fresh socket; players that lose the host search again.
//
// Amazing3D's shared state is only the maze: level (or custom settings) + seed. Any New / Next /
// Replay / Custom goes to the host (A3DMazeRequestMsg), the host picks a seed and sends the maze to
// everyone (A3DMazeMsg), and each device builds it. Players who join get the host's maze.
// Curved space and the wall style stay each player's own view settings.
//
// Race (2026-12): the first player to reach the goal cube wins it. Finishing sends A3DFinishMsg to
// the host, which keeps the finish order for the current maze (by seed) and sends it to everyone
// (A3DRaceMsg). The winner's colour goes on the cube and the map's end box, and everyone gets the
// confetti and jingle; later finishers get a short chime that everyone hears. A trophy
// board (A3DTrophyBoard) above the cube lists 1st-3rd with times on one shared clock: the host's
// time since it sent the maze to everyone. A player alone in a session plays single player: the
// board then only shows when they beat the level's best time.
//
// Start hold: after building a new maze, each player waits (maze still sunk, "Waiting for other
// players...") and tells the host (A3DMazeReadyMsg). When every player is ready, or after 15 s,
// the host sends A3DGoMsg: all the mazes rise together and the shared race clock starts.
//
// Desktop: M turns multiplayer on / off (remembered); the status shows bottom-left.

using System.Collections.Generic;
using Mirror;
using Mirror.Discovery;
using UnityEngine;

// player -> host: please start this maze for everyone
public struct A3DMazeRequestMsg : NetworkMessage {
  public bool custom;
  public int level;
  public int rows, cols;
  public int[] choices;
}

// host -> players: build this maze
public struct A3DMazeMsg : NetworkMessage {
  public bool custom;
  public int level;
  public int rows, cols;
  public int[] choices;
  public int seed;
}

// player -> host: I reached the goal of maze <seed> in <seconds> (my own maze timer)
public struct A3DFinishMsg : NetworkMessage {
  public int seed;
  public float seconds;
}

// player -> host: I've built maze <seed> and I'm holding at the start
public struct A3DMazeReadyMsg : NetworkMessage {
  public int seed;
}

// host -> players: everyone has built maze <seed>: go (the race clock starts now)
public struct A3DGoMsg : NetworkMessage {
  public int seed;
}

// host -> players: the finishers of maze <seed> in order. newest = index of the finisher just
// added (0 = the race was just won: everyone celebrates), -1 = state only (someone joined)
public struct A3DRaceMsg : NetworkMessage {
  public int seed;
  public uint[] netIds;
  public Color[] colors;
  public float[] seconds;
  public int newest;
}

public class A3DNetSession : MonoBehaviour {
  public enum State { Off, Searching, Host, Client }

  public static A3DNetSession instance;
  public State state { get; private set; } = State.Off;

  const string PrefOn = "A3D_NetOn";
  public static bool On { get { return PlayerPrefs.GetInt(PrefOn, 1) == 1; } }
  public const int MaxPlayers = 8;

  // "A3DM" + a fingerprint of every network message's fields (see the header)
  static long handshake;
  public static long Handshake {
    get {
      if (handshake == 0) {
        var names = new List<string>();
        foreach (System.Type t in typeof(A3DNetSession).Assembly.GetTypes()) {
          if (!t.IsValueType || !typeof(NetworkMessage).IsAssignableFrom(t)) continue;
          var sb = new System.Text.StringBuilder(t.Name);
          foreach (System.Reflection.FieldInfo f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            sb.Append('|').Append(f.Name).Append(':').Append(f.FieldType.Name);
          names.Add(sb.ToString());
        }
        // the pose packet isn't a NetworkMessage but crosses the network too
        var pb = new System.Text.StringBuilder("A3DPosePacket");
        foreach (System.Reflection.FieldInfo f in typeof(A3DPosePacket).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
          pb.Append('|').Append(f.Name).Append(':').Append(f.FieldType.Name);
        names.Add(pb.ToString());
        names.Sort(System.StringComparer.Ordinal);
        uint h = 2166136261;
        foreach (string n in names) foreach (char ch in n) h = (h ^ ch) * 16777619;
        handshake = 0x4133444D00000000L | h;
        Debug.Log("[A3DNetSession] network version " + h.ToString("X8") + " (" + names.Count + " messages): only builds with the same version find each other");
      }
      return handshake;
    }
  }

  A3DNetworkManager manager;
  kcp2k.KcpTransport kcp;
  NetworkDiscovery discovery;
  NetworkDiscovery hostProbe; // a lone host listens for other hosts with this (see ProbeOtherHosts)
  readonly Dictionary<long, ServerResponse> found = new Dictionary<long, ServerResponse>();
  bool sessionFull;
  const float FullRetry = 15f;
  static bool IsFull(int players) { return players >= MaxPlayers; }

  AmazingMazeBuilder3D builder;
  public AmazingMazeBuilder3D Builder {
    get { if (builder == null) builder = FindObjectOfType<AmazingMazeBuilder3D>(); return builder; }
  }

  [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
  static void Boot() {
    if (instance != null) return;
    if (FindObjectOfType<AmazingMazeBuilder3D>() == null) return; // not the maze scene
    GameObject g = new GameObject("A3DNetSession");
    DontDestroyOnLoad(g);
    instance = g.AddComponent<A3DNetSession>();
  }

  void Start() {
    AmazingMazeBuilder3D.NetMazeRequest = OnLocalMazeRequest;
    AmazingMazeBuilder3D.NetFinishReport = OnLocalFinish;
    AmazingMazeBuilder3D.NetMazeBuilt = OnLocalMazeBuilt;
    board = A3DTrophyBoard.Create();
    Debug.Log("[A3DNetSession] multiplayer " + (On ? "on" : "off") + ", xr=" + UnityEngine.XR.XRSettings.isDeviceActive +
              ", platform=" + Application.platform);
    if (On) StartLocal();
  }

  void OnDestroy() {
    if (AmazingMazeBuilder3D.NetMazeRequest == (System.Func<AmazingMazeBuilder3D.MazeSpec, bool>)OnLocalMazeRequest)
      AmazingMazeBuilder3D.NetMazeRequest = null;
    if (AmazingMazeBuilder3D.NetFinishReport == (System.Func<float, bool>)OnLocalFinish)
      AmazingMazeBuilder3D.NetFinishReport = null;
    if (AmazingMazeBuilder3D.NetMazeBuilt == (System.Func<int, bool>)OnLocalMazeBuilt)
      AmazingMazeBuilder3D.NetMazeBuilt = null;
  }

  public static void SetOn(bool on) {
    PlayerPrefs.SetInt(PrefOn, on ? 1 : 0);
    PlayerPrefs.Save();
    if (instance == null) return;
    Debug.Log("[A3DNetSession] multiplayer turned " + (on ? "on" : "off"));
    if (!on) instance.StopAll();
    else if (instance.state == State.Off) instance.StartLocal();
  }

  // ---- network objects ----

  void EnsureNetwork() {
    if (manager != null) return;
    GameObject g = new GameObject("Network");
    g.SetActive(false); // so Awake runs after the fields below are set
    DontDestroyOnLoad(g);

    kcp = g.AddComponent<kcp2k.KcpTransport>();
    // Taking a headset off pauses the app; give it 30 s before the others drop it.
    kcp.Timeout = 30000;

    manager = g.AddComponent<A3DNetworkManager>();
    manager.session = this;
    manager.transport = kcp;
    manager.networkAddress = "localhost";
    manager.playerPrefab = null;      // avatars are built in code (A3DNetPlayer.Build) ...
    manager.autoCreatePlayer = false; // ... and asked for in A3DNetworkManager.OnClientConnect
    manager.maxConnections = MaxPlayers;
    manager.sendRate = 30;
    manager.offlineScene = "";
    manager.onlineScene = "";
    manager.dontDestroyOnLoad = true;

    discovery = g.AddComponent<A3DDiscovery>();
    discovery.transport = kcp;
    discovery.secretHandshake = Handshake;
    discovery.OnServerFound = new ServerFoundUnityEvent<ServerResponse>();
    discovery.OnServerFound.AddListener(OnServerFound);

    // only one NetworkDiscovery is allowed per object
    GameObject probe = new GameObject("HostProbe");
    probe.transform.SetParent(g.transform, false);
    hostProbe = probe.AddComponent<A3DDiscovery>();
    hostProbe.transport = kcp;
    hostProbe.secretHandshake = Handshake;
    hostProbe.OnServerFound = new ServerFoundUnityEvent<ServerResponse>();
    hostProbe.OnServerFound.AddListener(OnOtherHostFound);

    g.SetActive(true);
    Transport.active = kcp;
  }

  // ---- find-or-host ----

  // (2026-12-18, from RocksRocketsAndRayguns) back from sleep we know the session is still out
  // there, so listen 6 s longer before hosting a separate one: a headset's Wi-Fi can take a few
  // seconds to settle after waking (seen there: the search missed the host and a second session
  // started). It still joins as soon as it hears the host.
  float searchExtra;
  const float WakeExtra = 6f;
  float resumedAt = -100f;

  void StartLocal() {
    EnsureNetwork();
    CancelInvoke();
    found.Clear();
    SetState(State.Searching);
    try {
      discovery.StartDiscovery();
    } catch (System.Exception e) {
      Debug.Log("[A3DNetSession] can't search the network yet (" + e.Message + "): trying again in 5 s");
      Invoke(nameof(StartLocal), 5f);
      return;
    }
    // wait so we hear any host already out there; the random part keeps two devices
    // started together from both becoming host
    Invoke(nameof(Decide), 2f + Random.Range(0f, 3f) + searchExtra);
    Debug.Log("[A3DNetSession] searching the local network" + (searchExtra > 0f ? " (a little longer: just woke up)" : ""));
    searchExtra = 0f;
  }

  void OnServerFound(ServerResponse r) {
    if (found.ContainsKey(r.serverId)) return;
    found[r.serverId] = r;
    Debug.Log("[A3DNetSession] found host " + r.EndPoint + " (" + r.uri + ")");
    if (IsFull(A3DDiscovery.Players(r))) return;
    if (state == State.Searching) Join(r);
  }

  void Decide() {
    if (state != State.Searching) return;
    bool anyFull = false;
    foreach (ServerResponse r in found.Values) {
      if (IsFull(A3DDiscovery.Players(r))) { anyFull = true; continue; }
      Join(r); return;
    }
    if (anyFull) { WaitWhileFull(); return; }
    BecomeHost();
  }

  void WaitWhileFull() {
    if (!sessionFull) Debug.Log("[A3DNetSession] session is full (" + MaxPlayers + " players): checking again every " + FullRetry + " s");
    sessionFull = true;
    if (discovery != null) discovery.StopDiscovery();
    Invoke(nameof(StartLocal), FullRetry);
  }

  void Join(ServerResponse r) {
    CancelInvoke(nameof(Decide));
    discovery.StopDiscovery();
    SetState(State.Client);
    manager.StartClient(r.uri);
    Debug.Log("[A3DNetSession] joining " + r.uri);
  }

  void BecomeHost() {
    discovery.StopDiscovery();
    SetState(State.Host);
    manager.maxConnections = MaxPlayers;
    try {
      manager.StartHost();
      discovery.AdvertiseServer();
    } catch (System.Exception e) {
      Debug.LogWarning("[A3DNetSession] couldn't host (" + e.Message + "): searching again in 5 s");
      StopAll();
      SetState(State.Searching);
      Invoke(nameof(StartLocal), 5f);
      return;
    }
    Debug.Log("[A3DNetSession] no host found: hosting");
    InvokeRepeating(nameof(ProbeOtherHosts), 3f, 6f);
    if (Builder != null) StartServerRace(Builder.CurrentMazeSpec.seed); // the race on the maze already on screen
  }

  // A host can end up alone next to another session (two devices started together, or a
  // headset that woke from sleep and hosted before its Wi-Fi was back). While we host with
  // nobody joined, look for other hosts every few seconds and merge (rules in the header;
  // the same on both sides, so they never swap back and forth).
  bool probingLogged;
  void ProbeOtherHosts() {
    if (state != State.Host || NetworkServer.connections.Count > 1) {
      hostProbe.StopDiscovery();
      probingLogged = false;
      return;
    }
    if (!probingLogged) { probingLogged = true; Debug.Log("[A3DNetSession] hosting alone: looking for other hosts every 6 s"); }
    try {
      hostProbe.StartDiscovery();
    } catch (System.Exception e) {
      Debug.Log("[A3DNetSession] can't look for other hosts yet: " + e.Message);
      return;
    }
    Invoke(nameof(StopProbe), 2f);
  }

  void StopProbe() { if (hostProbe != null) hostProbe.StopDiscovery(); }

  void Readvertise() {
    if (state != State.Host || discovery == null) return;
    try {
      discovery.AdvertiseServer(); // (closes the old socket first)
      Debug.Log("[A3DNetSession] awake again while hosting: advertising on a fresh socket");
    } catch (System.Exception e) {
      Debug.Log("[A3DNetSession] can't advertise yet (" + e.Message + "): trying again in 2 s");
      Invoke(nameof(Readvertise), 2f);
    }
  }

  string lastOnce;
  void LogOnce(string m) { if (m != lastOnce) { lastOnce = m; Debug.Log(m); } }

  // (2026-12-18, from RocksRocketsAndRayguns) when we first decided another lone host should join
  // us. If it still hasn't after StayLimit seconds, it can't reach us (typically a Windows
  // firewall Block rule for this program, which beats the Allow ticks), so we join it instead:
  // one session beats two.
  readonly Dictionary<long, float> waitingFor = new Dictionary<long, float>();
  const float StayLimit = 20f;

  bool KeepWaiting(ServerResponse r, string why) {
    if (!waitingFor.TryGetValue(r.serverId, out float since)) waitingFor[r.serverId] = since = Time.unscaledTime;
    if (Time.unscaledTime - since < StayLimit) { LogOnce(why); return true; }
    Debug.LogWarning("[A3DNetSession] the other lone host (" + r.uri + ") hasn't joined us in " + StayLimit + " s: it probably can't reach this machine " +
                     "(check the firewall lets Unity / Amazing in on this network, and has no Block rule for it). Joining it instead.");
    waitingFor.Remove(r.serverId);
    return false;
  }

  void OnOtherHostFound(ServerResponse r) {
    if (state != State.Host || r.serverId == discovery.ServerId) return; // ourselves
    if (NetworkServer.connections.Count > 1) return; // someone joined us: stay host
    int theirs = A3DDiscovery.Players(r);
    if (IsFull(theirs)) { LogOnce("[A3DNetSession] another host (" + r.uri + ") is full: staying"); return; }
    bool mePc = Application.platform != RuntimePlatform.Android, themPc = A3DDiscovery.IsPc(r);
    if (theirs > 1) {
      Debug.Log("[A3DNetSession] another host with " + theirs + " players is running (" + r.uri + "): joining it");
    } else if (mePc != themPc) {
      if (mePc && KeepWaiting(r, "[A3DNetSession] another lone host (a headset, " + r.uri + "): staying host, it joins us (the PC hosts)")) return;
      if (!mePc) Debug.Log("[A3DNetSession] another lone host is running on a PC (" + r.uri + "): joining it");
    } else {
      if (discovery.ServerId < r.serverId && KeepWaiting(r, "[A3DNetSession] another lone host (" + r.uri + "): staying host, it joins us")) return;
      if (discovery.ServerId >= r.serverId) Debug.Log("[A3DNetSession] another lone host is running (" + r.uri + "): joining it instead");
    }
    CancelInvoke();
    hostProbe.StopDiscovery();
    SetState(State.Searching); // so stopping the host doesn't count as losing a connection
    manager.StopHost();
    discovery.StopDiscovery();
    Join(r);
  }

  void StopAll() {
    CancelInvoke();
    ReleaseHold();
    State was = state;
    SetState(State.Off); // before stopping, so the disconnect callback doesn't restart the search
    if (manager != null) {
      if (NetworkServer.active && NetworkClient.active) manager.StopHost();
      else if (NetworkClient.active) manager.StopClient();
      else if (NetworkServer.active) manager.StopServer();
    }
    if (discovery != null) discovery.StopDiscovery();
    if (hostProbe != null) hostProbe.StopDiscovery();
    if (was != State.Off) Debug.Log("[A3DNetSession] stopped");
  }

  // Our client connection ended (host left, connect failed): look again after a random
  // moment. The maze stays as it is; if we end up hosting, it's the session's maze.
  public void OnClientConnectionLost() {
    if (state != State.Client) return;
    Debug.Log("[A3DNetSession] lost the host: searching again");
    if (Time.realtimeSinceStartup - resumedAt < 10f) searchExtra = WakeExtra; // timed out while asleep
    ReleaseHold();
    SetState(State.Searching);
    Invoke(nameof(StartLocal), .3f + Random.Range(0f, 1.5f));
  }

  void SetState(State s) {
    state = s;
    if (s != State.Searching) sessionFull = false;
  }

  // ---- the shared maze ----

  // AmazingMazeBuilder3D.NetMazeRequest: true = the session takes it
  bool OnLocalMazeRequest(AmazingMazeBuilder3D.MazeSpec spec) {
    if (state == State.Host && NetworkServer.active) {
      ServerStartMaze(ToRequest(spec));
      return true;
    }
    if (state == State.Client && NetworkClient.isConnected && NetworkClient.ready) {
      NetworkClient.Send(ToRequest(spec));
      Debug.Log("[A3DNetSession] asked the host for a new maze");
      return true;
    }
    return false; // not in a session (yet): build it here
  }

  public void ServerStartMaze(A3DMazeRequestMsg req) {
    A3DMazeMsg m = new A3DMazeMsg {
      custom = req.custom, level = req.level, rows = req.rows, cols = req.cols, choices = req.choices,
      seed = AmazingMazeData.NewSeed()
    };
    Debug.Log("[A3DNetSession] new maze for everyone: " + (m.custom ? "custom " + m.rows + "x" + m.cols : "level " + (m.level + 1)) + ", seed " + m.seed);
    StartServerRace(m.seed, false); // a new race: the clock starts when everyone has built it
    NetworkServer.SendToAll(m); // (the host's own player gets it too)
  }

  // ---- the race ----

  struct Finisher { public uint netId; public Color color; public float seconds; }

  // host: finish order of the maze it has on screen
  int serverRaceSeed;
  double serverRaceStart; // host NetworkTime when this maze was sent to everyone: the shared race clock
  readonly List<Finisher> serverFinishers = new List<Finisher>();

  // started = the clock runs now (hosting a maze already on screen); otherwise it starts at go
  void StartServerRace(int seed, bool started = true) {
    CancelInvoke(nameof(ForceGo));
    serverRaceSeed = seed;
    serverRaceStart = NetworkTime.time;
    serverFinishers.Clear();
    serverReady.Clear();
    serverGoSent = started;
    if (!started) Invoke(nameof(ForceGo), HostHoldSeconds);
  }

  // ---- start hold ----

  const float HostHoldSeconds = 15f; // the most the host waits for a slow (or stuck) player
  readonly HashSet<int> serverReady = new HashSet<int>(); // connection IDs that have built the race's maze
  bool serverGoSent;

  // AmazingMazeBuilder3D.NetMazeBuilt: true = hold until go
  bool OnLocalMazeBuilt(int seed) {
    if (state != State.Host && state != State.Client) return false;
    if (!NetworkClient.isConnected || !NetworkClient.ready || A3DNetPlayer.all.Count < 2) return false;
    NetworkClient.Send(new A3DMazeReadyMsg { seed = seed });
    Debug.Log("[A3DNetSession] maze built: waiting for the others");
    return true;
  }

  public void OnServerMazeReady(NetworkConnectionToClient conn, A3DMazeReadyMsg m) {
    if (m.seed != serverRaceSeed) return; // an older maze
    if (serverGoSent) { conn.Send(new A3DGoMsg { seed = m.seed }); return; } // joined late: go straight away
    serverReady.Add(conn.connectionId);
    CheckAllReady();
  }

  // also when someone leaves: they're no longer waited for
  public void CheckAllReady() {
    if (serverGoSent || !NetworkServer.active) return;
    foreach (NetworkConnectionToClient c in NetworkServer.connections.Values) {
      if (c == null || c.identity == null) continue; // still joining: they'll get go when they're ready
      if (!serverReady.Contains(c.connectionId)) return;
    }
    SendGo("every player has built the maze");
  }

  void ForceGo() {
    if (serverGoSent || !NetworkServer.active) return;
    SendGo("not everyone was ready after " + HostHoldSeconds + " s");
  }

  void SendGo(string why) {
    CancelInvoke(nameof(ForceGo));
    serverGoSent = true;
    serverRaceStart = NetworkTime.time;
    Debug.Log("[A3DNetSession] go (" + why + "): the race clock starts");
    NetworkServer.SendToAll(new A3DGoMsg { seed = serverRaceSeed });
  }

  public void OnClientGo(A3DGoMsg m) {
    if (Builder != null) Builder.NetGo(m.seed);
  }

  // no host to wait for any more: don't keep a maze held
  void ReleaseHold() {
    if (Builder != null) Builder.NetGo(Builder.CurrentMazeSpec.seed);
  }

  // everyone: the last race state from the host
  int raceSeed;
  readonly List<Finisher> finishers = new List<Finisher>();
  A3DTrophyBoard board;

  // AmazingMazeBuilder3D.NetFinishReport: true = the host decides who celebrates
  bool OnLocalFinish(float seconds) {
    if (Builder == null || NetworkClient.localPlayer == null || !NetworkClient.isConnected || !NetworkClient.ready) return false;
    if (state != State.Host && state != State.Client) return false;
    if (A3DNetPlayer.all.Count < 2) return false; // nobody else here: a single player finish (record board)
    NetworkClient.Send(new A3DFinishMsg { seed = Builder.CurrentMazeSpec.seed, seconds = seconds });
    Debug.Log("[A3DNetSession] reached the goal in " + A3DTrophyBoard.FormatTime(seconds) + ": telling the host");
    return true;
  }

  public void OnServerFinish(NetworkConnectionToClient conn, A3DFinishMsg m) {
    if (Builder == null || conn.identity == null) return;
    int seed = Builder.CurrentMazeSpec.seed;
    if (m.seed != seed) { Debug.Log("[A3DNetSession] a finish for an older maze: ignored"); return; }
    if (serverRaceSeed != seed) StartServerRace(seed); // (shouldn't happen: hosting starts the clock)
    uint id = conn.identity.netId;
    foreach (Finisher f in serverFinishers) if (f.netId == id) return; // already finished
    A3DNetPlayer p = conn.identity.GetComponent<A3DNetPlayer>();
    // Shared clock: time since the host sent this maze to everyone, as the host sees the finish
    // arrive (the player's own maze timer, m.seconds, is only logged).
    float seconds = (float)(NetworkTime.time - serverRaceStart);
    serverFinishers.Add(new Finisher { netId = id, color = p != null ? p.color : Color.white, seconds = seconds });
    Debug.Log("[A3DNetSession] " + conn.address + " finished " + serverFinishers.Count + (serverFinishers.Count == 1 ? " (wins the race)" : "") +
              " in " + A3DTrophyBoard.FormatTime(seconds) + " (own timer " + A3DTrophyBoard.FormatTime(m.seconds) + ")");
    NetworkServer.SendToAll(ServerRaceMsg(serverFinishers.Count - 1));
  }

  public A3DRaceMsg ServerRaceMsg(int newest) {
    int seed = Builder != null ? Builder.CurrentMazeSpec.seed : 0;
    bool current = serverRaceSeed == seed;
    int n = current ? serverFinishers.Count : 0;
    var m = new A3DRaceMsg { seed = seed, netIds = new uint[n], colors = new Color[n], seconds = new float[n], newest = current ? newest : -1 };
    for (int i = 0; i < n; i++) { m.netIds[i] = serverFinishers[i].netId; m.colors[i] = serverFinishers[i].color; m.seconds[i] = serverFinishers[i].seconds; }
    return m;
  }

  public void OnClientRace(A3DRaceMsg m) {
    raceSeed = m.seed;
    finishers.Clear();
    int n = m.netIds != null ? m.netIds.Length : 0;
    for (int i = 0; i < n; i++) finishers.Add(new Finisher { netId = m.netIds[i], color = m.colors[i], seconds = m.seconds[i] });
    if (m.newest < 0 || m.newest >= n || Builder == null || Builder.CurrentMazeSpec.seed != m.seed) return;
    uint me = NetworkClient.localPlayer != null ? NetworkClient.localPlayer.netId : 0;
    if (m.newest == 0) {
      Debug.Log("[A3DNetSession] the race was won" + (finishers[0].netId == me ? " (by you)" : "") + ": celebrating");
      Builder.CelebrateRaceWin(finishers[0].color);
    } else {
      // everyone hears it, from the goal
      Debug.Log("[A3DNetSession] " + (finishers[m.newest].netId == me ? "you" : "a player") + " finished " + (m.newest + 1));
      Builder.PlayFinishChime();
    }
  }


  // the cube colour and the board follow the race state (also after a rebuild or a new maze)
  void UpdateRaceDisplay() {
    if (Builder == null) return;
    bool current = finishers.Count > 0 && raceSeed == Builder.CurrentMazeSpec.seed && !Builder.IsGeneratingMaze;
    Builder.SetRaceWinnerColor(current ? finishers[0].color : (Color?)null);
    if (board == null) return;
    if (!Builder.GetGoalBoardAnchor(out Vector3 anchor)) { board.Hide(); return; }
    if (!current) {
      // single player: the board shows up when this level's best time was just beaten
      if (Builder.GetSoloRecord(out float newBest, out float oldBest)) {
        var rec = new List<A3DTrophyBoard.Row> {
          new A3DTrophyBoard.Row { label = "New", color = new Color(1f, .8f, .1f), seconds = newBest, you = true },
          new A3DTrophyBoard.Row { label = "Old", color = new Color(.75f, .75f, .75f), seconds = oldBest },
        };
        board.Show(rec, anchor, "Best Time!");
      } else board.Hide();
      return;
    }
    uint me = NetworkClient.localPlayer != null ? NetworkClient.localPlayer.netId : 0;
    var rows = new List<A3DTrophyBoard.Row>();
    for (int i = 0; i < finishers.Count; i++) {
      bool you = finishers[i].netId == me;
      if (i < 3 || you) rows.Add(new A3DTrophyBoard.Row { place = i + 1, color = finishers[i].color, seconds = finishers[i].seconds, you = you });
    }
    board.Show(rows, anchor);
  }

  public void OnServerMazeRequest(NetworkConnectionToClient conn, A3DMazeRequestMsg req) {
    Debug.Log("[A3DNetSession] " + conn.address + " asked for a new maze");
    ServerStartMaze(req);
  }

  public void OnClientMaze(A3DMazeMsg m) {
    if (Builder == null) return;
    Builder.ApplyNetworkMaze(FromMsg(m));
  }

  // the maze on the host's screen, for a player who just joined
  public A3DMazeMsg CurrentMazeMsg() {
    AmazingMazeBuilder3D.MazeSpec s = Builder != null ? Builder.CurrentMazeSpec : default;
    A3DMazeRequestMsg r = ToRequest(s);
    return new A3DMazeMsg { custom = r.custom, level = r.level, rows = r.rows, cols = r.cols, choices = r.choices, seed = s.seed };
  }

  static A3DMazeRequestMsg ToRequest(AmazingMazeBuilder3D.MazeSpec s) {
    int n = AmazingMazeData.CustomSettings.ChoiceKeys.Length;
    int[] ch = new int[n];
    for (int i = 0; i < n; i++) ch[i] = s.settings.GetChoice(i);
    return new A3DMazeRequestMsg { custom = s.custom, level = s.level, rows = s.settings.rows, cols = s.settings.cols, choices = ch };
  }

  static AmazingMazeBuilder3D.MazeSpec FromMsg(A3DMazeMsg m) {
    AmazingMazeData.CustomSettings cs = AmazingMazeData.CustomSettings.Defaults;
    if (m.custom) {
      cs.rows = m.rows;
      cs.cols = m.cols;
      if (m.choices != null)
        for (int i = 0; i < m.choices.Length && i < AmazingMazeData.CustomSettings.ChoiceKeys.Length; i++) cs.SetChoice(i, m.choices[i]);
      cs = cs.Normalized();
    }
    return new AmazingMazeBuilder3D.MazeSpec { custom = m.custom, level = m.level, settings = cs, seed = m.seed };
  }

  // ---- the host's headset sleeping (from SoundStage) ----
  // Taking a headset off pauses the app once its Auto Sleep time has passed. A paused host
  // would freeze the session for everyone for 30 s; instead it stops hosting as it pauses, the
  // others search and one of them hosts, and the old host joins again when it wakes.
  bool handedOver;

  void OnApplicationPause(bool paused) {
    if (paused) {
      if (state != State.Host || A3DNetPlayer.all.Count <= 1) return;
      Debug.Log("[A3DNetSession] pausing while hosting " + A3DNetPlayer.all.Count + " players: handing the session over");
      handedOver = true;
      HandOver();
      return;
    }
    resumedAt = Time.realtimeSinceStartup;
    if (!handedOver) {
      if (state == State.Host) Readvertise(); // a host that slept alone kept a stale discovery socket
      return;
    }
    handedOver = false;
    if (!On) { SetState(State.Off); return; }
    Debug.Log("[A3DNetSession] back after handing over: looking for the session");
    searchExtra = WakeExtra;
    StartLocal();
  }

  void HandOver() {
    CancelInvoke();
    SetState(State.Searching); // (so stopping the host doesn't count as losing a connection)
    if (manager != null && NetworkServer.active) manager.StopHost();
    if (discovery != null) discovery.StopDiscovery();
    if (hostProbe != null) hostProbe.StopDiscovery();
  }

  // Quitting: leave properly so nobody waits out the 30 s timeout.
  void OnApplicationQuit() {
    if (state == State.Host && NetworkServer.active && A3DNetPlayer.all.Count > 1) {
      Debug.Log("[A3DNetSession] quitting while hosting " + A3DNetPlayer.all.Count + " players: handing the session over");
      HandOver();
    } else if (manager != null && NetworkClient.active && !NetworkServer.active) {
      SetState(State.Off);
      manager.StopClient();
    }
  }

  // ---- every frame: M key, other players on the wrist map ----

  float mapTimer;
  int lastMapCount;

  void Update() {
    if (DesktopInput.KeyDown(KeyCode.M)) SetOn(!On);

    UpdateRaceDisplay();

    mapTimer += Time.unscaledDeltaTime;
    if (mapTimer < .2f) return; // the map is redrawn 5 times a second at most
    mapTimer = 0;
    var dots = AmazingMazeBuilder3D.OtherPlayersOnMap;
    dots.Clear();
    foreach (A3DNetPlayer p in A3DNetPlayer.all)
      if (p != null && p.Visible) dots.Add((p.HeadPosition, p.HeadYaw, (Color32)p.color));
    if ((dots.Count > 0 || lastMapCount > 0) && Builder != null) Builder.RefreshMapOverlay();
    lastMapCount = dots.Count;
  }

  // ---- status ----

  public static string StatusText() {
    if (instance == null || !On) return "OFFLINE";
    switch (instance.state) {
      case State.Searching:
        return instance.sessionFull ? "SESSION FULL" : "SEARCHING...";
      case State.Host:
        string h = "HOSTING (" + Mathf.Max(1, A3DNetPlayer.all.Count) + ")";
        int ping = HostPing();
        if (ping >= 0) h += " " + ping + "MS";
        return h;
      case State.Client:
        if (!NetworkClient.isConnected) return "JOINING...";
        return "JOINED (" + A3DNetPlayer.all.Count + ") " + Mathf.RoundToInt((float)(NetworkTime.rtt * 1000)) + "MS";
    }
    return "OFFLINE";
  }

  static int HostPing() {
    double sum = 0;
    int n = 0;
    foreach (NetworkConnectionToClient c in NetworkServer.connections.Values) {
      if (c == null || c == NetworkServer.localConnection) continue;
      sum += c.rtt;
      n++;
    }
    return n == 0 ? -1 : Mathf.RoundToInt((float)(sum / n * 1000));
  }

  GUIStyle statusStyle;
  void OnGUI() {
    if (UnityEngine.XR.XRSettings.isDeviceActive) return; // desktop window only
    if (Builder != null && !Builder.showDesktopHudMap) return;
    if (statusStyle == null) {
      statusStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold };
      statusStyle.normal.textColor = Color.white;
    }
    string s = "MULTIPLAYER: " + StatusText() + "   (M: on/off)";
    Rect r = new Rect(10, Screen.height - 28, 600, 24);
    GUI.color = Color.black;
    GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), s, statusStyle);
    GUI.color = Color.white;
    GUI.Label(r, s, statusStyle);
  }
}

public class A3DNetworkManager : NetworkManager {
  public A3DNetSession session;

  public override void OnStartServer() {
    base.OnStartServer();
    NetworkServer.ReplaceHandler<A3DMazeRequestMsg>((conn, m) => { if (session != null) session.OnServerMazeRequest(conn, m); });
    NetworkServer.ReplaceHandler<A3DFinishMsg>((conn, m) => { if (session != null) session.OnServerFinish(conn, m); });
    NetworkServer.ReplaceHandler<A3DMazeReadyMsg>((conn, m) => { if (session != null) session.OnServerMazeReady(conn, m); });
  }

  public override void OnStartClient() {
    base.OnStartClient();
    NetworkClient.ReplaceHandler<A3DMazeMsg>(m => { if (session != null) session.OnClientMaze(m); });
    NetworkClient.ReplaceHandler<A3DRaceMsg>(m => { if (session != null) session.OnClientRace(m); });
    NetworkClient.ReplaceHandler<A3DGoMsg>(m => { if (session != null) session.OnClientGo(m); });
    // the avatar has no prefab: build it in code for the asset ID the host spawns it with
    NetworkClient.UnregisterSpawnHandler(A3DNetPlayer.AssetId);
    NetworkClient.RegisterSpawnHandler(A3DNetPlayer.AssetId, msg => A3DNetPlayer.Build(), go => Destroy(go));
  }

  public override void OnClientConnect() {
    base.OnClientConnect(); // (ready)
    if (NetworkClient.localPlayer == null) NetworkClient.AddPlayer();
  }

  public override void OnServerAddPlayer(NetworkConnectionToClient conn) {
    GameObject player = A3DNetPlayer.Build();
    player.name = "NetPlayer [connId=" + conn.connectionId + "]";
    NetworkServer.AddPlayerForConnection(conn, player, A3DNetPlayer.AssetId);
  }

  // a player is ready for messages: send them the maze on the host's screen
  public override void OnServerReady(NetworkConnectionToClient conn) {
    base.OnServerReady(conn);
    if (session != null && conn != NetworkServer.localConnection) {
      conn.Send(session.CurrentMazeMsg());
      conn.Send(session.ServerRaceMsg(-1)); // who has finished it so far
    }
  }

  public override void OnServerConnect(NetworkConnectionToClient conn) {
    base.OnServerConnect(conn);
    Debug.Log("[A3DNetSession] player connected: " + conn.address);
  }

  public override void OnServerDisconnect(NetworkConnectionToClient conn) {
    Debug.Log("[A3DNetSession] player left: " + conn.address);
    base.OnServerDisconnect(conn);
    if (session != null) session.CheckAllReady();
  }

  public override void OnClientDisconnect() {
    base.OnClientDisconnect();
    if (session != null && !NetworkServer.active) session.OnClientConnectionLost();
  }
}
