using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

public class AmazingMazeBuilder3D : MonoBehaviour
{
    public enum WallArchitectureStyle
    {
        FlatEdgedMac1Bit,
        CycladicRounded
    }

    [Header("VR / XR Setup (Drag 'XR Origin (XR Rig)' here!)")]
    public Transform xrRigRoot;
    [Tooltip("When no XR headset is running (Play in the editor without Quest Link, or a PC build), switch the XR rig off and play with mouse look + WASD instead. A PC build started with -novr always plays this way.")]
    public bool desktopFallbackWithoutHeadset = true;
    public Transform leftWristTransform;
    public Vector3 wristMapLocalPosition = new Vector3(0.06f, 0.05f, -0.08f);
    public Vector3 wristMapLocalEuler = new Vector3(45f, 20f, 0f);
    public float wristMapWidthMeters = 0.18f;

    [Header("Locomotion: Walk / Run Mode & Teleport Settings")]
    [Tooltip("Click either VR Joystick Hat Button (Thumbstick Click), A/X button, or Left Shift on Desktop to toggle Run Mode!")]
    public bool isRunMode = false;
    public float walkSpeed = 3.2f;
    public float runSpeed = 7.2f;
    [Range(1, 20)] public int maxTeleportCellsPerJump = 6;

    [Header("Architecture & Maze Settings")]
    public WallArchitectureStyle architectureStyle = WallArchitectureStyle.FlatEdgedMac1Bit;
    [Tooltip("Starting level, 0-based (0 = Level 1, tiny and flat; 23 = Level 24, Hard). See AmazingMazeData.SKILL_CONFIGS. The last level played is remembered and takes precedence at startup.")]
    [Range(0, 23)] public int skillLevel = 0;
    public float cellSize = 3.0f;
    public float wallHeight = 0.85f;
    [Tooltip("Height of the enclosed Non-Euclidean Archway Tunnels")]
    public float tunnelArchHeight = 2.25f;
    public float wallThickness = 0.36f;
    [Range(0.01f, 0.08f)] public float blackEdgeOutlineWidth = 0.03f;

    [Header("Upper Narrow Plane & Tapered Stairs (Skill Levels 2 & 3 = Maze Levels 3 & 4)")]
    [Tooltip("Elevation of the upper narrow walkway plane (sits cleanly above lower archway roofs)")]
    public float upperFloorY = 2.65f;
    public float narrowCorridorWidth = 1.26f;
    public float narrowWallThickness = 0.24f;
    public float narrowWallHeight = 0.65f;
    public float narrowTunnelArchHeight = 2.05f;

    [Header("Unoccupied Area Checkerboard Settings")]
    public bool fillUnoccupiedWithCheckerboard = true;
    [Range(2, 16)] public int checkerSquaresPerMeter = 6;

    [Header("Dither3D Settings (Square Macintosh Pixels!)")]
    public bool useSquareMacintoshDots = true;
    public bool crisp1BitMacPixels = true;
    public Texture3D dither3DTexture;
    public Texture2D ditherRampTexture;
    [Range(2f, 10f)] public float dotScale = 6.2f;
    [Range(0f, 1f)]  public float dotSizeVariability = 0.0f;
    [Range(0.5f, 5f)] public float dotContrast = 2.5f;
    [Range(0.5f, 2f)] public float lightExposure = 1.05f;
    [Range(-0.5f, 0.5f)] public float lightOffset = 0.0f;
    public bool inverseDots = true;
    public bool quantizeLayers = true;

    [Header("Shadows")]
    [Tooltip("Directional lights cast real-time shadows. Bridge tunnel interiors never cast; shared roof and pillars do.")]
    public bool enableShadows = true;
    [Tooltip("Hard is cheapest and suits the 1-bit look; Soft costs more on Quest.")]
    public LightShadows shadowType = LightShadows.Hard;

    [Header("Non-Euclidean Shadows (custom 3-channel directional pass)")]
    [Tooltip("Custom sun shadows that respect the bridge/underpass tunnels: each tunnel interior is shadowed by its own walls only. When on, this replaces Unity's shadows above (they are switched off so nothing is shadowed twice).")]
    public bool enableNonEuclideanShadows = true;
    [Tooltip("Half-size in metres of the shadow box that follows the player. <= 0 fits the whole maze in one map.")]
    public float nonEuclideanShadowRadius = 24f;
    [Tooltip("Shadow map resolution (ARGBHalf). 1024 = 8 MB, 2048 = 32 MB.")]
    public int nonEuclideanShadowResolution = 1024;

    // Unity's built-in shadows are only used when the custom pass is off.
    bool UseUnityShadows => enableShadows && !enableNonEuclideanShadows;

    [Header("Curved Space (experimental: bends the view, not the gameplay)")]
    [Tooltip("Wraps the picture of the maze onto a cylinder, sphere or torus so far-away parts rise up into view. Movement, collisions, teleport and the sun stay flat. In game: the globe button on the map opens the Space page. Desktop keys: C cycles the shape, X cycles the axis, - / = less or more curve, B flips bend up / bend down. Choices made in game are remembered (PlayerPrefs) and override these at startup.")]
    public A3DWorldCurve.CurveMode curvedSpaceMode = A3DWorldCurve.CurveMode.Cylinder;
    [Tooltip("How far round the surface the maze's long side reaches, in degrees (30 = slight, 270 = wild). The radius follows from the maze size.")]
    [Range(10f, 300f)] public float curvedSpaceCoverageDegrees = 120f;
    [Tooltip("Cylinder: which way it curls. Torus: which way the ring runs. Auto = along the maze's long side.")]
    public A3DWorldCurve.CurveAxis curvedSpaceAxis = A3DWorldCurve.CurveAxis.Auto;
    [Tooltip("Off: the maze curls up around you (Inception). On: it falls away like a tiny planet.")]
    public bool curvedSpaceBendDown = false;

    // Current cylinder / sphere / torus for this maze's size
    public A3DWorldCurve.Shape CurrentCurveShape()
    {
        // Whole built area: the checkerboard border adds a ring of cells round the maze
        int border = fillUnoccupiedWithCheckerboard ? 2 : 0;
        float ns = MazeData != null ? (MazeData.MaxRow + border) * cellSize : 60f;
        float ew = MazeData != null ? (MazeData.MaxCol + border) * cellSize : 60f;
        return A3DWorldCurve.Compute(curvedSpaceMode, curvedSpaceAxis, curvedSpaceCoverageDegrees, curvedSpaceBendDown, ns, ew);
    }

    public Transform MazeRootTransform => mazeRoot != null ? mazeRoot.transform : null;
    private A3DWorldCurve worldCurve;
    private float builtCurveTessStep = 0f; // grid step the current maze meshes were cut at for curved space (0 = not cut)
    private bool showingSpacePage = false;
    private bool showingArchitecturePage = false;

    [Header("2D Map Display Settings")]
    public bool showDesktopHudMap = true;
    [Range(0.5f, 2.0f)] public float hudMapScale = 1.0f;

    [Header("Optional Materials")]
    public Material whiteWallMaterial;
    public Material whiteFloorMaterial;
    public Material blackBreadcrumbMaterial;
    public Material blackEdgeMaterial;
    public Material checkerboardMaterial;

    // Non-Euclidean Stencil Template Materials
    private Material portalMaskNS_Mat;
    private Material portalMaskEW_Mat;

    public AmazingMazeData MazeData { get; private set; }
    private GameObject mazeRoot;
    private Transform activePlayerHeadOrBody;
    private GameObject wristMapObject;
    private Material wristMapMaterial;

    private Dictionary<(int r, int c, int subLayer), GameObject[]> breadcrumbMeshes = new Dictionary<(int r, int c, int subLayer), GameObject[]>();
    private Dictionary<(int r, int c), List<GameObject>> rampBreadcrumbMeshes = new Dictionary<(int r, int c), List<GameObject>>();
    private Renderer startMarkerRenderer;
    private Renderer endMarkerRenderer;

    private class BridgeCellInstance
    {
        public int r, c;
        public int planeBaseLayer;
        public float baseFloorY;
        public float archHalfSpan;
        public float archWallThick;
        public Vector3 worldCenter;
        public int nsSubLayer;
        public int ewSubLayer;
        public List<Collider> nsWallColliders = new List<Collider>();
        public List<Collider> ewWallColliders = new List<Collider>();
        public List<GameObject> portalQuads = new List<GameObject>();

        // Per-cell stencil materials sorted front-to-back so nearer tunnel walls always Z-occlude distant portals
        public Material cellPortalNS, cellPortalEW;
        public Material cellWallNS, cellFloorNS, cellCrumbNS, cellEdgeNS;
        public Material cellWallEW, cellFloorEW, cellCrumbEW, cellEdgeEW;
    }
    private A3DNonEuclideanShadowPass nonEuclideanShadowPass;
    private readonly List<Renderer> combinedMazeRenderers = new List<Renderer>();

    private Dictionary<(int r, int c, int planeBaseLayer), BridgeCellInstance> bridgeCells = new Dictionary<(int r, int c, int planeBaseLayer), BridgeCellInstance>();
    private List<BridgeCellInstance> sortedBridgeList = new List<BridgeCellInstance>();

    // Exact 1-bit QuickDraw Framebuffer
    private const int TILE_STRIDE = 16;
    private const int MARGIN_X = 8;
    private const int MARGIN_Y = 8;
    private int fbWidth;
    private int fbHeight;
    private byte[] fbPixels;
    private Color32[] fbColors;
    private Texture2D mac2DMapTex;

    private Texture3D generatedSquareDither3D;
    private Texture2D generatedSquareRamp2D;
    private Texture2D generatedCheckerTex;

    private WallArchitectureStyle lastBuiltStyle;
    private int lastBuiltSkillLevel = -1;
    private Vector3 lastPlayerPos;
    private float lastPlayerYaw = -999f;

    // XRI Reflection caches
    private Type teleportAreaType;
    private object cachedTeleportProvider;
    private CharacterController xrCharacterController;
    private List<Collider> stairFloorColliders = new List<Collider>();
    private List<Collider> walkableTeleportColliders = new List<Collider>();
    private List<MonoBehaviour> moveProviders = new List<MonoBehaviour>();
    private List<MonoBehaviour> teleportRayInteractors = new List<MonoBehaviour>();
    private MethodInfo tryGetHitInfoMethod;
    private Vector3 lastBridgeSortPos = new Vector3(9999f, 9999f, 9999f);
    private int lastBridgeSortLayer = -1;

    // Teleport Reticle & State
    private bool wasTeleportRayActiveLastFrame = false;
    private bool hasValidPendingTeleportHit = false;
    private Vector3 pendingTeleportWorldHit;
    private GameObject teleportReticleObj;
    private Renderer teleportReticleRenderer;
    private Texture2D validTargetTex;
    private Texture2D invalidXTex;
    private Gradient blueValidGradient;
    private Gradient redInvalidGradient;

    // Joystick Hat Click (Run Mode) debounce
    private bool hatClickWasPressed = false;
    private bool rightTriggerWasPressed = false;

    // Right-hand Ray Interactor for pointing at the Left Wrist Map Tablet buttons
    private List<MonoBehaviour> rightInteractionRays = new List<MonoBehaviour>();
    private int hoveredWristButtonIndex = -1; // -1 = none, 0 = Level down arrow, 1 = Level up arrow, 2 = Custom..., 4 = New Game / Next Level, 5 = Solution / Replay, 6 = Trophy, 7 = Toggle Penguin, 8..10 = Stats Modal, 12..17 and 40+ = Custom page, 18 = Space (globe), 19 = Space Done, 100+ = Space page choices, 20 = Walls (arch), 21 = Walls Done, 300+ = Walls page choices

    // Timer, Statistics, Solution Preview, Ambient Wind & Fireworks
    private const int TOP_BAR_HEIGHT = 36;
    private const int BOT_BAR_HEIGHT = 44;
    private int mazeOffsetX = MARGIN_X;
    private int mazeOffsetY = TOP_BAR_HEIGHT + MARGIN_Y;
    // Whole-number zoom for the maze part of the wrist map. Maze drawing works in 1x "map space" whose origin is
    // (mazeOffsetX, mazeOffsetY); while mapSpaceDrawing is set, SetPixelFB/FillRectFB/FillGrayRectFB scale about it.
    private int mapZoom = 1;
    private bool mapSpaceDrawing = false;
    private const int MIN_CANVAS_W = 481;
    private const int MIN_MAP_AREA_H = 317;
    private const int MAX_MAP_AREA_H = 380;
    private int pendingSkillLevel = 0;
    private static int LastLevelIndex => AmazingMazeData.LevelCount - 1;

    private float currentMazeElapsedSeconds = 0f;
    private int lastDisplayedTimerInt = -1;
    private bool mazeSolvedState = false;
    private bool showVictoryPenguin = true;
    private bool solutionUsedThisMaze = false;
    private bool showingStatsPage = false;
    private bool confirmingStatsReset = false;
    // One stats slot per level, plus one more (CustomStatsIndex) shared by all custom mazes
    private int[] levelSolveCounts = new int[AmazingMazeData.LevelCount + 1];
    private float[] levelBestTimes = new float[AmazingMazeData.LevelCount + 1];
    private float[] levelTotalTimes = new float[AmazingMazeData.LevelCount + 1];
    private int[] levelTimedSolves = new int[AmazingMazeData.LevelCount + 1];
    private bool[] levelIntroSeen = new bool[AmazingMazeData.LevelCount + 1];
    private static int CustomStatsIndex => AmazingMazeData.LevelCount;

    // Custom maze (ported from the 2D game's Custom... dialog). customMazeActive: the maze being played is a
    // custom one. pendingCustom: the level stepper shows "C" and New Game builds another custom maze; either
    // stepper arrow goes back to the levels.
    private bool customMazeActive = false;
    private bool pendingCustom = false;
    private AmazingMazeData.CustomSettings customSettings = AmazingMazeData.CustomSettings.Defaults;
    private AmazingMazeData.CustomSettings customDraft;   // edited on the Custom page; Create builds it
    private bool showingCustomPage = false;
    private const float LEVEL_INTRO_SECONDS = 10f;

    private bool isShowingSolution = false;
    private float solutionTimerRemaining = 0f;
    private List<AmazingMazeData.NodePos> activeSolutionNodes = new List<AmazingMazeData.NodePos>();

    private AudioSource windAudioSource;
    private AudioSource tunnelRoomAudioSource;
    private AudioSource upperSkyAudioSource;
    private AudioSource fanfareAudioSource;
    private AudioSource sfxAudioSource;
    private AudioClip windLoopClip;
    private AudioClip tunnelRoomLoopClip;
    private AudioClip upperSkyLoopClip;
    private AudioClip clickBlipClip;
    private AudioClip victoryFanfareClip;
    private AudioClip fireworkPopClip;
    private float currentTunnelAudioBlend = 0f;
    private float currentUpperAudioBlend = 0f;
    private GameObject activeFireworksRoot;
    private Coroutine activeFireworksCoroutine;

    // Authentic 1984 Macintosh Chicago 12pt Proportional Bitmap Font (9 cap rows + 3 descender rows = 12 rows)
    private struct ChicagoGlyph
    {
        public int width;
        public string[] rows;
        public ChicagoGlyph(int w, params string[] r) { width = w; rows = r; }
    }

    private static readonly Dictionary<char, ChicagoGlyph> CHICAGO_FONT = new Dictionary<char, ChicagoGlyph>()
    {
        { ' ', new ChicagoGlyph(4, "....","....","....","....","....","....","....","....","....","....","....","....") },
        { ':', new ChicagoGlyph(2, "..","..","##","##","..","..","##","##","..","..","..","..") },
        { '.', new ChicagoGlyph(2, "..","..","..","..","..","..","..","##","##","..","..","..") },
        { '-', new ChicagoGlyph(5, ".....",".....",".....",".....","#####",".....",".....",".....",".....",".....",".....",".....") },
        { '!', new ChicagoGlyph(2, "##","##","##","##","##","##","..","##","##","..","..","..") },
        { '0', new ChicagoGlyph(6, ".####.","##..##","##.###","######","######","###.##","##..##","##..##",".####.","......","......","......") },
        { '1', new ChicagoGlyph(4, ".##.","###.",".##.",".##.",".##.",".##.",".##.",".##.","####","....","....","....") },
        { '2', new ChicagoGlyph(6, ".####.","##..##","....##","...##.","..##..",".##...","##....","##..##","######","......","......","......") },
        { '3', new ChicagoGlyph(6, ".####.","##..##","....##","..###.","....##","....##","....##","##..##",".####.","......","......","......") },
        { '4', new ChicagoGlyph(7, "...###.","..####.",".##.##.","##..##.","##..##.","#######","....##.","....##.","....##.",".......",".......",".......") },
        { '5', new ChicagoGlyph(6, "######","##....","##....","#####.","....##","....##","....##","##..##",".####.","......","......","......") },
        { '6', new ChicagoGlyph(6, ".####.","##..##","##....","#####.","##..##","##..##","##..##","##..##",".####.","......","......","......") },
        { '7', new ChicagoGlyph(6, "######","##..##","....##","...##.","..##..","..##..",".##...",".##...",".##...","......","......","......") },
        { '8', new ChicagoGlyph(6, ".####.","##..##","##..##",".####.","##..##","##..##","##..##","##..##",".####.","......","......","......") },
        { '9', new ChicagoGlyph(6, ".####.","##..##","##..##","##..##",".#####","....##","....##","##..##",".####.","......","......","......") },
        { 'A', new ChicagoGlyph(6, ".####.","##..##","##..##","##..##","######","##..##","##..##","##..##","##..##","......","......","......") },
        { 'B', new ChicagoGlyph(6, "#####.","##..##","##..##","#####.","##..##","##..##","##..##","##..##","#####.","......","......","......") },
        { 'C', new ChicagoGlyph(6, ".####.","##..##","##....","##....","##....","##....","##....","##..##",".####.","......","......","......") },
        { 'D', new ChicagoGlyph(6, "#####.","##..##","##..##","##..##","##..##","##..##","##..##","##..##","#####.","......","......","......") },
        { 'E', new ChicagoGlyph(6, "######","##....","##....","##....","####..","##....","##....","##....","######","......","......","......") },
        { 'F', new ChicagoGlyph(6, "######","##....","##....","##....","####..","##....","##....","##....","##....","......","......","......") },
        { 'G', new ChicagoGlyph(6, ".####.","##..##","##....","##....","##.###","##..##","##..##","##..##",".#####","......","......","......") },
        { 'H', new ChicagoGlyph(6, "##..##","##..##","##..##","##..##","######","##..##","##..##","##..##","##..##","......","......","......") },
        { 'I', new ChicagoGlyph(4, "####",".##.",".##.",".##.",".##.",".##.",".##.",".##.","####","....","....","....") },
        { 'L', new ChicagoGlyph(6, "##....","##....","##....","##....","##....","##....","##....","##....","######","......","......","......") },
        { 'M', new ChicagoGlyph(8, "##....##","###..###","########","########","##.##.##","##....##","##....##","##....##","##....##","........","........","........") },
        { 'N', new ChicagoGlyph(6, "##..##","###.##","######","######","##.###","##..##","##..##","##..##","##..##","......","......","......") },
        { 'O', new ChicagoGlyph(6, ".####.","##..##","##..##","##..##","##..##","##..##","##..##","##..##",".####.","......","......","......") },
        { 'P', new ChicagoGlyph(6, "#####.","##..##","##..##","##..##","#####.","##....","##....","##....","##....","......","......","......") },
        { 'R', new ChicagoGlyph(6, "#####.","##..##","##..##","##..##","#####.","##.##.","##..##","##..##","##..##","......","......","......") },
        { 'S', new ChicagoGlyph(6, ".####.","##..##","##....",".###..","...##.","....##","....##","##..##",".####.","......","......","......") },
        { 'T', new ChicagoGlyph(6, "######","..##..","..##..","..##..","..##..","..##..","..##..","..##..","..##..","......","......","......") },
        { 'U', new ChicagoGlyph(6, "##..##","##..##","##..##","##..##","##..##","##..##","##..##","##..##",".####.","......","......","......") },
        { 'V', new ChicagoGlyph(6, "##..##","##..##","##..##","##..##","##..##",".##.#.",".##.#.","..##..","..##..","......","......","......") },
        { 'W', new ChicagoGlyph(8, "##....##","##....##","##....##","##....##","##.##.##","########","########","###..###","##....##","........","........","........") },
        { 'Y', new ChicagoGlyph(6, "##..##","##..##","##..##",".##.#.","..##..","..##..","..##..","..##..","..##..","......","......","......") },
        { 'a', new ChicagoGlyph(6, "......","......",".####.","....##",".#####","##..##","##..##","##..##",".#####","......","......","......") },
        { 'b', new ChicagoGlyph(6, "##....","##....","#####.","##..##","##..##","##..##","##..##","##..##","#####.","......","......","......") },
        { 'c', new ChicagoGlyph(6, "......","......",".####.","##..##","##....","##....","##....","##..##",".####.","......","......","......") },
        { 'd', new ChicagoGlyph(6, "....##","....##",".#####","##..##","##..##","##..##","##..##","##..##",".#####","......","......","......") },
        { 'e', new ChicagoGlyph(6, "......","......",".####.","##..##","######","##....","##....","##..##",".####.","......","......","......") },
        { 'f', new ChicagoGlyph(5, "..##.",".##.#",".##..","####.",".##..",".##..",".##..",".##..",".##..",".....",".....",".....") },
        { 'g', new ChicagoGlyph(6, "......","......",".#####","##..##","##..##","##..##","##..##",".#####","....##","....##","##..##",".####.") },
        { 'h', new ChicagoGlyph(6, "##....","##....","#####.","##..##","##..##","##..##","##..##","##..##","##..##","......","......","......") },
        { 'i', new ChicagoGlyph(2, "##","..","##","##","##","##","##","##","##","..","..","..") },
        { 'l', new ChicagoGlyph(2, "##","##","##","##","##","##","##","##","##","..","..","..") },
        { 'm', new ChicagoGlyph(8, "........","........","###.###.","########","##.##.##","##.##.##","##.##.##","##.##.##","##.##.##","........","........","........") },
        { 'n', new ChicagoGlyph(6, "......","......","#####.","##..##","##..##","##..##","##..##","##..##","##..##","......","......","......") },
        { 'o', new ChicagoGlyph(6, "......","......",".####.","##..##","##..##","##..##","##..##","##..##",".####.","......","......","......") },
        { 'p', new ChicagoGlyph(6, "......","......","#####.","##..##","##..##","##..##","##..##","#####.","##....","##....","##....","......") },
        { 'r', new ChicagoGlyph(5, ".....",".....","##.##","###..","##...","##...","##...","##...","##...",".....",".....",".....") },
        { 's', new ChicagoGlyph(6, "......","......",".####.","##..##",".###..","...##.","....##","##..##",".####.","......","......","......") },
        { 't', new ChicagoGlyph(4, ".##.",".##.","####",".##.",".##.",".##.",".##.",".##.","..##","....","....","....") },
        { 'u', new ChicagoGlyph(6, "......","......","##..##","##..##","##..##","##..##","##..##","##..##",".#####","......","......","......") },
        { 'v', new ChicagoGlyph(6, "......","......","##..##","##..##","##..##","##..##",".##.#.","..##..","..##..","......","......","......") },
        { 'w', new ChicagoGlyph(8, "........","........","##....##","##....##","##.##.##","##.##.##","########","###..###","##....##","........","........","........") },
        { 'y', new ChicagoGlyph(6, "......","......","##..##","##..##","##..##","##..##","##..##",".#####","....##","....##","##..##",".####.") }
    };

    // Exact 1984 Macintosh Victory Penguin playing Bugle with Musical Notes (87x108 native 1-bit PICT)
    private static readonly string[] PENGUIN_SPRITE_87X112 = new string[]
    {
        "      #######                                                                          ",
        "    ##.......##                                                                        ",
        "   #..........##                                                                       ",
        "  #.............#                                                                      ",
        " #.......####...##                                                                     ",
        "##....#######....#.    #############################################                   ",
        "#.....####..#....########################################################              ",
        "#.....#.....#....###########################################################           ",
        "#.....#.....#.....####.#.###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.########          ",
        "#.....#...###.....###.#.#####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.######         ",
        "#.....#..####.....##.#.#####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#####       ",
        "#...###..###......###.####.##.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.####       ",
        "#..####...........########.###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.####      ",
        "#..###.............######.#####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###      ",
        "##...............########.##.#####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###     ",
        " #.............#############..#######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#####    ",
        "  #............###.###..###....#######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.####    ",
        "  ##..........###.####..###.....#########.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.####   ",
        "    ##.......###.#.##..############...######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###   ",
        "     ##########.#.####################..#######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.####   ",
        "       #####.#.#.#.#####.#.#####.#################.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###   ",
        "       ##.#.#.#.#.#.#.#.#.##.##.#.#.#.###################.#.#.#.#.#.#.#.#.#.#.#.#.##   ",
        "      ####.#.#.#.#.#.#.#.#.#####.#.#.#.#######################.#.#.#.#.#.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.###############.#.#.##.##############.#.#.#.#.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.###############.#.#.##...############.#.#.#.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#############.#.#.#.###..#####.######.#.#.#.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#######.#.#.#.#.#.#################.#.#.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#####.#.#.#.#.#.###############.#.#.#.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#######.#.#.#.#.#################.#.#.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#######.#.#.#.#.###############.#.#.#.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#######.#.#.#.#.###############.#.#.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#########.#.#.#.##########.######.#.#.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#########.#.#.#################.#.#.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#########.#.#.######.##########.#.#.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#########.#.#######.###########.#.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#########.######...############.#.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##############....###########.#.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.############.....############.#.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###########.....#############.#.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###########......############.#.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#########.......#############.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#######........##############.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#####.........#############.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.####..........#############.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...........############.#.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###...........#############.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...........##############.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###............##############.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.####.............############.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##..............#############.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#...............###########.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...............############.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###...............#############.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...............############.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###...............#############.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...............############.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#...............#############.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...............##############.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#...............#############.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...............############.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#...............#############.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###..............############.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...............############.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###...............###########.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...............############.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###...............###########.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##...............############.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###................##########.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##................###########.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.................#########.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###................##########.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##................#########.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.................#########.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###................########.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##................#########.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###................##########.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##................#########.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##................#########.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###.................#######.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##.................########.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##.................######.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###..................######.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###..................####.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##..................#####.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##.................####.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###.................###.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###.##.............####.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##..#............####.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.##..#...........#####.#.#.####  ",
        "      ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###...##.........####.#.#.#.###  ",
        "      ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###...###...#######.#.#.#.####  ",
        "       ##.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.####...#...######.#.#.#.####   ",
        "       ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#################.#.#.#.###   ",
        "       ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###########.#####.#.#.####   ",
        "       ###.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#######.#.#.#######.#.#####   ",
        "       ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#####.#.#.#######.#.#.####   ",
        "        ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#####.#.#.#########.#.####    ",
        "        #####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#######.#.#########.#.#####    ",
        "        ######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#########.#.#######.#.#.######    ",
        "         ####.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.###########.#.#####.#.#.######     ",
        "          ######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#############.#####.#.#.######      ",
        "           ######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#############.#.#.#.#.#.######       ",
        "           #######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#####.#       ",
        "             ######.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#######.         ",
        "              ##########.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#.#########.          ",
        "               #############################################################           ",
        "                  #######################################################              ",
        "                       #############################################                   "
    };

    private static readonly byte[] CIRCLE_ROWS = new byte[]
    {
        0b00111100,
        0b01111110,
        0b11111111,
        0b11111111,
        0b11111111,
        0b11111111,
        0b01111110,
        0b00111100
    };

    void Start()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            teleportAreaType = asm.GetType("UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation.TeleportationArea")
                            ?? asm.GetType("UnityEngine.XR.Interaction.Toolkit.TeleportationArea");
            if (teleportAreaType != null) break;
        }

        EnsureDither3DMaterials();
        EnsureWorldCurve();
        LoadCurvedSpaceSettings();
        LoadArchitectureStyle();
        LoadPersistentStats();
        LoadCustomSettings();
        skillLevel = Mathf.Clamp(PlayerPrefs.GetInt(PREFS_PREFIX + "LastLevel", skillLevel), 0, LastLevelIndex);
        pendingSkillLevel = skillLevel;
        MazeData = new AmazingMazeData();
        MazeData.MakeMaze(skillLevel);
        currentMazeSpec = new MazeSpec { custom = false, level = skillLevel, settings = customSettings, seed = MazeData.Seed };
        lastBuiltSkillLevel = skillLevel;
        ResetMazeTimerAndSolution();

        // -novr on the command line forces desktop play even with a headset connected
        bool forceDesktop = !Application.isMobilePlatform && HasCommandLineSwitch("-novr");
        if (forceDesktop) StopXRHeadset();
        if (xrRigRoot != null && !Application.isMobilePlatform &&
            (forceDesktop || (desktopFallbackWithoutHeadset && !IsXRHeadsetRunning())))
            SwitchXRRigOffForDesktopPlay();

        if (xrRigRoot != null)
            CacheXRLocomotionAndTeleportComponents();

        RebuildMazeGeometryOnly();

        if (xrRigRoot != null)
            SetupVRRigAndWristMap();
        else
            SpawnSimpleDesktopPlayer();

        RequestAndroidAudioFocus();
        // Initialize procedural audio AFTER the player camera / AudioListener is active
        EnsureProceduralAudioAndWind();

        IgnoreStairFloorCollisionsForPlayer();
        ApplyMoveSpeedToXR();
        ConfigureCameraAndGlobalDither();
        RegisterNonEuclideanShadowCasters(); // again, now that the player head exists to follow
        UpdateNonEuclideanTunnelState();
        UpdateBreadcrumbsAnd2DMap();
    }

    void SetXRRigPositionAndSync(Vector3 newRigPos)
    {
        if (xrRigRoot == null) return;
        bool wasEnabled = false;
        if (xrCharacterController != null && xrCharacterController.enabled)
        {
            wasEnabled = true;
            xrCharacterController.enabled = false;
        }
        xrRigRoot.position = newRigPos;
        Physics.SyncTransforms();
        if (wasEnabled)
        {
            xrCharacterController.enabled = true;
        }
    }

    void IgnoreStairFloorCollisionsForPlayer()
    {
        CharacterController playerCC = xrCharacterController;
        if (playerCC == null && activePlayerHeadOrBody != null)
            playerCC = activePlayerHeadOrBody.GetComponent<CharacterController>();

        if (playerCC == null) return;
        playerCC.slopeLimit = 75f;
        playerCC.stepOffset = 0.65f;

        foreach (Collider col in stairFloorColliders)
        {
            if (col != null)
                Physics.IgnoreCollision(col, playerCC, true);
        }

        // The player's own body must never block itself: the wrist map tablet has a solid BoxCollider (for ray clicks)
        // parented to the left hand, and a CharacterController DOES collide with colliders in its own hierarchy.
        // Whenever the hand sits in front of / inside the capsule, every move is blocked until a teleport.
        Transform playerRoot = (xrRigRoot != null) ? xrRigRoot : playerCC.transform;
        foreach (Collider col in playerRoot.GetComponentsInChildren<Collider>(true))
        {
            if (col != null && col != playerCC)
                Physics.IgnoreCollision(col, playerCC, true);
        }

        CancelInvoke(nameof(LogPlayerSpawnOverlaps));
        Invoke(nameof(LogPlayerSpawnOverlaps), 0.5f);
    }

    /// <summary>Diagnostic: logs any solid collider the player capsule is stuck inside shortly after spawning.</summary>
    void LogPlayerSpawnOverlaps()
    {
        CharacterController playerCC = xrCharacterController;
        if (playerCC == null && activePlayerHeadOrBody != null)
            playerCC = activePlayerHeadOrBody.GetComponent<CharacterController>();
        if (playerCC == null || !playerCC.enabled) return;

        Transform t = playerCC.transform;
        float scale = Mathf.Max(t.lossyScale.x, t.lossyScale.z);
        float radius = playerCC.radius * scale;
        float halfLine = Mathf.Max(0f, playerCC.height * t.lossyScale.y * 0.5f - radius);
        Vector3 center = t.TransformPoint(playerCC.center);
        Collider[] hits = Physics.OverlapCapsule(center - Vector3.up * halfLine, center + Vector3.up * halfLine, radius, ~0, QueryTriggerInteraction.Ignore);
        foreach (Collider h in hits)
        {
            if (h == null || h == playerCC || Physics.GetIgnoreCollision(h, playerCC)) continue;
            string path = h.name;
            for (Transform p = h.transform.parent; p != null; p = p.parent) path = p.name + "/" + path;
            Debug.LogWarning($"[AmazingMaze] Player capsule overlaps '{path}' at spawn (player at {center}).");
        }
    }

    private float nextAndroidAudioFocusRetryTime = 0f;

    void RequestAndroidAudioFocus()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                if (activity == null) return;
                using (AndroidJavaObject audioManager = activity.Call<AndroidJavaObject>("getSystemService", "audio"))
                {
                    if (audioManager == null) return;

                    int sdkInt = 0;
                    using (AndroidJavaClass versionClass = new AndroidJavaClass("android.os.Build$VERSION"))
                    {
                        sdkInt = versionClass.GetStatic<int>("SDK_INT");
                    }

                    if (sdkInt >= 26)
                    {
                        using (AndroidJavaObject attrBuilder = new AndroidJavaObject("android.media.AudioAttributes$Builder"))
                        {
                            attrBuilder.Call<AndroidJavaObject>("setUsage", 1); // USAGE_MEDIA = 1
                            attrBuilder.Call<AndroidJavaObject>("setContentType", 2); // CONTENT_TYPE_MUSIC = 2
                            using (AndroidJavaObject attributes = attrBuilder.Call<AndroidJavaObject>("build"))
                            using (AndroidJavaObject reqBuilder = new AndroidJavaObject("android.media.AudioFocusRequest$Builder", 1)) // AUDIOFOCUS_GAIN = 1
                            {
                                reqBuilder.Call<AndroidJavaObject>("setAudioAttributes", attributes);
                                reqBuilder.Call<AndroidJavaObject>("setAcceptsDelayedFocusGain", true);
                                reqBuilder.Call<AndroidJavaObject>("setWillPauseWhenDucked", false);
                                using (AndroidJavaObject focusReq = reqBuilder.Call<AndroidJavaObject>("build"))
                                {
                                    audioManager.Call<int>("requestAudioFocus", focusReq);
                                }
                            }
                        }
                    }
                    else
                    {
                        audioManager.Call<int>("requestAudioFocus", null, 3, 1);
                    }
                }
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[AmazingMaze] RequestAndroidAudioFocus: " + ex.Message);
        }
#endif
    }

    void OnApplicationPause(bool paused)
    {
        if (!paused)
        {
            RequestAndroidAudioFocus();
            AudioListener.pause = false;
            AudioListener.volume = 1.0f;
            EnsureProceduralAudioAndWind();
        }
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus)
        {
            RequestAndroidAudioFocus();
            AudioListener.pause = false;
            AudioListener.volume = 1.0f;
            EnsureProceduralAudioAndWind();
        }
    }

    void Update()
    {
        // Unconditionally keep AudioListener unpaused and full volume across Android Quest focus transitions
        if (AudioListener.pause) AudioListener.pause = false;
        if (AudioListener.volume < 1.0f) AudioListener.volume = 1.0f;

        if (Time.time < 5f || Time.time >= nextAndroidAudioFocusRetryTime)
        {
            nextAndroidAudioFocusRetryTime = Time.time + 3.0f;
            RequestAndroidAudioFocus();
        }

        // While a new maze is being generated/built across frames, gameplay logic is paused.
        // Head tracking keeps running (XR rendering never stalls) and the floating progress window follows the head.
        if (isGeneratingMaze)
        {
            UpdateMazeBuildProgressPanelPose(false);
            return;
        }

        // Desktop keys (work with either Active Input Handling setting; see DesktopInput)
        if (DesktopInput.KeyDown(KeyCode.Tab))
        {
            // Next wall style (the same list as the Walls page on the map)
            int ai = Mathf.Max(0, Array.IndexOf(ARCH_STYLES, architectureStyle));
            SetArchitectureStyle(ARCH_STYLES[(ai + 1) % ARCH_STYLES.Length]);
        }
        if (DesktopInput.KeyDown(KeyCode.LeftShift) || DesktopInput.KeyDown(KeyCode.RightShift))
        {
            ToggleRunMode();
        }
        FollowCapsLockForRun();
        if (DesktopInput.KeyDown(KeyCode.LeftBracket)) StepPendingSkillLevel(-1);
        if (DesktopInput.KeyDown(KeyCode.RightBracket)) StepPendingSkillLevel(+1);
        if (DesktopInput.KeyDown(KeyCode.N)) StartNewMazeWithPendingSkill();
        if ((DesktopInput.KeyDown(KeyCode.Return) || DesktopInput.KeyDown(KeyCode.KeypadEnter)) && IsNextLevelOffered()) StartNewMazeWithPendingSkill();
        if (DesktopInput.KeyDown(KeyCode.H)) ToggleSolutionDisplay();
        if (DesktopInput.KeyDown(KeyCode.F1)) showDesktopHudMap = !showDesktopHudMap;
        if (DesktopInput.KeyDown(KeyCode.R) && mazeSolvedState) ReplayMaze();
        HandleCurvedSpaceHotkeys();
        if (activePlayerHeadOrBody == null) return;

        bool needRedraw2D = false;

        if (!mazeSolvedState && !showingStatsPage && !showingCustomPage)
        {
            currentMazeElapsedSeconds += Time.deltaTime;
            int secInt = Mathf.FloorToInt(currentMazeElapsedSeconds);
            if (secInt != lastDisplayedTimerInt)
            {
                lastDisplayedTimerInt = secInt;
                needRedraw2D = true;
            }
        }

        if (isShowingSolution)
        {
            solutionTimerRemaining -= Time.deltaTime;
            if (solutionTimerRemaining <= 0f)
            {
                isShowingSolution = false;
                activeSolutionNodes.Clear();
                needRedraw2D = true;
            }
        }

        // Dynamically shape ambient audio for Lower Maze (Pine Forest), Arch Tunnels (Enclosed Room), and Upper Catwalks (Open Sky)
        UpdateDynamicAcousticEnvironment(activePlayerHeadOrBody.position);

        PollJoystickHatRunToggleSafe();
        MonitorWristMapUIInteraction(ref needRedraw2D);

        if (xrRigRoot != null)
        {
            MonitorAndExecuteVRTeleport();
        }

        Vector3 curPos = activePlayerHeadOrBody.position;
        var (curR, curC) = WorldToCell(curPos);
        if (curR != MazeData.PlayerPos.r || curC != MazeData.PlayerPos.c)
        {
            StepPlayerTowardCell(curR, curC);
            UpdateNonEuclideanTunnelState();
        }

        // Keep VR rig elevation synced with current plane or tapered stair steps
        if (xrRigRoot != null)
        {
            float targetFloorY = GetTargetPlayerFloorY(activePlayerHeadOrBody.position);
            Vector3 rigPos = xrRigRoot.position;
            float nextY = Mathf.Lerp(rigPos.y, targetFloorY + 0.02f, Mathf.Clamp01(Time.deltaTime * 18f));
            if (Mathf.Abs(nextY - rigPos.y) > 0.0005f)
            {
                rigPos.y = nextY;
                SetXRRigPositionAndSync(rigPos);
            }
        }

        UpdateBridgeRenderQueuesFrontToBack();

        if (needRedraw2D)
        {
            RenderEntireMaze2D();
        }

        float curYaw = activePlayerHeadOrBody.eulerAngles.y;
        if ((curPos - lastPlayerPos).sqrMagnitude > 0.0001f || Mathf.Abs(Mathf.DeltaAngle(curYaw, lastPlayerYaw)) > 0.25f)
        {
            lastPlayerPos = curPos;
            lastPlayerYaw = curYaw;
            FlushFramebufferWithPlayerWedge();
        }
    }

    public void SelectPendingSkillLevel(int newPendingLevel)
    {
        pendingSkillLevel = Mathf.Clamp(newPendingLevel, 0, LastLevelIndex);
        pendingCustom = false;
        PlayClickBlipSound();
        RenderEntireMaze2D();
    }

    public void StepPendingSkillLevel(int delta)
    {
        // From "C" (custom) either arrow goes back to the last level picked
        if (pendingCustom) { SelectPendingSkillLevel(pendingSkillLevel); return; }
        int target = Mathf.Clamp(pendingSkillLevel + delta, 0, LastLevelIndex);
        if (target == pendingSkillLevel) return;
        SelectPendingSkillLevel(target);
    }

    // After a solve, New Game becomes "Next Level" unless the player has already picked another level with the arrows
    // (never after a custom maze).
    bool IsNextLevelOffered()
    {
        return mazeSolvedState && !customMazeActive && !pendingCustom && pendingSkillLevel == skillLevel && skillLevel < LastLevelIndex;
    }

    public void StartNewMazeWithPendingSkill()
    {
        if (pendingCustom)
        {
            BuildCustomMaze(customSettings);
            return;
        }
        if (IsNextLevelOffered())
            pendingSkillLevel = skillLevel + 1;
        SwitchToSkillLevel(pendingSkillLevel);
    }

    /* ============================================================================
     * MULTIPLAYER HOOKS (Assets/Scripts/Net)
     * ----------------------------------------------------------------------------
     * A maze is fully described by a MazeSpec: level or custom settings + seed.
     * When a multiplayer session is running, every New / Next / Replay / Custom
     * goes to the host as a request (NetMazeRequest), the host picks the seed and
     * sends the spec to everyone, and each device builds it (ApplyNetworkMaze).
     * ============================================================================ */
    public struct MazeSpec
    {
        public bool custom;
        public int level;
        public AmazingMazeData.CustomSettings settings;
        public int seed;

        public bool SameMaze(MazeSpec o)
        {
            if (custom != o.custom || seed != o.seed) return false;
            if (!custom) return level == o.level;
            if (settings.rows != o.settings.rows || settings.cols != o.settings.cols) return false;
            for (int i = 0; i < AmazingMazeData.CustomSettings.ChoiceKeys.Length; i++)
                if (settings.GetChoice(i) != o.settings.GetChoice(i)) return false;
            return true;
        }
    }

    // Set by the network session: returns true when it took the request (it will come back through
    // ApplyNetworkMaze on every device, this one included); false = build locally as usual.
    public static Func<MazeSpec, bool> NetMazeRequest;

    // The maze on screen (or being built): what a host tells players who join.
    public MazeSpec CurrentMazeSpec => currentMazeSpec;
    private MazeSpec currentMazeSpec;
    private MazeSpec? pendingNetworkMaze;

    // Network: build this maze (queued if a build is running; the latest one wins).
    public void ApplyNetworkMaze(MazeSpec spec)
    {
        if (spec.SameMaze(currentMazeSpec) && (isGeneratingMaze || MazeData != null))
        {
            pendingNetworkMaze = null;
            return;
        }
        pendingNetworkMaze = spec;
        if (!isGeneratingMaze) StartPendingNetworkMaze();
    }

    void StartPendingNetworkMaze()
    {
        if (!pendingNetworkMaze.HasValue || isGeneratingMaze) return;
        MazeSpec spec = pendingNetworkMaze.Value;
        pendingNetworkMaze = null;
        if (spec.SameMaze(currentMazeSpec)) return;
        Debug.Log("[AmazingMaze] building the shared maze: " + (spec.custom ? "custom " + spec.settings.rows + "x" + spec.settings.cols : "level " + (spec.level + 1)) + ", seed " + spec.seed);
        if (spec.custom)
        {
            // (the custom settings someone else picked are used, not saved over this player's own)
            customSettings = spec.settings.Normalized();
            customMazeActive = true;
            pendingCustom = true;
        }
        else
        {
            skillLevel = Mathf.Clamp(spec.level, 0, LastLevelIndex);
            pendingSkillLevel = skillLevel;
            customMazeActive = false;
            pendingCustom = false;
            PlayerPrefs.SetInt(PREFS_PREFIX + "LastLevel", skillLevel);
            PlayerPrefs.Save();
            lastBuiltSkillLevel = skillLevel;
        }
        currentMazeSpec = spec;
        ResetMazeTimerAndSolution();
        PlayClickBlipSound();
        mazeGenerationCoroutine = StartCoroutine(GenerateNewMazeAsyncRoutine(skillLevel, spec.custom ? customSettings : (AmazingMazeData.CustomSettings?)null, spec.seed));
    }

    // Offers a new maze to the network session; true = it's handled there.
    bool SendMazeToNetwork(bool custom, int level, AmazingMazeData.CustomSettings settings)
    {
        if (NetMazeRequest == null) return false;
        var spec = new MazeSpec { custom = custom, level = Mathf.Clamp(level, 0, LastLevelIndex), settings = settings.Normalized(), seed = 0 };
        return NetMazeRequest(spec);
    }

    // The sub-layer the local player is on (multiplayer avatars carry it: two tunnels share one bridge cell).
    public int LocalPlayerLayer => MazeData != null ? MazeData.PlayerPos.layer : 0;

    // Fingerprint of the maze on screen (0 while a new one is being built): see AmazingMazeData.LayoutHash.
    public int CurrentLayoutHash => MazeData != null && !isGeneratingMaze ? MazeData.LayoutHash : 0;

    // Other players on the wrist map: filled by the network session (world position + colour).
    public static readonly List<(Vector3 pos, float yaw, Color32 color)> OtherPlayersOnMap = new List<(Vector3 pos, float yaw, Color32 color)>();

    /* ---- Multiplayer race (Assets/Scripts/Net/A3DNetSession.cs owns the result) ----
     * The first player to reach the goal cube wins: the cube and the map's end box take the
     * winner's colour, and everyone gets the confetti and jingle. Later finishers only get a
     * short two-note chime, no confetti. */

    // Set by the network session: called when this player reaches the end; true = the session
    // decides what happens (celebration only for the winner), false = celebrate here as usual.
    public static Func<float, bool> NetFinishReport;

    // Set by the network session: called when a maze has been built (before it rises); true = hold
    // until NetGo(seed) (every player has built it), so the race starts together.
    public static Func<int, bool> NetMazeBuilt;
    public const float NetHoldMaxSeconds = 20f;
    private int netGoSeed;

    // Network: the host says everyone has built maze <seed> (or stop waiting for it).
    public void NetGo(int seed)
    {
        netGoSeed = seed;
    }

    private Color? raceWinnerColor;
    private bool soloRecordActive;
    private float soloRecordNew, soloRecordOld;

    // Single player: this maze just beat the level's best time (the trophy board shows both).
    public bool GetSoloRecord(out float newSeconds, out float oldSeconds)
    {
        newSeconds = soloRecordNew;
        oldSeconds = soloRecordOld;
        return soloRecordActive && !isGeneratingMaze;
    }
    private bool raceCelebrating;
    private Material raceWinnerMaterial;
    private AudioClip finishChimeClip;

    // The winner's colour for the goal cube and the map's end box (null = no winner yet).
    public void SetRaceWinnerColor(Color? color)
    {
        if (raceWinnerColor.HasValue == color.HasValue && (!color.HasValue || raceWinnerColor.Value == color.Value)) return;
        raceWinnerColor = color;
        if (color.HasValue)
        {
            if (raceWinnerMaterial == null)
            {
                Shader sh = Resources.Load<Shader>("A3DNetAvatar");
                if (sh != null) raceWinnerMaterial = new Material(sh);
            }
            if (raceWinnerMaterial != null) raceWinnerMaterial.color = color.Value;
        }
        if (MazeData != null && !isGeneratingMaze) UpdateBreadcrumbsAnd2DMap(); // recolours the cube, redraws the map
    }

    // Everyone: the race was just won. Confetti and jingle at the goal, the same as a solo win.
    public void CelebrateRaceWin(Color winnerColor)
    {
        if (MazeData == null || isGeneratingMaze) return;
        SetRaceWinnerColor(winnerColor);
        raceCelebrating = true;
        PlayVictoryFanfareAndFireworks();
    }

    // This player finished, but not first: a short two-note chime, no confetti.
    public void PlayFinishChime()
    {
        EnsureProceduralAudioAndWind();
        if (finishChimeClip == null) finishChimeClip = CreateFinishChimeClip(AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000);
        PlayClipAt3D(finishChimeClip, GoalSoundPosition(), 0.7f, 20);
    }

    // ---- 3D sound at a place in the maze (everything but the ambience and the map's UI clicks) ----
    private AudioSource activeFanfare3D;

    Vector3 GoalSoundPosition()
    {
        if (MazeData == null) return activePlayerHeadOrBody != null ? activePlayerHeadOrBody.position : Vector3.zero;
        return CellToWorldCenter(MazeData.EndPos.r, MazeData.EndPos.c, GetLayerBaseFloorY(MazeData.EndPos.layer) + 1.8f);
    }

    // A one-shot 3D source at pos (flat maze space). Loud enough to hear across a big maze, and
    // panned by direction so you can turn towards it. Removed when the clip ends.
    AudioSource PlayClipAt3D(AudioClip clip, Vector3 pos, float volume, int priority)
    {
        if (clip == null) return null;
        GameObject g = new GameObject("Sound3D_" + clip.name);
        g.transform.position = pos;
        AudioSource s = g.AddComponent<AudioSource>();
        s.clip = clip;
        s.volume = volume;
        s.priority = priority;
        s.spatialBlend = 1f;
        s.rolloffMode = AudioRolloffMode.Linear;
        s.minDistance = 8f;
        s.maxDistance = 300f;
        s.dopplerLevel = 0f;
        s.spread = 0f;
        s.bypassReverbZones = true;
        s.ignoreListenerPause = true;
        s.playOnAwake = false;
        s.Play();
        Destroy(g, clip.length + 0.2f);
        return s;
    }

    static AudioClip CreateFinishChimeClip(int sampleRate)
    {
        // two soft bell notes, a fourth apart (E5 then A5)
        float[] freqs = { 659.25f, 880f };
        float noteLen = 0.32f, gap = 0.16f;
        int total = Mathf.RoundToInt((gap + noteLen * 2f + 0.3f) * sampleRate);
        float[] data = new float[total * 2];
        for (int n = 0; n < freqs.Length; n++)
        {
            int start = Mathf.RoundToInt(n * (noteLen + gap) * sampleRate);
            int len = Mathf.RoundToInt((noteLen + 0.3f) * sampleRate);
            for (int i = 0; i < len && start + i < total; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Min(1f, t / 0.008f) * Mathf.Exp(-t * 6f);
                float s = (Mathf.Sin(2f * Mathf.PI * freqs[n] * t) + 0.3f * Mathf.Sin(4f * Mathf.PI * freqs[n] * t)) * env * 0.35f;
                data[(start + i) * 2] += s;
                data[(start + i) * 2 + 1] += s;
            }
        }
        AudioClip clip = AudioClip.Create("FinishChime", total, 2, sampleRate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // Where the trophy board goes: just above the goal cube (world, flat space).
    public bool GetGoalBoardAnchor(out Vector3 pos)
    {
        pos = Vector3.zero;
        if (MazeData == null || isGeneratingMaze) return false;
        float markerOffsetY = Mathf.Max(0.55f, wallHeight * 0.65f);
        float cubeTop = GetLayerBaseFloorY(MazeData.EndPos.layer) + markerOffsetY + cellSize * 0.14f;
        pos = CellToWorldCenter(MazeData.EndPos.r, MazeData.EndPos.c, cubeTop);
        return true;
    }

    // Redraw the map overlay (player wedge + other players) without re-rendering the maze.
    public void RefreshMapOverlay()
    {
        if (!isGeneratingMaze) FlushFramebufferWithPlayerWedge();
    }

    // A remote avatar standing in one tunnel of a non-Euclidean bridge cell must only be seen
    // where that tunnel is seen: it takes the stencil test and render queue of that tunnel's walls.
    // False = not in a bridge tunnel (draw normally).
    public bool GetAvatarStencil(Vector3 worldPos, int layer, out int stencilRef, out int stencilComp, out int renderQueue)
    {
        stencilRef = 0; stencilComp = 8; renderQueue = 2000;
        if (bridgeCells.Count == 0) return false;
        var (r, c) = WorldToCell(worldPos);
        int planeBase = AmazingMazeData.BaseLayerOfPlane(layer);
        if (!bridgeCells.TryGetValue((r, c, planeBase), out BridgeCellInstance br)) return false;
        Material m = layer == br.nsSubLayer ? br.cellWallNS : layer == br.ewSubLayer ? br.cellWallEW : null;
        if (m == null) return false;
        if (m.HasProperty("_StencilRef")) stencilRef = m.GetInt("_StencilRef");
        if (m.HasProperty("_StencilComp")) stencilComp = m.GetInt("_StencilComp");
        renderQueue = m.renderQueue;
        return true;
    }

    // Replay: the level (or custom settings) just played, with a new maze.
    public void ReplayMaze()
    {
        if (isGeneratingMaze) return;
        if (customMazeActive) BuildCustomMaze(customSettings);
        else SwitchToSkillLevel(skillLevel);
    }

    // Builds a maze from the custom settings and remembers them.
    public void BuildCustomMaze(AmazingMazeData.CustomSettings settings)
    {
        if (isGeneratingMaze) return;
        customSettings = settings.Normalized();
        SaveCustomSettings();
        if (SendMazeToNetwork(true, skillLevel, customSettings)) return;
        customMazeActive = true;
        pendingCustom = true;
        ResetMazeTimerAndSolution();
        PlayClickBlipSound();
        int seed = AmazingMazeData.NewSeed();
        currentMazeSpec = new MazeSpec { custom = true, level = skillLevel, settings = customSettings, seed = seed };
        mazeGenerationCoroutine = StartCoroutine(GenerateNewMazeAsyncRoutine(skillLevel, customSettings, seed));
    }

    void LoadCustomSettings()
    {
        var d = AmazingMazeData.CustomSettings.Defaults;
        var s = d;
        s.rows = PlayerPrefs.GetInt(PREFS_PREFIX + "Custom_rows", d.rows);
        s.cols = PlayerPrefs.GetInt(PREFS_PREFIX + "Custom_cols", d.cols);
        for (int i = 0; i < AmazingMazeData.CustomSettings.ChoiceKeys.Length; i++)
            s.SetChoice(i, PlayerPrefs.GetInt(PREFS_PREFIX + "Custom_" + AmazingMazeData.CustomSettings.ChoiceKeys[i], d.GetChoice(i)));
        customSettings = s.Normalized();
    }

    void SaveCustomSettings()
    {
        PlayerPrefs.SetInt(PREFS_PREFIX + "Custom_rows", customSettings.rows);
        PlayerPrefs.SetInt(PREFS_PREFIX + "Custom_cols", customSettings.cols);
        for (int i = 0; i < AmazingMazeData.CustomSettings.ChoiceKeys.Length; i++)
            PlayerPrefs.SetInt(PREFS_PREFIX + "Custom_" + AmazingMazeData.CustomSettings.ChoiceKeys[i], customSettings.GetChoice(i));
        PlayerPrefs.Save();
    }

    public void GenerateNewMazeSameSkill()
    {
        SwitchToSkillLevel(pendingSkillLevel);
    }

    public void ToggleSolutionDisplay()
    {
        if (isShowingSolution)
        {
            isShowingSolution = false;
            solutionTimerRemaining = 0f;
            activeSolutionNodes.Clear();
            PlayClickBlipSound();
            RenderEntireMaze2D();
        }
        else
        {
            TriggerTemporarySolutionDisplay(8.0f);
        }
    }

    public void TriggerTemporarySolutionDisplay(float durationSeconds = 8.0f)
    {
        if (MazeData == null) return;
        solutionUsedThisMaze = true;
        activeSolutionNodes = MazeData.FindShortestPathToEnd();
        isShowingSolution = activeSolutionNodes.Count > 1;
        solutionTimerRemaining = durationSeconds;
        PlayClickBlipSound();
        RenderEntireMaze2D();
    }

    void ResetMazeTimerAndSolution()
    {
        currentMazeElapsedSeconds = 0f;
        lastDisplayedTimerInt = 0;
        mazeSolvedState = false;
        showVictoryPenguin = true;
        solutionUsedThisMaze = false;
        showingStatsPage = false;
        confirmingStatsReset = false;
        showingCustomPage = false;
        showingSpacePage = false;
        showingArchitecturePage = false;
        raceCelebrating = false;
        soloRecordActive = false;
        isShowingSolution = false;
        solutionTimerRemaining = 0f;
        activeSolutionNodes.Clear();
        if (activeFireworksCoroutine != null)
        {
            StopCoroutine(activeFireworksCoroutine);
            activeFireworksCoroutine = null;
        }
        if (activeFireworksRoot != null)
        {
            Destroy(activeFireworksRoot);
            activeFireworksRoot = null;
        }
    }

    public void SwitchToSkillLevel(int newSkillLevel)
    {
        if (isGeneratingMaze) return;
        if (SendMazeToNetwork(false, newSkillLevel, customSettings)) return;
        skillLevel = Mathf.Clamp(newSkillLevel, 0, LastLevelIndex);
        pendingSkillLevel = skillLevel;
        customMazeActive = false;
        pendingCustom = false;
        PlayerPrefs.SetInt(PREFS_PREFIX + "LastLevel", skillLevel);
        PlayerPrefs.Save();
        lastBuiltSkillLevel = skillLevel;
        ResetMazeTimerAndSolution();
        PlayClickBlipSound();
        int seed = AmazingMazeData.NewSeed();
        currentMazeSpec = new MazeSpec { custom = false, level = skillLevel, settings = customSettings, seed = seed };
        mazeGenerationCoroutine = StartCoroutine(GenerateNewMazeAsyncRoutine(skillLevel, null, seed));
    }

    /* ============================================================================
     * ASYNCHRONOUS (FRAME-SLICED) MAZE GENERATION WITH LIVE PROGRESS WINDOW
     * ----------------------------------------------------------------------------
     * 1. Maze topology is generated on a worker thread (pure C# data, no Unity API).
     * 2. 3D geometry is built under a hidden root, yielding whenever the per-frame
     *    time budget is exceeded so XR head tracking stays at full frame rate.
     * 3. A floating Macintosh window follows the head, drawing the new maze map
     *    cell-by-cell as it is constructed, with a progress bar in the title bar.
     * 4. When finished, the old maze sinks into the ground and the new one rises.
     * ============================================================================ */
    public bool IsGeneratingMaze => isGeneratingMaze;
    private bool isGeneratingMaze = false;
    private Coroutine mazeGenerationCoroutine;
    private float mazeBuildProgress01 = 0f;
    private string mazeBuildStatusText = "";
    private int mazeBuildTotalUnits = 1;
    private int mazeBuildDoneUnits = 0;
    private bool mazeBuildRevealCellsOnMap = false;
    private GameObject pendingOldMazeRoot;
    private readonly System.Diagnostics.Stopwatch buildFrameStopwatch = new System.Diagnostics.Stopwatch();
    private double buildFrameBudgetMs = double.MaxValue;
    private int buildDestroyBatchSize = int.MaxValue;
    private float lastProgressPanelFlushTime = -1f;

    private GameObject buildProgressPanel;
    private Material buildProgressPanelMaterial;
    private Vector3 buildPanelSmoothedPos;
    private Quaternion buildPanelSmoothedRot = Quaternion.identity;

    [Header("Asynchronous Maze Generation")]
    [Tooltip("Max milliseconds of maze-building work per frame (Quest 72Hz frame = 13.9ms).")]
    public float mazeBuildFrameBudgetMs = 6.0f;
    [Tooltip("Distance in meters of the floating progress window in front of the head.")]
    public float buildPanelDistance = 1.15f;
    [Tooltip("Width in meters of the floating progress window.")]
    public float buildPanelWidth = 0.80f;

    bool BuildBudgetExceeded()
    {
        return buildFrameStopwatch.Elapsed.TotalMilliseconds >= buildFrameBudgetMs;
    }

    void AdvanceBuildProgress(int units, string status = null)
    {
        mazeBuildDoneUnits += units;
        if (status != null) mazeBuildStatusText = status;
        mazeBuildProgress01 = Mathf.Clamp01(mazeBuildDoneUnits / (float)Mathf.Max(1, mazeBuildTotalUnits));
    }

    /// <summary>Called at every yield point inside the build routines: refreshes the floating progress window.</summary>
    void OnBuildYield()
    {
        if (!isGeneratingMaze) return;
        // Throttle texture uploads (~20Hz) to keep GPU upload cost tiny on Quest
        if (Time.unscaledTime - lastProgressPanelFlushTime >= 0.05f)
        {
            lastProgressPanelFlushTime = Time.unscaledTime;
            DrawBuildProgressTopBar2D();
            FlushFramebufferWithPlayerWedge();
        }
    }

    /// <summary>Drains an IEnumerator synchronously (used at startup and for the desktop Tab style toggle).</summary>
    static void RunEnumeratorToCompletion(IEnumerator routine)
    {
        Stack<IEnumerator> stack = new Stack<IEnumerator>();
        stack.Push(routine);
        while (stack.Count > 0)
        {
            IEnumerator top = stack.Peek();
            if (top.MoveNext())
            {
                if (top.Current is IEnumerator nested) stack.Push(nested);
            }
            else
            {
                stack.Pop();
            }
        }
    }

    // custom: build a custom maze from these settings instead of the level
    IEnumerator GenerateNewMazeAsyncRoutine(int level, AmazingMazeData.CustomSettings? custom = null, int seed = 0)
    {
        isGeneratingMaze = true;
        mazeBuildProgress01 = 0f;
        mazeBuildDoneUnits = 0;
        mazeBuildTotalUnits = 1;
        mazeBuildStatusText = "Generating maze...";
        mazeBuildRevealCellsOnMap = true;
        lastProgressPanelFlushTime = -1f;

        DisableTeleportAndLocomotionDuringBuild(true);
        ShowBuildProgressPanel();
        DrawBuildProgressTopBar2D();
        FlushFramebufferWithPlayerWedge();
        yield return null;

        // ---- 1. Maze topology on a worker thread ----
        AmazingMazeData newData = new AmazingMazeData();
        System.Exception genError = null;
        var genTask = System.Threading.Tasks.Task.Run(() =>
        {
            try { if (custom.HasValue) newData.MakeCustomMaze(custom.Value, seed); else newData.MakeMaze(level, seed); }
            catch (System.Exception ex) { genError = ex; }
        });
        float genStart = Time.unscaledTime;
        while (!genTask.IsCompleted)
        {
            // Animate an indeterminate sweep during topology generation
            mazeBuildProgress01 = Mathf.Repeat((Time.unscaledTime - genStart) * 0.6f, 1f) * 0.05f;
            OnBuildYield();
            yield return null;
        }
        if (genError != null)
        {
            Debug.LogError("[AmazingMaze] Maze generation failed: " + genError);
            newData = new AmazingMazeData();
            if (custom.HasValue) newData.MakeCustomMaze(custom.Value, seed); else newData.MakeMaze(level, seed);
        }
        MazeData = newData;

        // ---- 2. Frame-sliced 3D geometry build under a hidden root ----
        buildFrameBudgetMs = Mathf.Max(1.5f, mazeBuildFrameBudgetMs);
        buildDestroyBatchSize = 600;
        buildFrameStopwatch.Restart();
        yield return BuildMazeGeometryRoutine(asyncHiddenBuild: true);

        // Restore synchronous defaults for any later sync rebuilds
        buildFrameBudgetMs = double.MaxValue;
        buildDestroyBatchSize = int.MaxValue;
        buildFrameStopwatch.Stop();

        mazeBuildStatusText = "Ready!";
        mazeBuildProgress01 = 1f;
        lastProgressPanelFlushTime = -1f;
        OnBuildYield();
        yield return null;

        // ---- Multiplayer: hold here (new maze still hidden) until every player has built it ----
        // The host says go once all are ready (or after a timeout), so everyone's maze rises together
        // and the race starts fair however long each device took to build.
        if (NetMazeBuilt != null && NetMazeBuilt(seed))
        {
            mazeBuildStatusText = "Waiting for other players...";
            lastProgressPanelFlushTime = -1f;
            float holdStart = Time.unscaledTime;
            while (netGoSeed != seed && !pendingNetworkMaze.HasValue && Time.unscaledTime - holdStart < NetHoldMaxSeconds)
            {
                OnBuildYield();
                yield return null;
            }
            if (netGoSeed != seed && !pendingNetworkMaze.HasValue) Debug.Log("[AmazingMaze] no go from the host after " + NetHoldMaxSeconds + " s: starting anyway");
            mazeBuildStatusText = "Go!";
            lastProgressPanelFlushTime = -1f;
            OnBuildYield();
        }

        // ---- 3. Swap: old maze sinks, player moves to start, new maze rises ----
        GameObject oldRoot = pendingOldMazeRoot;
        pendingOldMazeRoot = null;
        if (oldRoot != null)
            yield return AnimateMazeRootVerticalScale(oldRoot, 1f, 0.02f, 0.45f);
        if (oldRoot != null) Destroy(oldRoot);

        HideBuildProgressPanel();

        if (xrRigRoot != null && leftWristTransform != null)
            Build3DWristMapTablet(leftWristTransform);
        RepositionPlayerAtStart();

        mazeRoot.transform.localScale = new Vector3(1f, 0.02f, 1f);
        mazeRoot.SetActive(true);
        IgnoreStairFloorCollisionsForPlayer();
        UpdateNonEuclideanTunnelState();
        mazeBuildRevealCellsOnMap = false;
        isGeneratingMaze = false;   // Map/wedge rendering resumes normally from here
        UpdateBreadcrumbsAnd2DMap();
        isGeneratingMaze = true;    // Keep gameplay paused during the rise animation

        yield return AnimateMazeRootVerticalScale(mazeRoot, 0.02f, 1f, 0.85f);
        mazeRoot.transform.localScale = Vector3.one;
        Physics.SyncTransforms();
        if (nonEuclideanShadowPass != null) nonEuclideanShadowPass.MarkDirty(); // maze is now at full height: re-render the shadow map

        ResetMazeTimerAndSolution();
        DisableTeleportAndLocomotionDuringBuild(false);
        isGeneratingMaze = false;
        mazeGenerationCoroutine = null;
        UpdateBreadcrumbsAnd2DMap();
        StartPendingNetworkMaze(); // someone picked another maze while this one was being built
    }

    IEnumerator AnimateMazeRootVerticalScale(GameObject root, float fromY, float toY, float duration)
    {
        if (root == null) yield break;
        float t = 0f;
        while (t < duration && root != null)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / duration);
            float eased = k * k * (3f - 2f * k);
            root.transform.localScale = new Vector3(1f, Mathf.Lerp(fromY, toY, eased), 1f);
            yield return null;
        }
        if (root != null) root.transform.localScale = new Vector3(1f, toY, 1f);
    }

    readonly List<Behaviour> buildDisabledLocomotion = new List<Behaviour>();

    void DisableTeleportAndLocomotionDuringBuild(bool disable)
    {
        if (disable)
        {
            buildDisabledLocomotion.Clear();
            if (xrRigRoot == null) return;
            foreach (MonoBehaviour mb in xrRigRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null || !mb.enabled) continue;
                string n = mb.GetType().Name;
                // Movement providers only; head tracking (TrackedPoseDriver) and controllers stay live
                if (n.Contains("MoveProvider") || n.Contains("TeleportationProvider") || n.Contains("TurnProvider"))
                {
                    mb.enabled = false;
                    buildDisabledLocomotion.Add(mb);
                }
            }
        }
        else
        {
            for (int i = 0; i < buildDisabledLocomotion.Count; i++)
                if (buildDisabledLocomotion[i] != null) buildDisabledLocomotion[i].enabled = true;
            buildDisabledLocomotion.Clear();
        }
    }

    void ShowBuildProgressPanel()
    {
        if (activePlayerHeadOrBody == null) return;
        if (buildProgressPanel == null)
        {
            buildProgressPanel = new GameObject("Mac1984_BuildProgressWindow");

            GameObject bezel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bezel.name = "Bezel";
            Destroy(bezel.GetComponent<Collider>());
            bezel.transform.SetParent(buildProgressPanel.transform, false);
            bezel.GetComponent<Renderer>().sharedMaterial = FlatUiBezelMaterial();

            GameObject screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
            screen.name = "Screen";
            Destroy(screen.GetComponent<Collider>());
            screen.transform.SetParent(buildProgressPanel.transform, false);
            buildProgressPanelMaterial = new Material(FindPureUnlitTextureShader());
            ConfigurePureUnlitMaterial(buildProgressPanelMaterial);
            screen.GetComponent<Renderer>().sharedMaterial = buildProgressPanelMaterial;
        }

        LayoutBuildProgressPanel();
        buildProgressPanel.SetActive(true);
        UpdateMazeBuildProgressPanelPose(true);
    }

    void LayoutBuildProgressPanel()
    {
        if (buildProgressPanel == null) return;
        float aspect = (fbWidth > 0) ? (float)fbHeight / fbWidth : 0.75f;
        float w = buildPanelWidth;
        float h = w * aspect;
        Transform bezel = buildProgressPanel.transform.Find("Bezel");
        Transform screen = buildProgressPanel.transform.Find("Screen");
        if (bezel != null)
        {
            bezel.localPosition = new Vector3(0f, 0f, 0.006f);
            bezel.localScale = new Vector3(w + 0.02f, h + 0.02f, 0.01f);
        }
        if (screen != null)
        {
            screen.localPosition = Vector3.zero;
            screen.localScale = new Vector3(w, h, 1f);
        }
        if (buildProgressPanelMaterial != null) buildProgressPanelMaterial.mainTexture = mac2DMapTex;
    }

    void HideBuildProgressPanel()
    {
        if (buildProgressPanel != null) buildProgressPanel.SetActive(false);
    }

    /// <summary>Lazy-follow placement: the window drifts to stay in front of the head (comfortable in VR).</summary>
    void UpdateMazeBuildProgressPanelPose(bool snap)
    {
        if (buildProgressPanel == null || !buildProgressPanel.activeSelf || activePlayerHeadOrBody == null) return;
        Transform head = activePlayerHeadOrBody;
        Vector3 flatFwd = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (flatFwd.sqrMagnitude < 1e-4f) flatFwd = Vector3.ProjectOnPlane(head.up, Vector3.up);
        flatFwd.Normalize();

        Vector3 targetPos = head.position + flatFwd * buildPanelDistance + Vector3.down * 0.08f;
        Quaternion targetRot = Quaternion.LookRotation(flatFwd, Vector3.up);

        if (snap)
        {
            buildPanelSmoothedPos = targetPos;
            buildPanelSmoothedRot = targetRot;
        }
        else
        {
            float k = 1f - Mathf.Exp(-Time.deltaTime * 4.0f);
            buildPanelSmoothedPos = Vector3.Lerp(buildPanelSmoothedPos, targetPos, k);
            buildPanelSmoothedRot = Quaternion.Slerp(buildPanelSmoothedRot, targetRot, k);
        }
        buildProgressPanel.transform.SetPositionAndRotation(buildPanelSmoothedPos, buildPanelSmoothedRot);
    }

    /// <summary>Draws "Building maze..." plus a classic Mac striped progress bar into the 36px title bar.</summary>
    void DrawBuildProgressTopBar2D()
    {
        if (fbPixels == null) return;
        FillRectFB(0, 0, fbWidth, TOP_BAR_HEIGHT, 0);
        FillRectFB(0, 0, fbWidth, 2, 1);
        FillRectFB(0, TOP_BAR_HEIGHT - 2, fbWidth, 2, 1);
        FillRectFB(0, 0, 2, TOP_BAR_HEIGHT, 1);
        FillRectFB(fbWidth - 2, 0, 2, TOP_BAR_HEIGHT, 1);

        string label = string.IsNullOrEmpty(mazeBuildStatusText) ? "Building maze..." : mazeBuildStatusText;
        int textY = (TOP_BAR_HEIGHT - 14) / 2;
        DrawChicagoTextFB(12, textY, label, 1);

        int labelW = MeasureChicagoText("Building walls...") + 24;
        int barX = Mathf.Max(labelW, 150);
        int barW = fbWidth - barX - 14;
        int barH = 14;
        int barY = (TOP_BAR_HEIGHT - barH) / 2;
        if (barW < 20) return;

        // 1px black frame, white interior, filled with black up to progress
        FillRectFB(barX, barY, barW, 1, 1);
        FillRectFB(barX, barY + barH - 1, barW, 1, 1);
        FillRectFB(barX, barY, 1, barH, 1);
        FillRectFB(barX + barW - 1, barY, 1, barH, 1);
        int innerW = barW - 4;
        int filled = Mathf.RoundToInt(innerW * mazeBuildProgress01);
        FillRectFB(barX + 2, barY + 2, filled, barH - 4, 1);
    }

    IEnumerator BuildMazeGeometryRoutine(bool asyncHiddenBuild)
    {
        // Ensure upper narrow walkway (including its 0.12m floor slab thickness) always sits cleanly above lower archway roofs and edge bars
        upperFloorY = Mathf.Max(upperFloorY, tunnelArchHeight + 0.25f);
        lastBuiltStyle = architectureStyle;

        GameObject previousRoot = mazeRoot;
        mazeRoot = new GameObject("MazeGeometryRoot");
        builtCurveTessStep = 0f;
        if (asyncHiddenBuild)
        {
            // Build invisibly; old maze stays visible until the swap
            mazeRoot.SetActive(false);
            if (pendingOldMazeRoot != null && pendingOldMazeRoot != previousRoot) Destroy(pendingOldMazeRoot);
            pendingOldMazeRoot = previousRoot;
        }
        else if (previousRoot != null)
        {
            previousRoot.SetActive(false); // remove old colliders from physics immediately; Destroy() is deferred to end of frame
            Destroy(previousRoot);
        }

        breadcrumbMeshes.Clear();
        rampBreadcrumbMeshes.Clear();
        stairFloorColliders.Clear();
        walkableTeleportColliders.Clear();
        bridgeCells.Clear();
        lastBridgeSortLayer = -1;

        int rawMazeW = MazeData.MaxCol * TILE_STRIDE + 1;
        int rawMazeH = MazeData.MaxRow * TILE_STRIDE + 1;
        int canvasW = Mathf.Max(MIN_CANVAS_W, rawMazeW + MARGIN_X * 2);

        // Small mazes are drawn at a whole-number zoom (every map pixel becomes a 2x2, 3x3... block) so they
        // fill the wrist map. The map area may grow taller, up to MAX_MAP_AREA_H, to allow a bigger zoom.
        mapZoom = 1;
        for (int z = 4; z >= 2; z--)
        {
            if (rawMazeW * z + 2 * z + MARGIN_X * 2 <= canvasW && rawMazeH * z + 2 * z + MARGIN_Y * 2 <= MAX_MAP_AREA_H)
            {
                mapZoom = z;
                break;
            }
        }
        int zoomedW = rawMazeW * mapZoom;
        int zoomedH = rawMazeH * mapZoom;
        int canvasMazeAreaH = Mathf.Max(MIN_MAP_AREA_H, zoomedH + 2 * mapZoom + MARGIN_Y * 2);
        mazeOffsetX = (canvasW - zoomedW) / 2;
        mazeOffsetY = TOP_BAR_HEIGHT + (canvasMazeAreaH - zoomedH) / 2;

        InitFramebuffer(canvasW, TOP_BAR_HEIGHT + canvasMazeAreaH + BOT_BAR_HEIGHT);

        int minR = fillUnoccupiedWithCheckerboard ? 0 : 1;
        int maxR = fillUnoccupiedWithCheckerboard ? MazeData.MaxRow + 1 : MazeData.MaxRow;
        int minC = fillUnoccupiedWithCheckerboard ? 0 : 1;
        int maxC = fillUnoccupiedWithCheckerboard ? MazeData.MaxCol + 1 : MazeData.MaxCol;

        int cellUnits = (maxR - minR + 1) * (maxC - minC + 1);
        int wallUnits = (MazeData.MaxRow + 1) * 3;
        int combineUnits = 64;
        mazeBuildTotalUnits = cellUnits + wallUnits + combineUnits;
        mazeBuildDoneUnits = 0;

        if (asyncHiddenBuild && mazeBuildRevealCellsOnMap)
        {
            // Empty Mac desktop gray canvas: the maze is drawn in cell-by-cell as it is built
            FillGrayRectFB(0, 0, fbWidth, fbHeight);
            DrawBottomButtonsBar2D();
            LayoutBuildProgressPanel();
            mazeBuildStatusText = "Building floors...";
            OnBuildYield();
        }

        for (int r = minR; r <= maxR; r++)
        {
            for (int c = minC; c <= maxC; c++)
            {
                bool insideGrid = (r >= 1 && r <= MazeData.MaxRow && c >= 1 && c <= MazeData.MaxCol);
                BuildSingleMazeCell(r, c, insideGrid);
                if (asyncHiddenBuild && insideGrid && mazeBuildRevealCellsOnMap) DrawSquare2D(r, c);
                AdvanceBuildProgress(1);

                if (BuildBudgetExceeded())
                {
                    OnBuildYield();
                    yield return null;
                    buildFrameStopwatch.Restart();
                }
            }
        }

        if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
        {
            mazeBuildStatusText = "Building walls...";
            yield return BuildSeamlessFlatWallsWithPhysicalOutlinesRoutine();
        }
        else
        {
            AdvanceBuildProgress(wallUnits);
        }

        if (asyncHiddenBuild && mazeBuildRevealCellsOnMap)
        {
            // Maze outline frame around the finished map
            DrawMazeOutlineFrame2D();
        }

        float markerOffsetY = Mathf.Max(0.55f, wallHeight * 0.65f);
        float startY = GetLayerBaseFloorY(MazeData.StartPos.layer) + markerOffsetY;
        float endY   = GetLayerBaseFloorY(MazeData.EndPos.layer) + markerOffsetY;
        startMarkerRenderer = SpawnMarkerPrimitive(PrimitiveType.Sphere, MazeData.StartPos.r, MazeData.StartPos.c, startY, "StartSphere_Marker");
        endMarkerRenderer   = SpawnMarkerPrimitive(PrimitiveType.Cube, MazeData.EndPos.r, MazeData.EndPos.c, endY, "GoalCube_Marker");

        mazeBuildStatusText = "Optimizing meshes...";
        yield return CombineStaticMazeMeshesRoutine(combineUnits);
        ApplyBridgeInteriorShadowFlags();
        RegisterSingleCombinedTeleportationArea();
        yield return TessellateMazeForCurvedSpaceRoutine();
        RegisterNonEuclideanShadowCasters();
        if (worldCurve != null) worldCurve.RefreshCullingBounds();
    }

    // Curved space bends meshes only at their vertices, so cut the maze along a world grid fine enough
    // for the current radius (see A3DCurveTessellator). Skipped while flat; finer cuts are added in place
    // if the curve is later made tighter.
    IEnumerator TessellateMazeForCurvedSpaceRoutine()
    {
        if (mazeRoot == null || curvedSpaceMode == A3DWorldCurve.CurveMode.Off) yield break;
        float step = A3DWorldCurve.TessellationStepFor(A3DWorldCurve.TightestRadius(CurrentCurveShape()), cellSize);
        if (builtCurveTessStep > 0f && builtCurveTessStep <= step + 1e-4f) yield break;

        MeshFilter[] filters = mazeRoot.GetComponentsInChildren<MeshFilter>(true);
        var users = new Dictionary<Mesh, int>();
        foreach (MeshFilter f in filters)
            if (f != null && f.sharedMesh != null) users[f.sharedMesh] = (users.TryGetValue(f.sharedMesh, out int u) ? u : 0) + 1;
        foreach (MeshCollider mc in mazeRoot.GetComponentsInChildren<MeshCollider>(true))
            if (mc != null && mc.sharedMesh != null) users[mc.sharedMesh] = (users.TryGetValue(mc.sharedMesh, out int u) ? u : 0) + 1000;

        int cutCount = 0;
        for (int i = 0; i < filters.Length; i++)
        {
            if ((i & 15) == 0 && BuildBudgetExceeded())
            {
                OnBuildYield();
                yield return null;
                buildFrameStopwatch.Restart();
            }
            MeshFilter mf = filters[i];
            if (mf == null || mf.sharedMesh == null) continue;
            MeshRenderer mr = mf.GetComponent<MeshRenderer>();
            if (mr == null) continue;
            if (!A3DCurveTessellator.NeedsCut(A3DWorldCurve.FlatWorldBounds(mr), step)) continue;

            Mesh old = mf.sharedMesh;
            Mesh cut = A3DCurveTessellator.Cut(old, mf.transform.localToWorldMatrix, step);
            if (cut == null) continue;
            mf.sharedMesh = cut;
            cutCount++;

            string n = old.name;
            bool runtimeMesh = n.EndsWith("(Clone)", StringComparison.Ordinal) || n.EndsWith("_Mesh", StringComparison.Ordinal) ||
                               n.EndsWith("_Curved", StringComparison.Ordinal) || n.StartsWith("CombinedMesh", StringComparison.Ordinal);
            if (runtimeMesh && users.TryGetValue(old, out int count) && count == 1) Destroy(old);
        }
        builtCurveTessStep = step;
        if (nonEuclideanShadowPass != null) nonEuclideanShadowPass.MarkDirty();
        Debug.Log($"[CurvedSpace] cut {cutCount} maze meshes on a {step:0.##} m grid");
    }

    // Applies a curved-space change made in game: remembers it and cuts the maze finer if needed.
    void OnCurvedSpaceChanged()
    {
        SaveCurvedSpaceSettings();
        if (!isGeneratingMaze) RunEnumeratorToCompletion(TessellateMazeForCurvedSpaceRoutine());
        if (worldCurve != null) worldCurve.RefreshCullingBounds();
        var sh = CurrentCurveShape();
        Debug.Log($"[CurvedSpace] {curvedSpaceMode}, axis {curvedSpaceAxis}, covers {curvedSpaceCoverageDegrees:0} deg, radius {Mathf.Abs(sh.radius):0.#} m, tube {Mathf.Abs(sh.tube):0.#} m, bend {(curvedSpaceBendDown ? "down" : "up")}");
    }

    void LoadCurvedSpaceSettings()
    {
        string k = PREFS_PREFIX + "Curve_";
        if (!PlayerPrefs.HasKey(k + "mode")) return;
        int m = PlayerPrefs.GetInt(k + "mode", (int)curvedSpaceMode);
        curvedSpaceMode = Array.IndexOf(A3DWorldCurve.CycleOrder, (A3DWorldCurve.CurveMode)m) >= 0 ? (A3DWorldCurve.CurveMode)m : A3DWorldCurve.CurveMode.Cylinder;
        curvedSpaceCoverageDegrees = Mathf.Clamp(PlayerPrefs.GetFloat(k + "coverage", curvedSpaceCoverageDegrees), 10f, 300f);
        curvedSpaceBendDown = PlayerPrefs.GetInt(k + "down", curvedSpaceBendDown ? 1 : 0) != 0;
        curvedSpaceAxis = (A3DWorldCurve.CurveAxis)Mathf.Clamp(PlayerPrefs.GetInt(k + "axis", (int)curvedSpaceAxis), 0, 2);
    }

    void SaveCurvedSpaceSettings()
    {
        string k = PREFS_PREFIX + "Curve_";
        PlayerPrefs.SetInt(k + "mode", (int)curvedSpaceMode);
        PlayerPrefs.SetFloat(k + "coverage", curvedSpaceCoverageDegrees);
        PlayerPrefs.SetInt(k + "down", curvedSpaceBendDown ? 1 : 0);
        PlayerPrefs.SetInt(k + "axis", (int)curvedSpaceAxis);
        PlayerPrefs.Save();
    }

    // Black bezel for the wrist map and build window. The maze's black edge material bends with curved
    // space, which pulled the bezel a centimetre or so toward the eye, in front of the map screen.
    private Material flatUiBezelMaterial;
    Material FlatUiBezelMaterial()
    {
        if (flatUiBezelMaterial == null && blackEdgeMaterial != null)
        {
            flatUiBezelMaterial = new Material(blackEdgeMaterial) { name = "UIBezel_FlatMat" };
            if (flatUiBezelMaterial.HasProperty("_A3DCurveAmount")) flatUiBezelMaterial.SetFloat("_A3DCurveAmount", 0f);
        }
        return flatUiBezelMaterial != null ? flatUiBezelMaterial : blackEdgeMaterial;
    }

    void EnsureWorldCurve()
    {
        if (worldCurve == null) worldCurve = GetComponent<A3DWorldCurve>();
        if (worldCurve == null) worldCurve = gameObject.AddComponent<A3DWorldCurve>();
        worldCurve.builder = this;
    }

    void HandleCurvedSpaceHotkeys()
    {
        bool changed = false;
        if (DesktopInput.KeyDown(KeyCode.C))
        {
            int idx = Array.IndexOf(A3DWorldCurve.CycleOrder, curvedSpaceMode);
            curvedSpaceMode = A3DWorldCurve.CycleOrder[(idx + 1) % A3DWorldCurve.CycleOrder.Length];
            changed = true;
        }
        if (DesktopInput.KeyDown(KeyCode.X)) { curvedSpaceAxis = (A3DWorldCurve.CurveAxis)(((int)curvedSpaceAxis + 1) % 3); changed = true; }
        if (DesktopInput.KeyDown(KeyCode.Minus) || DesktopInput.KeyDown(KeyCode.Equals))
        {
            int i = NearestPreset(SPACE_COVERAGE_PRESETS, curvedSpaceCoverageDegrees);
            i = Mathf.Clamp(i + (DesktopInput.KeyDown(KeyCode.Equals) ? 1 : -1), 0, SPACE_COVERAGE_PRESETS.Length - 1);
            curvedSpaceCoverageDegrees = SPACE_COVERAGE_PRESETS[i];
            changed = true;
        }
        if (DesktopInput.KeyDown(KeyCode.B)) { curvedSpaceBendDown = !curvedSpaceBendDown; changed = true; }
        if (changed)
        {
            OnCurvedSpaceChanged();
            RenderEntireMaze2D();
        }
    }

    void BuildSingleMazeCell(int r, int c, bool insideGrid)
    {
        bool isRampCell = insideGrid && MazeData.IsRamp(r, c);
        int wBaseOpen   = insideGrid ? (MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BASE) & 0x0F) : 0;
        int wBridgeOpen = insideGrid ? (MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BRIDGE) & 0x0F) : 0;
        int nBaseOpen   = insideGrid ? (MazeData.GetSquare(r, c, AmazingMazeData.LAYER_NARROW_BASE) & 0x0F) : 0;
        int nBridgeOpen = insideGrid ? (MazeData.GetSquare(r, c, AmazingMazeData.LAYER_NARROW_BRIDGE) & 0x0F) : 0;

        if (isRampCell)
        {
            BuildTaperedRampStairsCell(r, c, wBaseOpen, nBaseOpen);
            return;
        }

        // 1. LOWER WIDE PLANE (y = 0m)
        if (wBaseOpen == 0 && wBridgeOpen == 0)
        {
            if (fillUnoccupiedWithCheckerboard)
                BuildUnoccupiedCheckerboardCell(r, c);
        }
        else if (wBridgeOpen != 0)
        {
            BuildSimultaneousNonEuclideanBridgeCell(r, c, wBaseOpen, wBridgeOpen, isNarrowPlane: false);
        }
        else
        {
            BuildWideCellFloorAndBreadcrumbs(mazeRoot.transform, r, c, AmazingMazeData.LAYER_WIDE_BASE, whiteFloorMaterial, blackBreadcrumbMaterial, true);
            if (architectureStyle == WallArchitectureStyle.CycladicRounded)
                BuildCycladicCellWalls(r, c, wBaseOpen);
            if (MazeData.IsCoveredTunnel(r, c))
                BuildCoveredTunnelShell(r, c, wBaseOpen);
        }

        // 2. UPPER NARROW PLANE (y = upperFloorY)
        if (nBridgeOpen != 0)
        {
            BuildSimultaneousNonEuclideanBridgeCell(r, c, nBaseOpen, nBridgeOpen, isNarrowPlane: true);
        }
        else if (nBaseOpen != 0)
        {
            BuildUpperNarrowCorridorCell(r, c, nBaseOpen);
        }
    }

    void RepositionPlayerAtStart()
    {
        float startY = GetLayerBaseFloorY(MazeData.StartPos.layer);
        byte startMask = MazeData.GetSquare(MazeData.StartPos.r, MazeData.StartPos.c, MazeData.StartPos.layer);
        float startYaw = 0f;
        if ((startMask & (1 << AmazingMazeData.DIR_RIGHT)) != 0) startYaw = 90f;
        else if ((startMask & (1 << AmazingMazeData.DIR_DOWN)) != 0) startYaw = 180f;
        else if ((startMask & (1 << AmazingMazeData.DIR_LEFT)) != 0) startYaw = -90f;

        if (xrRigRoot != null)
        {
            Vector3 destWorld = CellToWorldCenter(MazeData.StartPos.r, MazeData.StartPos.c, startY + 0.02f);
            Vector3 headOffset = (activePlayerHeadOrBody != null) ? (activePlayerHeadOrBody.position - xrRigRoot.position) : Vector3.zero;
            headOffset.y = 0f;
            SetXRRigPositionAndSync(destWorld - headOffset);
            xrRigRoot.eulerAngles = new Vector3(0f, startYaw, 0f);
        }
        else if (activePlayerHeadOrBody != null)
        {
            CharacterController cc = activePlayerHeadOrBody.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            activePlayerHeadOrBody.position = CellToWorldCenter(MazeData.StartPos.r, MazeData.StartPos.c, startY + 0.05f);
            activePlayerHeadOrBody.eulerAngles = new Vector3(0f, startYaw, 0f);
            Physics.SyncTransforms();
            if (cc != null) cc.enabled = true;
        }
    }

    public float GetLayerBaseFloorY(int subLayer)
    {
        return AmazingMazeData.IsWideSubLayer(subLayer) ? 0f : upperFloorY;
    }

    public static Vector3 DirToWorldVec(int dir)
    {
        switch (dir)
        {
            case AmazingMazeData.DIR_LEFT:  return new Vector3(-1f, 0f, 0f);
            case AmazingMazeData.DIR_DOWN:  return new Vector3(0f, 0f, -1f);
            case AmazingMazeData.DIR_RIGHT: return new Vector3(1f, 0f, 0f);
            case AmazingMazeData.DIR_UP:    return new Vector3(0f, 0f, 1f);
            default:                        return Vector3.forward;
        }
    }

    public float GetTargetPlayerFloorY(Vector3 worldPos)
    {
        if (MazeData == null) return 0f;
        int pr = MazeData.PlayerPos.r;
        int pc = MazeData.PlayerPos.c;
        var (curR, curC) = WorldToCell(worldPos);

        int rampR = -1, rampC = -1;
        if (MazeData.IsRamp(pr, pc))
        {
            rampR = pr;
            rampC = pc;
        }
        else if (MazeData.IsRamp(curR, curC) && (Mathf.Abs(curR - pr) + Mathf.Abs(curC - pc) <= 1))
        {
            rampR = curR;
            rampC = curC;
        }

        if (rampR != -1)
        {
            int wMask = MazeData.GetSquare(rampR, rampC, AmazingMazeData.LAYER_WIDE_BASE) & 0x0F;
            int nMask = MazeData.GetSquare(rampR, rampC, AmazingMazeData.LAYER_NARROW_BASE) & 0x0F;
            int wideDir = 0, narrowDir = 2;
            for (int d = 0; d < 4; d++)
            {
                if ((wMask & (1 << d)) != 0) wideDir = d;
                if ((nMask & (1 << d)) != 0) narrowDir = d;
            }

            Vector3 rel = worldPos - CellToWorldCenter(rampR, rampC, 0f);
            float halfCell = cellSize * 0.5f;
            Vector3 vecW = DirToWorldVec(wideDir);
            Vector3 vecN = DirToWorldVec(narrowDir);

            if (narrowDir == AmazingMazeData.DirOpp(wideDir))
            {
                float distAlongNarrow = Vector3.Dot(rel, vecN);
                float t = Mathf.Clamp01((distAlongNarrow + halfCell) / cellSize);
                return t * upperFloorY;
            }
            else
            {
                float u = Vector3.Dot(rel, vecW);
                float v = Vector3.Dot(rel, vecN);
                float p1 = Mathf.Clamp01((halfCell - u) / halfCell) * 0.5f;
                float p2 = Mathf.Clamp01(v / halfCell) * 0.5f;
                return Mathf.Clamp01(p1 + p2) * upperFloorY;
            }
        }

        return GetLayerBaseFloorY(MazeData.PlayerPos.layer);
    }

    // Desktop: Caps Lock locks running on (and off again), following the keyboard's Caps Lock light.
    // Shift still toggles in between. Where the lock state can't be read, pressing Caps Lock toggles.
    private int lastCapsLockState = -1; // -1 = not read yet
    void FollowCapsLockForRun()
    {
        if (DesktopInput.CapsLockState(out bool capsOn))
        {
            int s = capsOn ? 1 : 0;
            if (s != lastCapsLockState)
            {
                bool first = lastCapsLockState < 0;
                lastCapsLockState = s;
                if (first && !capsOn) return; // starting with Caps Lock off leaves run mode alone
                if (isRunMode != capsOn) ToggleRunMode();
            }
        }
        else if (DesktopInput.KeyDown(KeyCode.CapsLock))
        {
            ToggleRunMode();
        }
    }

    public void ToggleRunMode()
    {
        isRunMode = !isRunMode;
        ApplyMoveSpeedToXR();
        FlushFramebufferWithPlayerWedge();
    }

    void ApplyMoveSpeedToXR()
    {
        float targetSpeed = isRunMode ? runSpeed : walkSpeed;
        foreach (MonoBehaviour mp in moveProviders)
        {
            if (mp == null) continue;
            Type t = mp.GetType();
            PropertyInfo p = t.GetProperty("moveSpeed", BindingFlags.Public | BindingFlags.Instance);
            p?.SetValue(mp, targetSpeed);

            // Disable built-in gravity so XRI does not fight stair & upper-plane elevation tracking
            PropertyInfo gravProp = t.GetProperty("useGravity", BindingFlags.Public | BindingFlags.Instance);
            gravProp?.SetValue(mp, false);
        }
    }

    void PollJoystickHatRunToggleSafe()
    {
        bool hatClicked = false;

        try
        {
            var rightHand = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
            var leftHand  = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.LeftHand);

            if (rightHand.isValid)
            {
                if (rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxisClick, out bool rStick) && rStick) hatClicked = true;
                if (rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool rBtn) && rBtn) hatClicked = true;
            }
            if (leftHand.isValid)
            {
                if (leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxisClick, out bool lStick) && lStick) hatClicked = true;
                if (leftHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool lBtn) && lBtn) hatClicked = true;
            }

            if (!hatClicked)
            {
                Type xrControllerType = Type.GetType("UnityEngine.InputSystem.XR.XRController, Unity.InputSystem");
                Type inputControlType = Type.GetType("UnityEngine.InputSystem.InputControl, Unity.InputSystem");
                MethodInfo tryGetChild = inputControlType?.GetMethod("TryGetChildControl", new Type[] { typeof(string) });

                if (xrControllerType != null && tryGetChild != null)
                {
                    foreach (string handPropName in new string[] { "leftHand", "rightHand" })
                    {
                        object handDev = xrControllerType.GetProperty(handPropName, BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                        if (handDev != null)
                        {
                            foreach (string ctrlName in new string[] { "thumbstickClicked", "primaryButton", "secondaryButton" })
                            {
                                object ctrl = tryGetChild.Invoke(handDev, new object[] { ctrlName });
                                if (ctrl != null)
                                {
                                    var isPressedProp = ctrl.GetType().GetProperty("isPressed");
                                    if (isPressedProp != null && (bool)isPressedProp.GetValue(ctrl))
                                    {
                                        hatClicked = true;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
        catch { }

        if (hatClicked && !hatClickWasPressed)
        {
            ToggleRunMode();
        }
        hatClickWasPressed = hatClicked;
    }

    /* ============================================================================
     * FRONT-TO-BACK STENCIL PORTAL SORTING & COLLIDER CONTROLLER
     * ============================================================================ */
    void UpdateBridgeRenderQueuesFrontToBack(bool force = false)
    {
        if (bridgeCells.Count == 0 || activePlayerHeadOrBody == null) return;

        Vector3 camPos = activePlayerHeadOrBody.position;
        int pr = MazeData.PlayerPos.r;
        int pc = MazeData.PlayerPos.c;
        int pLayer = MazeData.PlayerPos.layer;
        int playerPlaneBase = AmazingMazeData.BaseLayerOfPlane(pLayer);

        if (!force && pLayer == lastBridgeSortLayer && (camPos - lastBridgeSortPos).sqrMagnitude < 0.0025f)
            return;

        lastBridgeSortPos = camPos;
        lastBridgeSortLayer = pLayer;

        sortedBridgeList.Clear();
        foreach (var kvp in bridgeCells)
            sortedBridgeList.Add(kvp.Value);

        sortedBridgeList.Sort((a, b) =>
        {
            float da = (a.worldCenter - camPos).sqrMagnitude;
            float db = (b.worldCenter - camPos).sqrMagnitude;
            return da.CompareTo(db);
        });

        for (int i = 0; i < sortedBridgeList.Count; i++)
        {
            BridgeCellInstance br = sortedBridgeList[i];
            float absDX = Mathf.Abs(camPos.x - br.worldCenter.x);
            float absDZ = Mathf.Abs(camPos.z - br.worldCenter.z);

            float portalOuterDist = br.archHalfSpan + br.archWallThick * 0.5f;
            float thresholdDist = portalOuterDist + 0.28f;
            float corridorHalfWidth = (br.archHalfSpan - br.archWallThick * 0.5f) + 0.15f;

            // A ramp cell next to the crossing carries the upper plane's layer as soon as the head
            // crosses into it, but its foot is still on the crossing's floor. Count it as the same
            // plane, or the crossing drops back to portal mode while the head sits in its doorway
            // and the active tunnel's walls vanish.
            bool onSamePlane = (playerPlaneBase == br.planeBaseLayer)
                || RampFootOpensInto(pr, pc, br.r, br.c, br.planeBaseLayer);
            bool inCellGrid = onSamePlane && (pr == br.r && pc == br.c);
            bool atNSThreshold = onSamePlane && (absDX <= corridorHalfWidth && absDZ <= thresholdDist);
            bool atEWThreshold = onSamePlane && (absDZ <= corridorHalfWidth && absDX <= thresholdDist);

            // Check if the player is inside the bridge OR standing right at its active entrance threshold on the same plane
            bool activeIsNS = (inCellGrid) ? (pLayer == br.nsSubLayer) : (absDZ >= absDX);
            bool playerInsideOrAtThreshold = inCellGrid || (activeIsNS && atNSThreshold) || (!activeIsNS && atEWThreshold);

            int baseQ = 2005 + i * 10;

            if (playerInsideOrAtThreshold)
            {
                foreach (var pq in br.portalQuads)
                    if (pq != null && pq.activeSelf) pq.SetActive(false);

                ConfigureCellTunnelMaterials(br.cellWallNS, br.cellFloorNS, br.cellCrumbNS, br.cellEdgeNS, activeIsNS ? 8 : 1, 2002);
                ConfigureCellTunnelMaterials(br.cellWallEW, br.cellFloorEW, br.cellCrumbEW, br.cellEdgeEW, activeIsNS ? 1 : 8, 2002);
            }
            else
            {
                foreach (var pq in br.portalQuads)
                    if (pq != null && !pq.activeSelf) pq.SetActive(true);

                bool nsDoorIsCloser = (absDZ >= absDX);

                if (nsDoorIsCloser)
                {
                    if (br.cellPortalNS.renderQueue != baseQ) br.cellPortalNS.renderQueue = baseQ;
                    ConfigureCellTunnelMaterials(br.cellWallNS, br.cellFloorNS, br.cellCrumbNS, br.cellEdgeNS, 3, baseQ + 1);
                    if (br.cellPortalEW.renderQueue != baseQ + 2) br.cellPortalEW.renderQueue = baseQ + 2;
                    ConfigureCellTunnelMaterials(br.cellWallEW, br.cellFloorEW, br.cellCrumbEW, br.cellEdgeEW, 3, baseQ + 3);
                }
                else
                {
                    if (br.cellPortalEW.renderQueue != baseQ) br.cellPortalEW.renderQueue = baseQ;
                    ConfigureCellTunnelMaterials(br.cellWallEW, br.cellFloorEW, br.cellCrumbEW, br.cellEdgeEW, 3, baseQ + 1);
                    if (br.cellPortalNS.renderQueue != baseQ + 2) br.cellPortalNS.renderQueue = baseQ + 2;
                    ConfigureCellTunnelMaterials(br.cellWallNS, br.cellFloorNS, br.cellCrumbNS, br.cellEdgeNS, 3, baseQ + 3);
                }
            }
        }
    }

    // True when (rr, rc) is a ramp cell right next to (tr, tc) whose end on planeBase opens into it.
    bool RampFootOpensInto(int rr, int rc, int tr, int tc, int planeBase)
    {
        if (Mathf.Abs(rr - tr) + Mathf.Abs(rc - tc) != 1 || !MazeData.IsRamp(rr, rc)) return false;
        int dir = tc < rc ? AmazingMazeData.DIR_LEFT
                : tr > rr ? AmazingMazeData.DIR_DOWN
                : tc > rc ? AmazingMazeData.DIR_RIGHT
                : AmazingMazeData.DIR_UP;
        return MazeData.MemberOf(dir, rr, rc, planeBase);
    }

    void ConfigureCellTunnelMaterials(Material wallM, Material floorM, Material crumbM, Material edgeM, int stencilComp, int queue)
    {
        SetStencilAndQueueIfChanged(wallM, stencilComp, queue);
        SetStencilAndQueueIfChanged(floorM, stencilComp, queue);
        SetStencilAndQueueIfChanged(crumbM, stencilComp, queue);
        SetStencilAndQueueIfChanged(edgeM, stencilComp, queue);
    }

    static void SetStencilAndQueueIfChanged(Material m, int stencilComp, int queue)
    {
        if (m == null) return;
        // The ShadowCaster pass also draws the camera depth texture used for screen-space shadows,
        // and it ignores stencil. A tunnel set to Never (1) must not leave its walls in that depth,
        // or it blocks the view out of the active tunnel and shadows everything past the doorway.
        bool wantDepth = stencilComp != 1;
        if (m.GetShaderPassEnabled("ShadowCaster") != wantDepth)
            m.SetShaderPassEnabled("ShadowCaster", wantDepth);
        if (m.GetInt("_StencilComp") != stencilComp)
            m.SetInt("_StencilComp", stencilComp);
        if (m.renderQueue != queue)
            m.renderQueue = queue;
    }

    void UpdateNonEuclideanTunnelState()
    {
        if (bridgeCells.Count == 0) return;

        int pr = MazeData.PlayerPos.r;
        int pc = MazeData.PlayerPos.c;
        int pLayer = MazeData.PlayerPos.layer;

        var distMap = new Dictionary<(int r, int c, int l), int>();
        var queue = new Queue<(int r, int c, int l)>();
        var startState = (pr, pc, pLayer);
        distMap[startState] = 0;
        queue.Enqueue(startState);

        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            int curDist = distMap[cur];
            if (curDist >= 18) continue;

            for (int dir = 0; dir < 4; dir++)
            {
                var stepOpt = MazeData.CanMove(cur.r, cur.c, cur.l, dir);
                if (stepOpt.HasValue)
                {
                    var nextState = (stepOpt.Value.r, stepOpt.Value.c, stepOpt.Value.layer);
                    if (!distMap.ContainsKey(nextState))
                    {
                        distMap[nextState] = curDist + 1;
                        queue.Enqueue(nextState);
                    }
                }
            }
        }

        foreach (var kvp in bridgeCells)
        {
            BridgeCellInstance br = kvp.Value;
            bool enableNSColliders;

            if (pr == br.r && pc == br.c && AmazingMazeData.BaseLayerOfPlane(pLayer) == br.planeBaseLayer)
            {
                enableNSColliders = (pLayer == br.nsSubLayer);
            }
            else
            {
                int nsSteps = distMap.TryGetValue((br.r, br.c, br.nsSubLayer), out int dNS) ? dNS : 999;
                int ewSteps = distMap.TryGetValue((br.r, br.c, br.ewSubLayer), out int dEW) ? dEW : 999;
                if (nsSteps != ewSteps)
                    enableNSColliders = (nsSteps < ewSteps);
                else
                    enableNSColliders = Mathf.Abs(pr - br.r) >= Mathf.Abs(pc - br.c);
            }

            foreach (Collider col in br.nsWallColliders)
                if (col != null) col.enabled = enableNSColliders;
            foreach (Collider col in br.ewWallColliders)
                if (col != null) col.enabled = !enableNSColliders;
        }

        UpdateBridgeRenderQueuesFrontToBack(force: true);
    }

    /* ============================================================================
     * TELEPORT VISUAL RETICLE (BLUE TARGET ◎ vs RED X ✕) & ARC COLOR CONTROLLER
     * ============================================================================ */
    void EnsureTeleportReticleAndGradients()
    {
        if (blueValidGradient == null)
        {
            blueValidGradient = new Gradient();
            blueValidGradient.SetKeys(
                new GradientColorKey[] { new GradientColorKey(new Color(0.1f, 0.55f, 1f), 0f), new GradientColorKey(new Color(0.2f, 0.75f, 1f), 1f) },
                new GradientAlphaKey[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(1f, 1f) }
            );

            redInvalidGradient = new Gradient();
            redInvalidGradient.SetKeys(
                new GradientColorKey[] { new GradientColorKey(new Color(1f, 0.15f, 0.15f), 0f), new GradientColorKey(new Color(1f, 0.1f, 0.1f), 1f) },
                new GradientAlphaKey[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(1f, 1f) }
            );
        }

        if (validTargetTex == null)
        {
            validTargetTex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            validTargetTex.filterMode = FilterMode.Point;
            validTargetTex.wrapMode = TextureWrapMode.Clamp;
            Color32[] cols = new Color32[32 * 32];
            Color32 blue = new Color32(30, 160, 255, 255);
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 clear = new Color32(0, 0, 0, 0);

            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    float dx = x - 15.5f;
                    float dy = y - 15.5f;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    bool outerRing = (dist >= 12.0f && dist <= 14.8f);
                    bool innerRing = (dist >= 5.0f && dist <= 7.2f);
                    bool centerDot = (dist <= 2.0f);
                    bool crossTicks = (Mathf.Abs(dx) <= 1.2f && Mathf.Abs(dy) >= 8.5f && Mathf.Abs(dy) <= 14.5f) ||
                                      (Mathf.Abs(dy) <= 1.2f && Mathf.Abs(dx) >= 8.5f && Mathf.Abs(dx) <= 14.5f);

                    if (outerRing || innerRing || centerDot || crossTicks)
                        cols[y * 32 + x] = blue;
                    else if (Mathf.Abs(dist - 11.5f) < 0.8f || Mathf.Abs(dist - 15.3f) < 0.8f)
                        cols[y * 32 + x] = white;
                    else
                        cols[y * 32 + x] = clear;
                }
            }
            validTargetTex.SetPixels32(cols);
            validTargetTex.Apply();
        }

        if (invalidXTex == null)
        {
            invalidXTex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            invalidXTex.filterMode = FilterMode.Point;
            invalidXTex.wrapMode = TextureWrapMode.Clamp;
            Color32[] cols = new Color32[32 * 32];
            Color32 red = new Color32(255, 40, 40, 255);
            Color32 white = new Color32(255, 255, 255, 255);
            Color32 clear = new Color32(0, 0, 0, 0);

            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    float dx = x - 15.5f;
                    float dy = y - 15.5f;
                    if (Mathf.Abs(dx) > 12.5f || Mathf.Abs(dy) > 12.5f)
                    {
                        cols[y * 32 + x] = clear;
                        continue;
                    }

                    float d1 = Mathf.Abs(dx - dy);
                    float d2 = Mathf.Abs(dx + dy);
                    float minDiag = Mathf.Min(d1, d2);

                    if (minDiag <= 2.6f)
                        cols[y * 32 + x] = red;
                    else if (minDiag <= 3.8f)
                        cols[y * 32 + x] = white;
                    else
                        cols[y * 32 + x] = clear;
                }
            }
            invalidXTex.SetPixels32(cols);
            invalidXTex.Apply();
        }

        if (teleportReticleObj == null)
        {
            teleportReticleObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            teleportReticleObj.name = "TeleportFloorReticle";
            Destroy(teleportReticleObj.GetComponent<Collider>());
            teleportReticleObj.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            teleportReticleObj.transform.localScale = new Vector3(0.75f, 0.75f, 1f);

            Material reticleMat = new Material(FindPureUnlitTextureShader());
            reticleMat.SetFloat("_A3DCurveAmount", 1f);
            reticleMat.SetFloat("_AlphaCutoff", 0.5f);
            reticleMat.renderQueue = 3500;
            teleportReticleRenderer = teleportReticleObj.GetComponent<Renderer>();
            teleportReticleRenderer.sharedMaterial = reticleMat;
            teleportReticleObj.SetActive(false);
        }
    }

    void MonitorAndExecuteVRTeleport()
    {
        EnsureTeleportReticleAndGradients();

        bool anyTeleportRayActive = false;
        bool showReticleThisFrame = false;

        foreach (MonoBehaviour rayInteractor in teleportRayInteractors)
        {
            if (rayInteractor == null) continue;
            if (!rayInteractor.gameObject.activeInHierarchy || !rayInteractor.enabled) continue;

            anyTeleportRayActive = true;

            if (tryGetHitInfoMethod != null)
            {
                object[] args = new object[] { Vector3.zero, Vector3.zero, 0, false };
                bool hitAnything = (bool)tryGetHitInfoMethod.Invoke(rayInteractor, args);
                if (hitAnything)
                {
                    Vector3 hitPos = (Vector3)args[0];
                    Vector3 hitNormal = (Vector3)args[1];

                    var (hitR, hitC) = WorldToCell(hitPos);
                    bool isFloorOrStairHit = hitNormal.y > 0.45f;

                    bool isLegalCorridorJump = isFloorOrStairHit &&
                                               IsLegalStraightCorridorTeleport(hitR, hitC, hitPos.y, out int clampedR, out int clampedC) &&
                                               (clampedR == hitR && clampedC == hitC) &&
                                               (!(hitR == MazeData.PlayerPos.r && hitC == MazeData.PlayerPos.c) || MazeData.IsRamp(hitR, hitC));

                    if (isLegalCorridorJump)
                    {
                        hasValidPendingTeleportHit = true;
                        pendingTeleportWorldHit = hitPos;

                        SetTeleportRayVisualColor(rayInteractor.gameObject, true);
                        teleportReticleObj.transform.position = hitPos + hitNormal * 0.06f;
                        teleportReticleObj.transform.rotation = Quaternion.LookRotation(-hitNormal, Mathf.Abs(hitNormal.y) > 0.9f ? Vector3.forward : Vector3.up);
                        teleportReticleRenderer.sharedMaterial.mainTexture = validTargetTex;
                        showReticleThisFrame = true;
                    }
                    else
                    {
                        hasValidPendingTeleportHit = false;

                        SetTeleportRayVisualColor(rayInteractor.gameObject, false);
                        teleportReticleObj.transform.position = hitPos + hitNormal * 0.06f;
                        teleportReticleObj.transform.rotation = Quaternion.LookRotation(-hitNormal, Mathf.Abs(hitNormal.y) > 0.9f ? Vector3.forward : Vector3.up);
                        teleportReticleRenderer.sharedMaterial.mainTexture = invalidXTex;
                        showReticleThisFrame = true;
                    }
                }
                else
                {
                    hasValidPendingTeleportHit = false;
                    SetTeleportRayVisualColor(rayInteractor.gameObject, false);
                }
            }
        }

        if (teleportReticleObj != null && teleportReticleObj.activeSelf != showReticleThisFrame)
        {
            teleportReticleObj.SetActive(showReticleThisFrame);
        }

        if (wasTeleportRayActiveLastFrame && !anyTeleportRayActive && hasValidPendingTeleportHit)
        {
            hasValidPendingTeleportHit = false;
            var (targetR, targetC) = WorldToCell(pendingTeleportWorldHit);

            if (IsLegalStraightCorridorTeleport(targetR, targetC, pendingTeleportWorldHit.y, out int clampedR, out int clampedC))
            {
                StepPlayerTowardCell(clampedR, clampedC);
                Vector3 destWorld;
                if (MazeData.IsRamp(clampedR, clampedC))
                {
                    float stairY = GetTargetPlayerFloorY(pendingTeleportWorldHit);
                    destWorld = new Vector3(pendingTeleportWorldHit.x, stairY + 0.02f, pendingTeleportWorldHit.z);
                }
                else
                {
                    float destFloorY = GetLayerBaseFloorY(MazeData.PlayerPos.layer);
                    destWorld = CellToWorldCenter(clampedR, clampedC, destFloorY + 0.02f);
                }
                Vector3 headOffset = activePlayerHeadOrBody.position - xrRigRoot.position;
                headOffset.y = 0f;
                SetXRRigPositionAndSync(destWorld - headOffset);

                UpdateNonEuclideanTunnelState();
            }
        }

        if (!anyTeleportRayActive)
        {
            hasValidPendingTeleportHit = false;
        }
        wasTeleportRayActiveLastFrame = anyTeleportRayActive;
    }

    bool IsLegalStraightCorridorTeleport(int targetR, int targetC, float hitY, out int clampedR, out int clampedC)
    {
        clampedR = MazeData.PlayerPos.r;
        clampedC = MazeData.PlayerPos.c;

        int dr = targetR - clampedR;
        int dc = targetC - clampedC;

        if (dr != 0 && dc != 0)
            return false;

        if (dr == 0 && dc == 0)
        {
            if (MazeData.IsRamp(clampedR, clampedC)) return true;
            return Mathf.Abs(hitY - GetLayerBaseFloorY(MazeData.PlayerPos.layer)) < 0.60f;
        }

        int dir = -1;
        int dist = Mathf.Abs(dr) + Mathf.Abs(dc);
        if (dist > maxTeleportCellsPerJump)
            return false;

        if (dc < 0) dir = AmazingMazeData.DIR_LEFT;
        else if (dr > 0) dir = AmazingMazeData.DIR_DOWN;
        else if (dc > 0) dir = AmazingMazeData.DIR_RIGHT;
        else if (dr < 0) dir = AmazingMazeData.DIR_UP;

        int simR = MazeData.PlayerPos.r;
        int simC = MazeData.PlayerPos.c;
        int simLayer = MazeData.PlayerPos.layer;

        for (int s = 0; s < dist; s++)
        {
            var stepOpt = MazeData.CanMove(simR, simC, simLayer, dir);
            if (!stepOpt.HasValue) return false;

            simR = stepOpt.Value.r;
            simC = stepOpt.Value.c;
            simLayer = stepOpt.Value.layer;
        }

        // Anti-cheat check: if the destination cell is not a stair cell, its hit elevation MUST match the plane
        // reached by legally stepping through CanMove (prevents jumping from upper narrow path down into lower maze!)
        if (!MazeData.IsRamp(simR, simC))
        {
            float expectedTargetY = GetLayerBaseFloorY(simLayer);
            if (Mathf.Abs(hitY - expectedTargetY) > 0.60f)
                return false;
        }

        clampedR = simR;
        clampedC = simC;
        return true;
    }

    void SetTeleportRayVisualColor(GameObject rayObj, bool isValidBlue)
    {
        Gradient activeGrad = isValidBlue ? blueValidGradient : redInvalidGradient;

        foreach (MonoBehaviour mb in rayObj.GetComponents<MonoBehaviour>())
        {
            if (mb == null) continue;
            Type t = mb.GetType();
            if (t.Name == "XRInteractorLineVisual")
            {
                var validProp = t.GetProperty("validColorGradient");
                var invalidProp = t.GetProperty("invalidColorGradient");
                validProp?.SetValue(mb, activeGrad);
                invalidProp?.SetValue(mb, activeGrad);
            }
        }

        LineRenderer lr = rayObj.GetComponent<LineRenderer>();
        if (lr != null)
        {
            if (lr.sharedMaterial == null || lr.sharedMaterial.shader == null || lr.sharedMaterial.shader.name != "Custom/MacUnlitTexture")
            {
                Material rayMat = new Material(FindPureUnlitTextureShader());
                rayMat.SetFloat("_A3DCurveAmount", 1f);
                rayMat.renderQueue = 3500;
                lr.sharedMaterial = rayMat;
            }
            lr.colorGradient = activeGrad;
        }
    }

    void StepPlayerTowardCell(int targetR, int targetC)
    {
        bool anyMoved = false;
        int safety = 0;

        while ((MazeData.PlayerPos.r != targetR || MazeData.PlayerPos.c != targetC) && safety++ < maxTeleportCellsPerJump)
        {
            int dr = Mathf.Clamp(targetR - MazeData.PlayerPos.r, -1, 1);
            int dc = Mathf.Clamp(targetC - MazeData.PlayerPos.c, -1, 1);

            bool stepped = false;
            if (dr != 0 && MazeData.TryStepToAdjacentCell(MazeData.PlayerPos.r + dr, MazeData.PlayerPos.c))
            {
                stepped = true;
            }
            else if (dc != 0 && MazeData.TryStepToAdjacentCell(MazeData.PlayerPos.r, MazeData.PlayerPos.c + dc))
            {
                stepped = true;
            }

            if (stepped)
                anyMoved = true;
            else
                break;
        }

        if (MazeData.PlayerPos.r != targetR || MazeData.PlayerPos.c != targetC)
        {
            Vector3 legalCellCenter = CellToWorldCenter(MazeData.PlayerPos.r, MazeData.PlayerPos.c, 0f);
            float legalY = MazeData.IsRamp(MazeData.PlayerPos.r, MazeData.PlayerPos.c)
                ? GetTargetPlayerFloorY(legalCellCenter)
                : GetLayerBaseFloorY(MazeData.PlayerPos.layer);
            if (xrRigRoot != null)
            {
                Vector3 legalWorldPos = CellToWorldCenter(MazeData.PlayerPos.r, MazeData.PlayerPos.c, legalY + 0.02f);
                Vector3 headOffset = activePlayerHeadOrBody.position - xrRigRoot.position;
                headOffset.y = 0f;
                SetXRRigPositionAndSync(legalWorldPos - headOffset);
            }
            else if (activePlayerHeadOrBody != null)
            {
                CharacterController cc = activePlayerHeadOrBody.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                activePlayerHeadOrBody.position = CellToWorldCenter(MazeData.PlayerPos.r, MazeData.PlayerPos.c, legalY + 0.05f);
                Physics.SyncTransforms();
                if (cc != null) cc.enabled = true;
            }
        }

        if (anyMoved)
        {
            UpdateBreadcrumbsAnd2DMap();
            if (!mazeSolvedState && MazeData.GameWon)
            {
                OnMazeSolvedVictory();
            }
        }
    }

    static void SetAllInteractionLayersOnComponent(Component comp)
    {
        if (comp == null) return;
        Type t = comp.GetType();
        while (t != null && t != typeof(MonoBehaviour))
        {
            FieldInfo f = t.GetField("m_InteractionLayers", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
            if (f != null)
            {
                object maskBoxed = f.GetValue(comp);
                if (maskBoxed != null)
                {
                    FieldInfo bitsField = maskBoxed.GetType().GetField("m_Bits", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                    if (bitsField != null)
                    {
                        if (bitsField.FieldType == typeof(uint))
                            bitsField.SetValue(maskBoxed, uint.MaxValue);
                        else
                            bitsField.SetValue(maskBoxed, -1);

                        f.SetValue(comp, maskBoxed);
                    }
                }
                break;
            }
            t = t.BaseType;
        }
    }

    static bool IsUnderLeftHandHierarchy(Transform t)
    {
        for (Transform cur = t; cur != null; cur = cur.parent)
        {
            if (cur.name.IndexOf("left", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }
        return false;
    }

    static void DisableInputActionPropertyOnComponent(object comp, Type compType, string propOrFieldName)
    {
        if (comp == null || compType == null) return;

        for (Type t = compType; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
        {
            FieldInfo f = t.GetField(propOrFieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null && f.FieldType.Name == "InputActionProperty")
            {
                object curVal = f.GetValue(comp);
                if (curVal != null)
                {
                    object actionObj = f.FieldType.GetProperty("action")?.GetValue(curVal);
                    actionObj?.GetType().GetMethod("Disable")?.Invoke(actionObj, null);
                    f.SetValue(comp, Activator.CreateInstance(f.FieldType));
                }
                return;
            }

            PropertyInfo p = t.GetProperty(propOrFieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null && p.CanWrite && p.PropertyType.Name == "InputActionProperty")
            {
                object curVal = p.GetValue(comp);
                if (curVal != null)
                {
                    object actionObj = p.PropertyType.GetProperty("action")?.GetValue(curVal);
                    actionObj?.GetType().GetMethod("Disable")?.Invoke(actionObj, null);
                    p.SetValue(comp, Activator.CreateInstance(p.PropertyType));
                }
                return;
            }
        }
    }

    static void DisableInputActionReferenceField(object comp, Type compType, string fieldName)
    {
        if (comp == null || compType == null) return;
        FieldInfo f = compType.GetField(fieldName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (f != null)
        {
            object refVal = f.GetValue(comp);
            if (refVal != null)
            {
                object actionObj = refVal.GetType().GetProperty("action")?.GetValue(refVal);
                actionObj?.GetType().GetMethod("Disable")?.Invoke(actionObj, null);
                f.SetValue(comp, null);
            }
        }
    }

    void CacheXRLocomotionAndTeleportComponents()
    {
        teleportRayInteractors.Clear();
        rightInteractionRays.Clear();
        moveProviders.Clear();
        xrCharacterController = xrRigRoot.GetComponentInChildren<CharacterController>(true);
        if (xrCharacterController != null)
        {
            xrCharacterController.slopeLimit = 75f;
            xrCharacterController.stepOffset = 0.65f;
        }

        foreach (MonoBehaviour mb in xrRigRoot.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            Type t = mb.GetType();

            if (t.Name == "TeleportationProvider")
            {
                cachedTeleportProvider = mb;
            }
            else if (t.GetProperty("moveSpeed", BindingFlags.Public | BindingFlags.Instance) != null)
            {
                moveProviders.Add(mb);
                // Strictly split controller responsibilities: Left Controller = Continuous Move, Right Controller = Teleport & Turn
                DisableInputActionPropertyOnComponent(mb, t, "m_RightHandMoveAction");
                DisableInputActionPropertyOnComponent(mb, t, "rightHandMoveAction");
            }
            else if (t.Name.Contains("SnapTurnProvider") || t.Name.Contains("ContinuousTurnProvider"))
            {
                // Disable left-hand turning so the Left thumbstick is 100% dedicated to directional movement
                DisableInputActionPropertyOnComponent(mb, t, "m_LeftHandSnapTurnAction");
                DisableInputActionPropertyOnComponent(mb, t, "leftHandSnapTurnAction");
                DisableInputActionPropertyOnComponent(mb, t, "m_LeftHandTurnAction");
                DisableInputActionPropertyOnComponent(mb, t, "leftHandTurnAction");
            }
            else if (t.Name == "ActionBasedControllerManager")
            {
                bool isLeft = IsUnderLeftHandHierarchy(mb.transform);
                PropertyInfo smoothMotionProp = t.GetProperty("smoothMotionEnabled", BindingFlags.Public | BindingFlags.Instance);
                FieldInfo smoothMotionField = t.GetField("m_SmoothMotionEnabled", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);

                if (isLeft)
                {
                    // Left Controller: Smooth directional walking only (disable Teleport and Turn on Left hand)
                    smoothMotionField?.SetValue(mb, true);
                    smoothMotionProp?.SetValue(mb, true);
                    DisableInputActionReferenceField(mb, t, "m_TeleportModeActivate");
                    DisableInputActionReferenceField(mb, t, "m_TeleportModeCancel");
                    DisableInputActionReferenceField(mb, t, "m_Turn");
                    DisableInputActionReferenceField(mb, t, "m_SnapTurn");

                    FieldInfo teleField = t.GetField("m_TeleportInteractor", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance);
                    if (teleField != null)
                    {
                        Component leftTele = teleField.GetValue(mb) as Component;
                        if (leftTele != null) leftTele.gameObject.SetActive(false);
                        teleField.SetValue(mb, null);
                    }
                }
                else
                {
                    // Right Controller: Teleportation + Turn only (disable continuous Move on Right hand)
                    smoothMotionField?.SetValue(mb, false);
                    smoothMotionProp?.SetValue(mb, false);
                    DisableInputActionReferenceField(mb, t, "m_Move");
                }
            }
            else if (t.Name == "XRRayInteractor")
            {
                SetAllInteractionLayersOnComponent(mb);

                string goName = mb.gameObject.name.ToLowerInvariant();
                if (goName.Contains("teleport"))
                {
                    if (IsUnderLeftHandHierarchy(mb.transform))
                    {
                        mb.enabled = false;
                        mb.gameObject.SetActive(false);
                        continue;
                    }

                    teleportRayInteractors.Add(mb);
                    if (tryGetHitInfoMethod == null)
                    {
                        tryGetHitInfoMethod = t.GetMethod("TryGetHitInfo", new Type[] {
                            typeof(Vector3).MakeByRefType(),
                            typeof(Vector3).MakeByRefType(),
                            typeof(int).MakeByRefType(),
                            typeof(bool).MakeByRefType()
                        });
                    }

                    var velProp = t.GetProperty("velocity");
                    velProp?.SetValue(mb, 12f);
                }
                else
                {
                    if (!IsUnderLeftHandHierarchy(mb.transform))
                    {
                        rightInteractionRays.Add(mb);
                    }
                }
            }
        }
    }

    void ConfigureFloorTeleportationArea(GameObject floor)
    {
        if (floor == null) return;
        Collider col = floor.GetComponent<Collider>();
        if (col != null)
            walkableTeleportColliders.Add(col);
    }

    void RegisterSingleCombinedTeleportationArea()
    {
        if (teleportAreaType == null || mazeRoot == null || walkableTeleportColliders.Count == 0) return;

        GameObject teleHost = new GameObject("MazeWalkableTeleportArea");
        teleHost.transform.SetParent(mazeRoot.transform, false);
        teleHost.SetActive(false);

        Component teleArea = teleHost.AddComponent(teleportAreaType);

        var collidersProp = teleportAreaType.GetProperty("colliders");
        if (collidersProp != null)
        {
            var colList = collidersProp.GetValue(teleArea) as System.Collections.IList;
            if (colList != null)
            {
                colList.Clear();
                for (int i = 0; i < walkableTeleportColliders.Count; i++)
                {
                    if (walkableTeleportColliders[i] != null)
                        colList.Add(walkableTeleportColliders[i]);
                }
            }
        }

        if (cachedTeleportProvider != null)
        {
            var providerProp = teleportAreaType.GetProperty("teleportationProvider");
            providerProp?.SetValue(teleArea, cachedTeleportProvider);
        }

        SetAllInteractionLayersOnComponent(teleArea);
        teleHost.SetActive(true);
    }

    /* ============================================================================
     * PROCEDURAL TEXTURES & STENCIL MATERIALS
     * ============================================================================ */
    void BuildSquareMacintoshDitherTextures()
    {
        int[,] bayer4x4 = new int[4, 4]
        {
            {  0,  8,  2, 10 },
            { 12,  4, 14,  6 },
            {  3, 11,  1,  9 },
            { 15,  7, 13,  5 }
        };

        int dotsPerSide = 4;
        int dotsTotal = dotsPerSide * dotsPerSide;
        int texelsPerDot = 16;
        int resXY = dotsPerSide * texelsPerDot;
        int resZ = dotsTotal;

        if (generatedSquareDither3D == null)
        {
            generatedSquareDither3D = new Texture3D(resXY, resXY, resZ, TextureFormat.R8, false);
            generatedSquareDither3D.wrapMode = TextureWrapMode.Repeat;
        }
        generatedSquareDither3D.filterMode = crisp1BitMacPixels ? FilterMode.Point : FilterMode.Bilinear;

        Color32[] cols3D = new Color32[resXY * resXY * resZ];
        Vector2[] dotCenters = new Vector2[dotsTotal];
        for (int by = 0; by < dotsPerSide; by++)
            for (int bx = 0; bx < dotsPerSide; bx++)
                dotCenters[bayer4x4[by, bx]] = new Vector2((bx + 0.5f) / dotsPerSide, (by + 0.5f) / dotsPerSide);

        for (int z = 0; z < resZ; z++)
        {
            int activeDotCount = z + 1;
            float gridFreq = Mathf.Sqrt(activeDotCount);

            for (int y = 0; y < resXY; y++)
            {
                float v = (y + 0.5f) / resXY;
                for (int x = 0; x < resXY; x++)
                {
                    float u = (x + 0.5f) / resXY;
                    float minSquareDist = 999f;
                    for (int d = 0; d < activeDotCount; d++)
                    {
                        float dx = Mathf.Abs(u - dotCenters[d].x);
                        float dy = Mathf.Abs(v - dotCenters[d].y);
                        if (dx > 0.5f) dx = 1.0f - dx;
                        if (dy > 0.5f) dy = 1.0f - dy;

                        float sqDist = Mathf.Max(dx, dy) * gridFreq * 2.0f;
                        if (sqDist < minSquareDist) minSquareDist = sqDist;
                    }

                    float val = Mathf.Clamp01(1.0f - minSquareDist * 0.85f);
                    byte bVal = (byte)Mathf.RoundToInt(val * 255f);
                    cols3D[z * (resXY * resXY) + y * resXY + x] = new Color32(bVal, bVal, bVal, 255);
                }
            }
        }

        generatedSquareDither3D.SetPixels32(cols3D);
        generatedSquareDither3D.Apply();

        if (generatedSquareRamp2D == null)
        {
            generatedSquareRamp2D = new Texture2D(resXY, 2, TextureFormat.R8, false);
            generatedSquareRamp2D.wrapMode = TextureWrapMode.Clamp;
            generatedSquareRamp2D.filterMode = FilterMode.Bilinear;
        }

        Color32[] rampCols = new Color32[resXY * 2];
        for (int x = 0; x < resXY; x++)
        {
            byte b = (byte)Mathf.RoundToInt((x / (float)(resXY - 1)) * 255f);
            rampCols[x] = new Color32(b, b, b, 255);
            rampCols[resXY + x] = new Color32(b, b, b, 255);
        }
        generatedSquareRamp2D.SetPixels32(rampCols);
        generatedSquareRamp2D.Apply();
    }

    static Shader FindPureUnlitTextureShader()
    {
        Shader s = Shader.Find("Custom/MacUnlitTexture");
        if (s == null) s = Shader.Find("Unlit/Texture");
        if (s == null) s = Shader.Find("Sprites/Default");
        if (s == null) s = Shader.Find("UI/Default");
        if (s == null) s = Shader.Find("Standard");
        return s;
    }

    static void ConfigurePureUnlitMaterial(Material mat)
    {
        if (mat == null) return;
        mat.color = Color.white;
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0f);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
        if (mat.HasProperty("_SpecularHighlights")) mat.SetFloat("_SpecularHighlights", 0f);
        if (mat.HasProperty("_GlossyReflections")) mat.SetFloat("_GlossyReflections", 0f);
    }

    void BuildCheckerboardMaterial()
    {
        if (generatedCheckerTex == null)
        {
            generatedCheckerTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            generatedCheckerTex.filterMode = FilterMode.Point;
            generatedCheckerTex.wrapMode = TextureWrapMode.Repeat;
            Color32 w = new Color32(255, 255, 255, 255);
            Color32 b = new Color32(0, 0, 0, 255);
            generatedCheckerTex.SetPixels32(new Color32[] { b, w, w, b });
            generatedCheckerTex.Apply();
        }

        if (checkerboardMaterial == null)
        {
            checkerboardMaterial = new Material(FindPureUnlitTextureShader()) { name = "MacCheckerboard_Mat" };
        }
        else
        {
            checkerboardMaterial.shader = FindPureUnlitTextureShader();
        }
        ConfigurePureUnlitMaterial(checkerboardMaterial);
        checkerboardMaterial.mainTexture = generatedCheckerTex;
        // The checkerboard is maze ground, so it bends with the curved-space view (the wrist map does not).
        if (checkerboardMaterial.HasProperty("_A3DCurveAmount")) checkerboardMaterial.SetFloat("_A3DCurveAmount", 1f);
    }

    void EnsureDither3DMaterials()
    {
#if UNITY_EDITOR
        if (dither3DTexture == null)
            dither3DTexture = AssetDatabase.LoadAssetAtPath<Texture3D>("Assets/Dither3D/Dither3D_4x4.asset");
        if (ditherRampTexture == null)
            ditherRampTexture = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Dither3D/Dither3D_4x4_Ramp.png");
#endif
        if (useSquareMacintoshDots)
            BuildSquareMacintoshDitherTextures();

        BuildCheckerboardMaterial();

        Shader ditherShader = Shader.Find("Dither 3D/Opaque");
        if (ditherShader == null) ditherShader = Shader.Find("Dither3D/Opaque");
        if (ditherShader == null) ditherShader = Shader.Find("Standard");

        if (whiteWallMaterial == null)
            whiteWallMaterial = new Material(ditherShader) { name = "MazeWall_DitherMat" };
        if (whiteFloorMaterial == null)
            whiteFloorMaterial = new Material(ditherShader) { name = "MazeFloor_DitherMat" };
        if (blackBreadcrumbMaterial == null)
            blackBreadcrumbMaterial = new Material(ditherShader) { name = "Breadcrumb_DitherMat" };
        if (blackEdgeMaterial == null)
            blackEdgeMaterial = new Material(ditherShader) { name = "BlackEdgeOutline_Mat" };

        EnsureNonEuclideanStencilMaterials();
        ApplyAllMaterialProperties();
    }

    void EnsureNonEuclideanStencilMaterials()
    {
        Shader portalShader = Shader.Find("Custom/NonEuclideanPortalMask");
        if (portalShader == null)
        {
            Debug.LogWarning("Custom/NonEuclideanPortalMask shader not found! Make sure NonEuclideanPortalMask.shader is in Assets/Scripts.");
            portalShader = Shader.Find("Unlit/Color");
        }

        if (portalMaskNS_Mat == null)
        {
            portalMaskNS_Mat = new Material(portalShader) { name = "PortalMask_NS_Ref1" };
            if (portalMaskNS_Mat.HasProperty("_StencilRef")) portalMaskNS_Mat.SetInt("_StencilRef", 1);
        }
        if (portalMaskEW_Mat == null)
        {
            portalMaskEW_Mat = new Material(portalShader) { name = "PortalMask_EW_Ref2" };
            if (portalMaskEW_Mat.HasProperty("_StencilRef")) portalMaskEW_Mat.SetInt("_StencilRef", 2);
        }
    }

    Material CreateStencilClone(Material baseMat, string name, int stencilRef)
    {
        Material m = new Material(baseMat) { name = name };
        m.renderQueue = 2010;
        if (m.HasProperty("_StencilRef")) m.SetInt("_StencilRef", stencilRef);
        if (m.HasProperty("_StencilComp")) m.SetInt("_StencilComp", 3); // 3 = Equal
        return m;
    }

    void ApplyAllMaterialProperties()
    {
        ApplyDitherPropertiesToMaterial(whiteWallMaterial, Color.white, lightExposure, lightOffset, 0, 8);
        ApplyDitherPropertiesToMaterial(whiteFloorMaterial, new Color(0.95f, 0.95f, 0.95f), lightExposure, lightOffset, 0, 8);
        ApplyDitherPropertiesToMaterial(blackBreadcrumbMaterial, new Color(0.04f, 0.04f, 0.04f), 0.1f, -0.8f, 0, 8);
        ApplyDitherPropertiesToMaterial(blackEdgeMaterial, Color.black, 0.0f, -2.0f, 0, 8);

        foreach (var kvp in bridgeCells)
        {
            BridgeCellInstance br = kvp.Value;
            int nsRef = br.cellWallNS.HasProperty("_StencilRef") ? br.cellWallNS.GetInt("_StencilRef") : 1;
            int ewRef = br.cellWallEW.HasProperty("_StencilRef") ? br.cellWallEW.GetInt("_StencilRef") : 2;
            int nsComp = br.cellWallNS.HasProperty("_StencilComp") ? br.cellWallNS.GetInt("_StencilComp") : 3;
            int ewComp = br.cellWallEW.HasProperty("_StencilComp") ? br.cellWallEW.GetInt("_StencilComp") : 3;

            ApplyDitherPropertiesToMaterial(br.cellWallNS,  Color.white, lightExposure, lightOffset, nsRef, nsComp);
            ApplyDitherPropertiesToMaterial(br.cellFloorNS, new Color(0.95f, 0.95f, 0.95f), lightExposure, lightOffset, nsRef, nsComp);
            ApplyDitherPropertiesToMaterial(br.cellCrumbNS, new Color(0.04f, 0.04f, 0.04f), 0.1f, -0.8f, nsRef, nsComp);
            ApplyDitherPropertiesToMaterial(br.cellEdgeNS,  Color.black, 0.0f, -2.0f, nsRef, nsComp);

            ApplyDitherPropertiesToMaterial(br.cellWallEW,  Color.white, lightExposure, lightOffset, ewRef, ewComp);
            ApplyDitherPropertiesToMaterial(br.cellFloorEW, new Color(0.95f, 0.95f, 0.95f), lightExposure, lightOffset, ewRef, ewComp);
            ApplyDitherPropertiesToMaterial(br.cellCrumbEW, new Color(0.04f, 0.04f, 0.04f), 0.1f, -0.8f, ewRef, ewComp);
            ApplyDitherPropertiesToMaterial(br.cellEdgeEW,  Color.black, 0.0f, -2.0f, ewRef, ewComp);
        }
    }

    void ApplyDitherPropertiesToMaterial(Material mat, Color baseColor, float exposure, float offset, int stencilRef, int stencilComp)
    {
        if (mat == null) return;
        mat.color = baseColor;

        Texture3D active3DTex = (useSquareMacintoshDots && generatedSquareDither3D != null) ? generatedSquareDither3D : dither3DTexture;
        Texture2D activeRamp  = (useSquareMacintoshDots && generatedSquareRamp2D != null)   ? generatedSquareRamp2D   : ditherRampTexture;

        if (active3DTex != null && mat.HasProperty("_DitherTex"))
            mat.SetTexture("_DitherTex", active3DTex);
        if (activeRamp != null && mat.HasProperty("_DitherRampTex"))
            mat.SetTexture("_DitherRampTex", activeRamp);

        float contrastVal = crisp1BitMacPixels ? Mathf.Max(dotContrast, 3.0f) : dotContrast;

        if (mat.HasProperty("_InputExposure")) mat.SetFloat("_InputExposure", exposure);
        if (mat.HasProperty("_InputOffset")) mat.SetFloat("_InputOffset", offset);
        if (mat.HasProperty("_Scale")) mat.SetFloat("_Scale", dotScale);
        if (mat.HasProperty("_SizeVariability")) mat.SetFloat("_SizeVariability", dotSizeVariability);
        if (mat.HasProperty("_Contrast")) mat.SetFloat("_Contrast", contrastVal);
        if (mat.HasProperty("_StretchSmoothness")) mat.SetFloat("_StretchSmoothness", 1.0f);
        if (mat.HasProperty("_StencilRef")) mat.SetInt("_StencilRef", stencilRef);
        if (mat.HasProperty("_StencilComp")) mat.SetInt("_StencilComp", stencilComp);
    }

    void ConfigureCameraAndGlobalDither()
    {
        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.85f, 0.85f, 0.85f);
        }

        // Restore previous scene ambient lighting so maze wall shadows retain their original balanced brightness
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Skybox;
        RenderSettings.ambientIntensity = 1.0f;

        foreach (Light l in FindObjectsOfType<Light>())
        {
            // Only directional lights cast: point/spot shadows are too costly on Quest.
            l.shadows = (UseUnityShadows && l.type == LightType.Directional) ? shadowType : LightShadows.None;
            l.color = Color.white;
        }

        Shader.EnableKeyword("DITHERCOL_GRAYSCALE");
        Shader.DisableKeyword("DITHERCOL_RGB");
        Shader.DisableKeyword("DITHERCOL_CMYK");

        if (inverseDots) Shader.EnableKeyword("INVERSE_DOTS");
        else Shader.DisableKeyword("INVERSE_DOTS");

        if (quantizeLayers) Shader.EnableKeyword("QUANTIZE_LAYERS");
        else Shader.DisableKeyword("QUANTIZE_LAYERS");

        Shader.EnableKeyword("RADIAL_COMPENSATION");
    }

    void NormalizeMeshUVsToWorldSpacePosition(GameObject go, PrimitiveType type, Vector3 worldPos, Vector3 localScale, float uvPerMeter = 0.5f)
    {
        MeshFilter mf = go.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return;

        Mesh mesh = Instantiate(mf.sharedMesh);
        Vector3[] verts = mesh.vertices;
        Vector3[] normals = mesh.normals;
        Vector2[] uvs = mesh.uv;

        if (type == PrimitiveType.Cube || type == PrimitiveType.Quad)
        {
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 wp = go.transform.TransformPoint(verts[i]);
                Vector3 wn = go.transform.TransformDirection(normals[i]);
                if (Mathf.Abs(wn.x) > 0.5f)
                    uvs[i] = new Vector2(wp.z, wp.y) * uvPerMeter;
                else if (Mathf.Abs(wn.y) > 0.5f)
                    uvs[i] = new Vector2(wp.x, wp.z) * uvPerMeter;
                else
                    uvs[i] = new Vector2(wp.x, wp.y) * uvPerMeter;
            }
        }
        else if (type == PrimitiveType.Cylinder)
        {
            float circumference = Mathf.PI * localScale.x;
            float heightMeters = localScale.y * 2.0f;
            for (int i = 0; i < uvs.Length; i++)
                uvs[i] = new Vector2(uvs[i].x * circumference, uvs[i].y * heightMeters) * uvPerMeter;
        }
        else if (type == PrimitiveType.Sphere)
        {
            float circumference = Mathf.PI * localScale.x;
            for (int i = 0; i < uvs.Length; i++)
                uvs[i] = new Vector2(uvs[i].x * circumference, uvs[i].y * (circumference * 0.5f)) * uvPerMeter;
        }

        mesh.uv = uvs;
        mf.mesh = mesh;
    }

    public Vector3 CellToWorldCenter(int r, int c, float y = 0f)
    {
        float x = (c - 1) * cellSize;
        float z = -(r - 1) * cellSize;
        return new Vector3(x, y, z);
    }

    public (int r, int c) WorldToCell(Vector3 worldPos)
    {
        int c = Mathf.RoundToInt(worldPos.x / cellSize) + 1;
        int r = Mathf.RoundToInt(-worldPos.z / cellSize) + 1;
        return (r, c);
    }

    // True for any ground cell with the archway shell: non-Euclidean crossings and ordinary covered tunnels.
    // Used by the flat wall builder to raise the corner posts into archway pillars.
    bool IsBridgeCell(int r, int c)
    {
        if (r < 1 || r > MazeData.MaxRow || c < 1 || c > MazeData.MaxCol) return false;
        return (MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BRIDGE) & 0x0F) != 0 || MazeData.IsCoveredTunnel(r, c);
    }

    bool IsNonEuclideanCrossingCell(int r, int c)
    {
        if (r < 1 || r > MazeData.MaxRow || c < 1 || c > MazeData.MaxCol) return false;
        return (MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BRIDGE) & 0x0F) != 0;
    }

    bool IsNarrowBridgeCell(int r, int c)
    {
        if (r < 1 || r > MazeData.MaxRow || c < 1 || c > MazeData.MaxCol) return false;
        return (MazeData.GetSquare(r, c, AmazingMazeData.LAYER_NARROW_BRIDGE) & 0x0F) != 0;
    }

    /* ============================================================================
     * 3D MAZE GEOMETRY BUILDER (SEAMLESS ARCHWAYS + DUAL STENCIL PORTAL TUNNELS)
     * ============================================================================ */
    public void RebuildMazeGeometryOnly()
    {
        // Synchronous build (startup / style toggle): budget is unlimited so the routine never yields mid-way
        double savedBudget = buildFrameBudgetMs;
        int savedBatch = buildDestroyBatchSize;
        buildFrameBudgetMs = double.MaxValue;
        buildDestroyBatchSize = int.MaxValue;
        RunEnumeratorToCompletion(BuildMazeGeometryRoutine(asyncHiddenBuild: false));
        buildFrameBudgetMs = savedBudget;
        buildDestroyBatchSize = savedBatch;
    }

    /* ============================================================================
     * NON-EUCLIDEAN SHADOWS: register casters with the 3-channel light-view pass
     *   Shared (all channels): combined walls / floors / roofs / pillars / edges / checker blocks
     *   NS channel only (R):   each bridge cell's north-south tunnel walls + edge bars
     *   EW channel only (G):   each bridge cell's east-west tunnel walls + edge bars
     * Receivers: NS interior materials read R, EW interior materials read G, everything else B.
     * Tunnel floor quads and breadcrumbs are flat and sit on the shared floor slab, so they
     * only receive (casting them would just add acne).
     * ============================================================================ */
    void RegisterNonEuclideanShadowCasters()
    {
        if (!enableNonEuclideanShadows)
        {
            if (nonEuclideanShadowPass != null) nonEuclideanShadowPass.enabled = false;
            return;
        }

        if (nonEuclideanShadowPass == null)
        {
            nonEuclideanShadowPass = GetComponent<A3DNonEuclideanShadowPass>();
            if (nonEuclideanShadowPass == null) nonEuclideanShadowPass = gameObject.AddComponent<A3DNonEuclideanShadowPass>();
        }
        nonEuclideanShadowPass.enabled = true;
        nonEuclideanShadowPass.followTarget = activePlayerHeadOrBody;
        nonEuclideanShadowPass.coverageRadius = nonEuclideanShadowRadius;
        nonEuclideanShadowPass.resolution = nonEuclideanShadowResolution;
        nonEuclideanShadowPass.ClearCasters();

        foreach (Renderer r in combinedMazeRenderers)
            nonEuclideanShadowPass.AddCaster(r, A3DNonEuclideanShadowPass.CastChannel.Shared);

        BuildDoorwayShadowChannelMap();

        if (bridgeCells.Count == 0 || mazeRoot == null) return;

        var interiorChannel = new Dictionary<Material, A3DNonEuclideanShadowPass.CastChannel>();
        foreach (BridgeCellInstance br in bridgeCells.Values)
        {
            if (br.cellWallNS != null) interiorChannel[br.cellWallNS] = A3DNonEuclideanShadowPass.CastChannel.NorthSouth;
            if (br.cellEdgeNS != null) interiorChannel[br.cellEdgeNS] = A3DNonEuclideanShadowPass.CastChannel.NorthSouth;
            if (br.cellWallEW != null) interiorChannel[br.cellWallEW] = A3DNonEuclideanShadowPass.CastChannel.EastWest;
            if (br.cellEdgeEW != null) interiorChannel[br.cellEdgeEW] = A3DNonEuclideanShadowPass.CastChannel.EastWest;
        }

        foreach (MeshRenderer mr in mazeRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material m = mr.sharedMaterial;
            if (m != null && interiorChannel.TryGetValue(m, out var ch))
                nonEuclideanShadowPass.AddCaster(mr, ch);
        }
    }

    // Ground and walls just past a bridge doorway belong to that doorway's tunnel space, so the
    // neighbouring cell's shared receivers read the tunnel's channel: north/south neighbours read NS,
    // east/west neighbours read EW. One texel per maze cell; R = lower (wide) plane, G = upper (narrow) plane.
    // GUESS: only the directly adjacent cell is marked (not further along the corridor), diagonal cells stay
    // shared, neighbours that are themselves bridges stay shared, and a cell claimed by two bridges with
    // different channels falls back to shared.
    void BuildDoorwayShadowChannelMap()
    {
        if (bridgeCells.Count == 0 || MazeData == null)
        {
            nonEuclideanShadowPass.SetCellChannelMap(null, Vector4.zero, 0f);
            return;
        }

        int w = MazeData.MaxCol + 2;   // texel x = c, 0..MaxCol+1
        int h = MazeData.MaxRow + 2;   // texel y = r, 0..MaxRow+1
        Color32[] px = new Color32[w * h];
        bool[] conflict = new bool[w * h * 2];

        void Mark(int r, int c, int plane, byte code, int planeBaseLayer)
        {
            if (r < 0 || r >= h || c < 0 || c >= w) return;
            if (bridgeCells.ContainsKey((r, c, planeBaseLayer))) return;
            int i = r * w + c;
            if (conflict[i * 2 + plane]) return;
            byte cur = plane == 0 ? px[i].r : px[i].g;
            if (cur != A3DNonEuclideanShadowPass.CellShared && cur != code)
            {
                conflict[i * 2 + plane] = true;
                code = A3DNonEuclideanShadowPass.CellShared;
            }
            if (plane == 0) px[i].r = code; else px[i].g = code;
        }

        foreach (BridgeCellInstance br in bridgeCells.Values)
        {
            int plane = (br.planeBaseLayer == AmazingMazeData.LAYER_NARROW_BASE) ? 1 : 0;
            int open = (MazeData.GetSquare(br.r, br.c, br.nsSubLayer) | MazeData.GetSquare(br.r, br.c, br.ewSubLayer)) & 0x0F;
            byte ns = A3DNonEuclideanShadowPass.CellNS, ew = A3DNonEuclideanShadowPass.CellEW;
            if ((open & (1 << AmazingMazeData.DIR_UP)) != 0)    Mark(br.r - 1, br.c, plane, ns, br.planeBaseLayer); // north = +z
            if ((open & (1 << AmazingMazeData.DIR_DOWN)) != 0)  Mark(br.r + 1, br.c, plane, ns, br.planeBaseLayer);
            if ((open & (1 << AmazingMazeData.DIR_LEFT)) != 0)  Mark(br.r, br.c - 1, plane, ew, br.planeBaseLayer); // west = -x
            if ((open & (1 << AmazingMazeData.DIR_RIGHT)) != 0) Mark(br.r, br.c + 1, plane, ew, br.planeBaseLayer);
        }

        Texture2D map = new Texture2D(w, h, TextureFormat.RGBA32, false, true)
        {
            name = "A3D_DoorwayShadowChannelMap",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        map.SetPixels32(px);
        map.Apply(false, true);

        // Cell (r, c) is centred at x = (c - 1) * cellSize, z = -(r - 1) * cellSize (see CellToWorldCenter).
        // u = (c + 0.5) / w with c = x / cellSize + 1;  v = (r + 0.5) / h with r = -z / cellSize + 1.
        Vector4 st = new Vector4(1f / (cellSize * w), -1f / (cellSize * h), 1.5f / w, 1.5f / h);

        // Split between the lower plane (its bridge roofs top out at tunnelArchHeight) and the upper plane floor.
        float planeSplitY = (tunnelArchHeight + upperFloorY) * 0.5f;
        nonEuclideanShadowPass.SetCellChannelMap(map, st, planeSplitY);
    }

    static void SetBridgeReceiverChannels(Vector4 channel, params Material[] mats)
    {
        foreach (Material m in mats)
            A3DNonEuclideanShadowPass.SetReceiverChannel(m, channel);
    }

    // Bridge tunnel interiors are only "real" through their stencil portal, but the shadow map
    // ignores stencil, so both overlapping interiors (NS and EW) would cast into it at once.
    // They must never cast. They still receive, so they pick up the shared roof's shadow.
    // The shared roof, pillars and approach arms use the ordinary maze materials and keep casting.
    void ApplyBridgeInteriorShadowFlags()
    {
        if (mazeRoot == null) return;

        HashSet<Material> interiorMats = new HashSet<Material>();
        foreach (BridgeCellInstance br in bridgeCells.Values)
        {
            Material[] mats = { br.cellPortalNS, br.cellPortalEW,
                                br.cellWallNS, br.cellFloorNS, br.cellCrumbNS, br.cellEdgeNS,
                                br.cellWallEW, br.cellFloorEW, br.cellCrumbEW, br.cellEdgeEW };
            foreach (Material m in mats)
                if (m != null) interiorMats.Add(m);
        }

        foreach (MeshRenderer mr in mazeRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (mr == null) continue;
            Material m = mr.sharedMaterial;
            if (m != null && interiorMats.Contains(m))
            {
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = UseUnityShadows;
            }
        }
    }

    void CombineStaticMazeMeshes()
    {
        RunEnumeratorToCompletion(CombineStaticMazeMeshesRoutine(0));
    }

    IEnumerator CombineStaticMazeMeshesRoutine(int progressUnits)
    {
        combinedMazeRenderers.Clear();
        if (mazeRoot == null) yield break;

        // Collect all dynamic breadcrumb GameObjects so they are excluded from static mesh combining
        HashSet<GameObject> excludedObjects = new HashSet<GameObject>();
        foreach (var kvp in breadcrumbMeshes)
        {
            GameObject[] arr = kvp.Value;
            if (arr == null) continue;
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] == null) continue;
                excludedObjects.Add(arr[i]);
                foreach (Transform child in arr[i].GetComponentsInChildren<Transform>(true))
                    excludedObjects.Add(child.gameObject);
            }
        }
        foreach (var kvp in rampBreadcrumbMeshes)
        {
            List<GameObject> list = kvp.Value;
            if (list == null) continue;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null) excludedObjects.Add(list[i]);
            }
        }
        if (startMarkerRenderer != null) excludedObjects.Add(startMarkerRenderer.gameObject);
        if (endMarkerRenderer != null) excludedObjects.Add(endMarkerRenderer.gameObject);

        Dictionary<Material, List<CombineInstance>> combineGroups = new Dictionary<Material, List<CombineInstance>>();
        if (whiteWallMaterial != null) combineGroups[whiteWallMaterial] = new List<CombineInstance>(4096);
        if (whiteFloorMaterial != null) combineGroups[whiteFloorMaterial] = new List<CombineInstance>(1024);
        if (blackEdgeMaterial != null) combineGroups[blackEdgeMaterial] = new List<CombineInstance>(8192);
        if (checkerboardMaterial != null) combineGroups[checkerboardMaterial] = new List<CombineInstance>(512);

        List<GameObject> visualOnlyToDestroy = new List<GameObject>(12000);
        List<Mesh> instantiatedMeshesToDestroy = new List<Mesh>(12000);

        MeshRenderer[] allRenderers = mazeRoot.GetComponentsInChildren<MeshRenderer>(true);
        int gatherProgressUnits = progressUnits / 4;
        int gatherUnitsGiven = 0;
        for (int i = 0; i < allRenderers.Length; i++)
        {
            if ((i & 255) == 0 && BuildBudgetExceeded())
            {
                int target = gatherProgressUnits * i / Mathf.Max(1, allRenderers.Length);
                AdvanceBuildProgress(target - gatherUnitsGiven);
                gatherUnitsGiven = target;
                OnBuildYield();
                yield return null;
                buildFrameStopwatch.Restart();
            }

            MeshRenderer mr = allRenderers[i];
            if (mr == null) continue;
            GameObject go = mr.gameObject;
            if (excludedObjects.Contains(go)) continue;

            Material sharedMat = mr.sharedMaterial;
            if (sharedMat == null || !combineGroups.TryGetValue(sharedMat, out List<CombineInstance> groupList))
                continue;

            MeshFilter mf = go.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            Mesh srcMesh = mf.sharedMesh;
            groupList.Add(new CombineInstance
            {
                mesh = srcMesh,
                transform = go.transform.localToWorldMatrix,
                subMeshIndex = 0
            });

            // If this mesh was cloned at runtime (or generated procedurally), schedule it for cleanup after CombineMeshes
            if (srcMesh.name.EndsWith("(Clone)", StringComparison.Ordinal) || srcMesh.name.EndsWith("_Mesh", StringComparison.Ordinal))
            {
                instantiatedMeshesToDestroy.Add(srcMesh);
            }

            if (go.GetComponent<Collider>() == null && go.transform.childCount == 0)
            {
                visualOnlyToDestroy.Add(go);
            }
            else
            {
                Destroy(mr);
                Destroy(mf);
            }
        }
        AdvanceBuildProgress(gatherProgressUnits - gatherUnitsGiven);

        // Combine in bounded chunks so no single frame performs a giant CombineMeshes call
        const int MaxInstancesPerChunk = 1536;
        int totalChunks = 0;
        foreach (var kvp in combineGroups)
            totalChunks += (kvp.Value.Count + MaxInstancesPerChunk - 1) / MaxInstancesPerChunk;
        int combineProgressUnits = progressUnits / 2;
        int combineUnitsGiven = 0;
        int chunksDone = 0;

        foreach (var kvp in combineGroups)
        {
            Material mat = kvp.Key;
            List<CombineInstance> instances = kvp.Value;
            if (instances.Count == 0) continue;

            for (int start = 0; start < instances.Count; start += MaxInstancesPerChunk)
            {
                int count = Mathf.Min(MaxInstancesPerChunk, instances.Count - start);
                CombineInstance[] chunk = instances.GetRange(start, count).ToArray();

                GameObject combinedObj = new GameObject($"CombinedMaze_{mat.name}_{start / MaxInstancesPerChunk}");
                combinedObj.transform.SetParent(mazeRoot.transform, false);
                combinedObj.transform.position = Vector3.zero;
                combinedObj.transform.rotation = Quaternion.identity;
                combinedObj.transform.localScale = Vector3.one;

                Mesh combinedMesh = new Mesh
                {
                    name = $"CombinedMesh_{mat.name}",
                    indexFormat = UnityEngine.Rendering.IndexFormat.UInt32
                };
                combinedMesh.CombineMeshes(chunk, true, true, false);
                combinedMesh.RecalculateBounds();

                MeshFilter cmf = combinedObj.AddComponent<MeshFilter>();
                cmf.sharedMesh = combinedMesh;

                MeshRenderer cmr = combinedObj.AddComponent<MeshRenderer>();
                cmr.sharedMaterial = mat;
                cmr.shadowCastingMode = UseUnityShadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                cmr.receiveShadows = UseUnityShadows;
                combinedMazeRenderers.Add(cmr); // shared-channel caster for the custom non-Euclidean shadow pass

                chunksDone++;
                int target = combineProgressUnits * chunksDone / Mathf.Max(1, totalChunks);
                AdvanceBuildProgress(target - combineUnitsGiven);
                combineUnitsGiven = target;

                if (BuildBudgetExceeded())
                {
                    OnBuildYield();
                    yield return null;
                    buildFrameStopwatch.Restart();
                }
            }
        }
        AdvanceBuildProgress(combineProgressUnits - combineUnitsGiven);

        // Destroy the now-redundant individual pieces in batches (Destroy cost lands at end of frame)
        int destroyProgressUnits = progressUnits - gatherProgressUnits - combineProgressUnits;
        int totalToDestroy = visualOnlyToDestroy.Count + instantiatedMeshesToDestroy.Count;
        int destroyedSoFar = 0;
        int destroyUnitsGiven = 0;
        int batchCounter = 0;

        for (int i = 0; i < visualOnlyToDestroy.Count; i++)
        {
            if (visualOnlyToDestroy[i] != null)
                Destroy(visualOnlyToDestroy[i]);
            destroyedSoFar++;
            if (++batchCounter >= buildDestroyBatchSize)
            {
                batchCounter = 0;
                int target = destroyProgressUnits * destroyedSoFar / Mathf.Max(1, totalToDestroy);
                AdvanceBuildProgress(target - destroyUnitsGiven);
                destroyUnitsGiven = target;
                OnBuildYield();
                yield return null;
                buildFrameStopwatch.Restart();
            }
        }

        for (int i = 0; i < instantiatedMeshesToDestroy.Count; i++)
        {
            if (instantiatedMeshesToDestroy[i] != null)
                Destroy(instantiatedMeshesToDestroy[i]);
            destroyedSoFar++;
            if (++batchCounter >= buildDestroyBatchSize)
            {
                batchCounter = 0;
                int target = destroyProgressUnits * destroyedSoFar / Mathf.Max(1, totalToDestroy);
                AdvanceBuildProgress(target - destroyUnitsGiven);
                destroyUnitsGiven = target;
                OnBuildYield();
                yield return null;
                buildFrameStopwatch.Restart();
            }
        }
        AdvanceBuildProgress(destroyProgressUnits - destroyUnitsGiven);
    }

    // An ordinary (Euclidean) covered tunnel: the same roof, lintels and pillars as a non-Euclidean crossing,
    // so the two look alike from outside, but inside it is one plain room. Closed sides are walled up to the
    // lintel by the wall builder, flush with the path like any other maze wall.
    void BuildCoveredTunnelShell(int r, int c, int openMask)
    {
        Vector3 center = CellToWorldCenter(r, c, 0f);
        GameObject root = new GameObject($"CoveredTunnelCell_{r}_{c}");
        root.transform.SetParent(mazeRoot.transform, false);
        root.transform.position = center;

        float wt = wallThickness;
        float halfWT = wt * 0.5f;
        float innerSpan = cellSize - wt;
        float half = (innerSpan + wt) * 0.5f;
        float th = tunnelArchHeight;
        float roofThick = 0.24f;
        float doorH = th - roofThick;
        float fullTunnelLen = innerSpan + 2f * wt;
        float ew = blackEdgeOutlineWidth;

        if (architectureStyle == WallArchitectureStyle.CycladicRounded)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 pillarCenter = center + new Vector3(sx * half, th * 0.5f, sz * half);
                    GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    Destroy(post.GetComponent<Collider>());
                    post.transform.SetParent(root.transform, false);
                    post.transform.position = pillarCenter;
                    Vector3 postScale = new Vector3(wt, th * 0.5f, wt);
                    post.transform.localScale = postScale;
                    NormalizeMeshUVsToWorldSpacePosition(post, PrimitiveType.Cylinder, pillarCenter, postScale);
                    post.GetComponent<Renderer>().sharedMaterial = whiteWallMaterial;
                }
            }
            BuildCycladicCrossVaultRoof(root.transform, center, th, innerSpan, fullTunnelLen);
        }
        else
        {
            float fullWidth = fullTunnelLen;
            Vector3 roofCenter = center + new Vector3(0f, th - roofThick * 0.5f, 0f);
            CreateWallBoxWithMaterial(root.transform, "SharedArchRoof", roofCenter, new Vector3(fullWidth, roofThick, fullWidth), whiteWallMaterial);

            BuildGroundRoofTopOutline(root.transform, r, c, center, th, fullWidth, wt, ew);

            // Lintel lines only over the open sides; a closed side is one flat face from the ground to the roof.
            // An open side into a crossing next door continues under that roof as one ceiling: no line there either.
            for (int d = 0; d < 4; d++)
            {
                var (nr, nc) = AmazingMazeData.StepCoord(r, c, d);
                if (IsBridgeCell(nr, nc)) openMask &= ~(1 << d);
            }
            if ((openMask & (1 << AmazingMazeData.DIR_UP)) != 0)
                CreateBlackEdgeBarWithMaterial(root.transform, center + new Vector3(0f, doorH, half + halfWT), new Vector3(innerSpan + ew, ew, ew), blackEdgeMaterial);
            if ((openMask & (1 << AmazingMazeData.DIR_DOWN)) != 0)
                CreateBlackEdgeBarWithMaterial(root.transform, center + new Vector3(0f, doorH, -(half + halfWT)), new Vector3(innerSpan + ew, ew, ew), blackEdgeMaterial);
            if ((openMask & (1 << AmazingMazeData.DIR_RIGHT)) != 0)
                CreateBlackEdgeBarWithMaterial(root.transform, center + new Vector3(half + halfWT, doorH, 0f), new Vector3(ew, ew, innerSpan + ew), blackEdgeMaterial);
            if ((openMask & (1 << AmazingMazeData.DIR_LEFT)) != 0)
                CreateBlackEdgeBarWithMaterial(root.transform, center + new Vector3(-(half + halfWT), doorH, 0f), new Vector3(ew, ew, innerSpan + ew), blackEdgeMaterial);
        }

        // Closed sides: the flat wall builder raises those wall spans to the lintel (see TallHWall/TallVWall).
        // The rounded style builds its own low walls per cell, so fill the arch above them here.
        if (architectureStyle == WallArchitectureStyle.CycladicRounded)
        {
            float wh = wallHeight;
            for (int dir = 0; dir < 4; dir++)
            {
                if ((openMask & (1 << dir)) != 0) continue;
                Vector3 n = dir == AmazingMazeData.DIR_UP ? Vector3.forward : dir == AmazingMazeData.DIR_DOWN ? Vector3.back
                          : dir == AmazingMazeData.DIR_RIGHT ? Vector3.right : Vector3.left;
                bool facesZ = n.z != 0f;
                Vector3 scale = facesZ ? new Vector3(innerSpan, doorH - wh, wt) : new Vector3(wt, doorH - wh, innerSpan);
                CreateWallBoxWithMaterial(root.transform, $"BlindArch_{dir}", center + n * half + new Vector3(0f, (wh + doorH) * 0.5f, 0f), scale, whiteWallMaterial);
            }
        }
    }

    // Outline of a ground roof's top face. Where a roofed neighbour (a crossing or a covered tunnel) continues the
    // roof, that edge is inside one flat roof top and gets no line; the pieces over the corner pillars also check the
    // cell diagonally across, whose roof covers the pillar too.
    void BuildGroundRoofTopOutline(Transform parent, int r, int c, Vector3 center, float th, float fullWidth, float wt, float ew)
    {
        float rHalf = fullWidth * 0.5f;
        float midLen = fullWidth - 2f * wt;
        for (int d = 0; d < 4; d++)
        {
            Vector3 n = d == AmazingMazeData.DIR_UP ? Vector3.forward : d == AmazingMazeData.DIR_DOWN ? Vector3.back
                      : d == AmazingMazeData.DIR_RIGHT ? Vector3.right : Vector3.left;
            bool alongX = n.z != 0f;
            Vector3 t = alongX ? Vector3.right : Vector3.forward;
            var side = AmazingMazeData.StepCoord(r, c, d);
            if (IsBridgeCell(side.r, side.c)) continue;

            Vector3 basePos = center + n * rHalf + Vector3.up * th;
            CreateBlackEdgeBarWithMaterial(parent, basePos, alongX ? new Vector3(midLen + ew, ew, ew) : new Vector3(ew, ew, midLen + ew), blackEdgeMaterial);
            for (int k = -1; k <= 1; k += 2)
            {
                int tDir = alongX ? (k > 0 ? AmazingMazeData.DIR_RIGHT : AmazingMazeData.DIR_LEFT)
                                  : (k > 0 ? AmazingMazeData.DIR_UP : AmazingMazeData.DIR_DOWN);
                var diag = AmazingMazeData.StepCoord(side.r, side.c, tDir);
                if (IsBridgeCell(diag.r, diag.c)) continue;
                Vector3 pos = basePos + t * (k * (rHalf - wt * 0.5f));
                CreateBlackEdgeBarWithMaterial(parent, pos, alongX ? new Vector3(wt + ew, ew, ew) : new Vector3(ew, ew, wt + ew), blackEdgeMaterial);
            }
        }
    }

    void BuildSimultaneousNonEuclideanBridgeCell(int r, int c, int baseOpenMask, int bridgeOpenMask, bool isNarrowPlane)
    {
        float baseFloorY = isNarrowPlane ? upperFloorY : 0f;
        int planeBaseLayer = isNarrowPlane ? AmazingMazeData.LAYER_NARROW_BASE : AmazingMazeData.LAYER_WIDE_BASE;
        int planeBridgeLayer = isNarrowPlane ? AmazingMazeData.LAYER_NARROW_BRIDGE : AmazingMazeData.LAYER_WIDE_BRIDGE;

        Vector3 center = CellToWorldCenter(r, c, baseFloorY);
        string prefix = isNarrowPlane ? "UpperNarrowBridgeCell" : "NonEuclideanBridgeCell";
        GameObject bridgeRoot = new GameObject($"{prefix}_{r}_{c}");
        bridgeRoot.transform.SetParent(mazeRoot.transform, false);
        bridgeRoot.transform.position = center;

        float wt = isNarrowPlane ? narrowWallThickness : wallThickness;
        float halfWT = wt * 0.5f;
        float innerSpan = isNarrowPlane ? narrowCorridorWidth : (cellSize - wt);
        float half = (innerSpan + wt) * 0.5f;
        float th = isNarrowPlane ? narrowTunnelArchHeight : tunnelArchHeight;
        float roofThick = isNarrowPlane ? 0.20f : 0.24f;
        float doorH = th - roofThick;
        float fullTunnelLen = innerSpan + 2f * wt;
        float ew = blackEdgeOutlineWidth;

        GameObject baseColliderFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        baseColliderFloor.name = "BridgeTeleportFloor";
        baseColliderFloor.transform.SetParent(bridgeRoot.transform, false);
        float floorSlabThick = isNarrowPlane ? 0.12f : 0.1f;
        baseColliderFloor.transform.localPosition = new Vector3(0f, -(floorSlabThick * 0.5f + 0.002f), 0f);
        Vector3 floorScale = isNarrowPlane ? new Vector3(innerSpan, floorSlabThick, innerSpan) : new Vector3(cellSize, floorSlabThick, cellSize);
        baseColliderFloor.transform.localScale = floorScale;
        NormalizeMeshUVsToWorldSpacePosition(baseColliderFloor, PrimitiveType.Cube, center + new Vector3(0f, -(floorSlabThick * 0.5f + 0.002f), 0f), floorScale);
        baseColliderFloor.GetComponent<Renderer>().sharedMaterial = whiteFloorMaterial;
        ConfigureFloorTeleportationArea(baseColliderFloor);

        bool baseIsNS = (baseOpenMask & ((1 << AmazingMazeData.DIR_UP) | (1 << AmazingMazeData.DIR_DOWN))) != 0;
        int nsSubLayer = baseIsNS ? planeBaseLayer : planeBridgeLayer;
        int ewSubLayer = baseIsNS ? planeBridgeLayer : planeBaseLayer;

        int bridgeIndex = bridgeCells.Count;
        int nsStencilRef = ((bridgeIndex * 2) % 250) + 1;
        int ewStencilRef = nsStencilRef + 1;

        var brInfo = new BridgeCellInstance
        {
            r = r,
            c = c,
            planeBaseLayer = planeBaseLayer,
            baseFloorY = baseFloorY,
            archHalfSpan = half,
            archWallThick = wt,
            worldCenter = center,
            nsSubLayer = nsSubLayer,
            ewSubLayer = ewSubLayer,
            cellPortalNS = new Material(portalMaskNS_Mat) { name = $"PortalNS_{r}_{c}_P{planeBaseLayer}_Ref{nsStencilRef}" },
            cellPortalEW = new Material(portalMaskEW_Mat) { name = $"PortalEW_{r}_{c}_P{planeBaseLayer}_Ref{ewStencilRef}" },
            cellWallNS = CreateStencilClone(whiteWallMaterial, $"WallNS_{r}_{c}_P{planeBaseLayer}", nsStencilRef),
            cellFloorNS = CreateStencilClone(whiteFloorMaterial, $"FloorNS_{r}_{c}_P{planeBaseLayer}", nsStencilRef),
            cellCrumbNS = CreateStencilClone(blackBreadcrumbMaterial, $"CrumbNS_{r}_{c}_P{planeBaseLayer}", nsStencilRef),
            cellEdgeNS = CreateStencilClone(blackEdgeMaterial, $"EdgeNS_{r}_{c}_P{planeBaseLayer}", nsStencilRef),
            cellWallEW = CreateStencilClone(whiteWallMaterial, $"WallEW_{r}_{c}_P{planeBaseLayer}", ewStencilRef),
            cellFloorEW = CreateStencilClone(whiteFloorMaterial, $"FloorEW_{r}_{c}_P{planeBaseLayer}", ewStencilRef),
            cellCrumbEW = CreateStencilClone(blackBreadcrumbMaterial, $"CrumbEW_{r}_{c}_P{planeBaseLayer}", ewStencilRef),
            cellEdgeEW = CreateStencilClone(blackEdgeMaterial, $"EdgeEW_{r}_{c}_P{planeBaseLayer}", ewStencilRef)
        };
        brInfo.cellPortalNS.SetInt("_StencilRef", nsStencilRef);
        brInfo.cellPortalEW.SetInt("_StencilRef", ewStencilRef);

        // Non-Euclidean shadows: each tunnel interior samples shared geometry + its own walls only.
        SetBridgeReceiverChannels(A3DNonEuclideanShadowPass.ReceiveNS, brInfo.cellWallNS, brInfo.cellFloorNS, brInfo.cellCrumbNS, brInfo.cellEdgeNS);
        SetBridgeReceiverChannels(A3DNonEuclideanShadowPass.ReceiveEW, brInfo.cellWallEW, brInfo.cellFloorEW, brInfo.cellCrumbEW, brInfo.cellEdgeEW);

        bridgeCells[(r, c, planeBaseLayer)] = brInfo;

        // 1. Outward-Facing Stencil Portal Windows at the outer face of the archway (`half + halfWT`)
        float outerPortalDist = half + halfWT;
        brInfo.portalQuads.Add(CreatePortalQuad(bridgeRoot.transform, $"Portal_North_Ref{nsStencilRef}", new Vector3(0f, doorH * 0.5f, outerPortalDist), new Vector3(innerSpan, doorH, 1f), Quaternion.Euler(0f, 180f, 0f), brInfo.cellPortalNS));
        brInfo.portalQuads.Add(CreatePortalQuad(bridgeRoot.transform, $"Portal_South_Ref{nsStencilRef}", new Vector3(0f, doorH * 0.5f, -outerPortalDist), new Vector3(innerSpan, doorH, 1f), Quaternion.identity, brInfo.cellPortalNS));
        brInfo.portalQuads.Add(CreatePortalQuad(bridgeRoot.transform, $"Portal_East_Ref{ewStencilRef}", new Vector3(outerPortalDist, doorH * 0.5f, 0f), new Vector3(innerSpan, doorH, 1f), Quaternion.Euler(0f, -90f, 0f), brInfo.cellPortalEW));
        brInfo.portalQuads.Add(CreatePortalQuad(bridgeRoot.transform, $"Portal_West_Ref{ewStencilRef}", new Vector3(-outerPortalDist, doorH * 0.5f, 0f), new Vector3(innerSpan, doorH, 1f), Quaternion.Euler(0f, 90f, 0f), brInfo.cellPortalEW));

        // 2. Pillars & Roof
        if (architectureStyle == WallArchitectureStyle.CycladicRounded)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 pillarCenter = center + new Vector3(sx * half, th * 0.5f, sz * half);
                    GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    Destroy(post.GetComponent<Collider>());
                    post.transform.SetParent(bridgeRoot.transform, false);
                    post.transform.position = pillarCenter;
                    Vector3 postScale = new Vector3(wt, th * 0.5f, wt);
                    post.transform.localScale = postScale;
                    NormalizeMeshUVsToWorldSpacePosition(post, PrimitiveType.Cylinder, pillarCenter, postScale);
                    post.GetComponent<Renderer>().sharedMaterial = whiteWallMaterial;
                }
            }
            BuildCycladicCrossVaultRoof(bridgeRoot.transform, center, th, innerSpan, fullTunnelLen);
        }
        else
        {
            // Flat-Edged Roof Slab
            float fullWidth = fullTunnelLen;
            Vector3 roofCenter = center + new Vector3(0f, th - roofThick * 0.5f, 0f);
            Vector3 roofScale = new Vector3(fullWidth, roofThick, fullWidth);
            CreateWallBoxWithMaterial(bridgeRoot.transform, "SharedArchRoof", roofCenter, roofScale, whiteWallMaterial);

            float rHalf = fullWidth * 0.5f;
            // Top outer roof perimeter bars
            if (isNarrowPlane)
            {
                CreateBlackEdgeBarWithMaterial(bridgeRoot.transform, center + new Vector3(0f, th, rHalf), new Vector3(fullWidth + ew, ew, ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(bridgeRoot.transform, center + new Vector3(0f, th, -rHalf), new Vector3(fullWidth + ew, ew, ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(bridgeRoot.transform, center + new Vector3(rHalf, th, 0f), new Vector3(ew, ew, fullWidth + ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(bridgeRoot.transform, center + new Vector3(-rHalf, th, 0f), new Vector3(ew, ew, fullWidth + ew), blackEdgeMaterial);
            }
            else
            {
                BuildGroundRoofTopOutline(bridgeRoot.transform, r, c, center, th, fullWidth, wt, ew);
            }

            // Outer bottom lintel bars above the 4 doorway openings. Where another crossing or a covered tunnel sits next door
            // the two roofs run on as one ceiling, so that side has no lintel line.
            bool CoveredNext(int dir) { var (nr, nc) = AmazingMazeData.StepCoord(r, c, dir); return !isNarrowPlane && IsBridgeCell(nr, nc); }
            if (!CoveredNext(AmazingMazeData.DIR_UP))
                CreateBlackEdgeBarWithMaterial(bridgeRoot.transform, center + new Vector3(0f, doorH, half + halfWT), new Vector3(innerSpan + ew, ew, ew), blackEdgeMaterial);
            if (!CoveredNext(AmazingMazeData.DIR_DOWN))
                CreateBlackEdgeBarWithMaterial(bridgeRoot.transform, center + new Vector3(0f, doorH, -(half + halfWT)), new Vector3(innerSpan + ew, ew, ew), blackEdgeMaterial);
            if (!CoveredNext(AmazingMazeData.DIR_RIGHT))
                CreateBlackEdgeBarWithMaterial(bridgeRoot.transform, center + new Vector3(half + halfWT, doorH, 0f), new Vector3(ew, ew, innerSpan + ew), blackEdgeMaterial);
            if (!CoveredNext(AmazingMazeData.DIR_LEFT))
                CreateBlackEdgeBarWithMaterial(bridgeRoot.transform, center + new Vector3(-(half + halfWT), doorH, 0f), new Vector3(ew, ew, innerSpan + ew), blackEdgeMaterial);

            if (isNarrowPlane)
            {
                BuildUpperNarrowBridgePillarsAndApproachArms(bridgeRoot.transform, center, half, wt, doorH, th, innerSpan);
            }
        }

        if (isNarrowPlane && architectureStyle == WallArchitectureStyle.CycladicRounded)
        {
            BuildUpperNarrowBridgePillarsAndApproachArms(bridgeRoot.transform, center, half, wt, doorH, th, innerSpan);
        }

        // 3. Build NORTH-SOUTH Tunnel Interior (Inset by 0.004m so it sits cleanly in front of the pillar inner face with ZERO z-fighting!)
        BuildTunnelStencilFloorAndBreadcrumbs(bridgeRoot.transform, r, c, nsSubLayer, baseFloorY, fullTunnelLen, isNarrowPlane, brInfo.cellFloorNS, brInfo.cellCrumbNS);
        BuildInwardStencilTunnelWalls(bridgeRoot.transform, center, alongZ: true, doorH, innerSpan - 0.008f, fullTunnelLen, wt, brInfo.cellWallNS, brInfo.cellEdgeNS, brInfo.nsWallColliders);

        // 4. Build EAST-WEST Tunnel Interior (Inset by 0.004m so it sits cleanly in front of the pillar inner face with ZERO z-fighting!)
        BuildTunnelStencilFloorAndBreadcrumbs(bridgeRoot.transform, r, c, ewSubLayer, baseFloorY, fullTunnelLen, isNarrowPlane, brInfo.cellFloorEW, brInfo.cellCrumbEW);
        BuildInwardStencilTunnelWalls(bridgeRoot.transform, center, alongZ: false, doorH, innerSpan - 0.008f, fullTunnelLen, wt, brInfo.cellWallEW, brInfo.cellEdgeEW, brInfo.ewWallColliders);
    }

    void BuildUpperNarrowBridgePillarsAndApproachArms(Transform parent, Vector3 center, float half, float nwt, float doorH, float th, float innerSpan)
    {
        float halfWT = nwt * 0.5f;
        float outerHW = half + halfWT;
        float halfCell = cellSize * 0.5f;
        float armLen = Mathf.Max(0.05f, halfCell - outerHW);
        float armMid = outerHW + armLen * 0.5f;
        float nwh = narrowWallHeight;
        float ew = blackEdgeOutlineWidth;
        float floorThick = 0.12f;
        float fullWallH = nwh + floorThick;
        float wallMidY = (nwh - floorThick) * 0.5f;
        float pillarH = doorH + floorThick;
        float pillarMidY = (doorH - floorThick) * 0.5f;

        if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
        {
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 pPos = center + new Vector3(sx * half, 0f, sz * half);
                    CreateWallBoxWithMaterial(parent, $"NarrowArchPillar_{sx}_{sz}", pPos + new Vector3(0f, pillarMidY, 0f), new Vector3(nwt, pillarH, nwt), whiteWallMaterial);

                    // Transverse horizontal edge bars at height nwh where low approach walls butt against the pillar
                    CreateBlackEdgeBarWithMaterial(parent, pPos + new Vector3(0f, nwh, sz * halfWT), new Vector3(nwt + ew, ew, ew), blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(parent, pPos + new Vector3(sx * halfWT, nwh, 0f), new Vector3(ew, ew, nwt + ew), blackEdgeMaterial);

                    // Outer vertical corner bar extending from -floorThick all the way to the roof top (th)
                    float fullCornerH = th + floorThick;
                    float fullCornerMidY = (th - floorThick) * 0.5f;
                    CreateBlackEdgeBarWithMaterial(parent, pPos + new Vector3(sx * halfWT, fullCornerMidY, sz * halfWT), new Vector3(ew, fullCornerH + ew, ew), blackEdgeMaterial);

                    // Vertical doorway jamb bars above the approach wall (nwh .. doorH)
                    float jambSegH = doorH - nwh;
                    float jambMidY = nwh + jambSegH * 0.5f;
                    CreateBlackEdgeBarWithMaterial(parent, pPos + new Vector3(sx * halfWT, jambMidY, -sz * halfWT), new Vector3(ew, jambSegH + ew, ew), blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(parent, pPos + new Vector3(-sx * halfWT, jambMidY, sz * halfWT), new Vector3(ew, jambSegH + ew, ew), blackEdgeMaterial);
                }
            }
        }

        float armFloorLen = halfCell - (half - halfWT);
        float armFloorMid = (half - halfWT) + armFloorLen * 0.5f;

        for (int dir = 0; dir < 4; dir++)
        {
            bool alongZ = (dir == AmazingMazeData.DIR_UP || dir == AmazingMazeData.DIR_DOWN);
            float sign = (dir == AmazingMazeData.DIR_UP || dir == AmazingMazeData.DIR_RIGHT) ? 1f : -1f;

            Vector3 armCenter = center + (alongZ ? new Vector3(0f, 0f, sign * armMid) : new Vector3(sign * armMid, 0f, 0f));
            Vector3 armFloorPos = center + (alongZ ? new Vector3(0f, -floorThick * 0.5f, sign * armFloorMid) : new Vector3(sign * armFloorMid, -floorThick * 0.5f, 0f));
            Vector3 fScale = alongZ ? new Vector3(innerSpan, floorThick, armFloorLen) : new Vector3(armFloorLen, floorThick, innerSpan);

            GameObject armFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            armFloor.name = $"NarrowBridgeApproachFloor_{dir}";
            armFloor.transform.SetParent(parent, false);
            armFloor.transform.position = armFloorPos;
            armFloor.transform.localScale = fScale;
            NormalizeMeshUVsToWorldSpacePosition(armFloor, PrimitiveType.Cube, armFloorPos, fScale);
            armFloor.GetComponent<Renderer>().sharedMaterial = whiteFloorMaterial;
            ConfigureFloorTeleportationArea(armFloor);

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 wallPos = armCenter + (alongZ ? new Vector3(side * half, wallMidY, 0f) : new Vector3(0f, wallMidY, side * half));
                Vector3 wallScale = alongZ ? new Vector3(nwt, fullWallH, armLen) : new Vector3(armLen, fullWallH, nwt);
                CreateWallBoxWithMaterial(parent, "NarrowApproachWall", wallPos, wallScale, whiteWallMaterial);

                Vector3 colPos = armCenter + (alongZ ? new Vector3(side * half, 1.5f, 0f) : new Vector3(0f, 1.5f, side * half));
                CreateTunnelCollider(parent, "NarrowApproachCol", colPos, alongZ ? new Vector3(nwt, 3.0f, armLen) : new Vector3(armLen, 3.0f, nwt));

                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                {
                    Vector3 barScale = alongZ ? new Vector3(ew, ew, armLen + ew) : new Vector3(armLen + ew, ew, ew);
                    float innerCoord = side * (half - halfWT);
                    float outerCoord = side * outerHW;

                    // Inner walkway face: top bar at nwh and floor crease bar at ew * 0.5f
                    Vector3 innerTop = armCenter + (alongZ ? new Vector3(innerCoord, nwh, 0f) : new Vector3(0f, nwh, innerCoord));
                    Vector3 innerBot = armCenter + (alongZ ? new Vector3(innerCoord, ew * 0.5f, 0f) : new Vector3(0f, ew * 0.5f, innerCoord));
                    CreateBlackEdgeBarWithMaterial(parent, innerTop, barScale, blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(parent, innerBot, barScale, blackEdgeMaterial);

                    // Outer exterior face: top bar at nwh and bottom bar at -floorThick (NO mid-seam bar at y=0!)
                    Vector3 outerTop = armCenter + (alongZ ? new Vector3(outerCoord, nwh, 0f) : new Vector3(0f, nwh, outerCoord));
                    Vector3 outerBot = armCenter + (alongZ ? new Vector3(outerCoord, -floorThick, 0f) : new Vector3(0f, -floorThick, outerCoord));
                    CreateBlackEdgeBarWithMaterial(parent, outerTop, barScale, blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(parent, outerBot, barScale, blackEdgeMaterial);
                }
            }
        }
    }

    void BuildTunnelStencilFloorAndBreadcrumbs(Transform parent, int r, int c, int subLayer, float baseFloorY, float tunnelFloorSpan, bool isNarrowPlane, Material stencilFloorMat, Material stencilCrumbMat)
    {
        Vector3 center = CellToWorldCenter(r, c, baseFloorY);
        GameObject cellObj = new GameObject($"TunnelFloorAndCrumbs_{r}_{c}_Sub{subLayer}");
        cellObj.transform.SetParent(parent, false);
        cellObj.transform.position = center;

        GameObject floorQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        floorQuad.name = "StencilTunnelFloor";
        Destroy(floorQuad.GetComponent<Collider>());
        floorQuad.transform.SetParent(cellObj.transform, false);
        floorQuad.transform.localPosition = new Vector3(0f, 0.002f, 0f);
        floorQuad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        Vector3 fScale = new Vector3(tunnelFloorSpan, tunnelFloorSpan, 1f);
        floorQuad.transform.localScale = fScale;
        NormalizeMeshUVsToWorldSpacePosition(floorQuad, PrimitiveType.Quad, center + new Vector3(0f, 0.002f, 0f), fScale);
        floorQuad.GetComponent<Renderer>().sharedMaterial = stencilFloorMat;

        float crumbWidth = isNarrowPlane ? (cellSize * 0.25f) : (cellSize * 0.625f);
        float stubLen = (cellSize - crumbWidth) * 0.5f;
        float stubOffset = (crumbWidth + stubLen) * 0.5f;
        float crumbY = 0.008f;

        GameObject[] crumbs = new GameObject[5];
        crumbs[4] = CreateCrumbPiece(cellObj.transform, "Crumb_Center", center, Vector3.up * crumbY, new Vector3(crumbWidth, 0.012f, crumbWidth), stencilCrumbMat);

        if (!isNarrowPlane)
        {
            crumbs[AmazingMazeData.DIR_LEFT] = CreateCrumbPiece(cellObj.transform, "Crumb_W", center, new Vector3(-stubOffset, crumbY, 0f), new Vector3(stubLen, 0.012f, crumbWidth), stencilCrumbMat);
            crumbs[AmazingMazeData.DIR_DOWN] = CreateCrumbPiece(cellObj.transform, "Crumb_S", center, new Vector3(0f, crumbY, -stubOffset), new Vector3(crumbWidth, 0.012f, stubLen), stencilCrumbMat);
            crumbs[AmazingMazeData.DIR_RIGHT] = CreateCrumbPiece(cellObj.transform, "Crumb_E", center, new Vector3(stubOffset, crumbY, 0f), new Vector3(stubLen, 0.012f, crumbWidth), stencilCrumbMat);
            crumbs[AmazingMazeData.DIR_UP] = CreateCrumbPiece(cellObj.transform, "Crumb_N", center, new Vector3(0f, crumbY, stubOffset), new Vector3(crumbWidth, 0.012f, stubLen), stencilCrumbMat);
        }
        else
        {
            // On the upper narrow plane, the archway portal quads sit at +/- (tunnelFloorSpan * 0.5f) = +/- 0.87m,
            // while the approach arms extend from 0.87m to 1.50m (cellSize * 0.5f) outside the stencil portal.
            // Split each directional stub at the portal plane so the inner part uses stencilCrumbMat and the outer approach arm uses blackBreadcrumbMaterial!
            float innerStubLen = (tunnelFloorSpan - crumbWidth) * 0.5f;
            float innerOffset = (crumbWidth + innerStubLen) * 0.5f;
            float outerArmLen = (cellSize - tunnelFloorSpan) * 0.5f;
            float outerOffset = (tunnelFloorSpan + outerArmLen) * 0.5f;

            GameObject CreateSplitNarrowBridgeCrumb(string name, Vector3 dirVec, bool alongZ)
            {
                GameObject group = new GameObject(name);
                group.transform.SetParent(cellObj.transform, false);
                group.transform.localPosition = Vector3.zero;

                Vector3 innerPos = dirVec * innerOffset + Vector3.up * crumbY;
                Vector3 innerScale = alongZ ? new Vector3(crumbWidth, 0.012f, innerStubLen) : new Vector3(innerStubLen, 0.012f, crumbWidth);
                GameObject innerPiece = CreateCrumbPiece(group.transform, "InnerStencilStub", center, innerPos, innerScale, stencilCrumbMat);
                innerPiece.SetActive(true);

                Vector3 outerPos = dirVec * outerOffset + Vector3.up * crumbY;
                Vector3 outerScale = alongZ ? new Vector3(crumbWidth, 0.015f, outerArmLen) : new Vector3(outerArmLen, 0.015f, crumbWidth);
                GameObject outerPiece = CreateCrumbPiece(group.transform, "OuterApproachStub", center, outerPos, outerScale, blackBreadcrumbMaterial);
                outerPiece.SetActive(true);

                group.SetActive(false);
                return group;
            }

            crumbs[AmazingMazeData.DIR_LEFT]  = CreateSplitNarrowBridgeCrumb("Crumb_W", Vector3.left, false);
            crumbs[AmazingMazeData.DIR_DOWN]  = CreateSplitNarrowBridgeCrumb("Crumb_S", Vector3.back, true);
            crumbs[AmazingMazeData.DIR_RIGHT] = CreateSplitNarrowBridgeCrumb("Crumb_E", Vector3.right, false);
            crumbs[AmazingMazeData.DIR_UP]    = CreateSplitNarrowBridgeCrumb("Crumb_N", Vector3.forward, true);
        }

        breadcrumbMeshes[(r, c, subLayer)] = crumbs;
    }

    void BuildInwardStencilTunnelWalls(Transform parent, Vector3 cellCenter, bool alongZ, float doorH, float innerSpan, float tunnelLength, float wt, Material stencilWallMat, Material stencilEdgeMat, List<Collider> outColliders)
    {
        float halfInner = innerSpan * 0.5f;
        float halfCol = (innerSpan + wt) * 0.5f;
        float ew = blackEdgeOutlineWidth;

        if (alongZ)
        {
            CreateInwardWallQuad(parent, "NS_EastInnerWall_Ref", cellCenter + new Vector3(halfInner, doorH * 0.5f, 0f), new Vector3(tunnelLength, doorH, 1f), Quaternion.Euler(0f, 90f, 0f), stencilWallMat);
            CreateInwardWallQuad(parent, "NS_WestInnerWall_Ref", cellCenter + new Vector3(-halfInner, doorH * 0.5f, 0f), new Vector3(tunnelLength, doorH, 1f), Quaternion.Euler(0f, -90f, 0f), stencilWallMat);

            if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
            {
                // Horizontal floor & ceiling edge bars along the NS tunnel walls (NO vertical bars inside the tunnel!)
                CreateBlackEdgeBarWithMaterial(parent, cellCenter + new Vector3(halfInner, ew * 0.5f, 0f), new Vector3(ew, ew, tunnelLength + ew), stencilEdgeMat);
                CreateBlackEdgeBarWithMaterial(parent, cellCenter + new Vector3(-halfInner, ew * 0.5f, 0f), new Vector3(ew, ew, tunnelLength + ew), stencilEdgeMat);
                CreateBlackEdgeBarWithMaterial(parent, cellCenter + new Vector3(halfInner, doorH, 0f), new Vector3(ew, ew, tunnelLength + ew), stencilEdgeMat);
                CreateBlackEdgeBarWithMaterial(parent, cellCenter + new Vector3(-halfInner, doorH, 0f), new Vector3(ew, ew, tunnelLength + ew), stencilEdgeMat);
            }

            outColliders.Add(CreateTunnelCollider(parent, "NS_EastCol", cellCenter + new Vector3(halfCol, 1.05f, 0f), new Vector3(wt, 2.10f, tunnelLength)));
            outColliders.Add(CreateTunnelCollider(parent, "NS_WestCol", cellCenter + new Vector3(-halfCol, 1.05f, 0f), new Vector3(wt, 2.10f, tunnelLength)));
        }
        else
        {
            CreateInwardWallQuad(parent, "EW_NorthInnerWall_Ref", cellCenter + new Vector3(0f, doorH * 0.5f, halfInner), new Vector3(tunnelLength, doorH, 1f), Quaternion.identity, stencilWallMat);
            CreateInwardWallQuad(parent, "EW_SouthInnerWall_Ref", cellCenter + new Vector3(0f, doorH * 0.5f, -halfInner), new Vector3(tunnelLength, doorH, 1f), Quaternion.Euler(0f, 180f, 0f), stencilWallMat);

            if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
            {
                // Horizontal floor & ceiling edge bars along the EW tunnel walls (NO vertical bars inside the tunnel!)
                CreateBlackEdgeBarWithMaterial(parent, cellCenter + new Vector3(0f, ew * 0.5f, halfInner), new Vector3(tunnelLength + ew, ew, ew), stencilEdgeMat);
                CreateBlackEdgeBarWithMaterial(parent, cellCenter + new Vector3(0f, ew * 0.5f, -halfInner), new Vector3(tunnelLength + ew, ew, ew), stencilEdgeMat);
                CreateBlackEdgeBarWithMaterial(parent, cellCenter + new Vector3(0f, doorH, halfInner), new Vector3(tunnelLength + ew, ew, ew), stencilEdgeMat);
                CreateBlackEdgeBarWithMaterial(parent, cellCenter + new Vector3(0f, doorH, -halfInner), new Vector3(tunnelLength + ew, ew, ew), stencilEdgeMat);
            }

            outColliders.Add(CreateTunnelCollider(parent, "EW_NorthCol", cellCenter + new Vector3(0f, 1.05f, halfCol), new Vector3(tunnelLength, 2.10f, wt)));
            outColliders.Add(CreateTunnelCollider(parent, "EW_SouthCol", cellCenter + new Vector3(0f, 1.05f, -halfCol), new Vector3(tunnelLength, 2.10f, wt)));
        }
    }

    Renderer CreateInwardWallQuad(Transform parent, string name, Vector3 worldPos, Vector3 scale, Quaternion rot, Material mat)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        Destroy(q.GetComponent<Collider>());
        q.transform.SetParent(parent, false);
        q.transform.position = worldPos;
        q.transform.rotation = rot;
        q.transform.localScale = scale;
        NormalizeMeshUVsToWorldSpacePosition(q, PrimitiveType.Quad, worldPos, scale);
        Renderer r = q.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        return r;
    }

    Collider CreateTunnelCollider(Transform parent, string name, Vector3 worldPos, Vector3 size)
    {
        GameObject colObj = new GameObject(name);
        colObj.transform.SetParent(parent, false);
        colObj.transform.position = worldPos;
        BoxCollider bc = colObj.AddComponent<BoxCollider>();
        bc.size = size;
        return bc;
    }

    void BuildCycladicCrossVaultRoof(Transform parent, Vector3 cellCenter, float th, float innerSpan, float fullLen)
    {
        int archSegments = 7;
        float archRadius = innerSpan * 0.5f;
        float springY = th - 0.35f;

        for (int axis = 0; axis < 2; axis++)
        {
            bool alongZ = (axis == 0);
            for (int i = 0; i < archSegments; i++)
            {
                float t0 = (i / (float)archSegments) * Mathf.PI;
                float t1 = ((i + 1) / (float)archSegments) * Mathf.PI;
                float tMid = (t0 + t1) * 0.5f;

                float xOff = Mathf.Cos(tMid) * archRadius;
                float yOff = Mathf.Sin(tMid) * (archRadius * 0.5f);
                float segWidth = (Mathf.PI * archRadius / archSegments) * 1.15f;
                float tiltDeg = (tMid * Mathf.Rad2Deg) - 90f;

                GameObject archSeg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Destroy(archSeg.GetComponent<Collider>());
                archSeg.transform.SetParent(parent, false);

                Vector3 segWorldPos = cellCenter + (alongZ ? new Vector3(xOff, springY + yOff, 0f) : new Vector3(0f, springY + yOff, xOff));
                archSeg.transform.position = segWorldPos;
                archSeg.transform.rotation = alongZ ? Quaternion.Euler(0f, 0f, tiltDeg) : Quaternion.Euler(-tiltDeg, 0f, 0f);
                Vector3 segScale = alongZ ? new Vector3(segWidth, 0.18f, fullLen) : new Vector3(fullLen, 0.18f, segWidth);
                archSeg.transform.localScale = segScale;
                NormalizeMeshUVsToWorldSpacePosition(archSeg, PrimitiveType.Cube, segWorldPos, segScale);
                archSeg.GetComponent<Renderer>().sharedMaterial = whiteWallMaterial;
            }
        }
    }

    GameObject CreatePortalQuad(Transform parent, string name, Vector3 localPos, Vector3 scale, Quaternion localRot, Material mat)
    {
        GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        Destroy(q.GetComponent<Collider>());
        q.transform.SetParent(parent, false);
        q.transform.localPosition = localPos;
        q.transform.localRotation = localRot;
        q.transform.localScale = scale;
        Renderer r = q.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        return q;
    }

    void BuildSeamlessFlatWallsWithPhysicalOutlines()
    {
        RunEnumeratorToCompletion(BuildSeamlessFlatWallsWithPhysicalOutlinesRoutine());
    }

    IEnumerator BuildSeamlessFlatWallsWithPhysicalOutlinesRoutine()
    {
        int R = MazeData.MaxRow;
        int C = MazeData.MaxCol;

        bool[,] hWall = new bool[R + 2, C + 2];
        bool[,] vWall = new bool[R + 2, C + 2];
        bool[,] rampStubN = new bool[R + 2, C + 2];
        bool[,] rampStubS = new bool[R + 2, C + 2];
        bool[,] rampStubW = new bool[R + 2, C + 2];
        bool[,] rampStubE = new bool[R + 2, C + 2];

        bool IsOpenInDir(int r, int c, int dir)
        {
            if (r < 1 || r > R || c < 1 || c > C) return false;
            int combined = (MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BASE) |
                            MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BRIDGE)) & 0x0F;
            return (combined & (1 << dir)) != 0;
        }

        bool IsAnyWideCarved(int r, int c)
        {
            if (r < 1 || r > R || c < 1 || c > C) return false;
            if (MazeData.IsRamp(r, c)) return false;
            return ((MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BASE) |
                     MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BRIDGE)) & 0x0F) != 0;
        }

        for (int r = 1; r <= R; r++)
        {
            for (int c = 1; c <= C; c++)
            {
                if (MazeData.IsRamp(r, c))
                {
                    int wOpen = MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BASE) & 0x0F;
                    if ((wOpen & (1 << AmazingMazeData.DIR_UP)) != 0)
                    {
                        rampStubS[r - 1, c - 1] = true;
                        rampStubS[r - 1, c] = true;
                    }
                    else if ((wOpen & (1 << AmazingMazeData.DIR_DOWN)) != 0)
                    {
                        rampStubN[r, c - 1] = true;
                        rampStubN[r, c] = true;
                    }
                    else if ((wOpen & (1 << AmazingMazeData.DIR_LEFT)) != 0)
                    {
                        rampStubE[r - 1, c - 1] = true;
                        rampStubE[r, c - 1] = true;
                    }
                    else if ((wOpen & (1 << AmazingMazeData.DIR_RIGHT)) != 0)
                    {
                        rampStubW[r - 1, c] = true;
                        rampStubW[r, c] = true;
                    }
                    continue;
                }
                if (!IsAnyWideCarved(r, c)) continue;
                if (!IsOpenInDir(r, c, AmazingMazeData.DIR_UP)) hWall[r - 1, c] = true;
                if (!IsOpenInDir(r, c, AmazingMazeData.DIR_DOWN)) hWall[r, c] = true;
                if (!IsOpenInDir(r, c, AmazingMazeData.DIR_LEFT)) vWall[r, c - 1] = true;
                if (!IsOpenInDir(r, c, AmazingMazeData.DIR_RIGHT)) vWall[r, c] = true;
            }
        }

        // A closed side of an ordinary covered tunnel is a full-height wall up to the lintel (a blind arch),
        // flush with the path like every other maze wall.
        bool TallHWall(int r, int c) => MazeData.IsCoveredTunnel(r, c) || MazeData.IsCoveredTunnel(r + 1, c);
        bool TallVWall(int r, int c) => MazeData.IsCoveredTunnel(r, c) || MazeData.IsCoveredTunnel(r, c + 1);

        GameObject wallsRoot = new GameObject("SeamlessFlatWalls");
        wallsRoot.transform.SetParent(mazeRoot.transform, false);

        float wt = wallThickness;
        float halfWT = wt * 0.5f;
        float wh = wallHeight;
        float th = tunnelArchHeight;
        float doorH = th - 0.24f;
        float ew = blackEdgeOutlineWidth;
        float spanLen = cellSize - wt;

        Vector3 VertexWorldPos(int vr, int vc)
        {
            float vx = (vc - 0.5f) * cellSize;
            float vz = -(vr - 0.5f) * cellSize;
            return new Vector3(vx, 0f, vz);
        }

        for (int r = 0; r <= R; r++)
        {
            for (int c = 1; c <= C; c++)
            {
                if (!hWall[r, c]) continue;
                Vector3 vLeft = VertexWorldPos(r, c - 1);
                Vector3 vRight = VertexWorldPos(r, c);
                Vector3 mid = (vLeft + vRight) * 0.5f;

                float hh = TallHWall(r, c) ? doorH : wh;
                Vector3 scale = new Vector3(spanLen, hh, wt);
                Vector3 bodyCenter = mid + new Vector3(0f, hh * 0.5f, 0f);
                CreateWallBoxWithMaterial(wallsRoot.transform, "HWallSpan", bodyCenter, scale, whiteWallMaterial);

                // A tall wall's outer face runs flush up into the tunnel roof, so it has no top line on that side.
                if (!MazeData.IsCoveredTunnel(r + 1, c))
                    CreateBlackEdgeBarWithMaterial(wallsRoot.transform, mid + new Vector3(0f, hh, halfWT), new Vector3(spanLen + ew, ew, ew), blackEdgeMaterial);
                if (!MazeData.IsCoveredTunnel(r, c))
                    CreateBlackEdgeBarWithMaterial(wallsRoot.transform, mid + new Vector3(0f, hh, -halfWT), new Vector3(spanLen + ew, ew, ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(wallsRoot.transform, mid + new Vector3(0f, ew * 0.5f, halfWT), new Vector3(spanLen + ew, ew, ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(wallsRoot.transform, mid + new Vector3(0f, ew * 0.5f, -halfWT), new Vector3(spanLen + ew, ew, ew), blackEdgeMaterial);

                CreateWallColliderWorld(wallsRoot.transform, mid, new Vector3(cellSize, 4.5f, wt));
            }

            AdvanceBuildProgress(1);
            if (BuildBudgetExceeded())
            {
                OnBuildYield();
                yield return null;
                buildFrameStopwatch.Restart();
            }
        }

        for (int r = 1; r <= R; r++)
        {
            for (int c = 0; c <= C; c++)
            {
                if (!vWall[r, c]) continue;
                Vector3 vTop = VertexWorldPos(r - 1, c);
                Vector3 vBot = VertexWorldPos(r, c);
                Vector3 mid = (vTop + vBot) * 0.5f;

                float vh = TallVWall(r, c) ? doorH : wh;
                Vector3 scale = new Vector3(wt, vh, spanLen);
                Vector3 bodyCenter = mid + new Vector3(0f, vh * 0.5f, 0f);
                CreateWallBoxWithMaterial(wallsRoot.transform, "VWallSpan", bodyCenter, scale, whiteWallMaterial);

                if (!MazeData.IsCoveredTunnel(r, c))
                    CreateBlackEdgeBarWithMaterial(wallsRoot.transform, mid + new Vector3(halfWT, vh, 0f), new Vector3(ew, ew, spanLen + ew), blackEdgeMaterial);
                if (!MazeData.IsCoveredTunnel(r, c + 1))
                    CreateBlackEdgeBarWithMaterial(wallsRoot.transform, mid + new Vector3(-halfWT, vh, 0f), new Vector3(ew, ew, spanLen + ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(wallsRoot.transform, mid + new Vector3(halfWT, ew * 0.5f, 0f), new Vector3(ew, ew, spanLen + ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(wallsRoot.transform, mid + new Vector3(-halfWT, ew * 0.5f, 0f), new Vector3(ew, ew, spanLen + ew), blackEdgeMaterial);

                CreateWallColliderWorld(wallsRoot.transform, mid, new Vector3(wt, 4.5f, cellSize));
            }

            AdvanceBuildProgress(1);
            if (BuildBudgetExceeded())
            {
                OnBuildYield();
                yield return null;
                buildFrameStopwatch.Restart();
            }
        }
        AdvanceBuildProgress(1); // balance: vertical-wall loop has R rows vs R+1 budgeted units

        // Build all vertex posts (both normal 0.85m posts AND 2.01m Archway Pillars) using exact hWall/vWall topology!
        for (int vr = 0; vr <= R; vr++)
        {
            for (int vc = 0; vc <= C; vc++)
            {
                // Which of the 4 cells surrounding vertex (vr, vc) is a Bridge Cell?
                bool brNW = IsBridgeCell(vr, vc);
                bool brNE = IsBridgeCell(vr, vc + 1);
                bool brSW = IsBridgeCell(vr + 1, vc);
                bool brSE = IsBridgeCell(vr + 1, vc + 1);
                bool isBridgeCorner = brNW || brNE || brSW || brSE;

                bool hasN = ((vr >= 1) && vWall[vr, vc]) || rampStubN[vr, vc];
                bool hasS = ((vr < R) && vWall[vr + 1, vc]) || rampStubS[vr, vc];
                bool hasW = ((vc >= 1) && hWall[vr, vc]) || rampStubW[vr, vc];
                bool hasE = ((vc < C) && hWall[vr, vc + 1]) || rampStubE[vr, vc];

                if (!isBridgeCorner && !hasN && !hasS && !hasW && !hasE) continue;

                Vector3 vPos = VertexWorldPos(vr, vc);

                if (!isBridgeCorner)
                {
                    // Normal 0.85m Corner Post
                    Vector3 postScale = new Vector3(wt, wh, wt);
                    CreateWallBoxWithMaterial(wallsRoot.transform, $"CornerPost_{vr}_{vc}", vPos + new Vector3(0f, wh * 0.5f, 0f), postScale, whiteWallMaterial);

                    if (!hasN)
                    {
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, wh, halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, ew * 0.5f, halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                    }
                    if (!hasS)
                    {
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, wh, -halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, ew * 0.5f, -halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                    }
                    if (!hasE)
                    {
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(halfWT, wh, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(halfWT, ew * 0.5f, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);
                    }
                    if (!hasW)
                    {
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(-halfWT, wh, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(-halfWT, ew * 0.5f, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);
                    }

                    if (hasN == hasE)
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(halfWT, wh * 0.5f, halfWT), new Vector3(ew, wh + ew, ew), blackEdgeMaterial);
                    if (hasN == hasW)
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(-halfWT, wh * 0.5f, halfWT), new Vector3(ew, wh + ew, ew), blackEdgeMaterial);
                    if (hasS == hasE)
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(halfWT, wh * 0.5f, -halfWT), new Vector3(ew, wh + ew, ew), blackEdgeMaterial);
                    if (hasS == hasW)
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(-halfWT, wh * 0.5f, -halfWT), new Vector3(ew, wh + ew, ew), blackEdgeMaterial);
                }
                else
                {
                    // ARCHWAY PILLAR AT BRIDGE VERTEX (vr, vc):
                    // Height goes from 0m to doorH (2.01m), where it meets the bottom of SharedArchRoof!
                    Vector3 pillarScale = new Vector3(wt, doorH, wt);
                    CreateWallBoxWithMaterial(wallsRoot.transform, $"ArchPillar_{vr}_{vc}", vPos + new Vector3(0f, doorH * 0.5f, 0f), pillarScale, whiteWallMaterial);

                    // 1. Transverse horizontal edge bar at height wh (0.85m) where a low wall's top surface
                    //    butts against the vertical face of the 2.01m ArchPillar (and NO longitudinal bars across the pillar faces!)
                    bool tallN = hasN && vr >= 1 && TallVWall(vr, vc);
                    bool tallS = hasS && vr < R && TallVWall(vr + 1, vc);
                    bool tallW = hasW && vc >= 1 && TallHWall(vr, vc);
                    bool tallE = hasE && vc < C && TallHWall(vr, vc + 1);
                    if (hasN && !tallN) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, wh, halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                    if (hasS && !tallS) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, wh, -halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                    if (hasE && !tallE) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(halfWT, wh, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);
                    if (hasW && !tallW) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(-halfWT, wh, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);

                    // Ceiling crease: inside an ordinary covered tunnel, each pillar face under the roof meets its
                    // underside at doorH. Faces on the roof's outer edge are flush with it and get no line.
                    bool covNW = MazeData.IsCoveredTunnel(vr, vc), covNE = MazeData.IsCoveredTunnel(vr, vc + 1);
                    bool covSW = MazeData.IsCoveredTunnel(vr + 1, vc), covSE = MazeData.IsCoveredTunnel(vr + 1, vc + 1);
                    if ((covNW || covNE) && !tallN) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, doorH, halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                    if ((covSW || covSE) && !tallS) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, doorH, -halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                    if ((covNE || covSE) && !tallE) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(halfWT, doorH, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);
                    if ((covNW || covSW) && !tallW) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(-halfWT, doorH, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);

                    // Floor-level (0m) horizontal trim around exposed sides of the pillar
                    if (!hasN) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, ew * 0.5f, halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                    if (!hasS) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(0f, ew * 0.5f, -halfWT), new Vector3(wt + ew, ew, ew), blackEdgeMaterial);
                    if (!hasE) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(halfWT, ew * 0.5f, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);
                    if (!hasW) CreateBlackEdgeBarWithMaterial(wallsRoot.transform, vPos + new Vector3(-halfWT, ew * 0.5f, 0f), new Vector3(ew, ew, wt + ew), blackEdgeMaterial);

                    // 2. RED & BLUE OVAL FIX: Vertical corner lines on the 4 quadrants (NE, NW, SE, SW) of the pillar:
                    //    - NEVER draw a vertical line on a quadrant that is INSIDE a Bridge Cell (brNE, brNW, brSE, brSW)
                    //      because the continuous Stencil Tunnel Wall runs flush across that inner corner!
                    //    - On exterior quadrants: if a low wall connects on ONE side of the quadrant (e.g. hasN != hasE),
                    //      the lower 0..0.85m face is flat/continuous with the low wall, so start the vertical bar at wh (0.85m)!
                    //      If NO low wall connects (hasN == false && hasE == false) or BOTH connect (90-deg low corner), start at 0m!
                    void DrawPillarQuadrantVerticalEdge(int qx, int qz, bool isInsideBridgeQuadrant, bool wallZ, bool wallX, bool tallZ, bool tallX)
                    {
                        if (isInsideBridgeQuadrant) return; // Inside the arch tunnel -> NO vertical line!

                        // Above wh (0.85m..doorH), the pillar is exposed on all exterior quadrants
                        // Below wh (0m..0.85m), only draw if it's a true 90-degree corner (wallZ == wallX)!
                        // A full-height blind-arch wall on one side keeps the face flush all the way up to doorH.
                        float botY = (wallZ == wallX) ? 0f : ((wallZ ? tallZ : tallX) ? doorH : wh);
                        // Outer roof corner goes up to th (2.25m); doorway jamb corners stop at doorH (2.01m)
                        // Up to the roof top (th) only where the roofs make a real vertical corner there: the outer
                        // corner of a lone roof diagonally across, or the inside corner where two roofs on either
                        // side of this quadrant meet. A roof straight across one face runs flush past the pillar.
                        bool Roofed(int sx, int sz) => sx > 0 ? (sz > 0 ? brNE : brSE) : (sz > 0 ? brNW : brSW);
                        bool roofDiag = Roofed(-qx, -qz), roofSideX = Roofed(-qx, qz), roofSideZ = Roofed(qx, -qz);
                        bool isOutermostRoofCorner = !Roofed(qx, qz) &&
                            ((roofDiag && !roofSideX && !roofSideZ) || (roofSideX && roofSideZ));
                        float topY = isOutermostRoofCorner ? th : doorH;
                        // A low wall meeting a blind-arch wall: only the crease below the low wall's top. Above it the
                        // pillar face is flush with the tall wall (and the roof) all the way up.
                        if (wallZ && wallX && tallZ != tallX) topY = wh;
                        if (topY - botY <= 0.001f) return;

                        float segH = topY - botY;
                        float segMidY = botY + segH * 0.5f;
                        Vector3 edgePos = vPos + new Vector3(qx * halfWT, segMidY, qz * halfWT);
                        CreateBlackEdgeBarWithMaterial(wallsRoot.transform, edgePos, new Vector3(ew, segH + ew, ew), blackEdgeMaterial);
                    }

                    // Only a non-Euclidean crossing has a stencil tunnel wall across the pillar's inner corner.
                    // Inside an ordinary covered tunnel the corner is exposed and keeps its outline.
                    bool xNE = IsNonEuclideanCrossingCell(vr, vc + 1);
                    bool xNW = IsNonEuclideanCrossingCell(vr, vc);
                    bool xSE = IsNonEuclideanCrossingCell(vr + 1, vc + 1);
                    bool xSW = IsNonEuclideanCrossingCell(vr + 1, vc);
                    DrawPillarQuadrantVerticalEdge(1, 1, xNE, hasN, hasE, tallN, tallE); // NE quadrant
                    DrawPillarQuadrantVerticalEdge(-1, 1, xNW, hasN, hasW, tallN, tallW); // NW quadrant
                    DrawPillarQuadrantVerticalEdge(1, -1, xSE, hasS, hasE, tallS, tallE); // SE quadrant
                    DrawPillarQuadrantVerticalEdge(-1, -1, xSW, hasS, hasW, tallS, tallW); // SW quadrant
                }
            }

            AdvanceBuildProgress(1);
            if (BuildBudgetExceeded())
            {
                OnBuildYield();
                yield return null;
                buildFrameStopwatch.Restart();
            }
        }
    }

   
    GameObject CreateWallBoxWithMaterial(Transform parent, string name, Vector3 worldCenter, Vector3 scale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.position = worldCenter;
        go.transform.localScale = scale;
        NormalizeMeshUVsToWorldSpacePosition(go, PrimitiveType.Cube, worldCenter, scale);
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    void CreateBlackEdgeBarWithMaterial(Transform parent, Vector3 worldPos, Vector3 scale, Material mat)
    {
        GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bar.name = "PhysicalCornerEdge";
        Destroy(bar.GetComponent<Collider>());
        bar.transform.SetParent(parent, false);
        bar.transform.position = worldPos;
        bar.transform.localScale = scale;
        bar.GetComponent<Renderer>().sharedMaterial = mat;
    }

    void CreateEdgeBarBetweenPoints(Transform parent, Vector3 pA, Vector3 pB, float ew, Material mat)
    {
        Vector3 diff = pB - pA;
        float len = diff.magnitude;
        if (len < 0.001f) return;

        GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bar.name = "PhysicalSlopedEdge";
        Destroy(bar.GetComponent<Collider>());
        bar.transform.SetParent(parent, false);
        bar.transform.position = (pA + pB) * 0.5f;
        bar.transform.rotation = Quaternion.LookRotation(diff / len, Vector3.up);
        bar.transform.localScale = new Vector3(ew, ew, len + ew);
        bar.GetComponent<Renderer>().sharedMaterial = mat;
    }

    GameObject CreateSlopedTaperedWallMesh(
        Transform parent,
        string name,
        Vector3 fIB, Vector3 fIT, Vector3 fOB, Vector3 fOT,
        Vector3 bIB, Vector3 bIT, Vector3 bOB, Vector3 bOT,
        Vector3 innerNormal, Vector3 outerNormal, Vector3 fwdDir,
        Material mat)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;

        MeshFilter mf = go.AddComponent<MeshFilter>();
        MeshRenderer mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;

        List<Vector3> verts = new List<Vector3>(24);
        List<Vector3> norms = new List<Vector3>(24);
        List<Vector2> uvs   = new List<Vector2>(24);
        List<int> tris      = new List<int>(36);

        float uvPerMeter = 0.5f;

        void AddQuadFace(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector3 shadingNormal, Vector3 geomOutwardHint)
        {
            Vector3 geomN = Vector3.Cross(v1 - v0, v2 - v0);
            if (Vector3.Dot(geomN, geomOutwardHint) < 0f)
            {
                Vector3 tmp = v1; v1 = v3; v3 = tmp;
            }

            int baseIdx = verts.Count;
            verts.Add(v0); verts.Add(v1); verts.Add(v2); verts.Add(v3);

            Vector3 n = shadingNormal.normalized;
            for (int i = 0; i < 4; i++)
            {
                norms.Add(n);
                Vector3 wp = verts[baseIdx + i];
                if (Mathf.Abs(n.y) > 0.5f)
                    uvs.Add(new Vector2(wp.x, wp.z) * uvPerMeter);
                else if (Mathf.Abs(n.x) >= Mathf.Abs(n.z))
                    uvs.Add(new Vector2(wp.z, wp.y) * uvPerMeter);
                else
                    uvs.Add(new Vector2(wp.x, wp.y) * uvPerMeter);
            }

            tris.Add(baseIdx + 0); tris.Add(baseIdx + 1); tris.Add(baseIdx + 2);
            tris.Add(baseIdx + 0); tris.Add(baseIdx + 2); tris.Add(baseIdx + 3);
        }

        // 1. Flat Sloped Top Handrail Face (uses Vector3.up shading normal so it matches all other bright white wall tops)
        AddQuadFace(fIT, fOT, bOT, bIT, Vector3.up, Vector3.up);
        // 2. Flat Bottom Face on the floor
        AddQuadFace(fIB, bIB, bOB, fOB, Vector3.down, Vector3.down);
        // 3. Flat Inner Wall Face (facing the stairs)
        AddQuadFace(fIB, fIT, bIT, bIB, innerNormal, innerNormal);
        // 4. Flat Outer Wall Face (facing the exterior of the staircase)
        AddQuadFace(fOB, bOB, bOT, fOT, outerNormal, outerNormal);
        // 5. Front Vertical Cap Face at stairStartS
        AddQuadFace(fIB, fOB, fOT, fIT, -fwdDir, -fwdDir);
        // 6. Back Vertical Cap Face at stairEndS
        AddQuadFace(bIB, bIT, bOT, bOB, fwdDir, fwdDir);

        Mesh mesh = new Mesh { name = name + "_Mesh" };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        mf.sharedMesh = mesh;

        return go;
    }

    void CreateWallColliderWorld(Transform parent, Vector3 worldPos, Vector3 size)
    {
        GameObject colObj = new GameObject("WallCollider");
        colObj.transform.SetParent(parent, false);
        colObj.transform.position = new Vector3(worldPos.x, 1.05f, worldPos.z);
        BoxCollider bc = colObj.AddComponent<BoxCollider>();
        bc.size = new Vector3(size.x, 2.10f, size.z);
    }

    void BuildUnoccupiedCheckerboardCell(int r, int c)
    {
        Vector3 center = CellToWorldCenter(r, c, 0f);
        GameObject chkObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
        chkObj.name = $"CheckerBlock_{r}_{c}";
        Destroy(chkObj.GetComponent<Collider>());
        chkObj.transform.SetParent(mazeRoot.transform, false);

        float blockH = Mathf.Max(0.1f, wallHeight - 0.04f);
        Vector3 worldCenter = center + new Vector3(0f, blockH * 0.5f - 0.02f, 0f);
        chkObj.transform.position = worldCenter;
        Vector3 scale = new Vector3(cellSize, blockH, cellSize);
        chkObj.transform.localScale = scale;

        NormalizeMeshUVsToWorldSpacePosition(chkObj, PrimitiveType.Cube, worldCenter, scale, checkerSquaresPerMeter * 0.5f);
        chkObj.GetComponent<Renderer>().sharedMaterial = checkerboardMaterial;
    }

    void BuildWideCellFloorAndBreadcrumbs(Transform parent, int r, int c, int subLayer, Material floorMat, Material crumbMat, bool includeFloorMesh)
    {
        Vector3 center = CellToWorldCenter(r, c, 0f);
        GameObject cellObj = new GameObject($"Cell_{r}_{c}_Sub{subLayer}");
        cellObj.transform.SetParent(parent, false);
        cellObj.transform.position = center;

        if (includeFloorMesh)
        {
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "WhiteFloor";
            floor.transform.SetParent(cellObj.transform, false);
            floor.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            Vector3 floorScale = new Vector3(cellSize, 0.1f, cellSize);
            floor.transform.localScale = floorScale;
            NormalizeMeshUVsToWorldSpacePosition(floor, PrimitiveType.Cube, center + new Vector3(0f, -0.05f, 0f), floorScale);
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;
            ConfigureFloorTeleportationArea(floor);
        }

        float crumbWidth = cellSize * 0.625f;
        float stubLen = (cellSize - crumbWidth) * 0.5f;
        float stubOffset = (crumbWidth + stubLen) * 0.5f;
        float crumbY = 0.008f + (subLayer == AmazingMazeData.LAYER_WIDE_BRIDGE ? 0.002f : 0f);

        GameObject[] crumbs = new GameObject[5];
        crumbs[4] = CreateCrumbPiece(cellObj.transform, "Crumb_Center", center, Vector3.up * crumbY, new Vector3(crumbWidth, 0.015f, crumbWidth), crumbMat);
        crumbs[AmazingMazeData.DIR_LEFT]  = CreateCrumbPiece(cellObj.transform, "Crumb_W", center, new Vector3(-stubOffset, crumbY, 0f), new Vector3(stubLen, 0.015f, crumbWidth), crumbMat);
        crumbs[AmazingMazeData.DIR_DOWN]  = CreateCrumbPiece(cellObj.transform, "Crumb_S", center, new Vector3(0f, crumbY, -stubOffset), new Vector3(crumbWidth, 0.015f, stubLen), crumbMat);
        crumbs[AmazingMazeData.DIR_RIGHT] = CreateCrumbPiece(cellObj.transform, "Crumb_E", center, new Vector3(stubOffset, crumbY, 0f),  new Vector3(stubLen, 0.015f, crumbWidth), crumbMat);
        crumbs[AmazingMazeData.DIR_UP]    = CreateCrumbPiece(cellObj.transform, "Crumb_N", center, new Vector3(0f, crumbY, stubOffset),  new Vector3(crumbWidth, 0.015f, stubLen), crumbMat);

        breadcrumbMeshes[(r, c, subLayer)] = crumbs;
    }

    void BuildCycladicCellWalls(int r, int c, int openMask)
    {
        Vector3 center = CellToWorldCenter(r, c, 0f);
        Transform cellTransform = mazeRoot.transform.Find($"Cell_{r}_{c}_Sub1");
        if (cellTransform == null) return;

        float half = cellSize * 0.5f;
        if ((openMask & (1 << AmazingMazeData.DIR_LEFT)) == 0)
            CreateCycladicWall(cellTransform, center + new Vector3(-half, 0f, 0f), new Vector3(-half, 0f, 0f), cellSize, true);
        if ((openMask & (1 << AmazingMazeData.DIR_RIGHT)) == 0)
            CreateCycladicWall(cellTransform, center + new Vector3(half, 0f, 0f), new Vector3(half, 0f, 0f), cellSize, true);
        if ((openMask & (1 << AmazingMazeData.DIR_UP)) == 0)
            CreateCycladicWall(cellTransform, center + new Vector3(0f, 0f, half), new Vector3(0f, 0f, half), cellSize, false);
        if ((openMask & (1 << AmazingMazeData.DIR_DOWN)) == 0)
            CreateCycladicWall(cellTransform, center + new Vector3(0f, 0f, -half), new Vector3(0f, 0f, -half), cellSize, false);
    }

    void CreateCycladicWall(Transform parent, Vector3 worldBaseCenter, Vector3 localBaseCenter, float length, bool alongZ)
    {
        GameObject wallGroup = new GameObject("CycladicWallGroup");
        wallGroup.transform.SetParent(parent, false);
        wallGroup.transform.localPosition = localBaseCenter;

        float radius = wallThickness * 0.5f;
        float bodyHeight = Mathf.Max(0.2f, wallHeight - radius);

        GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(body.GetComponent<Collider>());
        body.transform.SetParent(wallGroup.transform, false);
        body.transform.localPosition = new Vector3(0f, bodyHeight * 0.5f, 0f);
        Vector3 bodyScale = alongZ
            ? new Vector3(wallThickness, bodyHeight, length)
            : new Vector3(length, bodyHeight, wallThickness);
        body.transform.localScale = bodyScale;
        NormalizeMeshUVsToWorldSpacePosition(body, PrimitiveType.Cube, worldBaseCenter + new Vector3(0f, bodyHeight * 0.5f, 0f), bodyScale);
        body.GetComponent<Renderer>().sharedMaterial = whiteWallMaterial;

        GameObject topCap = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(topCap.GetComponent<Collider>());
        topCap.transform.SetParent(wallGroup.transform, false);
        topCap.transform.localPosition = new Vector3(0f, bodyHeight, 0f);
        topCap.transform.localRotation = alongZ ? Quaternion.Euler(90f, 0f, 0f) : Quaternion.Euler(0f, 0f, 90f);
        Vector3 capScale = new Vector3(wallThickness, length * 0.5f, wallThickness);
        topCap.transform.localScale = capScale;
        NormalizeMeshUVsToWorldSpacePosition(topCap, PrimitiveType.Cylinder, worldBaseCenter + new Vector3(0f, bodyHeight, 0f), capScale);
        topCap.GetComponent<Renderer>().sharedMaterial = whiteWallMaterial;

        float endOffset = length * 0.5f;
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Vector3 postPos = alongZ ? new Vector3(0f, 0f, sign * endOffset) : new Vector3(sign * endOffset, 0f, 0f);

            GameObject post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(post.GetComponent<Collider>());
            post.transform.SetParent(wallGroup.transform, false);
            post.transform.localPosition = postPos + new Vector3(0f, bodyHeight * 0.5f, 0f);
            Vector3 postScale = new Vector3(wallThickness, bodyHeight * 0.5f, wallThickness);
            post.transform.localScale = postScale;
            NormalizeMeshUVsToWorldSpacePosition(post, PrimitiveType.Cylinder, worldBaseCenter + postPos, postScale);
            post.GetComponent<Renderer>().sharedMaterial = whiteWallMaterial;

            GameObject dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(dome.GetComponent<Collider>());
            dome.transform.SetParent(wallGroup.transform, false);
            dome.transform.localPosition = postPos + new Vector3(0f, bodyHeight, 0f);
            Vector3 domeScale = Vector3.one * wallThickness;
            dome.transform.localScale = domeScale;
            NormalizeMeshUVsToWorldSpacePosition(dome, PrimitiveType.Sphere, worldBaseCenter + postPos, domeScale);
            dome.GetComponent<Renderer>().sharedMaterial = whiteWallMaterial;
        }

        BoxCollider col = wallGroup.AddComponent<BoxCollider>();
        col.center = new Vector3(0f, 1.05f, 0f);
        col.size = alongZ
            ? new Vector3(wallThickness, 2.10f, length + wallThickness)
            : new Vector3(length + wallThickness, 2.10f, wallThickness);
    }

    void BuildUpperNarrowCorridorCell(int r, int c, int nBaseOpen)
    {
        Vector3 center = CellToWorldCenter(r, c, upperFloorY);
        GameObject cellObj = new GameObject($"NarrowCell_{r}_{c}_Sub3");
        cellObj.transform.SetParent(mazeRoot.transform, false);
        cellObj.transform.position = center;

        float innerW = narrowCorridorWidth;
        float innerHW = innerW * 0.5f;
        float nwt = narrowWallThickness;
        float halfWT = nwt * 0.5f;
        float nwh = narrowWallHeight;
        float halfWall = (innerW + nwt) * 0.5f;
        float outerHW = innerHW + nwt;
        float outerW = outerHW * 2f;
        float armLen = cellSize * 0.5f - outerHW;
        float armMid = outerHW + armLen * 0.5f;
        float armFloorLen = cellSize * 0.5f - innerHW;
        float armFloorMid = innerHW + armFloorLen * 0.5f;
        float floorThick = 0.12f;
        float fullWallH = nwh + floorThick;
        float wallMidY = (nwh - floorThick) * 0.5f;
        float ew = blackEdgeOutlineWidth;

        // 1. Center junction floor slab (spans innerW x innerW between the walls so exterior wall faces have zero z-fighting)
        GameObject centerFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        centerFloor.name = "NarrowCenterFloor";
        centerFloor.transform.SetParent(cellObj.transform, false);
        centerFloor.transform.position = center + new Vector3(0f, -floorThick * 0.5f, 0f);
        Vector3 cfScale = new Vector3(innerW, floorThick, innerW);
        centerFloor.transform.localScale = cfScale;
        NormalizeMeshUVsToWorldSpacePosition(centerFloor, PrimitiveType.Cube, centerFloor.transform.position, cfScale);
        centerFloor.GetComponent<Renderer>().sharedMaterial = whiteFloorMaterial;
        ConfigureFloorTeleportationArea(centerFloor);

        bool openN = (nBaseOpen & (1 << AmazingMazeData.DIR_UP)) != 0;
        bool openS = (nBaseOpen & (1 << AmazingMazeData.DIR_DOWN)) != 0;
        bool openW = (nBaseOpen & (1 << AmazingMazeData.DIR_LEFT)) != 0;
        bool openE = (nBaseOpen & (1 << AmazingMazeData.DIR_RIGHT)) != 0;

        // 2. 4 Corner Posts around the center junction (extending from -floorThick to +nwh)
        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 pPos = center + new Vector3(sx * halfWall, 0f, sz * halfWall);
                CreateWallBoxWithMaterial(cellObj.transform, $"NarrowPost_{sx}_{sz}", pPos + new Vector3(0f, wallMidY, 0f), new Vector3(nwt, fullWallH, nwt), whiteWallMaterial);

                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                {
                    bool openX = (sx == 1) ? openE : openW;
                    bool openZ = (sz == 1) ? openN : openS;

                    // Outer +sx face (exposed when !openX): top bar at nwh and bottom bar at -floorThick (NO mid-seam bar at y=0!)
                    if (!openX)
                    {
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(sx * halfWT, nwh, 0f), new Vector3(ew, ew, nwt + ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(sx * halfWT, -floorThick, 0f), new Vector3(ew, ew, nwt + ew), blackEdgeMaterial);
                    }
                    // Inner -sx face (exposed onto the openZ walkway when openZ is true): top bar at nwh and inner floor bar at ew * 0.5f
                    if (openZ)
                    {
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(-sx * halfWT, nwh, 0f), new Vector3(ew, ew, nwt + ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(-sx * halfWT, ew * 0.5f, 0f), new Vector3(ew, ew, nwt + ew), blackEdgeMaterial);
                    }
                    // Outer +sz face (exposed when !openZ): top bar at nwh and bottom bar at -floorThick (NO mid-seam bar at y=0!)
                    if (!openZ)
                    {
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(0f, nwh, sz * halfWT), new Vector3(nwt + ew, ew, ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(0f, -floorThick, sz * halfWT), new Vector3(nwt + ew, ew, ew), blackEdgeMaterial);
                    }
                    // Inner -sz face (exposed onto the openX walkway when openX is true): top bar at nwh and inner floor bar at ew * 0.5f
                    if (openX)
                    {
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(0f, nwh, -sz * halfWT), new Vector3(nwt + ew, ew, ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(0f, ew * 0.5f, -sz * halfWT), new Vector3(nwt + ew, ew, ew), blackEdgeMaterial);
                    }

                    // Vertical corner bars: only exist when openX == openZ (either both closed = corner/dead-end, or both open = L-turn/intersection)
                    if (openX == openZ)
                    {
                        // Outer corner at (+sx * halfWT, +sz * halfWT) extends from -floorThick to +nwh
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(sx * halfWT, wallMidY, sz * halfWT), new Vector3(ew, fullWallH + ew, ew), blackEdgeMaterial);
                        // Inner walkway corner at (-sx * halfWT, -sz * halfWT) extends from 0 to +nwh
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, pPos + new Vector3(-sx * halfWT, nwh * 0.5f, -sz * halfWT), new Vector3(ew, nwh + ew, ew), blackEdgeMaterial);
                    }
                }
            }
        }

        // 3. Open Arms or Closed Cross-Walls in each of the 4 directions
        for (int dir = 0; dir < 4; dir++)
        {
            bool isOpen = (nBaseOpen & (1 << dir)) != 0;
            bool alongZ = (dir == AmazingMazeData.DIR_UP || dir == AmazingMazeData.DIR_DOWN);
            float sign = (dir == AmazingMazeData.DIR_UP || dir == AmazingMazeData.DIR_RIGHT) ? 1f : -1f;

            if (isOpen)
            {
                Vector3 armCenter = center + (alongZ ? new Vector3(0f, 0f, sign * armMid) : new Vector3(sign * armMid, 0f, 0f));
                Vector3 armFloorPos = center + (alongZ ? new Vector3(0f, -floorThick * 0.5f, sign * armFloorMid) : new Vector3(sign * armFloorMid, -floorThick * 0.5f, 0f));
                Vector3 fScale = alongZ ? new Vector3(innerW, floorThick, armFloorLen) : new Vector3(armFloorLen, floorThick, innerW);

                GameObject armFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                armFloor.name = $"NarrowArmFloor_{dir}";
                armFloor.transform.SetParent(cellObj.transform, false);
                armFloor.transform.position = armFloorPos;
                armFloor.transform.localScale = fScale;
                NormalizeMeshUVsToWorldSpacePosition(armFloor, PrimitiveType.Cube, armFloorPos, fScale);
                armFloor.GetComponent<Renderer>().sharedMaterial = whiteFloorMaterial;
                ConfigureFloorTeleportationArea(armFloor);

                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 wallPos = armCenter + (alongZ ? new Vector3(side * halfWall, wallMidY, 0f) : new Vector3(0f, wallMidY, side * halfWall));
                    Vector3 wallScale = alongZ ? new Vector3(nwt, fullWallH, armLen) : new Vector3(armLen, fullWallH, nwt);
                    CreateWallBoxWithMaterial(cellObj.transform, "NarrowArmSideWall", wallPos, wallScale, whiteWallMaterial);

                    Vector3 colPos = armCenter + (alongZ ? new Vector3(side * halfWall, 1.5f, 0f) : new Vector3(0f, 1.5f, side * halfWall));
                    CreateTunnelCollider(cellObj.transform, "NarrowArmCol", colPos, alongZ ? new Vector3(nwt, 3.0f, armLen) : new Vector3(armLen, 3.0f, nwt));

                    if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                    {
                        Vector3 barScale = alongZ ? new Vector3(ew, ew, armLen + ew) : new Vector3(armLen + ew, ew, ew);
                        float innerCoord = side * innerHW;
                        float outerCoord = side * outerHW;

                        // Inner walkway face: top bar at nwh and floor crease bar at ew * 0.5f
                        Vector3 innerTop = armCenter + (alongZ ? new Vector3(innerCoord, nwh, 0f) : new Vector3(0f, nwh, innerCoord));
                        Vector3 innerBot = armCenter + (alongZ ? new Vector3(innerCoord, ew * 0.5f, 0f) : new Vector3(0f, ew * 0.5f, innerCoord));
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, innerTop, barScale, blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, innerBot, barScale, blackEdgeMaterial);

                        // Outer exterior face: top bar at nwh and bottom bar at -floorThick (NO mid-seam bar at y=0!)
                        Vector3 outerTop = armCenter + (alongZ ? new Vector3(outerCoord, nwh, 0f) : new Vector3(0f, nwh, outerCoord));
                        Vector3 outerBot = armCenter + (alongZ ? new Vector3(outerCoord, -floorThick, 0f) : new Vector3(0f, -floorThick, outerCoord));
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, outerTop, barScale, blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(cellObj.transform, outerBot, barScale, blackEdgeMaterial);
                    }
                }
            }
            else
            {
                Vector3 closeMid = center + (alongZ ? new Vector3(0f, 0f, sign * halfWall) : new Vector3(sign * halfWall, 0f, 0f));
                Vector3 closeScale = alongZ ? new Vector3(innerW, fullWallH, nwt) : new Vector3(nwt, fullWallH, innerW);
                CreateWallBoxWithMaterial(cellObj.transform, $"NarrowCloseWall_{dir}", closeMid + new Vector3(0f, wallMidY, 0f), closeScale, whiteWallMaterial);

                CreateTunnelCollider(cellObj.transform, $"NarrowCloseCol_{dir}", closeMid + new Vector3(0f, 1.5f, 0f), alongZ ? new Vector3(outerW, 3.0f, nwt) : new Vector3(nwt, 3.0f, outerW));

                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                {
                    Vector3 barScale = alongZ ? new Vector3(innerW + ew, ew, ew) : new Vector3(ew, ew, innerW + ew);

                    // Inner walkway face (-sign * halfWT): top bar at nwh and floor crease bar at ew * 0.5f
                    Vector3 innerTop = closeMid + (alongZ ? new Vector3(0f, nwh, -sign * halfWT) : new Vector3(-sign * halfWT, nwh, 0f));
                    Vector3 innerBot = closeMid + (alongZ ? new Vector3(0f, ew * 0.5f, -sign * halfWT) : new Vector3(-sign * halfWT, ew * 0.5f, 0f));
                    CreateBlackEdgeBarWithMaterial(cellObj.transform, innerTop, barScale, blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(cellObj.transform, innerBot, barScale, blackEdgeMaterial);

                    // Outer exterior face (+sign * halfWT): top bar at nwh and bottom bar at -floorThick (NO mid-seam bar at y=0!)
                    Vector3 outerTop = closeMid + (alongZ ? new Vector3(0f, nwh, sign * halfWT) : new Vector3(sign * halfWT, nwh, 0f));
                    Vector3 outerBot = closeMid + (alongZ ? new Vector3(0f, -floorThick, sign * halfWT) : new Vector3(sign * halfWT, -floorThick, 0f));
                    CreateBlackEdgeBarWithMaterial(cellObj.transform, outerTop, barScale, blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(cellObj.transform, outerBot, barScale, blackEdgeMaterial);
                }
            }
        }

        // 4. Upper Narrow Breadcrumbs
        float crumbWidth = cellSize * 0.25f;
        float stubLen = (cellSize - crumbWidth) * 0.5f;
        float stubOffset = (crumbWidth + stubLen) * 0.5f;
        float crumbY = 0.008f;

        GameObject[] crumbs = new GameObject[5];
        crumbs[4] = CreateCrumbPiece(cellObj.transform, "Crumb_Center", center, Vector3.up * crumbY, new Vector3(crumbWidth, 0.015f, crumbWidth), blackBreadcrumbMaterial);
        crumbs[AmazingMazeData.DIR_LEFT]  = CreateCrumbPiece(cellObj.transform, "Crumb_W", center, new Vector3(-stubOffset, crumbY, 0f), new Vector3(stubLen, 0.015f, crumbWidth), blackBreadcrumbMaterial);
        crumbs[AmazingMazeData.DIR_DOWN]  = CreateCrumbPiece(cellObj.transform, "Crumb_S", center, new Vector3(0f, crumbY, -stubOffset), new Vector3(crumbWidth, 0.015f, stubLen), blackBreadcrumbMaterial);
        crumbs[AmazingMazeData.DIR_RIGHT] = CreateCrumbPiece(cellObj.transform, "Crumb_E", center, new Vector3(stubOffset, crumbY, 0f),  new Vector3(stubLen, 0.015f, crumbWidth), blackBreadcrumbMaterial);
        crumbs[AmazingMazeData.DIR_UP]    = CreateCrumbPiece(cellObj.transform, "Crumb_N", center, new Vector3(0f, crumbY, stubOffset),  new Vector3(crumbWidth, 0.015f, stubLen), blackBreadcrumbMaterial);

        breadcrumbMeshes[(r, c, AmazingMazeData.LAYER_NARROW_BASE)] = crumbs;
    }

    void BuildTaperedRampStairsCell(int r, int c, int wBaseOpen, int nBaseOpen)
    {
        Vector3 cellCenter = CellToWorldCenter(r, c, 0f);
        GameObject rampObj = new GameObject($"TaperedRampStairs_{r}_{c}");
        rampObj.transform.SetParent(mazeRoot.transform, false);
        rampObj.transform.position = cellCenter;

        int wideDir = 0, narrowDir = 2;
        for (int d = 0; d < 4; d++)
        {
            if ((wBaseOpen & (1 << d)) != 0) wideDir = d;
            if ((nBaseOpen & (1 << d)) != 0) narrowDir = d;
        }

        // fwd points from the lower wide entrance (s = -1.5m) into the ramp cell toward s = +1.5m
        Vector3 fwd = -DirToWorldVec(wideDir);
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
        bool fwdAlongZ = Mathf.Abs(fwd.z) > 0.5f;

        Vector3 LocalToWorld(float uRight, float y, float sFwd)
        {
            return cellCenter + right * uRight + Vector3.up * y + fwd * sFwd;
        }

        Vector3 LocalScale(float sizeRight, float sizeY, float sizeFwd)
        {
            return fwdAlongZ ? new Vector3(sizeRight, sizeY, sizeFwd) : new Vector3(sizeFwd, sizeY, sizeRight);
        }

        float wt = wallThickness;
        float halfWT = wt * 0.5f;
        float wh = wallHeight;
        float nwt = narrowWallThickness;
        float halfNWT = nwt * 0.5f;
        float nwh = narrowWallHeight;
        float ew = blackEdgeOutlineWidth;
        float wideWallCenterU = cellSize * 0.5f;
        float halfWideInner = wideWallCenterU - halfWT;
        float halfNarrowInner = narrowCorridorWidth * 0.5f;

        List<GameObject> rampCrumbs = new List<GameObject>();

        bool isStraightRamp = (narrowDir == AmazingMazeData.DirOpp(wideDir));

        if (isStraightRamp)
        {
            // 1. Lower Wide Entrance Landing (s in [-1.50, -1.10])
            float lowLandingLen = 0.40f;
            float lowLandingMidS = -cellSize * 0.5f + lowLandingLen * 0.5f;
            Vector3 lowFloorPos = LocalToWorld(0f, -0.05f, lowLandingMidS);
            Vector3 lowFloorScale = LocalScale(cellSize, 0.1f, lowLandingLen);
            CreateWallBoxWithMaterial(rampObj.transform, "RampLowerLanding", lowFloorPos, lowFloorScale, whiteFloorMaterial);

            // Wide side wall stubs centered at wideWallCenterU (+/-1.50m) so they connect 100% flush with CornerPost and wide walls
            float stubLen = lowLandingLen - halfWT;
            float stubMidS = -cellSize * 0.5f + halfWT + stubLen * 0.5f;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 stubPos = LocalToWorld(side * wideWallCenterU, wh * 0.5f, stubMidS);
                CreateWallBoxWithMaterial(rampObj.transform, "RampWideStubWall", stubPos, LocalScale(wt, wh, stubLen), whiteWallMaterial);
                // Beside an ordinary covered tunnel the wall here is the tunnel's full-height closed side, which
                // swallows this low stub: no outline of its own.
                Vector3 sideVec = right * side;
                int sideDir = Mathf.Abs(sideVec.x) > 0.5f ? (sideVec.x > 0f ? AmazingMazeData.DIR_RIGHT : AmazingMazeData.DIR_LEFT)
                                                         : (sideVec.z > 0f ? AmazingMazeData.DIR_UP : AmazingMazeData.DIR_DOWN);
                var sideCell = AmazingMazeData.StepCoord(r, c, sideDir);
                bool besideCoveredTunnel = MazeData.IsCoveredTunnel(sideCell.r, sideCell.c);
                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit && !besideCoveredTunnel)
                {
                    for (int fSide = -1; fSide <= 1; fSide += 2)
                    {
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(side * wideWallCenterU + fSide * halfWT, wh, stubMidS), LocalScale(ew, ew, stubLen + ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(side * wideWallCenterU + fSide * halfWT, ew * 0.5f, stubMidS), LocalScale(ew, ew, stubLen + ew), blackEdgeMaterial);
                    }
                }
            }

            // Crumb on lower landing
            float crumbWide = cellSize * 0.625f;
            rampCrumbs.Add(CreateCrumbPiece(rampObj.transform, "RampCrumb_Low", cellCenter, LocalToWorld(0f, 0.008f, lowLandingMidS) - cellCenter, LocalScale(crumbWide, 0.015f, lowLandingLen), blackBreadcrumbMaterial));

            // 2. Smooth Flat-Topped Sloped Handrail Side Walls (s in [-1.10, +1.10], extending solidly down to the floor y = 0)
            int numSteps = 10;
            float stairStartS = -1.10f;
            float stairEndS = 1.10f;
            float stepDepth = (stairEndS - stairStartS) / numSteps;
            float stepRise = upperFloorY / numSteps;
            float floorThick = 0.12f;
            float outerNarrowW = narrowCorridorWidth + nwt * 2f;

            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 fIB = LocalToWorld(side * halfWideInner, 0f, stairStartS);
                Vector3 fIT = LocalToWorld(side * halfWideInner, wh, stairStartS);
                Vector3 fOB = LocalToWorld(side * (halfWideInner + wt), 0f, stairStartS);
                Vector3 fOT = LocalToWorld(side * (halfWideInner + wt), wh, stairStartS);

                Vector3 bIB = LocalToWorld(side * halfNarrowInner, 0f, stairEndS);
                Vector3 bIT = LocalToWorld(side * halfNarrowInner, upperFloorY + nwh, stairEndS);
                Vector3 bOB = LocalToWorld(side * (halfNarrowInner + nwt), 0f, stairEndS);
                Vector3 bOT = LocalToWorld(side * (halfNarrowInner + nwt), upperFloorY + nwh, stairEndS);

                CreateSlopedTaperedWallMesh(
                    rampObj.transform,
                    $"StairSmoothSlopedWall_{side}",
                    fIB, fIT, fOB, fOT,
                    bIB, bIT, bOB, bOT,
                    -side * right, side * right, fwd,
                    whiteWallMaterial);

                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                {
                    // Sloped top inner & outer handrail edges (matching the blue lines!)
                    CreateEdgeBarBetweenPoints(rampObj.transform, fIT, bIT, ew, blackEdgeMaterial);
                    CreateEdgeBarBetweenPoints(rampObj.transform, fOT, bOT, ew, blackEdgeMaterial);

                    // Outer floor-level bottom edge bar along y = 0
                    CreateEdgeBarBetweenPoints(rampObj.transform, fOB + Vector3.up * (ew * 0.5f), bOB + Vector3.up * (ew * 0.5f), ew, blackEdgeMaterial);

                    // Transverse top handrail creases at bottom (s = stairStartS, y = wh) and top (s = stairEndS, y = upperFloorY + nwh)
                    CreateEdgeBarBetweenPoints(rampObj.transform, fIT, fOT, ew, blackEdgeMaterial);
                    CreateEdgeBarBetweenPoints(rampObj.transform, bIT, bOT, ew, blackEdgeMaterial);

                    // Vertical corner bars at front transition (s = stairStartS) and back transition (s = stairEndS)
                    CreateEdgeBarBetweenPoints(rampObj.transform, fOB, fOT, ew, blackEdgeMaterial);
                    CreateEdgeBarBetweenPoints(rampObj.transform, fIB, fIT, ew, blackEdgeMaterial);
                    CreateEdgeBarBetweenPoints(rampObj.transform, bOB, bOT, ew, blackEdgeMaterial);
                    CreateEdgeBarBetweenPoints(rampObj.transform, LocalToWorld(side * halfNarrowInner, upperFloorY, stairEndS), bIT, ew, blackEdgeMaterial);
                }
            }

            // Solid back wall at s = stairEndS closing the underside of the stairs from y = 0 up to upperFloorY - floorThick
            float pedestalBackH = upperFloorY - floorThick;
            CreateWallBoxWithMaterial(
                rampObj.transform,
                "RampPedestalBackWall",
                LocalToWorld(0f, pedestalBackH * 0.5f, stairEndS - 0.02f),
                LocalScale(outerNarrowW, pedestalBackH, 0.04f),
                whiteWallMaterial);
            if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
            {
                CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(0f, ew * 0.5f, stairEndS), LocalScale(outerNarrowW + ew, ew, ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(0f, pedestalBackH, stairEndS), LocalScale(outerNarrowW + ew, ew, ew), blackEdgeMaterial);
            }

            // 10 Solid Stair Steps between the two flat sloped side walls (extending all the way down to y = 0 so no stepped underside is ever visible)
            for (int i = 0; i < numSteps; i++)
            {
                float t0 = (float)i / numSteps;
                float t1 = (float)(i + 1) / numSteps;
                float tMid = (i + 0.5f) / numSteps;

                float uFront = Mathf.Lerp(halfWideInner, halfNarrowInner, t0);
                float uBack  = Mathf.Lerp(halfWideInner, halfNarrowInner, t1);

                float frontS = stairStartS + i * stepDepth;
                float backS  = frontS + stepDepth;
                float stepMidS = (frontS + backS) * 0.5f;
                float stepTopY = (i + 1) * stepRise;

                // Step block extends solidly from y = 0 to stepTopY and tucks 0.06m inside the solid side walls
                Vector3 stepPos = LocalToWorld(0f, stepTopY * 0.5f, stepMidS);
                Vector3 stepScale = LocalScale((uFront + 0.06f) * 2f, stepTopY, stepDepth + 0.005f);
                CreateWallBoxWithMaterial(rampObj.transform, $"StairStep_{i}", stepPos, stepScale, whiteFloorMaterial);

                // Step surface outlines (strictly on the walkable stair treads and risers between the two flat walls)
                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                {
                    CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(0f, stepTopY, frontS), LocalScale(uFront * 2f + ew, ew, ew), blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(0f, i * stepRise + ew * 0.5f, frontS), LocalScale(uFront * 2f + ew, ew, ew), blackEdgeMaterial);

                    for (int side = -1; side <= 1; side += 2)
                    {
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(side * uFront, stepTopY - stepRise * 0.5f, frontS), LocalScale(ew, stepRise + ew, ew), blackEdgeMaterial);
                        CreateEdgeBarBetweenPoints(
                            rampObj.transform,
                            LocalToWorld(side * uFront, stepTopY + ew * 0.5f, frontS),
                            LocalToWorld(side * uBack, stepTopY + ew * 0.5f, backS),
                            ew,
                            blackEdgeMaterial);
                    }
                }

                // Step breadcrumb strip on top of step i (plus riser crumb so path looks continuous from any angle!)
                float curCrumbW = Mathf.Lerp(crumbWide, cellSize * 0.25f, tMid);
                rampCrumbs.Add(CreateCrumbPiece(rampObj.transform, $"RampCrumb_Step_{i}", cellCenter, LocalToWorld(0f, stepTopY + 0.008f, stepMidS) - cellCenter, LocalScale(curCrumbW, 0.015f, stepDepth + 0.01f), blackBreadcrumbMaterial));
                rampCrumbs.Add(CreateCrumbPiece(rampObj.transform, $"RampCrumb_Riser_{i}", cellCenter, LocalToWorld(0f, stepTopY - stepRise * 0.5f, frontS - 0.006f) - cellCenter, LocalScale(curCrumbW, stepRise, 0.012f), blackBreadcrumbMaterial));
            }

            // 3. Upper Narrow Exit Landing (s in [+1.10, +1.50])
            float highLandingLen = 0.40f;
            float highLandingMidS = cellSize * 0.5f - highLandingLen * 0.5f;
            float fullHighWallH = nwh + floorThick;
            float highWallMidY = upperFloorY + (nwh - floorThick) * 0.5f;
            Vector3 highFloorPos = LocalToWorld(0f, upperFloorY - floorThick * 0.5f, highLandingMidS);
            CreateWallBoxWithMaterial(rampObj.transform, "RampUpperLanding", highFloorPos, LocalScale(narrowCorridorWidth, floorThick, highLandingLen), whiteFloorMaterial);

            float highWallU = (narrowCorridorWidth + nwt) * 0.5f;
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 hwPos = LocalToWorld(side * highWallU, highWallMidY, highLandingMidS);
                CreateWallBoxWithMaterial(rampObj.transform, "RampNarrowExitWall", hwPos, LocalScale(nwt, fullHighWallH, highLandingLen), whiteWallMaterial);
                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                {
                    float innerU = side * halfNarrowInner;
                    float outerU = side * (halfNarrowInner + nwt);
                    Vector3 barScale = LocalScale(ew, ew, highLandingLen + ew);

                    // Inner walkway face: top bar at upperFloorY + nwh and floor bar at upperFloorY + ew * 0.5f
                    CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(innerU, upperFloorY + nwh, highLandingMidS), barScale, blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(innerU, upperFloorY + ew * 0.5f, highLandingMidS), barScale, blackEdgeMaterial);

                    // Outer exterior face: top bar at upperFloorY + nwh and bottom bar at upperFloorY - floorThick (NO mid-seam bar at upperFloorY!)
                    CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(outerU, upperFloorY + nwh, highLandingMidS), barScale, blackEdgeMaterial);
                    CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(outerU, upperFloorY - floorThick, highLandingMidS), barScale, blackEdgeMaterial);
                }
            }

            rampCrumbs.Add(CreateCrumbPiece(rampObj.transform, "RampCrumb_High", cellCenter, LocalToWorld(0f, upperFloorY + 0.008f, highLandingMidS) - cellCenter, LocalScale(cellSize * 0.25f, 0.015f, highLandingLen), blackBreadcrumbMaterial));

            // 4. Ground-level checkerboard base pad under the tapered/narrowed section of the ramp cell
            if (fillUnoccupiedWithCheckerboard)
            {
                float padLen = cellSize - lowLandingLen;
                float padMidS = -cellSize * 0.5f + lowLandingLen + padLen * 0.5f;
                GameObject chkPad = GameObject.CreatePrimitive(PrimitiveType.Cube);
                chkPad.name = "RampGroundCheckerPad";
                Destroy(chkPad.GetComponent<Collider>());
                chkPad.transform.SetParent(rampObj.transform, false);
                Vector3 chkPos = LocalToWorld(0f, -0.05f, padMidS);
                Vector3 chkScale = LocalScale(cellSize, 0.1f, padLen);
                chkPad.transform.position = chkPos;
                chkPad.transform.localScale = chkScale;
                NormalizeMeshUVsToWorldSpacePosition(chkPad, PrimitiveType.Cube, chkPos, chkScale, checkerSquaresPerMeter * 0.5f);
                chkPad.GetComponent<Renderer>().sharedMaterial = checkerboardMaterial;
            }

            // 5. Smooth Physics Colliders & Teleportation Surfaces for walking and teleporting up/down the straight tapered ramp
            Collider lowLandCol = CreateTunnelCollider(rampObj.transform, "RampLowLandingCol", LocalToWorld(0f, -0.05f, lowLandingMidS), LocalScale(cellSize, 0.1f, lowLandingLen));
            ConfigureFloorTeleportationArea(lowLandCol.gameObject);
            stairFloorColliders.Add(lowLandCol);

            Collider highLandCol = CreateTunnelCollider(rampObj.transform, "RampHighLandingCol", LocalToWorld(0f, upperFloorY - 0.05f, highLandingMidS), LocalScale(outerNarrowW, 0.1f, highLandingLen));
            ConfigureFloorTeleportationArea(highLandCol.gameObject);
            stairFloorColliders.Add(highLandCol);

            float slopeRun = stairEndS - stairStartS;
            float slopeLen = Mathf.Sqrt(slopeRun * slopeRun + upperFloorY * upperFloorY);
            float slopeAngle = Mathf.Atan2(upperFloorY, slopeRun) * Mathf.Rad2Deg;
            GameObject slopeColObj = new GameObject("RampSlopeCollider");
            slopeColObj.transform.SetParent(rampObj.transform, false);
            slopeColObj.transform.position = LocalToWorld(0f, upperFloorY * 0.5f - 0.04f, 0f);
            slopeColObj.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(-slopeAngle, 0f, 0f);
            BoxCollider slopeBC = slopeColObj.AddComponent<BoxCollider>();
            slopeBC.size = new Vector3(cellSize, 0.1f, slopeLen);
            ConfigureFloorTeleportationArea(slopeColObj);
            stairFloorColliders.Add(slopeBC);

            // Angled side-wall colliders that taper smoothly from wide (u = +/-1.32m) to narrow (u = +/-0.75m)
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 pStart = LocalToWorld(side * halfWideInner, 2.0f, -1.10f);
                Vector3 pEnd   = LocalToWorld(side * highWallU, 2.0f, 1.10f);
                Vector3 segVec = pEnd - pStart;
                GameObject taperWallCol = new GameObject($"RampTaperSideCol_{side}");
                taperWallCol.transform.SetParent(rampObj.transform, false);
                taperWallCol.transform.position = (pStart + pEnd) * 0.5f;
                taperWallCol.transform.rotation = Quaternion.LookRotation(segVec.normalized, Vector3.up);
                taperWallCol.AddComponent<BoxCollider>().size = new Vector3(nwt, 4.5f, segVec.magnitude);

                CreateTunnelCollider(rampObj.transform, "RampSideCol_HighStub", LocalToWorld(side * highWallU, upperFloorY + 1.2f, highLandingMidS), LocalScale(nwt, 2.6f, highLandingLen));
            }
        }
        else
        {
            // 90-DEGREE CORNER TURNING RAMP (Level 4):
            // Enters wide from wideDir (s = -1.50m, y = 0m) and turns 90 degrees toward narrowDir (turnSign * right, y = upperFloorY)
            Vector3 narrowVec = DirToWorldVec(narrowDir);
            float turnSign = (Vector3.Dot(narrowVec, right) >= 0f) ? 1f : -1f;

            // 1. Lower Wide Entrance Flight: 5 steps rising from y = 0m to y = 1.20m along s in [-1.50, -0.35]
            int lowSteps = 5;
            float lowStartS = -1.35f;
            float lowEndS = -0.35f;
            float lowStepDepth = (lowEndS - lowStartS) / lowSteps;
            float midY = upperFloorY * 0.5f;
            float lowStepRise = midY / lowSteps;

            CreateWallBoxWithMaterial(rampObj.transform, "CornerRampEntryPad", LocalToWorld(0f, -0.05f, -1.425f), LocalScale(cellSize, 0.1f, 0.15f), whiteFloorMaterial);

            for (int i = 0; i < lowSteps; i++)
            {
                float t = (i + 0.5f) / lowSteps;
                float curHalfInner = Mathf.Lerp(halfWideInner - halfWT, halfNarrowInner + 0.15f, t);
                float stepMidS = lowStartS + (i + 0.5f) * lowStepDepth;
                float stepTopY = (i + 1) * lowStepRise;

                CreateWallBoxWithMaterial(rampObj.transform, $"CornerLowStep_{i}", LocalToWorld(0f, stepTopY * 0.5f, stepMidS), LocalScale((curHalfInner + nwt) * 2f, stepTopY, lowStepDepth + 0.01f), whiteFloorMaterial);
                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                {
                    float frontS = lowStartS + i * lowStepDepth;
                    CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(0f, stepTopY, frontS), LocalScale(curHalfInner * 2f + ew, ew, ew), blackEdgeMaterial);
                }

                for (int side = -1; side <= 1; side += 2)
                {
                    float wU = side * (curHalfInner + halfNWT);
                    CreateWallBoxWithMaterial(rampObj.transform, $"CornerLowWall_{i}_{side}", LocalToWorld(wU, stepTopY + nwh * 0.5f, stepMidS), LocalScale(nwt, nwh, lowStepDepth + 0.01f), whiteWallMaterial);
                    if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                    {
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(side * curHalfInner, stepTopY + nwh, stepMidS), LocalScale(ew, ew, lowStepDepth + ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(side * (curHalfInner + nwt), stepTopY + nwh, stepMidS), LocalScale(ew, ew, lowStepDepth + ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(side * curHalfInner, stepTopY + ew * 0.5f, stepMidS), LocalScale(ew, ew, lowStepDepth + ew), blackEdgeMaterial);
                    }
                }

                float curCrumbW = Mathf.Lerp(cellSize * 0.625f, cellSize * 0.25f, t);
                rampCrumbs.Add(CreateCrumbPiece(rampObj.transform, $"CornerCrumb_Low_{i}", cellCenter, LocalToWorld(0f, stepTopY + 0.008f, stepMidS) - cellCenter, LocalScale(curCrumbW, 0.015f, lowStepDepth + 0.02f), blackBreadcrumbMaterial));
            }

            // 2. Corner Turn Mid-Landing at y = midY (s in [-0.35, +0.63], u in [-0.63, +0.63])
            float landHalf = halfNarrowInner + nwt;
            CreateWallBoxWithMaterial(rampObj.transform, "CornerMidLanding", LocalToWorld(0f, midY * 0.5f, 0.14f), LocalScale(landHalf * 2f, midY, 0.98f), whiteFloorMaterial);
            rampCrumbs.Add(CreateCrumbPiece(rampObj.transform, "CornerCrumb_Mid", cellCenter, LocalToWorld(0f, midY + 0.008f, 0f) - cellCenter, LocalScale(cellSize * 0.25f, 0.015f, cellSize * 0.25f), blackBreadcrumbMaterial));

            // Back & outer corner parapet walls around the mid-landing
            float highWallOffset = (narrowCorridorWidth + nwt) * 0.5f;
            CreateWallBoxWithMaterial(rampObj.transform, "CornerMidBackWall", LocalToWorld(0f, midY + nwh * 0.5f, highWallOffset), LocalScale(landHalf * 2f, nwh, nwt), whiteWallMaterial);
            CreateWallBoxWithMaterial(rampObj.transform, "CornerMidOuterWall", LocalToWorld(-turnSign * highWallOffset, midY + nwh * 0.5f, 0.14f), LocalScale(nwt, nwh, 0.98f), whiteWallMaterial);
            if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
            {
                CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(0f, midY + nwh, halfNarrowInner), LocalScale(narrowCorridorWidth + ew, ew, ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(0f, midY + ew * 0.5f, halfNarrowInner), LocalScale(narrowCorridorWidth + ew, ew, ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(-turnSign * halfNarrowInner, midY + nwh, 0.14f), LocalScale(ew, ew, 0.98f + ew), blackEdgeMaterial);
                CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(-turnSign * halfNarrowInner, midY + ew * 0.5f, 0.14f), LocalScale(ew, ew, 0.98f + ew), blackEdgeMaterial);
            }

            // 3. Upper Narrow Exit Flight: 5 steps rising from y = midY to y = upperFloorY along turnSign * u in [0.50, 1.50]
            int highSteps = 5;
            float highStartU = 0.50f;
            float highEndU = 1.50f;
            float highStepDepth = (highEndU - highStartU) / highSteps;
            float highStepRise = (upperFloorY - midY) / highSteps;

            for (int i = 0; i < highSteps; i++)
            {
                float stepMidU = turnSign * (highStartU + (i + 0.5f) * highStepDepth);
                float stepTopY = midY + (i + 1) * highStepRise;
                float stepBotY = midY - 0.12f;
                float blockH = stepTopY - stepBotY;

                CreateWallBoxWithMaterial(rampObj.transform, $"CornerHighStep_{i}", LocalToWorld(stepMidU, stepBotY + blockH * 0.5f, 0f), LocalScale(highStepDepth + 0.01f, blockH, (halfNarrowInner + nwt) * 2f), whiteFloorMaterial);
                if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                {
                    float frontU = turnSign * (highStartU + i * highStepDepth);
                    CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(frontU, stepTopY, 0f), LocalScale(ew, ew, narrowCorridorWidth + ew), blackEdgeMaterial);
                }

                for (int sSide = -1; sSide <= 1; sSide += 2)
                {
                    float wallS = sSide * highWallOffset;
                    CreateWallBoxWithMaterial(rampObj.transform, $"CornerHighWall_{i}_{sSide}", LocalToWorld(stepMidU, stepTopY + nwh * 0.5f, wallS), LocalScale(highStepDepth + 0.01f, nwh, nwt), whiteWallMaterial);
                    if (architectureStyle == WallArchitectureStyle.FlatEdgedMac1Bit)
                    {
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(stepMidU, stepTopY + nwh, sSide * halfNarrowInner), LocalScale(highStepDepth + ew, ew, ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(stepMidU, stepTopY + nwh, sSide * (halfNarrowInner + nwt)), LocalScale(highStepDepth + ew, ew, ew), blackEdgeMaterial);
                        CreateBlackEdgeBarWithMaterial(rampObj.transform, LocalToWorld(stepMidU, stepTopY + ew * 0.5f, sSide * halfNarrowInner), LocalScale(highStepDepth + ew, ew, ew), blackEdgeMaterial);
                    }
                }

                rampCrumbs.Add(CreateCrumbPiece(rampObj.transform, $"CornerCrumb_High_{i}", cellCenter, LocalToWorld(stepMidU, stepTopY + 0.008f, 0f) - cellCenter, LocalScale(highStepDepth + 0.02f, 0.015f, cellSize * 0.25f), blackBreadcrumbMaterial));
            }

            // Ground-level closing walls on the 3 non-wide sides of the cell
            CreateWallBoxWithMaterial(rampObj.transform, "CornerGroundBackWall", LocalToWorld(0f, wh * 0.5f, cellSize * 0.5f), LocalScale(cellSize - wt, wh, wt), whiteWallMaterial);
            for (int side = -1; side <= 1; side += 2)
            {
                CreateWallBoxWithMaterial(rampObj.transform, "CornerGroundSideWall", LocalToWorld(side * cellSize * 0.5f, wh * 0.5f, 0f), LocalScale(wt, wh, cellSize - wt), whiteWallMaterial);
            }

            // Smooth physics colliders & teleport surfaces for the 2 flights + mid-landing + walls
            Collider midLandCol = CreateTunnelCollider(rampObj.transform, "CornerMidLandingCol", LocalToWorld(0f, midY - 0.05f, 0.14f), LocalScale(landHalf * 2f, 0.1f, 0.98f));
            ConfigureFloorTeleportationArea(midLandCol.gameObject);
            stairFloorColliders.Add(midLandCol);

            GameObject lowSlope = new GameObject("CornerLowSlopeCol");
            lowSlope.transform.SetParent(rampObj.transform, false);
            lowSlope.transform.position = LocalToWorld(0f, midY * 0.5f - 0.04f, -0.85f);
            float lowAng = Mathf.Atan2(midY, 1.15f) * Mathf.Rad2Deg;
            lowSlope.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(-lowAng, 0f, 0f);
            BoxCollider lowSlopeBC = lowSlope.AddComponent<BoxCollider>();
            lowSlopeBC.size = new Vector3(cellSize, 0.1f, Mathf.Sqrt(1.15f * 1.15f + midY * midY));
            ConfigureFloorTeleportationArea(lowSlope);
            stairFloorColliders.Add(lowSlopeBC);

            GameObject highSlope = new GameObject("CornerHighSlopeCol");
            highSlope.transform.SetParent(rampObj.transform, false);
            highSlope.transform.position = LocalToWorld(turnSign * 1.0f, (midY + upperFloorY) * 0.5f - 0.04f, 0f);
            float highAng = Mathf.Atan2(upperFloorY - midY, 1.0f) * Mathf.Rad2Deg;
            highSlope.transform.rotation = Quaternion.LookRotation(turnSign * right, Vector3.up) * Quaternion.Euler(-highAng, 0f, 0f);
            BoxCollider highSlopeBC = highSlope.AddComponent<BoxCollider>();
            highSlopeBC.size = new Vector3(narrowCorridorWidth + nwt * 2f, 0.1f, Mathf.Sqrt(1.0f + (upperFloorY - midY) * (upperFloorY - midY)));
            ConfigureFloorTeleportationArea(highSlope);
            stairFloorColliders.Add(highSlopeBC);

            CreateTunnelCollider(rampObj.transform, "CornerBackWallCol", LocalToWorld(0f, 2.0f, highWallOffset), LocalScale(cellSize, 4.0f, nwt));
            CreateTunnelCollider(rampObj.transform, "CornerOuterWallCol", LocalToWorld(-turnSign * highWallOffset, 2.0f, 0.14f), LocalScale(nwt, 4.0f, 1.05f));
            for (int sSide = -1; sSide <= 1; sSide += 2)
            {
                CreateTunnelCollider(rampObj.transform, $"CornerHighSideCol_{sSide}", LocalToWorld(turnSign * 1.0f, upperFloorY + 1.0f, sSide * highWallOffset), LocalScale(1.0f, 2.5f, nwt));
            }
        }

        rampBreadcrumbMeshes[(r, c)] = rampCrumbs;
    }

    GameObject CreateCrumbPiece(Transform parent, string name, Vector3 cellWorldCenter, Vector3 localPos, Vector3 scale, Material mat)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        NormalizeMeshUVsToWorldSpacePosition(go, PrimitiveType.Cube, cellWorldCenter + localPos, scale);
        go.GetComponent<Renderer>().sharedMaterial = mat;
        go.SetActive(false);
        return go;
    }

    Renderer SpawnMarkerPrimitive(PrimitiveType type, int r, int c, float yHeight, string name)
    {
        GameObject marker = GameObject.CreatePrimitive(type);
        marker.name = name;
        // Disable first: Destroy() is deferred to end of frame, and the player spawns inside the start sphere in that same frame.
        Collider markerCol = marker.GetComponent<Collider>();
        if (markerCol != null) { markerCol.enabled = false; Destroy(markerCol); }
        marker.transform.SetParent(mazeRoot.transform, false);
        Vector3 worldPos = CellToWorldCenter(r, c, yHeight);
        marker.transform.position = worldPos;
        Vector3 markerScale = Vector3.one * (cellSize * 0.28f);
        marker.transform.localScale = markerScale;
        NormalizeMeshUVsToWorldSpacePosition(marker, type, worldPos, markerScale);
        Renderer rend = marker.GetComponent<Renderer>();
        rend.sharedMaterial = blackBreadcrumbMaterial;
        return rend;
    }

    public void UpdateBreadcrumbsAnd2DMap()
    {
        foreach (var kvp in breadcrumbMeshes)
        {
            var (r, c, subLayer) = kvp.Key;
            GameObject[] pieces = kvp.Value;
            byte sq = MazeData.GetSquare(r, c, subLayer);
            bool occupied = (sq & 0x30) != 0;
            byte nibs = MazeData.NibMask[r, c, subLayer];

            pieces[4].SetActive(occupied);
            for (int d = 0; d < 4; d++)
                pieces[d].SetActive(occupied && (nibs & (1 << d)) != 0);
        }

        foreach (var kvp in rampBreadcrumbMeshes)
        {
            var (r, c) = kvp.Key;
            List<GameObject> pieces = kvp.Value;
            bool occupied = ((MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BASE) |
                              MazeData.GetSquare(r, c, AmazingMazeData.LAYER_NARROW_BASE)) & 0x30) != 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i] != null) pieces[i].SetActive(occupied);
            }
        }

        // Invert Start Sphere and Goal Cube between black (unoccupied) and white (when black breadcrumb path is present) to match 2D map!
        if (startMarkerRenderer != null)
        {
            bool startOccupied = (MazeData.GetSquare(MazeData.StartPos.r, MazeData.StartPos.c, MazeData.StartPos.layer) & 0x30) != 0;
            startMarkerRenderer.sharedMaterial = startOccupied ? whiteWallMaterial : blackBreadcrumbMaterial;
        }
        if (endMarkerRenderer != null)
        {
            bool endOccupied = MazeData.GameWon || mazeSolvedState ||
                               (MazeData.GetSquare(MazeData.EndPos.r, MazeData.EndPos.c, MazeData.EndPos.layer) & 0x30) != 0;
            endMarkerRenderer.sharedMaterial = endOccupied ? whiteWallMaterial : blackBreadcrumbMaterial;
            if (raceWinnerColor.HasValue && raceWinnerMaterial != null) endMarkerRenderer.sharedMaterial = raceWinnerMaterial;
        }

        RenderEntireMaze2D();
    }

    void SetupVRRigAndWristMap()
    {
        ForceEnableAllXRInputActions(xrRigRoot.gameObject);
        CacheXRLocomotionAndTeleportComponents();

        float startY = GetLayerBaseFloorY(MazeData.StartPos.layer);
        SetXRRigPositionAndSync(CellToWorldCenter(MazeData.StartPos.r, MazeData.StartPos.c, startY + 0.02f));

        byte startMask = MazeData.GetSquare(MazeData.StartPos.r, MazeData.StartPos.c, MazeData.StartPos.layer);
        float startYaw = 0f;
        if ((startMask & (1 << AmazingMazeData.DIR_RIGHT)) != 0) startYaw = 90f;
        else if ((startMask & (1 << AmazingMazeData.DIR_DOWN)) != 0) startYaw = 180f;
        else if ((startMask & (1 << AmazingMazeData.DIR_LEFT)) != 0) startYaw = -90f;
        xrRigRoot.eulerAngles = new Vector3(0f, startYaw, 0f);

        Transform camOffset = xrRigRoot.Find("Camera Offset");
        if (camOffset != null && camOffset.localPosition.y < 0.1f)
        {
            camOffset.localPosition = new Vector3(0f, 1.36f, 0f);
        }

        Camera vrCam = xrRigRoot.GetComponentInChildren<Camera>();
        activePlayerHeadOrBody = (vrCam != null) ? vrCam.transform : xrRigRoot;

        if (leftWristTransform == null)
        {
            foreach (Transform t in xrRigRoot.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("left") && (n.Contains("controller") || n.Contains("hand")))
                {
                    leftWristTransform = t;
                    break;
                }
            }
        }

        foreach (LineRenderer lr in xrRigRoot.GetComponentsInChildren<LineRenderer>(true))
        {
            lr.widthMultiplier = 0.004f;
        }

        if (leftWristTransform != null)
        {
            Build3DWristMapTablet(leftWristTransform);
        }
    }

    void ForceEnableAllXRInputActions(GameObject rigRoot)
    {
        foreach (MonoBehaviour mb in FindObjectsOfType<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            Type t = mb.GetType();
            if (t.Name == "InputActionManager")
            {
                var enableMethod = t.GetMethod("EnableInput", BindingFlags.Public | BindingFlags.Instance);
                enableMethod?.Invoke(mb, null);
            }

            foreach (var field in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (field.FieldType.Name == "InputActionProperty")
                {
                    object propVal = field.GetValue(mb);
                    if (propVal != null)
                    {
                        var actionProp = field.FieldType.GetProperty("action");
                        object actionObj = actionProp?.GetValue(propVal);
                        var enableAct = actionObj?.GetType().GetMethod("Enable");
                        enableAct?.Invoke(actionObj, null);
                    }
                }
                else if (field.FieldType.Name == "InputActionAsset")
                {
                    object assetObj = field.GetValue(mb);
                    var enableAsset = assetObj?.GetType().GetMethod("Enable");
                    enableAsset?.Invoke(assetObj, null);
                }
            }
        }
    }

    void Build3DWristMapTablet(Transform wristParent)
    {
        if (wristMapObject != null) Destroy(wristMapObject);

        wristMapObject = new GameObject("Mac1984_WristMap");
        wristMapObject.transform.SetParent(wristParent, false);
        wristMapObject.transform.localPosition = wristMapLocalPosition;
        wristMapObject.transform.localEulerAngles = wristMapLocalEuler;

        float aspect = (float)fbHeight / fbWidth;
        float w = Mathf.Max(wristMapWidthMeters, 0.28f);
        float h = w * aspect;

        GameObject bezel = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bezel.name = "MacWindowBezel";
        Destroy(bezel.GetComponent<Collider>());
        bezel.transform.SetParent(wristMapObject.transform, false);
        bezel.transform.localPosition = new Vector3(0f, 0f, 0.003f);
        bezel.transform.localScale = new Vector3(w + 0.01f, h + 0.01f, 0.005f);
        bezel.GetComponent<Renderer>().sharedMaterial = FlatUiBezelMaterial();

        GameObject screen = GameObject.CreatePrimitive(PrimitiveType.Quad);
        screen.name = "MacMapScreen";
        // Keep a thin BoxCollider on the wrist map screen so the Right-hand Ray Interactor can point at and click the Macintosh buttons!
        Collider existingCol = screen.GetComponent<Collider>();
        if (existingCol != null) Destroy(existingCol);
        BoxCollider mapCollider = screen.AddComponent<BoxCollider>();
        mapCollider.size = new Vector3(1f, 1f, 0.03f);

        screen.transform.SetParent(wristMapObject.transform, false);
        screen.transform.localPosition = Vector3.zero;
        screen.transform.localScale = new Vector3(w, h, 1f);

        wristMapMaterial = new Material(FindPureUnlitTextureShader()) { mainTexture = mac2DMapTex };
        ConfigurePureUnlitMaterial(wristMapMaterial);
        screen.GetComponent<Renderer>().sharedMaterial = wristMapMaterial;
    }

    /* ============================================================================
     * PERSISTENT STATS, PROCEDURAL AUDIO (WIND / FANFARE) & FIREWORKS CELEBRATION
     * ============================================================================ */
    // Stats from the original 4-level game do not map onto the 24 levels, so they live under new keys
    // and the old "Amazing_*_L0..L3" keys are deleted once.
    private const string PREFS_PREFIX = "Amazing24_";

    void LoadPersistentStats()
    {
        if (PlayerPrefs.HasKey("Amazing_Solves_L0") || PlayerPrefs.HasKey("Amazing_BestTime_L0"))
        {
            for (int i = 0; i < 4; i++)
            {
                PlayerPrefs.DeleteKey($"Amazing_Solves_L{i}");
                PlayerPrefs.DeleteKey($"Amazing_BestTime_L{i}");
                PlayerPrefs.DeleteKey($"Amazing_TotalTime_L{i}");
                PlayerPrefs.DeleteKey($"Amazing_TimedSolves_L{i}");
            }
            PlayerPrefs.Save();
        }

        for (int i = 0; i <= CustomStatsIndex; i++)
        {
            string k = StatsKeySuffix(i);
            levelSolveCounts[i] = PlayerPrefs.GetInt($"{PREFS_PREFIX}Solves_{k}", 0);
            levelBestTimes[i]   = PlayerPrefs.GetFloat($"{PREFS_PREFIX}BestTime_{k}", 0f);
            levelTotalTimes[i]  = PlayerPrefs.GetFloat($"{PREFS_PREFIX}TotalTime_{k}", 0f);
            levelTimedSolves[i] = PlayerPrefs.GetInt($"{PREFS_PREFIX}TimedSolves_{k}", 0);
            levelIntroSeen[i]   = PlayerPrefs.GetInt($"{PREFS_PREFIX}IntroSeen_{k}", 0) != 0;
        }
    }

    // Levels are saved as "L0".."L23"; all custom mazes share "Custom".
    static string StatsKeySuffix(int i) => i == CustomStatsIndex ? "Custom" : "L" + i;

    void SavePersistentStats(int lvl)
    {
        if (lvl < 0 || lvl > CustomStatsIndex) return;
        string k = StatsKeySuffix(lvl);
        PlayerPrefs.SetInt($"{PREFS_PREFIX}Solves_{k}", levelSolveCounts[lvl]);
        PlayerPrefs.SetFloat($"{PREFS_PREFIX}BestTime_{k}", levelBestTimes[lvl]);
        PlayerPrefs.SetFloat($"{PREFS_PREFIX}TotalTime_{k}", levelTotalTimes[lvl]);
        PlayerPrefs.SetInt($"{PREFS_PREFIX}TimedSolves_{k}", levelTimedSolves[lvl]);
        PlayerPrefs.Save();
    }

    // The one-line "New: ..." note for a level shows in the top bar for the first seconds of its first maze.
    string GetActiveLevelIntroNote()
    {
        if (mazeSolvedState || customMazeActive || skillLevel < 0 || skillLevel >= AmazingMazeData.LevelCount) return null;
        if (levelIntroSeen[skillLevel]) return null;
        string note = AmazingMazeData.SKILL_CONFIGS[skillLevel].intro;
        if (string.IsNullOrEmpty(note)) return null;
        if (currentMazeElapsedSeconds >= LEVEL_INTRO_SECONDS)
        {
            levelIntroSeen[skillLevel] = true;
            PlayerPrefs.SetInt($"{PREFS_PREFIX}IntroSeen_L{skillLevel}", 1);
            PlayerPrefs.Save();
            return null;
        }
        return note;
    }

    float GetLevelAverageTime(int lvl)
    {
        if (lvl < 0 || lvl > CustomStatsIndex) return 0f;
        if (levelTimedSolves[lvl] > 0 && levelTotalTimes[lvl] > 0f)
            return levelTotalTimes[lvl] / levelTimedSolves[lvl];
        if (levelSolveCounts[lvl] == 1 && levelBestTimes[lvl] > 0f)
            return levelBestTimes[lvl];
        return 0f;
    }

    void ClearAllPersistentStats()
    {
        for (int i = 0; i <= CustomStatsIndex; i++)
        {
            levelSolveCounts[i] = 0;
            levelBestTimes[i] = 0f;
            levelTotalTimes[i] = 0f;
            levelTimedSolves[i] = 0;
            string k = StatsKeySuffix(i);
            PlayerPrefs.DeleteKey($"{PREFS_PREFIX}Solves_{k}");
            PlayerPrefs.DeleteKey($"{PREFS_PREFIX}BestTime_{k}");
            PlayerPrefs.DeleteKey($"{PREFS_PREFIX}TotalTime_{k}");
            PlayerPrefs.DeleteKey($"{PREFS_PREFIX}TimedSolves_{k}");
        }
        PlayerPrefs.Save();
    }

    static void NormalizeStereoBuffer(float[] interleavedStereo, int totalFrames, float targetPeak)
    {
        float maxAbs = 0.0001f;
        int len = totalFrames * 2;
        for (int i = 0; i < len; i++)
        {
            float a = Mathf.Abs(interleavedStereo[i]);
            if (a > maxAbs) maxAbs = a;
        }
        float gain = targetPeak / maxAbs;
        for (int i = 0; i < len; i++)
        {
            interleavedStereo[i] = Mathf.Clamp(interleavedStereo[i] * gain, -0.98f, 0.98f);
        }
    }

    void EnsureProceduralAudioAndWind()
    {
        AudioListener.pause = false;
        AudioListener.volume = 1.0f;

        Transform activeCamTransform = activePlayerHeadOrBody != null ? activePlayerHeadOrBody : (Camera.main != null ? Camera.main.transform : transform);

        // Find ALL AudioListeners in scene (including inactive) to prevent duplicate listener failure on Android Quest
        AudioListener[] allListeners = FindObjectsOfType<AudioListener>(true);
        AudioListener primaryListener = null;

        if (activeCamTransform != null)
        {
            primaryListener = activeCamTransform.GetComponent<AudioListener>();
        }

        if (primaryListener == null && allListeners != null && allListeners.Length > 0)
        {
            primaryListener = allListeners[0];
        }

        if (primaryListener == null && activeCamTransform != null)
        {
            primaryListener = activeCamTransform.gameObject.AddComponent<AudioListener>();
        }

        if (primaryListener != null)
        {
            primaryListener.enabled = true;
            if (!primaryListener.gameObject.activeSelf)
                primaryListener.gameObject.SetActive(true);

            if (allListeners != null)
            {
                for (int i = 0; i < allListeners.Length; i++)
                {
                    if (allListeners[i] != null && allListeners[i] != primaryListener)
                    {
                        Destroy(allListeners[i]);
                    }
                }
            }
        }

        Transform audioParent = (primaryListener != null) ? primaryListener.transform : activeCamTransform;

        AudioConfiguration config = AudioSettings.GetConfiguration();
        int sr = (config.sampleRate > 8000) ? config.sampleRate : (AudioSettings.outputSampleRate > 8000 ? AudioSettings.outputSampleRate : 48000);

        if (windLoopClip == null)
            windLoopClip = CreateProceduralPineForestWindLoopClip(16.0f, sr);
        if (tunnelRoomLoopClip == null)
            tunnelRoomLoopClip = CreateProceduralArchTunnelRoomLoopClip(12.0f, sr);
        if (upperSkyLoopClip == null)
            upperSkyLoopClip = CreateProceduralUpperOpenSkyWindLoopClip(16.0f, sr);
        if (clickBlipClip == null)
            clickBlipClip = CreateProceduralMacBlipClip(sr);
        if (victoryFanfareClip == null)
            victoryFanfareClip = CreateProceduralVictoryFanfareClip(sr);
        if (fireworkPopClip == null)
            fireworkPopClip = CreateProceduralFireworkPopClip(sr);

        if (windAudioSource == null)
        {
            GameObject windObj = new GameObject("AmbientWindAudio");
            windObj.transform.SetParent(audioParent, false);
            windObj.transform.localPosition = Vector3.zero;
            windAudioSource = windObj.AddComponent<AudioSource>();
            windAudioSource.clip = windLoopClip;
            windAudioSource.loop = true;
            windAudioSource.spatialBlend = 0f;
            windAudioSource.bypassEffects = true;
            windAudioSource.bypassListenerEffects = true;
            windAudioSource.bypassReverbZones = true;
            windAudioSource.priority = 0;
            windAudioSource.volume = 0.32f;
            windAudioSource.playOnAwake = true;
            windAudioSource.ignoreListenerPause = true;

            windAudioSource.Play();
        }

        if (tunnelRoomAudioSource == null)
        {
            GameObject roomObj = new GameObject("ArchTunnelRoomAudio");
            roomObj.transform.SetParent(audioParent, false);
            roomObj.transform.localPosition = Vector3.zero;
            tunnelRoomAudioSource = roomObj.AddComponent<AudioSource>();
            tunnelRoomAudioSource.clip = tunnelRoomLoopClip;
            tunnelRoomAudioSource.loop = true;
            tunnelRoomAudioSource.spatialBlend = 0f;
            tunnelRoomAudioSource.bypassEffects = true;
            tunnelRoomAudioSource.bypassListenerEffects = true;
            tunnelRoomAudioSource.bypassReverbZones = true;
            tunnelRoomAudioSource.priority = 1;
            tunnelRoomAudioSource.volume = 0f;
            tunnelRoomAudioSource.playOnAwake = true;
            tunnelRoomAudioSource.ignoreListenerPause = true;
            tunnelRoomAudioSource.Play();
        }

        if (upperSkyAudioSource == null)
        {
            GameObject skyObj = new GameObject("UpperOpenSkyWindAudio");
            skyObj.transform.SetParent(audioParent, false);
            skyObj.transform.localPosition = Vector3.zero;
            upperSkyAudioSource = skyObj.AddComponent<AudioSource>();
            upperSkyAudioSource.clip = upperSkyLoopClip;
            upperSkyAudioSource.loop = true;
            upperSkyAudioSource.spatialBlend = 0f;
            upperSkyAudioSource.bypassEffects = true;
            upperSkyAudioSource.bypassListenerEffects = true;
            upperSkyAudioSource.bypassReverbZones = true;
            upperSkyAudioSource.priority = 2;
            upperSkyAudioSource.volume = 0f;
            upperSkyAudioSource.playOnAwake = true;
            upperSkyAudioSource.ignoreListenerPause = true;
            upperSkyAudioSource.Play();
        }

        if (fanfareAudioSource == null)
        {
            GameObject fanObj = new GameObject("MazeVictoryFanfareAudio");
            fanObj.transform.SetParent(audioParent, false);
            fanObj.transform.localPosition = Vector3.zero;
            fanfareAudioSource = fanObj.AddComponent<AudioSource>();
            fanfareAudioSource.clip = victoryFanfareClip;
            fanfareAudioSource.loop = false;
            fanfareAudioSource.spatialBlend = 0f;
            fanfareAudioSource.bypassEffects = true;
            fanfareAudioSource.bypassListenerEffects = true;
            fanfareAudioSource.bypassReverbZones = true;
            fanfareAudioSource.priority = 0;
            fanfareAudioSource.volume = 0.95f;
            fanfareAudioSource.playOnAwake = false;
            fanfareAudioSource.ignoreListenerPause = true;
        }

        if (sfxAudioSource == null)
        {
            GameObject sfxObj = new GameObject("MazeSFXAudio");
            sfxObj.transform.SetParent(audioParent, false);
            sfxObj.transform.localPosition = Vector3.zero;
            sfxAudioSource = sfxObj.AddComponent<AudioSource>();
            sfxAudioSource.loop = false;
            sfxAudioSource.spatialBlend = 0f;
            sfxAudioSource.bypassEffects = true;
            sfxAudioSource.bypassListenerEffects = true;
            sfxAudioSource.bypassReverbZones = true;
            sfxAudioSource.priority = 10;
            sfxAudioSource.volume = 0.90f;
            sfxAudioSource.playOnAwake = false;
            sfxAudioSource.ignoreListenerPause = true;
        }
    }

    void PlayClickBlipSound()
    {
        if (sfxAudioSource != null && clickBlipClip != null)
            sfxAudioSource.PlayOneShot(clickBlipClip, 0.70f);
    }

    static AudioClip CreateProceduralPineForestWindLoopClip(float durationSec, int sampleRate)
    {
        int totalFrames = Mathf.RoundToInt(durationSec * sampleRate);
        float[] stereoData = new float[totalFrames * 2];
        System.Random prng = new System.Random(1984);

        float[] rawL = new float[totalFrames];
        float[] rawR = new float[totalFrames];
        for (int i = 0; i < totalFrames; i++)
        {
            rawL[i] = (float)(prng.NextDouble() * 2.0 - 1.0);
            rawR[i] = (float)(prng.NextDouble() * 2.0 - 1.0);
        }

        // Pine Forest Ambient Sound Generator:
        // Deep soft Brownian/pink canopy breeze + subtle high-frequency pine needle whisper
        // Modulated by 5 incommensurate prime-ratio slow cycles for natural, non-repeating organic gusts
        float lpAirL = 0f, lpAirR = 0f;
        float lpHalfL = 0f, lpHalfR = 0f;
        float bpNeedleL = 0f, bpNeedleR = 0f;
        int warmup = sampleRate * 2; // Warm up filters to guarantee click-free seamless loop

        for (int pass = -warmup; pass < totalFrames; pass++)
        {
            int idx = (pass + totalFrames * 4) % totalFrames;
            float normPhase = idx / (float)totalFrames;

            // 5 co-prime integer LFO cycles over 16 seconds (periods: 16s, 8s, 5.33s, 3.2s, 2.28s)
            float lfo1L = Mathf.Sin(normPhase * Mathf.PI * 2f * 1f);
            float lfo2L = Mathf.Sin(normPhase * Mathf.PI * 2f * 2f + 0.9f);
            float lfo3L = Mathf.Sin(normPhase * Mathf.PI * 2f * 3f + 2.1f);
            float lfo5L = Mathf.Sin(normPhase * Mathf.PI * 2f * 5f + 1.4f);
            float lfo7L = Mathf.Sin(normPhase * Mathf.PI * 2f * 7f + 3.8f);

            float lfo1R = Mathf.Sin(normPhase * Mathf.PI * 2f * 1f + 0.45f);
            float lfo2R = Mathf.Sin(normPhase * Mathf.PI * 2f * 2f + 1.35f);
            float lfo3R = Mathf.Sin(normPhase * Mathf.PI * 2f * 3f + 2.70f);
            float lfo5R = Mathf.Sin(normPhase * Mathf.PI * 2f * 5f + 2.10f);
            float lfo7R = Mathf.Sin(normPhase * Mathf.PI * 2f * 7f + 4.30f);

            // Natural gust envelope: subtle gentle swells followed by serene, peaceful forest lulls
            float rawGustL = 0.38f + 0.22f * lfo1L + 0.16f * lfo2L + 0.12f * lfo3L + 0.08f * lfo5L + 0.04f * lfo7L;
            float rawGustR = 0.38f + 0.22f * lfo1R + 0.16f * lfo2R + 0.12f * lfo3R + 0.08f * lfo5R + 0.04f * lfo7R;
            float gustL = Mathf.Clamp01(rawGustL * rawGustL);
            float gustR = Mathf.Clamp01(rawGustR * rawGustR);

            // 1. Soft canopy air movement (deep low-pass 90 Hz - 220 Hz)
            float fAirL = Mathf.Lerp(90f, 220f, gustL);
            float aAirL = Mathf.Clamp(2f * Mathf.PI * fAirL / sampleRate, 0.002f, 0.10f);
            lpAirL += aAirL * (rawL[idx] - lpAirL);
            lpHalfL += aAirL * 0.7f * (lpAirL - lpHalfL);

            float fAirR = Mathf.Lerp(90f, 220f, gustR);
            float aAirR = Mathf.Clamp(2f * Mathf.PI * fAirR / sampleRate, 0.002f, 0.10f);
            lpAirR += aAirR * (rawR[idx] - lpAirR);
            lpHalfR += aAirR * 0.7f * (lpAirR - lpHalfR);

            // 2. Gentle pine needle rustle / whisper (soft high bandpass 1.6 kHz - 3.4 kHz)
            float aNeedle = Mathf.Clamp(2f * Mathf.PI * 2200f / sampleRate, 0.02f, 0.40f);
            bpNeedleL += aNeedle * (rawL[idx] - bpNeedleL);
            bpNeedleR += aNeedle * (rawR[idx] - bpNeedleR);
            float needleWhisperL = (rawL[idx] - bpNeedleL) * (0.04f + 0.08f * gustL);
            float needleWhisperR = (rawR[idx] - bpNeedleR) * (0.04f + 0.08f * gustR);

            if (pass >= 0)
            {
                float forestSoundL = (lpHalfL * 1.8f + needleWhisperL) * (0.25f + 0.75f * gustL);
                float forestSoundR = (lpHalfR * 1.8f + needleWhisperR) * (0.25f + 0.75f * gustR);
                stereoData[idx * 2]     = forestSoundL;
                stereoData[idx * 2 + 1] = forestSoundR;
            }
        }

        NormalizeStereoBuffer(stereoData, totalFrames, 0.42f);
        AudioClip clip = AudioClip.Create("PineForestWindLoop", totalFrames, 2, sampleRate, false);
        clip.SetData(stereoData, 0);
        return clip;
    }

    void UpdateDynamicAcousticEnvironment(Vector3 headWorldPos)
    {
        if (windAudioSource != null && !windAudioSource.isPlaying && windAudioSource.clip != null)
            windAudioSource.Play();
        if (tunnelRoomAudioSource != null && !tunnelRoomAudioSource.isPlaying && tunnelRoomAudioSource.clip != null)
            tunnelRoomAudioSource.Play();
        if (upperSkyAudioSource != null && !upperSkyAudioSource.isPlaying && upperSkyAudioSource.clip != null)
            upperSkyAudioSource.Play();

        if (MazeData == null) return;

        // 1. Compute Upper-Level Open Sky exposure (0 on lower maze floor -> 1 on upper narrow catwalks)
        float targetFloorY = GetTargetPlayerFloorY(headWorldPos);
        float targetUpper = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(targetFloorY / Mathf.Max(1f, upperFloorY)));

        // 2. Compute a wide, overlapping Arch Tunnel spatial field (begins ~2.8m outside the doorway and peaks inside)
        //    so audio transitions begin gradually as you approach an arch and linger smoothly as you exit.
        float targetTunnel = 0f;
        int pLayer = MazeData.PlayerPos.layer;
        int playerPlaneBase = AmazingMazeData.BaseLayerOfPlane(pLayer);

        foreach (var kvp in bridgeCells)
        {
            BridgeCellInstance br = kvp.Value;
            if (br.planeBaseLayer != playerPlaneBase) continue;

            float absDX = Mathf.Abs(headWorldPos.x - br.worldCenter.x);
            float absDZ = Mathf.Abs(headWorldPos.z - br.worldCenter.z);
            float portalOuterDist = br.archHalfSpan + br.archWallThick * 0.5f;
            float corridorHalfW = (br.archHalfSpan - br.archWallThick * 0.5f) + 0.35f;
            float outerApproachReach = portalOuterDist + 1.60f; // Overlap gently just outside arch opening

            bool nearCorridorNS = (absDX <= corridorHalfW && absDZ <= outerApproachReach);
            bool nearCorridorEW = (absDZ <= corridorHalfW && absDX <= outerApproachReach);

            if (nearCorridorNS || nearCorridorEW)
            {
                float dAlong = nearCorridorNS ? absDZ : absDX;
                float dAcross = nearCorridorNS ? absDX : absDZ;

                // Axial fade: 1.0 deep inside the arch, smoothly tapering to 0.0 at outerApproachReach
                float innerFullDist = Mathf.Max(0.25f, portalOuterDist - 0.35f);
                float axialT = 1.0f - Mathf.Clamp01((dAlong - innerFullDist) / (outerApproachReach - innerFullDist));

                // Lateral fade near corridor walls so passing perpendicular to an arch stays gentle
                float innerHalfW = Mathf.Max(0.20f, corridorHalfW - 0.35f);
                float lateralT = 1.0f - Mathf.Clamp01((dAcross - innerHalfW) / 0.35f);

                float cellEnc = Mathf.SmoothStep(0f, 1f, axialT * lateralT);
                if (cellEnc > targetTunnel) targetTunnel = cellEnc;
            }
        }

        // 3. Responsive, overlapping crossfade (~1.2 - 1.5 seconds full sweep, cut in half from previous ~3s)
        //    for natural, timely transitions between open air and enclosed arch tunnels.
        float dt = Time.deltaTime;
        float tunnelStep = Mathf.MoveTowards(currentTunnelAudioBlend, targetTunnel, dt * 0.76f);
        currentTunnelAudioBlend = Mathf.Lerp(currentTunnelAudioBlend, tunnelStep, Mathf.Clamp01(dt * 3.0f));

        float upperStep = Mathf.MoveTowards(currentUpperAudioBlend, targetUpper, dt * 0.70f);
        currentUpperAudioBlend = Mathf.Lerp(currentUpperAudioBlend, upperStep, Mathf.Clamp01(dt * 2.5f));

        float smoothTunnel = Mathf.SmoothStep(0f, 1f, currentTunnelAudioBlend);
        float smoothUpper  = Mathf.SmoothStep(0f, 1f, currentUpperAudioBlend);

        // 4. Modulate Main Pine Forest Breeze (open sky fullness -> gentle muffled shelter inside arch tunnel)
        if (windAudioSource != null)
        {
            // Keep a generous overlap floor (0.16 inside tunnel) so the outdoor breeze never drops out abruptly
            float openVol = Mathf.Lerp(0.32f, 0.39f, smoothUpper);
            windAudioSource.volume = Mathf.Lerp(openVol, 0.16f, smoothTunnel);

            // Subtle, natural pitch shift without abrupt tape-speed warping
            float openPitch = Mathf.Lerp(0.96f, 1.04f, smoothUpper);
            windAudioSource.pitch = Mathf.Lerp(openPitch, 0.88f, smoothTunnel);
        }

        // 5. Overlapping Crossfade for Enclosed Arch Room Acoustics (lingers gently on exit)
        if (tunnelRoomAudioSource != null)
        {
            float roomEnv = Mathf.Pow(smoothTunnel, 0.75f); // Rises early and lingers softly for smooth overlap
            tunnelRoomAudioSource.volume = 0.25f * roomEnv;
            tunnelRoomAudioSource.pitch = Mathf.Lerp(0.94f, 1.00f, smoothUpper);
        }

        // 6. Overlapping Crossfade for Upper-Level Open Sky & Treetop Gusts
        if (upperSkyAudioSource != null)
        {
            float skyExposure = smoothUpper * (1.0f - 0.70f * smoothTunnel);
            upperSkyAudioSource.volume = 0.28f * skyExposure;
            upperSkyAudioSource.pitch = Mathf.Lerp(0.98f, 1.08f, smoothUpper);
        }
    }

    static AudioClip CreateProceduralArchTunnelRoomLoopClip(float durationSec, int sampleRate)
    {
        int totalFrames = Mathf.RoundToInt(durationSec * sampleRate);
        float[] stereoData = new float[totalFrames * 2];
        System.Random prng = new System.Random(4219);

        float[] rawL = new float[totalFrames];
        float[] rawR = new float[totalFrames];
        for (int i = 0; i < totalFrames; i++)
        {
            rawL[i] = (float)(prng.NextDouble() * 2.0 - 1.0);
            rawR[i] = (float)(prng.NextDouble() * 2.0 - 1.0);
        }

        // Hollow enclosed chamber acoustics: warm low-frequency room air + short wall comb reflections (17ms L / 23ms R)
        int combDelayL = Mathf.Max(1, Mathf.RoundToInt(0.017f * sampleRate));
        int combDelayR = Mathf.Max(1, Mathf.RoundToInt(0.023f * sampleRate));
        float[] combBufL = new float[combDelayL];
        float[] combBufR = new float[combDelayR];
        int combIdxL = 0, combIdxR = 0;

        float lp1L = 0f, lp2L = 0f;
        float lp1R = 0f, lp2R = 0f;
        int warmup = sampleRate * 2;

        for (int pass = -warmup; pass < totalFrames; pass++)
        {
            int idx = (pass + totalFrames * 4) % totalFrames;
            float normPhase = idx / (float)totalFrames;

            // Slow gentle draft modulation inside the tunnel
            float draftL = 0.55f + 0.28f * Mathf.Sin(normPhase * Mathf.PI * 2f * 1f)
                                 + 0.17f * Mathf.Sin(normPhase * Mathf.PI * 2f * 3f + 1.2f);
            float draftR = 0.55f + 0.28f * Mathf.Sin(normPhase * Mathf.PI * 2f * 1f + 0.8f)
                                 + 0.17f * Mathf.Sin(normPhase * Mathf.PI * 2f * 3f + 2.3f);

            // Deep enclosed room low-pass (~145 Hz)
            float aRoom = Mathf.Clamp(2f * Mathf.PI * 145f / sampleRate, 0.002f, 0.08f);
            lp1L += aRoom * (rawL[idx] - lp1L);
            lp2L += aRoom * (lp1L - lp2L);

            lp1R += aRoom * (rawR[idx] - lp1R);
            lp2R += aRoom * (lp1R - lp2R);

            // Short stone-wall comb reflection for authentic indoor room hollowness
            float delayedL = combBufL[combIdxL];
            float outL = lp2L * draftL + delayedL * 0.52f;
            combBufL[combIdxL] = outL;
            combIdxL = (combIdxL + 1) % combDelayL;

            float delayedR = combBufR[combIdxR];
            float outR = lp2R * draftR + delayedR * 0.52f;
            combBufR[combIdxR] = outR;
            combIdxR = (combIdxR + 1) % combDelayR;

            if (pass >= 0)
            {
                stereoData[idx * 2]     = outL;
                stereoData[idx * 2 + 1] = outR;
            }
        }

        NormalizeStereoBuffer(stereoData, totalFrames, 0.38f);
        AudioClip clip = AudioClip.Create("ArchTunnelRoomLoop", totalFrames, 2, sampleRate, false);
        clip.SetData(stereoData, 0);
        return clip;
    }

    static AudioClip CreateProceduralUpperOpenSkyWindLoopClip(float durationSec, int sampleRate)
    {
        int totalFrames = Mathf.RoundToInt(durationSec * sampleRate);
        float[] stereoData = new float[totalFrames * 2];
        System.Random prng = new System.Random(8419);

        float[] rawL = new float[totalFrames];
        float[] rawR = new float[totalFrames];
        for (int i = 0; i < totalFrames; i++)
        {
            rawL[i] = (float)(prng.NextDouble() * 2.0 - 1.0);
            rawR[i] = (float)(prng.NextDouble() * 2.0 - 1.0);
        }

        // Open-Sky Upper Canopy Breeze: wide stereo high-treetop needle shimmer + airy open-sky breeze sweep
        float lpSweepL = 0f, lpSweepR = 0f;
        float lpSubL = 0f, lpSubR = 0f;
        float bpShimmerL = 0f, bpShimmerR = 0f;
        int warmup = sampleRate * 2;

        for (int pass = -warmup; pass < totalFrames; pass++)
        {
            int idx = (pass + totalFrames * 4) % totalFrames;
            float normPhase = idx / (float)totalFrames;

            float skyGustL = 0.44f + 0.24f * Mathf.Sin(normPhase * Mathf.PI * 2f * 2f + 0.3f)
                                   + 0.18f * Mathf.Sin(normPhase * Mathf.PI * 2f * 5f + 1.7f)
                                   + 0.14f * Mathf.Sin(normPhase * Mathf.PI * 2f * 9f + 0.6f);
            float skyGustR = 0.44f + 0.24f * Mathf.Sin(normPhase * Mathf.PI * 2f * 2f + 1.4f)
                                   + 0.18f * Mathf.Sin(normPhase * Mathf.PI * 2f * 5f + 2.9f)
                                   + 0.14f * Mathf.Sin(normPhase * Mathf.PI * 2f * 9f + 2.1f);

            skyGustL = Mathf.Clamp01(skyGustL);
            skyGustR = Mathf.Clamp01(skyGustR);

            // Sweeping airy mid-high breeze (420 Hz - 980 Hz)
            float fSweepL = Mathf.Lerp(420f, 980f, skyGustL);
            float aSweepL = Mathf.Clamp(2f * Mathf.PI * fSweepL / sampleRate, 0.01f, 0.35f);
            float aSubL = aSweepL * 0.45f;
            lpSweepL += aSweepL * (rawL[idx] - lpSweepL);
            lpSubL += aSubL * (lpSweepL - lpSubL);

            float fSweepR = Mathf.Lerp(420f, 980f, skyGustR);
            float aSweepR = Mathf.Clamp(2f * Mathf.PI * fSweepR / sampleRate, 0.01f, 0.35f);
            float aSubR = aSweepR * 0.45f;
            lpSweepR += aSweepR * (rawR[idx] - lpSweepR);
            lpSubR += aSubR * (lpSweepR - lpSubR);

            // Crisp high-altitude pine needle shimmer (~3.0 kHz)
            float aShimmer = Mathf.Clamp(2f * Mathf.PI * 3000f / sampleRate, 0.03f, 0.48f);
            bpShimmerL += aShimmer * (rawL[idx] - bpShimmerL);
            bpShimmerR += aShimmer * (rawR[idx] - bpShimmerR);
            float shimmerL = (rawL[idx] - bpShimmerL) * (0.08f + 0.14f * skyGustL);
            float shimmerR = (rawR[idx] - bpShimmerR) * (0.08f + 0.14f * skyGustR);

            if (pass >= 0)
            {
                float airyL = ((lpSweepL - lpSubL * 0.82f) * 0.9f + shimmerL) * skyGustL;
                float airyR = ((lpSweepR - lpSubR * 0.82f) * 0.9f + shimmerR) * skyGustR;
                stereoData[idx * 2]     = airyL;
                stereoData[idx * 2 + 1] = airyR;
            }
        }

        NormalizeStereoBuffer(stereoData, totalFrames, 0.40f);
        AudioClip clip = AudioClip.Create("UpperOpenSkyWindLoop", totalFrames, 2, sampleRate, false);
        clip.SetData(stereoData, 0);
        return clip;
    }

    static AudioClip CreateProceduralMacBlipClip(int sampleRate)
    {
        int totalFrames = Mathf.RoundToInt(0.065f * sampleRate);
        float[] stereoData = new float[totalFrames * 2];
        for (int i = 0; i < totalFrames; i++)
        {
            float t = i / (float)sampleRate;
            float env = 1f - (i / (float)totalFrames);
            float freq = (i < totalFrames / 2) ? 880f : 1318.5f;
            float wave = (Mathf.Sign(Mathf.Sin(2f * Mathf.PI * freq * t)) * 0.45f + Mathf.Sin(2f * Mathf.PI * freq * t) * 0.55f) * env;
            stereoData[i * 2] = wave;
            stereoData[i * 2 + 1] = wave;
        }
        NormalizeStereoBuffer(stereoData, totalFrames, 0.85f);
        AudioClip clip = AudioClip.Create("MacClickBlip", totalFrames, 2, sampleRate, false);
        clip.SetData(stereoData, 0);
        return clip;
    }

    static AudioClip CreateProceduralVictoryFanfareClip(int sampleRate)
    {
        // Classic 1984 Macintosh Penguin Bugle Fanfare ("First Call / Charge!"): G4, C5, E5, G5, E5, G5!
        float[] freqs = { 392.00f, 523.25f, 659.25f, 783.99f, 659.25f, 783.99f };
        float[] durs  = { 0.14f,   0.14f,   0.14f,   0.28f,   0.14f,   0.65f   };
        float totalDur = 0f;
        for (int i = 0; i < durs.Length; i++) totalDur += durs[i];

        int totalFrames = Mathf.RoundToInt(totalDur * sampleRate);
        float[] stereoData = new float[totalFrames * 2];

        int curFrame = 0;
        for (int n = 0; n < freqs.Length; n++)
        {
            int noteFrames = Mathf.RoundToInt(durs[n] * sampleRate);
            float f = freqs[n];
            for (int i = 0; i < noteFrames && (curFrame + i) < totalFrames; i++)
            {
                float t = i / (float)sampleRate;
                float norm = i / (float)noteFrames;
                float attack = Mathf.Clamp01(i / (0.008f * sampleRate));
                float decay = (n == freqs.Length - 1) ? Mathf.Pow(1f - norm * 0.85f, 1.2f) : Mathf.Pow(1f - norm * 0.65f, 1.3f);
                float env = attack * decay;

                // Brassy bugle harmonic series (1st, 2nd, 3rd, 4th harmonics + crisp Macintosh square edge)
                float brass = Mathf.Sin(2f * Mathf.PI * f * t) * 0.45f
                            + Mathf.Sin(2f * Mathf.PI * (f * 2f) * t) * 0.30f
                            + Mathf.Sin(2f * Mathf.PI * (f * 3f) * t) * 0.18f
                            + Mathf.Sign(Mathf.Sin(2f * Mathf.PI * f * t)) * 0.15f;

                if (n == freqs.Length - 1)
                {
                    // Rich major triad chord on the final held bugle note
                    brass += Mathf.Sin(2f * Mathf.PI * 523.25f * t) * 0.22f
                           + Mathf.Sin(2f * Mathf.PI * 659.25f * t) * 0.22f;
                }

                float sample = brass * env;
                int dst = (curFrame + i) * 2;
                stereoData[dst] = sample;
                stereoData[dst + 1] = sample;
            }
            curFrame += noteFrames;
        }

        NormalizeStereoBuffer(stereoData, totalFrames, 0.95f);
        AudioClip clip = AudioClip.Create("VictoryFanfare1984", totalFrames, 2, sampleRate, false);
        clip.SetData(stereoData, 0);
        return clip;
    }

    static AudioClip CreateProceduralFireworkPopClip(int sampleRate)
    {
        int totalFrames = Mathf.RoundToInt(0.38f * sampleRate);
        float[] stereoData = new float[totalFrames * 2];
        System.Random prng = new System.Random(42);
        float bp1 = 0f, bp2 = 0f;
        for (int i = 0; i < totalFrames; i++)
        {
            float t = i / (float)sampleRate;
            float norm = i / (float)totalFrames;
            float env = Mathf.Pow(1f - norm, 2.0f);
            float n = (float)(prng.NextDouble() * 2.0 - 1.0);

            // Mid-range explosion crackle (400 Hz - 2400 Hz) + punchy 280->90 Hz pitch-drop thump
            bp1 += 0.32f * (n - bp1);
            bp2 += 0.06f * (bp1 - bp2);
            float crackle = (bp1 - bp2) * 0.85f;
            float punch = Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(280f, 85f, Mathf.Sqrt(norm)) * t) * Mathf.Pow(1f - norm, 3.2f) * 0.80f;

            float val = (crackle + punch) * env;
            stereoData[i * 2] = val;
            stereoData[i * 2 + 1] = val;
        }
        NormalizeStereoBuffer(stereoData, totalFrames, 0.92f);
        AudioClip clip = AudioClip.Create("FireworkPop", totalFrames, 2, sampleRate, false);
        clip.SetData(stereoData, 0);
        return clip;
    }

    void OnMazeSolvedVictory()
    {
        mazeSolvedState = true;
        showVictoryPenguin = true;
        int lvl = customMazeActive ? CustomStatsIndex : Mathf.Clamp(skillLevel, 0, LastLevelIndex);
        // single player trophy board: only when an existing best time for this level is beaten
        float previousBest = levelBestTimes[lvl];
        bool beatRecord = !solutionUsedThisMaze && previousBest > 0.01f && currentMazeElapsedSeconds > 0f && currentMazeElapsedSeconds < previousBest;
        if (!solutionUsedThisMaze)
        {
            levelSolveCounts[lvl]++;
            if (levelBestTimes[lvl] <= 0.01f || currentMazeElapsedSeconds < levelBestTimes[lvl])
            {
                levelBestTimes[lvl] = currentMazeElapsedSeconds;
            }
            if (currentMazeElapsedSeconds > 0f)
            {
                levelTotalTimes[lvl] += currentMazeElapsedSeconds;
                levelTimedSolves[lvl]++;
            }
            SavePersistentStats(lvl);
        }

        // Multiplayer race: the host decides who was first; only the winner's finish gets the
        // confetti and jingle (for everyone), see CelebrateRaceWin / PlayFinishChime.
        if (NetFinishReport != null && NetFinishReport(currentMazeElapsedSeconds))
        {
            UpdateBreadcrumbsAnd2DMap();
            return;
        }
        if (beatRecord)
        {
            soloRecordActive = true;
            soloRecordNew = currentMazeElapsedSeconds;
            soloRecordOld = previousBest;
        }
        PlayVictoryFanfareAndFireworks();
    }

    void PlayVictoryFanfareAndFireworks()
    {
        EnsureProceduralAudioAndWind();
        // From the goal, in 3D, so a player elsewhere in the maze can tell where it is.
        if (victoryFanfareClip != null)
        {
            if (activeFanfare3D != null) Destroy(activeFanfare3D.gameObject);
            activeFanfare3D = PlayClipAt3D(victoryFanfareClip, GoalSoundPosition(), 0.95f, 0);
        }

        UpdateBreadcrumbsAnd2DMap();

        if (activeFireworksCoroutine != null)
            StopCoroutine(activeFireworksCoroutine);
        activeFireworksCoroutine = StartCoroutine(SpawnVictoryFireworksRoutine());
    }

    IEnumerator SpawnVictoryFireworksRoutine()
    {
        if (activeFireworksRoot != null) Destroy(activeFireworksRoot);
        activeFireworksRoot = new GameObject("VictoryFireworksRoot");
        if (mazeRoot != null)
            activeFireworksRoot.transform.SetParent(mazeRoot.transform, false);

        float endFloorY = GetLayerBaseFloorY(MazeData.EndPos.layer);
        Vector3 goalPos = CellToWorldCenter(MazeData.EndPos.r, MazeData.EndPos.c, endFloorY + 1.8f);

        int numBursts = 6;
        for (int b = 0; b < numBursts; b++)
        {
            if ((!mazeSolvedState && !raceCelebrating) || activeFireworksRoot == null) yield break;

            Vector3 burstOrigin = goalPos + new Vector3(
                UnityEngine.Random.Range(-1.6f, 1.6f),
                UnityEngine.Random.Range(0.5f, 2.2f),
                UnityEngine.Random.Range(-1.6f, 1.6f)
            );

            if (fireworkPopClip != null)
                PlayClipAt3D(fireworkPopClip, burstOrigin, 0.85f, 30);

            StartCoroutine(AnimateSingleFireworkBurst(activeFireworksRoot.transform, burstOrigin));
            yield return new WaitForSeconds(0.55f);
        }
    }

    IEnumerator AnimateSingleFireworkBurst(Transform parent, Vector3 burstOrigin)
    {
        int sparkCount = 26;
        Transform[] sparks = new Transform[sparkCount];
        Vector3[] velocities = new Vector3[sparkCount];

        for (int i = 0; i < sparkCount; i++)
        {
            GameObject sp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sp.name = "MacFireworkSpark";
            Destroy(sp.GetComponent<Collider>());
            sp.transform.SetParent(parent, false);
            sp.transform.position = burstOrigin;
            sp.transform.localScale = Vector3.one * 0.11f;
            sp.transform.rotation = UnityEngine.Random.rotation;

            // Alternate crisp 1-bit white dither and pure black Macintosh pixel sparks
            sp.GetComponent<Renderer>().sharedMaterial = ((i & 1) == 0) ? whiteWallMaterial : blackEdgeMaterial;
            sparks[i] = sp.transform;
            velocities[i] = UnityEngine.Random.onUnitSphere * UnityEngine.Random.Range(2.4f, 5.2f) + Vector3.up * 1.4f;
        }

        float duration = 1.45f;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            if (parent == null) yield break;
            float dt = Time.deltaTime;
            elapsed += dt;
            float t = Mathf.Clamp01(elapsed / duration);
            float scale = Mathf.Lerp(0.12f, 0.01f, t);

            for (int i = 0; i < sparkCount; i++)
            {
                if (sparks[i] == null) continue;
                velocities[i] += Vector3.down * (4.8f * dt);
                sparks[i].position += velocities[i] * dt;
                sparks[i].Rotate(240f * dt, 180f * dt, 0f);
                sparks[i].localScale = Vector3.one * scale;
            }
            yield return null;
        }

        for (int i = 0; i < sparkCount; i++)
        {
            if (sparks[i] != null) Destroy(sparks[i].gameObject);
        }
    }

    /* ============================================================================
     * INTERACTIVE WRIST MAP TABLET BUTTONS (RIGHT CONTROLLER RAY + DESKTOP CLICK)
     * ============================================================================ */
    void GetStatsModalRect(out int x0, out int y0, out int w, out int h)
    {
        w = Mathf.Min(452, fbWidth - 24);
        h = Mathf.Min(360, fbHeight - 24);
        x0 = (fbWidth - w) / 2;
        y0 = (fbHeight - h) / 2;
    }

    void GetWristButtonRect(int btnIndex, out int x0, out int y0, out int w, out int h)
    {
        int barTop = fbHeight - BOT_BAR_HEIGHT;
        if (btnIndex == 0 || btnIndex == 1)
        {
            // Level stepper arrow boxes: "Level [<] 7 [>]". The hit area is a little larger than the drawn box.
            GetLevelStepperArrowBox(btnIndex, out int bx, out int by, out int bs);
            w = bs + 6;
            h = BOT_BAR_HEIGHT - 8;
            x0 = bx - 3;
            y0 = barTop + 4;
        }
        else if (btnIndex == 2)
        {
            // "Custom..." button, between the level stepper and New Game
            GetLevelStepperArrowBox(1, out int rbx, out int rby, out int rbs);
            x0 = rbx + rbs + 10;
            w = Mathf.Min(84, fbWidth - 246 - 6 - x0);
            h = 30;
            y0 = barTop + (BOT_BAR_HEIGHT - h) / 2;
        }
        else if (btnIndex == 4)
        {
            // "New Game" Macintosh Rounded-Rect Button
            w = 114;
            h = 30;
            x0 = fbWidth - 246;
            y0 = barTop + (BOT_BAR_HEIGHT - h) / 2;
        }
        else if (btnIndex == 5)
        {
            // "Solution" / "Hide" Macintosh Rounded-Rect Button
            w = 114;
            h = 30;
            x0 = fbWidth - 122;
            y0 = barTop + (BOT_BAR_HEIGHT - h) / 2;
        }
        else if (btnIndex == 6)
        {
            // Top-right Trophy Icon Button in Stats Bar
            w = 24;
            h = 24;
            x0 = fbWidth - 30;
            y0 = (TOP_BAR_HEIGHT - h) / 2;
        }
        else if (btnIndex == 8 || btnIndex == 9)
        {
            GetStatsModalRect(out int mx, out int my, out int mw, out int mh);
            h = 26;
            int by = my + mh - h - 12;
            if (confirmingStatsReset)
            {
                w = 78;
                x0 = (btnIndex == 8) ? (mx + mw - 12 - w) : (mx + mw - 12 - w * 2 - 8);
            }
            else
            {
                w = (btnIndex == 8) ? 104 : 84;
                x0 = (btnIndex == 8) ? (mx + 14) : (mx + mw - 14 - w);
            }
            y0 = by;
        }
        else if (btnIndex == SPACE_BTN_OPEN)
        {
            // Top bar, left of the trophy: globe icon that opens the Space page
            w = 24;
            h = 24;
            x0 = fbWidth - 58;
            y0 = (TOP_BAR_HEIGHT - h) / 2;
        }
        else if (btnIndex == SPACE_BTN_DONE)
        {
            GetSpaceModalRect(out int mx, out int my, out int mw, out int mh);
            h = 26;
            w = 84;
            y0 = my + mh - h - 10;
            x0 = mx + mw - 14 - w;
        }
        else if (btnIndex == ARCH_BTN_OPEN)
        {
            // Top bar, left of the globe: arch icon that opens the Walls (architecture) page
            w = 24;
            h = 24;
            x0 = fbWidth - 86;
            y0 = (TOP_BAR_HEIGHT - h) / 2;
        }
        else if (btnIndex == ARCH_BTN_DONE)
        {
            GetArchitectureModalRect(out int mx, out int my, out int mw, out int mh);
            h = 26;
            w = 84;
            y0 = my + mh - h - 10;
            x0 = mx + mw - 14 - w;
        }
        else if (btnIndex == 12 || btnIndex == 13)
        {
            // Custom page footer: Cancel (12) and Create (13)
            GetCustomModalRect(out int mx, out int my, out int mw, out int mh);
            h = 26;
            w = 84;
            y0 = my + mh - h - 10;
            x0 = (btnIndex == 13) ? (mx + mw - 14 - w) : (mx + mw - 14 - w * 2 - 10);
        }
        else
        {
            x0 = 0; y0 = 0; w = 0; h = 0;
        }
    }

    int HitTestWristButton(int fbX, int fbY)
    {
        if (showingCustomPage) return HitTestCustomPage(fbX, fbY);
        if (showingSpacePage) return HitTestSpacePage(fbX, fbY);
        if (showingArchitecturePage) return HitTestArchitecturePage(fbX, fbY);
        if (showingStatsPage)
        {
            for (int i = 8; i <= 9; i++)
            {
                GetWristButtonRect(i, out int bx, out int by, out int bw, out int bh);
                if (fbX >= bx && fbX < bx + bw && fbY >= by && fbY < by + bh)
                    return i;
            }
            GetStatsModalRect(out int mx, out int my, out int mw, out int mh);
            if (fbX < mx || fbX >= mx + mw || fbY < my || fbY >= my + mh)
                return 10; // Click outside modal closes stats page
            return -1;
        }

        // Top-right Trophy button
        GetWristButtonRect(6, out int tx, out int ty, out int tw, out int th);
        if (fbX >= tx && fbX < tx + tw && fbY >= ty && fbY < ty + th)
            return 6;

        // Globe button (Space page), left of the trophy
        GetWristButtonRect(SPACE_BTN_OPEN, out int gx, out int gy, out int gw, out int gh);
        if (fbX >= gx && fbX < gx + gw && fbY >= gy && fbY < gy + gh)
            return SPACE_BTN_OPEN;

        // Arch button (Walls page), left of the globe
        GetWristButtonRect(ARCH_BTN_OPEN, out int ax, out int ay, out int aw, out int ah);
        if (fbX >= ax && fbX < ax + aw && fbY >= ay && fbY < ay + ah)
            return ARCH_BTN_OPEN;

        // Post-win tap on maze area toggles victory penguin visibility
        if (mazeSolvedState && fbY >= TOP_BAR_HEIGHT && fbY < fbHeight - BOT_BAR_HEIGHT)
            return 7;

        // Clicking/tapping the map while showing solution hides it immediately
        if (isShowingSolution && fbY >= TOP_BAR_HEIGHT && fbY < fbHeight - BOT_BAR_HEIGHT)
            return 11;

        if (fbY < fbHeight - BOT_BAR_HEIGHT) return -1;
        for (int i = 0; i < 6; i++)
        {
            GetWristButtonRect(i, out int bx, out int by, out int bw, out int bh);
            if (fbX >= bx && fbX < bx + bw && fbY >= by && fbY < by + bh)
                return i;
        }
        return -1;
    }

    void ExecuteWristButtonAction(int btnIndex)
    {
        if (isGeneratingMaze) return;
        if (showingCustomPage)
        {
            ExecuteCustomPageAction(btnIndex);
            return;
        }
        if (showingSpacePage)
        {
            ExecuteSpacePageAction(btnIndex);
            return;
        }
        if (showingArchitecturePage)
        {
            ExecuteArchitecturePageAction(btnIndex);
            return;
        }
        if (showingStatsPage)
        {
            PlayClickBlipSound();
            if (btnIndex == 8)
            {
                if (!confirmingStatsReset) confirmingStatsReset = true;
                else { ClearAllPersistentStats(); confirmingStatsReset = false; }
                RenderEntireMaze2D();
            }
            else if (btnIndex == 9)
            {
                if (confirmingStatsReset) confirmingStatsReset = false;
                else showingStatsPage = false;
                RenderEntireMaze2D();
            }
            else if (btnIndex == 10)
            {
                confirmingStatsReset = false;
                showingStatsPage = false;
                RenderEntireMaze2D();
            }
            return;
        }

        if (btnIndex == 0 || btnIndex == 1)
        {
            // Level stepper arrows: pick a level without regenerating; New Game builds it
            StepPendingSkillLevel(btnIndex == 0 ? -1 : +1);
        }
        else if (btnIndex == 2)
        {
            OpenCustomPage();
        }
        else if (btnIndex == 4)
        {
            // "New Game" builds the picked level; after a solve it reads "Next Level" and builds the next one
            StartNewMazeWithPendingSkill();
        }
        else if (btnIndex == 5)
        {
            // "Solution" button: toggle temporary solution display. After a solve it reads "Replay":
            // the same level (or custom settings) again with a new maze.
            if (mazeSolvedState) ReplayMaze();
            else ToggleSolutionDisplay();
        }
        else if (btnIndex == SPACE_BTN_OPEN)
        {
            OpenSpacePage();
        }
        else if (btnIndex == ARCH_BTN_OPEN)
        {
            OpenArchitecturePage();
        }
        else if (btnIndex == 6)
        {
            PlayClickBlipSound();
            confirmingStatsReset = false;
            showingStatsPage = true;
            RenderEntireMaze2D();
        }
        else if (btnIndex == 7 && mazeSolvedState)
        {
            showVictoryPenguin = !showVictoryPenguin;
            RenderEntireMaze2D();
        }
        else if (btnIndex == 11 && isShowingSolution)
        {
            isShowingSolution = false;
            solutionTimerRemaining = 0f;
            activeSolutionNodes.Clear();
            RenderEntireMaze2D();
        }
    }

    bool IsRightTriggerOrSelectPressed()
    {
        bool pressed = false;
        try
        {
            var rightHand = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.RightHand);
            if (rightHand.isValid)
            {
                if (rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool trig) && trig) pressed = true;
                if (rightHand.TryGetFeatureValue(UnityEngine.XR.CommonUsages.gripButton, out bool grip) && grip) pressed = true;
            }

            if (!pressed)
            {
                Type xrControllerType = Type.GetType("UnityEngine.InputSystem.XR.XRController, Unity.InputSystem");
                Type inputControlType = Type.GetType("UnityEngine.InputSystem.InputControl, Unity.InputSystem");
                MethodInfo tryGetChild = inputControlType?.GetMethod("TryGetChildControl", new Type[] { typeof(string) });
                if (xrControllerType != null && tryGetChild != null)
                {
                    object rightDev = xrControllerType.GetProperty("rightHand", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                    if (rightDev != null)
                    {
                        foreach (string ctrlName in new string[] { "triggerPressed", "selectPressed", "gripPressed" })
                        {
                            object ctrl = tryGetChild.Invoke(rightDev, new object[] { ctrlName });
                            if (ctrl != null)
                            {
                                var isPressedProp = ctrl.GetType().GetProperty("isPressed");
                                if (isPressedProp != null && (bool)isPressedProp.GetValue(ctrl))
                                {
                                    pressed = true;
                                    break;
                                }
                            }
                        }
                    }
                }
            }
        }
        catch { }
        return pressed;
    }

    void MonitorWristMapUIInteraction(ref bool needRedraw2D)
    {
        int newHover = -1;

        if (wristMapObject != null && tryGetHitInfoMethod != null)
        {
            Transform screenTrans = wristMapObject.transform.Find("MacMapScreen");
            if (screenTrans != null)
            {
                foreach (MonoBehaviour rayInteractor in rightInteractionRays)
                {
                    if (rayInteractor == null || !rayInteractor.gameObject.activeInHierarchy || !rayInteractor.enabled)
                        continue;

                    object[] args = new object[] { Vector3.zero, Vector3.zero, 0, false };
                    bool hitAnything = (bool)tryGetHitInfoMethod.Invoke(rayInteractor, args);
                    if (hitAnything)
                    {
                        Vector3 hitPos = (Vector3)args[0];
                        Vector3 localHit = screenTrans.InverseTransformPoint(hitPos);
                        if (Mathf.Abs(localHit.x) <= 0.52f && Mathf.Abs(localHit.y) <= 0.52f && Mathf.Abs(localHit.z) <= 0.08f)
                        {
                            float u = Mathf.Clamp01(localHit.x + 0.5f);
                            float v = Mathf.Clamp01(localHit.y + 0.5f);
                            int fbX = Mathf.Clamp(Mathf.FloorToInt(u * fbWidth), 0, fbWidth - 1);
                            int fbY = Mathf.Clamp(Mathf.FloorToInt((1f - v) * fbHeight), 0, fbHeight - 1);
                            newHover = HitTestWristButton(fbX, fbY);
                            break;
                        }
                    }
                }
            }
        }

        if (newHover != hoveredWristButtonIndex)
        {
            hoveredWristButtonIndex = newHover;
            needRedraw2D = true;
        }

        bool triggerNow = IsRightTriggerOrSelectPressed();
        if (triggerNow && !rightTriggerWasPressed && hoveredWristButtonIndex != -1)
        {
            ExecuteWristButtonAction(hoveredWristButtonIndex);
        }
        rightTriggerWasPressed = triggerNow;
    }

    void OnValidate()
    {
        if (Application.isPlaying && whiteWallMaterial != null)
        {
            if (useSquareMacintoshDots)
                BuildSquareMacintoshDitherTextures();
            BuildCheckerboardMaterial();

            ApplyAllMaterialProperties();
            ConfigureCameraAndGlobalDither();
            ApplyMoveSpeedToXR();

            if (wristMapObject != null)
            {
                wristMapObject.transform.localPosition = wristMapLocalPosition;
                wristMapObject.transform.localEulerAngles = wristMapLocalEuler;
            }

            if (skillLevel != lastBuiltSkillLevel && MazeData != null)
            {
                lastBuiltSkillLevel = skillLevel;
                customMazeActive = false;
                pendingCustom = false;
                MazeData.MakeMaze(skillLevel);
                currentMazeSpec = new MazeSpec { custom = false, level = skillLevel, settings = customSettings, seed = MazeData.Seed };
                RebuildMazeGeometryOnly();
                IgnoreStairFloorCollisionsForPlayer();
                RepositionPlayerAtStart();
                UpdateNonEuclideanTunnelState();
                UpdateBreadcrumbsAnd2DMap();
            }
            else if (architectureStyle != lastBuiltStyle && MazeData != null)
            {
                RebuildMazeGeometryOnly();
                IgnoreStairFloorCollisionsForPlayer();
                UpdateNonEuclideanTunnelState();
                UpdateBreadcrumbsAnd2DMap();
            }
        }
    }

    /* ============================================================================
     * EXACT 1-BIT QUICKDRAW FRAMEBUFFER PORT + CONTINUOUS POSITION/ANGLE WEDGE
     * ============================================================================ */
    void InitFramebuffer(int w, int h)
    {
        fbWidth = w;
        fbHeight = h;
        fbPixels = new byte[w * h];
        fbColors = new Color32[w * h];
        if (mac2DMapTex != null) Destroy(mac2DMapTex);
        mac2DMapTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        mac2DMapTex.filterMode = FilterMode.Point;
        mac2DMapTex.wrapMode = TextureWrapMode.Clamp;
        if (wristMapMaterial != null) wristMapMaterial.mainTexture = mac2DMapTex;
        if (buildProgressPanelMaterial != null) buildProgressPanelMaterial.mainTexture = mac2DMapTex;

        // Each maze size gives the map its own aspect ratio: reshape the wrist tablet and the floating build
        // window right away, so the map is never shown stretched while the next maze is being built.
        ResizeWristMapTabletToFramebuffer();
        LayoutBuildProgressPanel();
    }

    void ResizeWristMapTabletToFramebuffer()
    {
        if (wristMapObject == null || fbWidth <= 0) return;
        float w = Mathf.Max(wristMapWidthMeters, 0.28f);
        float h = w * fbHeight / fbWidth;
        Transform bezel = wristMapObject.transform.Find("MacWindowBezel");
        Transform screen = wristMapObject.transform.Find("MacMapScreen");
        if (bezel != null) bezel.localScale = new Vector3(w + 0.01f, h + 0.01f, 0.005f);
        if (screen != null) screen.localScale = new Vector3(w, h, 1f);
    }

    void SetPixelFB(int x, int y, byte val)
    {
        if (mapSpaceDrawing && mapZoom > 1)
        {
            FillRectFB(x, y, 1, 1, val);
            return;
        }
        if (x >= 0 && x < fbWidth && y >= 0 && y < fbHeight)
            fbPixels[y * fbWidth + x] = val;
    }

    void MapSpaceToFramebuffer(ref int x0, ref int y0, ref int w, ref int h)
    {
        x0 = mazeOffsetX + (x0 - mazeOffsetX) * mapZoom;
        y0 = mazeOffsetY + (y0 - mazeOffsetY) * mapZoom;
        w *= mapZoom;
        h *= mapZoom;
    }

    // Runs maze drawing in 1x map space (scaled by mapZoom into the framebuffer).
    void DrawInMapSpace(System.Action draw)
    {
        bool was = mapSpaceDrawing;
        mapSpaceDrawing = true;
        try { draw(); }
        finally { mapSpaceDrawing = was; }
    }

    void FillRectFB(int x0, int y0, int w, int h, byte val)
    {
        if (mapSpaceDrawing && mapZoom > 1) MapSpaceToFramebuffer(ref x0, ref y0, ref w, ref h);
        for (int y = y0; y < y0 + h; y++)
        {
            if (y < 0 || y >= fbHeight) continue;
            int rowIdx = y * fbWidth;
            for (int x = x0; x < x0 + w; x++)
            {
                if (x >= 0 && x < fbWidth)
                    fbPixels[rowIdx + x] = val;
            }
        }
    }

    void FillGrayRectFB(int x0, int y0, int w, int h)
    {
        // The 50% gray stays a fine 1-pixel checkerboard at any zoom, like the Mac desktop pattern.
        if (mapSpaceDrawing && mapZoom > 1) MapSpaceToFramebuffer(ref x0, ref y0, ref w, ref h);
        for (int y = y0; y < y0 + h; y++)
        {
            if (y < 0 || y >= fbHeight) continue;
            int rowIdx = y * fbWidth;
            for (int x = x0; x < x0 + w; x++)
            {
                if (x >= 0 && x < fbWidth)
                    fbPixels[rowIdx + x] = (byte)(((x + y) & 1) == 0 ? 1 : 0);
            }
        }
    }

    void DrawSquare2D(int r, int c)
    {
        bool was = mapSpaceDrawing;
        mapSpaceDrawing = true;
        try { DrawSquare2DInMapSpace(r, c); }
        finally { mapSpaceDrawing = was; }
    }

    void DrawMazeOutlineFrame2D()
    {
        DrawInMapSpace(() =>
        {
            FillRectFB(mazeOffsetX - 1, mazeOffsetY - 1, MazeData.MaxCol * TILE_STRIDE + 2, 1, 1);
            FillRectFB(mazeOffsetX - 1, mazeOffsetY + MazeData.MaxRow * TILE_STRIDE, MazeData.MaxCol * TILE_STRIDE + 2, 1, 1);
            FillRectFB(mazeOffsetX - 1, mazeOffsetY - 1, 1, MazeData.MaxRow * TILE_STRIDE + 2, 1);
            FillRectFB(mazeOffsetX + MazeData.MaxCol * TILE_STRIDE, mazeOffsetY - 1, 1, MazeData.MaxRow * TILE_STRIDE + 2, 1);
        });
    }

    void DrawSquare2DInMapSpace(int r, int c)
    {
        if (r < 1 || r > MazeData.MaxRow || c < 1 || c > MazeData.MaxCol) return;
        int ox = mazeOffsetX + (c - 1) * TILE_STRIDE;
        int oy = mazeOffsetY + (r - 1) * TILE_STRIDE;

        FillGrayRectFB(ox, oy, 16, 16);

        byte wBase   = MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BASE);
        byte wBridge = MazeData.GetSquare(r, c, AmazingMazeData.LAYER_WIDE_BRIDGE);
        byte nBase   = MazeData.GetSquare(r, c, AmazingMazeData.LAYER_NARROW_BASE);
        byte nBridge = MazeData.GetSquare(r, c, AmazingMazeData.LAYER_NARROW_BRIDGE);

        int wBaseOpen   = wBase & 0x0F;
        int wBridgeOpen = wBridge & 0x0F;
        int nBaseOpen   = nBase & 0x0F;
        int nBridgeOpen = nBridge & 0x0F;
        bool isRamp     = MazeData.IsRamp(r, c);

        void DrawWideCorridor(int openMask)
        {
            if (openMask == 0) return;
            FillRectFB(ox + 2, oy + 2, 12, 12, 0);

            if ((openMask & (1 << AmazingMazeData.DIR_LEFT)) != 0)
            {
                FillRectFB(ox, oy + 2, 2, 12, 0);
                FillRectFB(ox, oy + 1, 2, 1, 1);
                FillRectFB(ox, oy + 14, 2, 1, 1);
            }
            if ((openMask & (1 << AmazingMazeData.DIR_RIGHT)) != 0)
            {
                FillRectFB(ox + 14, oy + 2, 2, 12, 0);
                FillRectFB(ox + 14, oy + 1, 2, 1, 1);
                FillRectFB(ox + 14, oy + 14, 2, 1, 1);
            }
            if ((openMask & (1 << AmazingMazeData.DIR_UP)) != 0)
            {
                FillRectFB(ox + 2, oy, 12, 2, 0);
                FillRectFB(ox + 1, oy, 1, 2, 1);
                FillRectFB(ox + 14, oy, 1, 2, 1);
            }
            if ((openMask & (1 << AmazingMazeData.DIR_DOWN)) != 0)
            {
                FillRectFB(ox + 2, oy + 14, 12, 2, 0);
                FillRectFB(ox + 1, oy + 14, 1, 2, 1);
                FillRectFB(ox + 14, oy + 14, 1, 2, 1);
            }

            if ((openMask & (1 << AmazingMazeData.DIR_LEFT)) == 0)  FillRectFB(ox + 1, oy + 1, 1, 14, 1);
            if ((openMask & (1 << AmazingMazeData.DIR_RIGHT)) == 0) FillRectFB(ox + 14, oy + 1, 1, 14, 1);
            if ((openMask & (1 << AmazingMazeData.DIR_UP)) == 0)    FillRectFB(ox + 1, oy + 1, 14, 1, 1);
            if ((openMask & (1 << AmazingMazeData.DIR_DOWN)) == 0)  FillRectFB(ox + 1, oy + 14, 14, 1, 1);

            SetPixelFB(ox + 1, oy + 1, 1);
            SetPixelFB(ox + 14, oy + 1, 1);
            SetPixelFB(ox + 1, oy + 14, 1);
            SetPixelFB(ox + 14, oy + 14, 1);
        }

        void DrawWideOverpass(int openMask)
        {
            if (openMask == 0) return;
            if ((openMask & ((1 << AmazingMazeData.DIR_LEFT) | (1 << AmazingMazeData.DIR_RIGHT))) != 0)
            {
                FillRectFB(ox, oy + 2, 16, 12, 0);
                FillRectFB(ox, oy + 1, 16, 1, 1);
                FillRectFB(ox, oy + 14, 16, 1, 1);
            }
            else
            {
                FillRectFB(ox + 2, oy, 12, 16, 0);
                FillRectFB(ox + 1, oy, 1, 16, 1);
                FillRectFB(ox + 14, oy, 1, 16, 1);
            }
        }

        void DrawNarrowCorridor(int openMask)
        {
            if (openMask == 0) return;
            FillRectFB(ox + 6, oy + 6, 4, 4, 0);

            if ((openMask & (1 << AmazingMazeData.DIR_LEFT)) != 0)
            {
                FillRectFB(ox, oy + 6, 6, 4, 0);
                FillRectFB(ox, oy + 5, 6, 1, 1);
                FillRectFB(ox, oy + 10, 6, 1, 1);
            }
            if ((openMask & (1 << AmazingMazeData.DIR_RIGHT)) != 0)
            {
                FillRectFB(ox + 10, oy + 6, 6, 4, 0);
                FillRectFB(ox + 10, oy + 5, 6, 1, 1);
                FillRectFB(ox + 10, oy + 10, 6, 1, 1);
            }
            if ((openMask & (1 << AmazingMazeData.DIR_UP)) != 0)
            {
                FillRectFB(ox + 6, oy, 4, 6, 0);
                FillRectFB(ox + 5, oy, 1, 6, 1);
                FillRectFB(ox + 10, oy, 1, 6, 1);
            }
            if ((openMask & (1 << AmazingMazeData.DIR_DOWN)) != 0)
            {
                FillRectFB(ox + 6, oy + 10, 4, 6, 0);
                FillRectFB(ox + 5, oy + 10, 1, 6, 1);
                FillRectFB(ox + 10, oy + 10, 1, 6, 1);
            }

            if ((openMask & (1 << AmazingMazeData.DIR_LEFT)) == 0)  FillRectFB(ox + 5, oy + 5, 1, 6, 1);
            if ((openMask & (1 << AmazingMazeData.DIR_RIGHT)) == 0) FillRectFB(ox + 10, oy + 5, 1, 6, 1);
            if ((openMask & (1 << AmazingMazeData.DIR_UP)) == 0)    FillRectFB(ox + 5, oy + 5, 6, 1, 1);
            if ((openMask & (1 << AmazingMazeData.DIR_DOWN)) == 0)  FillRectFB(ox + 5, oy + 10, 6, 1, 1);

            SetPixelFB(ox + 5, oy + 5, 1);
            SetPixelFB(ox + 10, oy + 5, 1);
            SetPixelFB(ox + 5, oy + 10, 1);
            SetPixelFB(ox + 10, oy + 10, 1);
        }

        void DrawNarrowOverpass(int openMask)
        {
            if (openMask == 0) return;
            if ((openMask & ((1 << AmazingMazeData.DIR_LEFT) | (1 << AmazingMazeData.DIR_RIGHT))) != 0)
            {
                FillRectFB(ox, oy + 6, 16, 4, 0);
                FillRectFB(ox, oy + 5, 16, 1, 1);
                FillRectFB(ox, oy + 10, 16, 1, 1);
            }
            else
            {
                FillRectFB(ox + 6, oy, 4, 16, 0);
                FillRectFB(ox + 5, oy, 1, 16, 1);
                FillRectFB(ox + 10, oy, 1, 16, 1);
            }
        }

        void DrawOccupiedSubLayer(int subLayer)
        {
            byte sq = MazeData.GetSquare(r, c, subLayer);
            if ((sq & 0x30) == 0) return;

            byte nibs = MazeData.NibMask[r, c, subLayer];
            if (nibs == 0) nibs = (byte)(sq & 0x0F);

            if (AmazingMazeData.IsWideSubLayer(subLayer))
            {
                FillRectFB(ox + 3, oy + 3, 10, 10, 1);
                if ((nibs & (1 << AmazingMazeData.DIR_LEFT)) != 0)  FillRectFB(ox, oy + 3, 3, 10, 1);
                if ((nibs & (1 << AmazingMazeData.DIR_RIGHT)) != 0) FillRectFB(ox + 13, oy + 3, 3, 10, 1);
                if ((nibs & (1 << AmazingMazeData.DIR_UP)) != 0)    FillRectFB(ox + 3, oy, 10, 3, 1);
                if ((nibs & (1 << AmazingMazeData.DIR_DOWN)) != 0)  FillRectFB(ox + 3, oy + 13, 10, 3, 1);
            }
            else
            {
                FillRectFB(ox + 7, oy + 7, 2, 2, 1);
                if ((nibs & (1 << AmazingMazeData.DIR_LEFT)) != 0)  FillRectFB(ox, oy + 7, 7, 2, 1);
                if ((nibs & (1 << AmazingMazeData.DIR_RIGHT)) != 0) FillRectFB(ox + 9, oy + 7, 7, 2, 1);
                if ((nibs & (1 << AmazingMazeData.DIR_UP)) != 0)    FillRectFB(ox + 7, oy, 2, 7, 1);
                if ((nibs & (1 << AmazingMazeData.DIR_DOWN)) != 0)  FillRectFB(ox + 7, oy + 9, 2, 7, 1);
            }
        }

        if (!isRamp)
        {
            if (wBaseOpen != 0)
            {
                DrawWideCorridor(wBaseOpen);
                DrawOccupiedSubLayer(AmazingMazeData.LAYER_WIDE_BASE);
                DrawSolutionDotsForCellLayer(r, c, AmazingMazeData.LAYER_WIDE_BASE);
            }
            if (wBridgeOpen != 0)
            {
                DrawWideOverpass(wBridgeOpen);
                DrawOccupiedSubLayer(AmazingMazeData.LAYER_WIDE_BRIDGE);
                DrawSolutionDotsForCellLayer(r, c, AmazingMazeData.LAYER_WIDE_BRIDGE);
            }
            if (nBaseOpen != 0)
            {
                DrawNarrowCorridor(nBaseOpen);
                DrawOccupiedSubLayer(AmazingMazeData.LAYER_NARROW_BASE);
                DrawSolutionDotsForCellLayer(r, c, AmazingMazeData.LAYER_NARROW_BASE);
            }
            if (nBridgeOpen != 0)
            {
                DrawNarrowOverpass(nBridgeOpen);
                DrawOccupiedSubLayer(AmazingMazeData.LAYER_NARROW_BRIDGE);
                DrawSolutionDotsForCellLayer(r, c, AmazingMazeData.LAYER_NARROW_BRIDGE);
            }
        }
        else
        {
            // Draw 16x16 Macintosh Tapered Ramp (Straight or 90-Degree Corner)
            int wideDir = 0, narrowDir = 2;
            for (int d = 0; d < 4; d++)
            {
                if ((wBaseOpen & (1 << d)) != 0) wideDir = d;
                if ((nBaseOpen & (1 << d)) != 0) narrowDir = d;
            }
            bool rampOccupied = ((wBase | nBase) & 0x30) != 0;

            // Map canonical (u, v) in [0..15]x[0..15] where wide entrance is at v = 15 (DIR_DOWN)
            void SetRampPixel(int u, int v, byte val)
            {
                int px, py;
                switch (wideDir)
                {
                    case AmazingMazeData.DIR_DOWN:  px = u;      py = v;      break;
                    case AmazingMazeData.DIR_UP:    px = 15 - u; py = 15 - v; break;
                    case AmazingMazeData.DIR_RIGHT: px = v;      py = 15 - u; break;
                    case AmazingMazeData.DIR_LEFT:  px = 15 - v; py = u;      break;
                    default:                        px = u;      py = v;      break;
                }
                SetPixelFB(ox + px, oy + py, val);
            }

            if (narrowDir == AmazingMazeData.DirOpp(wideDir))
            {
                // Straight Tapered Ramp: narrow on v=0..5, 45-degree diagonal taper on v=6..9, wide on v=10..15
                for (int v = 0; v <= 15; v++)
                {
                    int uL, uR, cL, cR;
                    if (v <= 5)
                    {
                        uL = 5; uR = 10;
                        cL = 7; cR = 8;
                    }
                    else if (v <= 9)
                    {
                        int s = v - 5;
                        uL = 5 - s; uR = 10 + s;
                        cL = 7 - s; cR = 8 + s;
                    }
                    else
                    {
                        uL = 1; uR = 14;
                        cL = 3; cR = 12;
                    }

                    SetRampPixel(uL, v, 1);
                    SetRampPixel(uR, v, 1);
                    for (int u = uL + 1; u <= uR - 1; u++)
                        SetRampPixel(u, v, 0);

                    if (rampOccupied)
                    {
                        for (int u = cL; u <= cR; u++)
                            SetRampPixel(u, v, 1);
                    }
                }
            }
            else
            {
                // 90-Degree Corner Turning Ramp (Level 4)
                // Determine if narrowDir is towards u=0 (left in canonical frame) or u=15 (right in canonical frame)
                int leftOfWide = (wideDir + 1) & 3;
                bool turnToZeroU = (narrowDir == leftOfWide);

                void SetCornerPixel(int u0, int v, byte val)
                {
                    int u = turnToZeroU ? u0 : (15 - u0);
                    SetRampPixel(u, v, val);
                }

                // Wide lower half (v = 10..15)
                for (int v = 10; v <= 15; v++)
                {
                    SetCornerPixel(1, v, 1);
                    SetCornerPixel(14, v, 1);
                    for (int u = 2; u <= 13; u++) SetCornerPixel(u, v, 0);
                    if (rampOccupied)
                    {
                        for (int u = 3; u <= 12; u++) SetCornerPixel(u, v, 1);
                    }
                }

                // Corner transition & narrow exit (v = 5..9)
                for (int u = 0; u <= 10; u++) SetCornerPixel(u, 5, 1);
                SetCornerPixel(1, 10, 1);
                for (int v = 6; v <= 9; v++)
                {
                    int s = v - 5;
                    int uOuter = 10 + s;
                    for (int u = 0; u < uOuter; u++) SetCornerPixel(u, v, 0);
                    SetCornerPixel(uOuter, v, 1);
                    if (v == 9) SetCornerPixel(0, 10, 1);

                    if (rampOccupied)
                    {
                        int cR = 8 + s;
                        int cL = (v <= 8) ? 0 : 3;
                        for (int u = cL; u <= cR; u++) SetCornerPixel(u, v, 1);
                    }
                }
            }
            DrawSolutionDotsForCellLayer(r, c, AmazingMazeData.LAYER_WIDE_BASE);
            DrawSolutionDotsForCellLayer(r, c, AmazingMazeData.LAYER_NARROW_BASE);
        }

        if (r == MazeData.EndPos.r && c == MazeData.EndPos.c)
        {
            bool endOccupied = MazeData.GameWon || mazeSolvedState ||
                               (MazeData.GetSquare(r, c, MazeData.EndPos.layer) & 0x30) != 0;
            byte endColor = (byte)(endOccupied ? 0 : 1);
            FillRectFB(ox + 4, oy + 4, 8, 8, endColor);
        }

        if (r == MazeData.StartPos.r && c == MazeData.StartPos.c)
        {
            bool startOccupied = (MazeData.GetSquare(r, c, MazeData.StartPos.layer) & 0x30) != 0;
            byte circleColor = (byte)(startOccupied ? 0 : 1);
            for (int cy = 0; cy < 8; cy++)
            {
                for (int cx = 0; cx < 8; cx++)
                {
                    if ((CIRCLE_ROWS[cy] & (0x80 >> cx)) != 0)
                        SetPixelFB(ox + 4 + cx, oy + 4 + cy, circleColor);
                }
            }
        }
    }

    private static Font loadedChicagoFont;
    private static Texture2D chicagoFontTextureCPU;
    private static Dictionary<char, CharacterInfo> chicagoCharInfoCache = new Dictionary<char, CharacterInfo>();
    private const int CHICAGO_TARGET_FONT_SIZE = 16;

    void EnsureChicagoFontLoaded()
    {
        if (loadedChicagoFont == null)
        {
            loadedChicagoFont = Resources.Load<Font>("ChicagoKare");
            if (loadedChicagoFont == null)
            {
                Font[] allFonts = Resources.FindObjectsOfTypeAll<Font>();
                for (int i = 0; i < allFonts.Length; i++)
                {
                    if (allFonts[i] != null && allFonts[i].name.IndexOf("Chicago", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        loadedChicagoFont = allFonts[i];
                        break;
                    }
                }
            }
        }

        if (loadedChicagoFont != null && (chicagoFontTextureCPU == null || chicagoCharInfoCache.Count == 0))
        {
            string neededChars = " 0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz:.-!/•";
            loadedChicagoFont.RequestCharactersInTexture(neededChars, CHICAGO_TARGET_FONT_SIZE, FontStyle.Normal);

            Texture fontTex = loadedChicagoFont.material != null ? loadedChicagoFont.material.mainTexture : null;
            if (fontTex != null && fontTex.width > 0 && fontTex.height > 0)
            {
                try
                {
                    RenderTexture rt = RenderTexture.GetTemporary(fontTex.width, fontTex.height, 0, RenderTextureFormat.ARGB32);
                    Graphics.Blit(fontTex, rt);
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    if (chicagoFontTextureCPU != null) Destroy(chicagoFontTextureCPU);
                    chicagoFontTextureCPU = new Texture2D(fontTex.width, fontTex.height, TextureFormat.RGBA32, false);
                    chicagoFontTextureCPU.ReadPixels(new Rect(0, 0, fontTex.width, fontTex.height), 0, 0);
                    chicagoFontTextureCPU.Apply();
                    RenderTexture.active = prev;
                    RenderTexture.ReleaseTemporary(rt);

                    chicagoCharInfoCache.Clear();
                    for (int i = 0; i < neededChars.Length; i++)
                    {
                        char c = neededChars[i];
                        if (loadedChicagoFont.GetCharacterInfo(c, out CharacterInfo info, CHICAGO_TARGET_FONT_SIZE, FontStyle.Normal))
                        {
                            chicagoCharInfoCache[c] = info;
                        }
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning("[Amazing] Chicago TrueType font GPU readback notice: " + ex.Message);
                }
            }
        }
    }

    // Crisp 1-bit Chicago 12pt (Chicago Kare bitmap glyphs, see ChicagoBitmapFont12.cs).
    // Matches the 2D HTML / Android ports; set false to fall back to the old runtime TTF atlas sampling.
    private static readonly bool USE_CHICAGO_BITMAP_12PT = true;

    static bool TryGetChicago12Glyph(char ch, out ChicagoBitmapFont12.Glyph g)
    {
        if (ChicagoBitmapFont12.Glyphs.TryGetValue(ch, out g)) return true;
        return ChicagoBitmapFont12.Glyphs.TryGetValue(char.ToUpperInvariant(ch), out g);
    }

    int MeasureChicagoText(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        if (USE_CHICAGO_BITMAP_12PT)
        {
            int w = 0;
            for (int i = 0; i < text.Length; i++)
                w += TryGetChicago12Glyph(text[i], out var g) ? g.advance : 8;
            return w;
        }
        EnsureChicagoFontLoaded();

        if (chicagoFontTextureCPU != null && chicagoCharInfoCache.Count > 0)
        {
            int totalAdvance = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (chicagoCharInfoCache.TryGetValue(ch, out CharacterInfo info))
                {
                    totalAdvance += info.advance;
                }
                else if (chicagoCharInfoCache.TryGetValue(char.ToUpperInvariant(ch), out info))
                {
                    totalAdvance += info.advance;
                }
                else
                {
                    totalAdvance += 8;
                }
            }
            return totalAdvance;
        }

        // Clean unscaled 1:1 fallback so text is never distorted
        int fallbackW = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (!CHICAGO_FONT.TryGetValue(ch, out ChicagoGlyph g))
                CHICAGO_FONT.TryGetValue(char.ToUpperInvariant(ch), out g);
            fallbackW += (g.rows != null ? g.width + 2 : 6);
        }
        return Mathf.Max(0, fallbackW - 2);
    }

    void DrawChicagoTextFB(int x, int y, string text, byte color)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (USE_CHICAGO_BITMAP_12PT)
        {
            // Callers center a 14px-tall text box at y; 9px caps sit on baseline y+11 (rows y+2..y+10),
            // descenders reach y+13.
            int baselineY = y + 11;
            int topY = baselineY - ChicagoBitmapFont12.BASELINE_ROW;
            int penX = x;
            for (int i = 0; i < text.Length; i++)
            {
                if (!TryGetChicago12Glyph(text[i], out var g)) { penX += 8; continue; }
                for (int ry = 0; ry < g.rows.Length; ry++)
                {
                    string row = g.rows[ry];
                    for (int rx = 0; rx < row.Length; rx++)
                        if (row[rx] == '#') SetPixelFB(penX + rx, topY + ry, color);
                }
                penX += g.advance;
            }
            return;
        }
        EnsureChicagoFontLoaded();

        if (chicagoFontTextureCPU != null && chicagoCharInfoCache.Count > 0)
        {
            int curX = x;
            int baselineY = y + 12; // Baseline inside the status/button line

            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (!chicagoCharInfoCache.TryGetValue(ch, out CharacterInfo info))
                {
                    if (!chicagoCharInfoCache.TryGetValue(char.ToUpperInvariant(ch), out info))
                    {
                        curX += 8;
                        continue;
                    }
                }

                int glyphW = info.maxX - info.minX;
                int glyphH = info.maxY - info.minY;

                // Typography Baseline Alignment:
                // Non-descender characters ('A'..'Z', '0'..'9', 'a','c','e','m','w','n','o','r','s','t','u','v','x','z', etc.)
                // must ALWAYS have their bottom pixel row rest cleanly on `baselineY - 1`.
                // Only true descenders ('g', 'j', 'p', 'q', 'y') extend below the baseline.
                bool hasDescender = (ch == 'g' || ch == 'j' || ch == 'p' || ch == 'q' || ch == 'y');
                int descenderDepth = hasDescender ? ((info.minY < 0) ? -info.minY : 3) : 0;
                int bottomY = baselineY - 1 + descenderDepth;

                if (glyphW > 0 && glyphH > 0)
                {
                    for (int gy = 0; gy < glyphH; gy++)
                    {
                        float normY = (gy + 0.5f) / glyphH;
                        // Bottom row (gy == glyphH - 1) lands exactly on bottomY (baselineY - 1 for non-descenders)
                        int py = bottomY - (glyphH - 1 - gy);
                        if (!hasDescender && py >= baselineY)
                            continue; // Hard safety: strictly forbid any non-descender pixel from extending below the baseline

                        for (int gx = 0; gx < glyphW; gx++)
                        {
                            float normX = (gx + 0.5f) / glyphW;
                            // Bilinearly interpolate across all 4 CharacterInfo UV corners so wide glyphs
                            // packed with 90-degree rotation in Unity's font atlas ('m', 'w') render upright!
                            Vector2 uvTop = Vector2.Lerp(info.uvTopLeft, info.uvTopRight, normX);
                            Vector2 uvBot = Vector2.Lerp(info.uvBottomLeft, info.uvBottomRight, normX);
                            Vector2 uv = Vector2.Lerp(uvTop, uvBot, normY);
                            int px = curX + info.minX + gx;

                            Color col = chicagoFontTextureCPU.GetPixelBilinear(uv.x, uv.y);
                            float coverage = Mathf.Max(col.a, col.r);
                            if (coverage > 0.42f)
                            {
                                SetPixelFB(px, py, color);
                            }
                        }
                    }
                }
                curX += info.advance;
            }
            return;
        }

        // Clean unscaled 1:1 fallback (no pixel-doubling distortion)
        int curXFallback = x;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (!CHICAGO_FONT.TryGetValue(ch, out ChicagoGlyph g))
                CHICAGO_FONT.TryGetValue(char.ToUpperInvariant(ch), out g);

            if (g.rows != null)
            {
                for (int ry = 0; ry < g.rows.Length; ry++)
                {
                    string rowStr = g.rows[ry];
                    for (int rx = 0; rx < g.width && rx < rowStr.Length; rx++)
                    {
                        if (rowStr[rx] == '#')
                        {
                            SetPixelFB(curXFallback + rx, y + ry, color);
                        }
                    }
                }
                curXFallback += g.width + 2;
            }
            else
            {
                curXFallback += 6;
            }
        }
    }

    void DrawMacRoundRectButtonFB(int x0, int y0, int w, int h, string label, bool inverted)
    {
        byte fillCol = (byte)(inverted ? 1 : 0);
        byte textCol = (byte)(inverted ? 0 : 1);
        int r = 5;

        for (int py = y0; py < y0 + h; py++)
        {
            int cy = Mathf.Clamp(py, y0 + r, y0 + h - 1 - r);
            for (int px = x0; px < x0 + w; px++)
            {
                int cx = Mathf.Clamp(px, x0 + r, x0 + w - 1 - r);
                int dx = px - cx;
                int dy = py - cy;
                int distSq = dx * dx + dy * dy;

                if (distSq > 29) continue; // Outside rounded corner

                bool isBorder = (distSq >= 15) ||
                                (px <= x0 + 1) || (px >= x0 + w - 2) ||
                                (py <= y0 + 1) || (py >= y0 + h - 2);

                SetPixelFB(px, py, isBorder ? (byte)1 : fillCol);
            }
        }

        int textW = MeasureChicagoText(label);
        int tx = x0 + (w - textW) / 2;
        int ty = y0 + (h - 14) / 2;
        DrawChicagoTextFB(tx, ty, label, textCol);
    }

    void DrawRadioButtonPrimitiveFB(int centerX, int centerY, bool selected, bool hovered)
    {
        // Authentic Macintosh radio button drawn with mathematical geometric primitives:
        // - Crisp outer circle border
        // - Clear white interior
        // - Filled circular black center dot when selected
        // - Subtle hover target indicator when pointed at by VR ray
        const int radius = 7;
        for (int dy = -radius - 1; dy <= radius + 1; dy++)
        {
            for (int dx = -radius - 1; dx <= radius + 1; dx++)
            {
                int distSq = dx * dx + dy * dy;
                if (distSq > 50) continue; // Outside circular bounding region

                int px = centerX + dx;
                int py = centerY + dy;

                if (distSq >= 32)
                {
                    // Clean circular black perimeter outline
                    SetPixelFB(px, py, 1);
                }
                else if (selected && distSq <= 9)
                {
                    // Solid black center dot (diameter 5-6px)
                    SetPixelFB(px, py, 1);
                }
                else if (hovered && !selected && distSq <= 4)
                {
                    // Subtle hover focus dot
                    SetPixelFB(px, py, 1);
                }
                else
                {
                    // Clear white interior ring
                    SetPixelFB(px, py, 0);
                }
            }
        }
    }

    // Classic Macintosh (1984) scroll-bar arrow, pointing up: 15 x 12 px outline.
    private static readonly string[] SCROLL_ARROW_UP_15X12 = new string[]
    {
        ".......#.......",
        "......#.#......",
        ".....#...#.....",
        "....#.....#....",
        "...#.......#...",
        "..#.........#..",
        ".#...........#.",
        "#####.....#####",
        "....#.....#....",
        "....#.....#....",
        "....#.....#....",
        "....#######....",
    };

    void GetLevelStepperArrowBox(int which, out int x0, out int y0, out int size)
    {
        size = 24;
        int barTop = fbHeight - BOT_BAR_HEIGHT;
        y0 = barTop + (BOT_BAR_HEIGHT - size) / 2;
        const int firstBoxX = 58;
        const int numberFieldW = 30;
        x0 = (which == 0) ? firstBoxX : firstBoxX + size + numberFieldW;
    }

    // A scroll-bar arrow box: 1px frame, hollow arrow; filled (highlighted) while pointed at. When it can't move
    // further the box is left empty, the way an inactive 1984 Mac scroll bar shows no arrows.
    void DrawScrollArrowBoxFB(int x0, int y0, int size, bool pointsRight, bool highlighted, bool enabled)
    {
        FillRectFB(x0, y0, size, size, 0);
        FillRectFB(x0, y0, size, 1, 1);
        FillRectFB(x0, y0 + size - 1, size, 1, 1);
        FillRectFB(x0, y0, 1, size, 1);
        FillRectFB(x0 + size - 1, y0, 1, size, 1);
        if (!enabled) return;

        int rows = SCROLL_ARROW_UP_15X12.Length;      // 12: becomes the arrow's width
        int cols = SCROLL_ARROW_UP_15X12[0].Length;   // 15: becomes the arrow's height
        int ax = x0 + (size - rows) / 2;
        int ay = y0 + (size - cols) / 2;
        for (int i = 0; i < rows; i++)
        {
            string row = SCROLL_ARROW_UP_15X12[i];
            int first = row.IndexOf('#');
            int last = row.LastIndexOf('#');
            for (int j = 0; j < cols; j++)
            {
                bool outline = row[j] == '#';
                bool inside = j >= first && j <= last;
                bool on = highlighted ? inside : outline;
                if (!on) continue;
                int px = pointsRight ? ax + (rows - 1 - i) : ax + i;
                SetPixelFB(px, ay + j, 1);
            }
        }
    }

    static string FormatTimeMMSS(float sec)
    {
        if (sec <= 0.01f) return "--:--";
        int totalSec = Mathf.Clamp(Mathf.FloorToInt(sec), 0, 5999);
        int mins = totalSec / 60;
        int secs = totalSec % 60;
        return string.Format("{0:00}:{1:00}", mins, secs);
    }

    private static readonly string[] TROPHY_ICON_14X14 = new string[]
    {
        "              ",
        "  ##########  ",
        "##############",
        "# ########## #",
        "#  ########  #",
        "## ######## ##",
        "   ########   ",
        "    ######    ",
        "      ##      ",
        "      ##      ",
        "      ##      ",
        "    ######    ",
        "  ##########  ",
        "              "
    };

    void DrawTopStatsBar2D()
    {
        // Classic 1984 Mac Window Header / Status Bar (36px tall) with crisp 2px border
        FillRectFB(0, 0, fbWidth, TOP_BAR_HEIGHT, 0);
        FillRectFB(0, 0, fbWidth, 2, 1);
        FillRectFB(0, TOP_BAR_HEIGHT - 2, fbWidth, 2, 1);
        FillRectFB(0, 0, 2, TOP_BAR_HEIGHT, 1);
        FillRectFB(fbWidth - 2, 0, 2, TOP_BAR_HEIGHT, 1);

        int statsLvl = pendingCustom ? CustomStatsIndex : Mathf.Clamp(pendingSkillLevel, 0, LastLevelIndex);
        int solves = levelSolveCounts[statsLvl];
        float best = levelBestTimes[statsLvl];
        string lvName = pendingCustom ? string.Format("Custom {0}x{1}", customSettings.rows, customSettings.cols) : "Lv." + (statsLvl + 1);

        string solvedPrefix = solutionUsedThisMaze ? "Solved (w/ Sol)" : "Solved!";
        string introNote = GetActiveLevelIntroNote();
        string statusText = mazeSolvedState
            ? string.Format("{0}  Time: {1}   Solves: {2}   Best: {3}", solvedPrefix, FormatTimeMMSS(currentMazeElapsedSeconds), solves, FormatTimeMMSS(best))
            : (introNote != null && !pendingCustom && statsLvl == skillLevel)
                ? introNote
                : string.Format("Time: {0}    {1} Solves: {2}    Best: {3}", FormatTimeMMSS(currentMazeElapsedSeconds), lvName, solves, FormatTimeMMSS(best));

        int textW = MeasureChicagoText(statusText);
        int startX = Mathf.Max(8, (fbWidth - 90 - textW) / 2);
        int startY = (TOP_BAR_HEIGHT - 14) / 2;

        if (mazeSolvedState)
        {
            FillRectFB(2, 2, fbWidth - 4, TOP_BAR_HEIGHT - 4, 1);
            DrawChicagoTextFB(startX, startY, statusText, 0);
        }
        else
        {
            DrawChicagoTextFB(startX, startY, statusText, 1);
        }

        // Top-right 1-bit Trophy Icon Button
        GetWristButtonRect(6, out int tx, out int ty, out int tw, out int th);
        bool trophyInvert = (hoveredWristButtonIndex == 6) || showingStatsPage;
        byte fg = (byte)(mazeSolvedState ? (trophyInvert ? 1 : 0) : (trophyInvert ? 0 : 1));
        byte bg = (byte)(fg == 1 ? 0 : 1);
        FillRectFB(tx, ty, tw, th, fg);
        FillRectFB(tx + 2, ty + 2, tw - 4, th - 4, bg);
        int ix = tx + (tw - 14) / 2;
        int iy = ty + (th - 14) / 2;
        for (int r = 0; r < 14; r++)
        {
            string row = TROPHY_ICON_14X14[r];
            for (int c = 0; c < 14; c++)
            {
                if (row[c] == '#') SetPixelFB(ix + c, iy + r, fg);
            }
        }

        // Globe icon button (Space page)
        GetWristButtonRect(SPACE_BTN_OPEN, out int gx, out int gy, out int gw, out int gh);
        bool globeInvert = (hoveredWristButtonIndex == SPACE_BTN_OPEN) || showingSpacePage;
        byte gfg = (byte)(mazeSolvedState ? (globeInvert ? 1 : 0) : (globeInvert ? 0 : 1));
        byte gbg = (byte)(gfg == 1 ? 0 : 1);
        FillRectFB(gx, gy, gw, gh, gfg);
        FillRectFB(gx + 2, gy + 2, gw - 4, gh - 4, gbg);
        int gix = gx + (gw - 14) / 2;
        int giy = gy + (gh - 14) / 2;
        for (int r = 0; r < 14; r++)
        {
            string row = GLOBE_ICON_14X14[r];
            for (int c = 0; c < 14; c++)
            {
                if (row[c] == '#') SetPixelFB(gix + c, giy + r, gfg);
            }
        }

        // Arch icon button (Walls page)
        GetWristButtonRect(ARCH_BTN_OPEN, out int ax, out int ay, out int aw, out int ah);
        bool archInvert = (hoveredWristButtonIndex == ARCH_BTN_OPEN) || showingArchitecturePage;
        byte afg = (byte)(mazeSolvedState ? (archInvert ? 1 : 0) : (archInvert ? 0 : 1));
        byte abg = (byte)(afg == 1 ? 0 : 1);
        FillRectFB(ax, ay, aw, ah, afg);
        FillRectFB(ax + 2, ay + 2, aw - 4, ah - 4, abg);
        int aix = ax + (aw - 14) / 2;
        int aiy = ay + (ah - 14) / 2;
        for (int r = 0; r < 14; r++)
        {
            string row = ARCH_ICON_14X14[r];
            for (int c = 0; c < 14; c++)
            {
                if (row[c] == '#') SetPixelFB(aix + c, aiy + r, afg);
            }
        }
    }

    void DrawBottomButtonsBar2D()
    {
        int barY = fbHeight - BOT_BAR_HEIGHT;
        FillRectFB(0, barY, fbWidth, BOT_BAR_HEIGHT, 0);
        FillRectFB(0, barY, fbWidth, 2, 1);
        FillRectFB(0, fbHeight - 2, fbWidth, 2, 1);
        FillRectFB(0, barY, 2, BOT_BAR_HEIGHT, 1);
        FillRectFB(fbWidth - 2, barY, 2, BOT_BAR_HEIGHT, 1);

        int textY = barY + (BOT_BAR_HEIGHT - 14) / 2;

        // 1. "Level [<] 7 [>]" stepper on the left, built from 1984 scroll-bar arrow boxes
        DrawChicagoTextFB(12, textY, "Level", 1);
        for (int b = 0; b < 2; b++)
        {
            GetLevelStepperArrowBox(b, out int bx, out int by, out int bs);
            bool enabled = pendingCustom || ((b == 0) ? pendingSkillLevel > 0 : pendingSkillLevel < LastLevelIndex);
            bool hovered = enabled && hoveredWristButtonIndex == b;
            DrawScrollArrowBoxFB(bx, by, bs, b == 1, hovered, enabled);
        }
        GetLevelStepperArrowBox(0, out int lbx, out int lby, out int lbs);
        GetLevelStepperArrowBox(1, out int rbx, out int rby, out int rbs);
        string lvlStr = pendingCustom ? "C" : (pendingSkillLevel + 1).ToString();
        int fieldX = lbx + lbs;
        int fieldW = rbx - fieldX;
        DrawChicagoTextFB(fieldX + (fieldW - MeasureChicagoText(lvlStr)) / 2, textY, lvlStr, 1);
        bool pickedNotBuilt = pendingCustom ? !customMazeActive : (customMazeActive || pendingSkillLevel != skillLevel);
        if (pickedNotBuilt)
        {
            // Picked but not built yet: underline the number, like a pending selection
            int uw = MeasureChicagoText(lvlStr);
            FillRectFB(fieldX + (fieldW - uw) / 2, textY + 15, uw, 1, 1);
        }

        // 2. "Custom..." opens the custom maze page
        GetWristButtonRect(2, out int cusX, out int cusY, out int cusW, out int cusH);
        DrawMacRoundRectButtonFB(cusX, cusY, cusW, cusH, "Custom...", hoveredWristButtonIndex == 2 || showingCustomPage);

        // 3. "New Game" / "Next Level" and "Solution" / "Replay" Macintosh Rounded-Rectangle Buttons on Right
        GetWristButtonRect(4, out int newX, out int newY, out int newW, out int newH);
        bool newInvert = (hoveredWristButtonIndex == 4);
        DrawMacRoundRectButtonFB(newX, newY, newW, newH, IsNextLevelOffered() ? "Next Level" : "New Game", newInvert);

        GetWristButtonRect(5, out int solX, out int solY, out int solW, out int solH);
        bool solInvert = (hoveredWristButtonIndex == 5) || (isShowingSolution && !mazeSolvedState);
        string solLabel = mazeSolvedState ? "Replay" : (isShowingSolution ? "Hide Sol" : "Solution");
        DrawMacRoundRectButtonFB(solX, solY, solW, solH, solLabel, solInvert);
    }

    private Dictionary<(int r, int c, int layer), List<(int x, int y, int w, int h)>> solutionDotsByCellLayer =
        new Dictionary<(int r, int c, int layer), List<(int x, int y, int w, int h)>>();

    void BuildSolutionDotsMap()
    {
        solutionDotsByCellLayer.Clear();
        if (!isShowingSolution || activeSolutionNodes == null || activeSolutionNodes.Count < 2)
            return;

        for (int i = 0; i < activeSolutionNodes.Count - 1; i++)
        {
            var a = activeSolutionNodes[i];
            var b = activeSolutionNodes[i + 1];

            int dir = -1;
            if (b.c == a.c - 1) dir = AmazingMazeData.DIR_LEFT;
            else if (b.r == a.r + 1) dir = AmazingMazeData.DIR_DOWN;
            else if (b.c == a.c + 1) dir = AmazingMazeData.DIR_RIGHT;
            else if (b.r == a.r - 1) dir = AmazingMazeData.DIR_UP;

            int outLayer = a.layer;
            int inLayer = b.layer;
            if (dir != -1)
            {
                var stepInfo = MazeData.CanMove(a.r, a.c, a.layer, dir);
                if (stepInfo.HasValue)
                {
                    int otherBase = (AmazingMazeData.BaseLayerOfPlane(a.layer) == AmazingMazeData.LAYER_WIDE_BASE)
                        ? AmazingMazeData.LAYER_NARROW_BASE
                        : AmazingMazeData.LAYER_WIDE_BASE;
                    outLayer = MazeData.MemberOf(dir, a.r, a.c, a.layer) ? a.layer : otherBase;
                    inLayer = stepInfo.Value.entryLayer;
                }
            }

            int ax = mazeOffsetX + (a.c - 1) * TILE_STRIDE + 7;
            int ay = mazeOffsetY + (a.r - 1) * TILE_STRIDE + 7;
            int bx = mazeOffsetX + (b.c - 1) * TILE_STRIDE + 7;
            int by = mazeOffsetY + (b.r - 1) * TILE_STRIDE + 7;
            bool isHorizontal = (by == ay);
            bool isCornerStart = (i > 0) && ((activeSolutionNodes[i - 1].r == a.r) != (a.r == b.r));

            int steps = Mathf.Max(Mathf.Abs(bx - ax), Mathf.Abs(by - ay));
            for (int s = 0; s <= steps; s++)
            {
                bool firstHalf = s < steps / 2;
                int segLayer = firstHalf ? outLayer : inLayer;
                bool isWide = (segLayer == AmazingMazeData.LAYER_WIDE_BASE || segLayer == AmazingMazeData.LAYER_WIDE_BRIDGE);

                if (isWide)
                {
                    if ((s & 2) != 0) continue;
                }
                else
                {
                    if ((s & 1) != 0) continue;
                }

                int px = (steps == 0) ? ax : (ax + (bx - ax) * s / steps);
                int py = (steps == 0) ? ay : (ay + (by - ay) * s / steps);
                int dw = (isWide || (s == 0 && isCornerStart) || !isHorizontal) ? 2 : 1;
                int dh = (isWide || (s == 0 && isCornerStart) || isHorizontal) ? 2 : 1;

                var key = firstHalf ? (a.r, a.c, outLayer) : (b.r, b.c, inLayer);
                if (!solutionDotsByCellLayer.TryGetValue(key, out var list))
                {
                    list = new List<(int x, int y, int w, int h)>();
                    solutionDotsByCellLayer[key] = list;
                }
                list.Add((px, py, dw, dh));
            }
        }
    }

    void DrawSolutionDotsForCellLayer(int r, int c, int layer)
    {
        if (!isShowingSolution || solutionDotsByCellLayer.Count == 0) return;
        if (solutionDotsByCellLayer.TryGetValue((r, c, layer), out var list))
        {
            for (int i = 0; i < list.Count; i++)
            {
                var d = list[i];
                FillRectFB(d.x, d.y, d.w, d.h, 1);
            }
        }
    }

    void DrawVictoryPenguinOverlay2D()
    {
        if (!mazeSolvedState || !showVictoryPenguin) return;

        int spriteH = PENGUIN_SPRITE_87X112.Length;
        int spriteW = PENGUIN_SPRITE_87X112[0].Length;
        int scale = 2;
        int drawW = spriteW * scale;
        int drawH = spriteH * scale;

        int mazeAreaH = fbHeight - TOP_BAR_HEIGHT - BOT_BAR_HEIGHT;
        int startX = (fbWidth - drawW) / 2;
        int startY = TOP_BAR_HEIGHT + (mazeAreaH - drawH) / 2;

        for (int sy = 0; sy < spriteH; sy++)
        {
            string row = PENGUIN_SPRITE_87X112[sy];
            for (int sx = 0; sx < row.Length; sx++)
            {
                char ch = row[sx];
                if (ch == ' ') continue; // Transparent outside rounded card & speech bubble
                byte col = (byte)(ch == '#' ? 1 : 0);
                FillRectFB(startX + sx * scale, startY + sy * scale, scale, scale, col);
            }
        }
    }

    void DrawStatsModalOverlay2D()
    {
        if (!showingStatsPage) return;

        GetStatsModalRect(out int mx, out int my, out int mw, out int mh);

        // Drop shadow + white interior + 2px black border
        FillRectFB(mx + 4, my + 4, mw, mh, 1);
        FillRectFB(mx, my, mw, mh, 0);
        FillRectFB(mx, my, mw, 2, 1);
        FillRectFB(mx, my + mh - 2, mw, 2, 1);
        FillRectFB(mx, my, 2, mh, 1);
        FillRectFB(mx + mw - 2, my, 2, mh, 1);

        // Classic 1984 Mac pinstripe title bar
        int titleH = 24;
        for (int y = my + 3; y < my + titleH - 2; y += 2)
            FillRectFB(mx + 4, y, mw - 8, 1, 1);
        FillRectFB(mx, my + titleH, mw, 2, 1);

        string title = "Statistics";
        int titleW = MeasureChicagoText(title);
        int titleX = mx + (mw - titleW) / 2;
        FillRectFB(titleX - 8, my + 3, titleW + 16, titleH - 4, 0);
        DrawChicagoTextFB(titleX, my + (titleH - 14) / 2, title, 1);

        // All 24 levels in two side-by-side tables of 12 rows; the picked level's row is highlighted (inverted).
        int levelCount = AmazingMazeData.LevelCount;
        int rowsPerCol = (levelCount + 1) / 2;
        const int rowH = 17;
        int gutter = 14;
        int colW = (mw - 24 - gutter) / 2;
        int headerY = my + titleH + 8;
        int activeLvl = pendingCustom ? -1 : Mathf.Clamp(pendingSkillLevel, 0, LastLevelIndex);

        int totalSolves = 0;
        float totalTime = 0f;
        int totalTimed = 0;
        float overallBest = 0f;

        for (int half = 0; half < 2; half++)
        {
            int cx = mx + 12 + half * (colW + gutter);
            int lvRight = cx + 24;
            int solvesRight = cx + 82;
            int bestRight = cx + 140;
            int avgRight = cx + colW - 4;
            DrawChicagoTextFB(lvRight - MeasureChicagoText("Lv"), headerY, "Lv", 1);
            DrawChicagoTextFB(solvesRight - MeasureChicagoText("Solves"), headerY, "Solves", 1);
            DrawChicagoTextFB(bestRight - MeasureChicagoText("Best"), headerY, "Best", 1);
            DrawChicagoTextFB(avgRight - MeasureChicagoText("Avg"), headerY, "Avg", 1);
            FillRectFB(cx, headerY + 16, colW, 2, 1);

            for (int k = 0; k < rowsPerCol; k++)
            {
                int i = half * rowsPerCol + k;
                if (i >= levelCount) break;
                int ry = headerY + 21 + k * rowH;
                byte ink = 1;
                if (i == activeLvl)
                {
                    FillRectFB(cx, ry - 1, colW, rowH - 1, 1);
                    ink = 0;
                }
                string lStr = (i + 1).ToString();
                string sStr = levelSolveCounts[i].ToString();
                string bStr = FormatTimeMMSS(levelBestTimes[i]);
                string aStr = FormatTimeMMSS(GetLevelAverageTime(i));
                DrawChicagoTextFB(lvRight - MeasureChicagoText(lStr), ry, lStr, ink);
                DrawChicagoTextFB(solvesRight - MeasureChicagoText(sStr), ry, sStr, ink);
                DrawChicagoTextFB(bestRight - MeasureChicagoText(bStr), ry, bStr, ink);
                DrawChicagoTextFB(avgRight - MeasureChicagoText(aStr), ry, aStr, ink);
            }
        }
        if (levelCount > 1)
        {
            int divX = mx + 12 + colW + gutter / 2;
            FillRectFB(divX, headerY, 1, 21 + rowsPerCol * rowH - 4, 1);
        }

        for (int i = 0; i < levelCount; i++)
        {
            int solves = levelSolveCounts[i];
            float best = levelBestTimes[i];
            totalSolves += solves;
            if (levelTimedSolves[i] > 0 && levelTotalTimes[i] > 0f)
            {
                totalTimed += levelTimedSolves[i];
                totalTime += levelTotalTimes[i];
            }
            else if (solves == 1 && best > 0f)
            {
                totalTimed += 1;
                totalTime += best;
            }
            if (best > 0f && (overallBest <= 0f || best < overallBest))
                overallBest = best;
        }

        int totalY = headerY + 21 + rowsPerCol * rowH + 6;
        FillRectFB(mx + 12, totalY - 5, mw - 24, 2, 1);
        float overallAvg = (totalTimed > 0) ? (totalTime / totalTimed) : 0f;
        string pickedName = pendingCustom
            ? string.Format("Custom maze {0} x {1}", customSettings.rows, customSettings.cols)
            : "Lv." + (activeLvl + 1) + " " + AmazingMazeData.SKILL_CONFIGS[activeLvl].label;
        string totalsText = string.Format("All levels: {0} solves   Best {1}   Avg {2}", totalSolves, FormatTimeMMSS(overallBest), FormatTimeMMSS(overallAvg));
        int ci = CustomStatsIndex;
        string customText = string.Format("Custom: {0} solves   Best {1}   Avg {2}", levelSolveCounts[ci], FormatTimeMMSS(levelBestTimes[ci]), FormatTimeMMSS(GetLevelAverageTime(ci)));
        DrawChicagoTextFB(mx + 14, totalY, totalsText, 1);
        if (pendingCustom)
        {
            // The picked "row" is the custom line, inverted like a picked level
            FillRectFB(mx + 12, totalY + 15, mw - 24, 16, 1);
            DrawChicagoTextFB(mx + 14, totalY + 16, customText, 0);
        }
        else
        {
            DrawChicagoTextFB(mx + 14, totalY + 16, customText, 1);
        }
        DrawChicagoTextFB(mx + 14, totalY + 32, pickedName, 1);

        // Footer Buttons
        GetWristButtonRect(8, out int b8x, out int b8y, out int b8w, out int b8h);
        GetWristButtonRect(9, out int b9x, out int b9y, out int b9w, out int b9h);
        if (confirmingStatsReset)
        {
            DrawChicagoTextFB(mx + 14, b8y + (b8h - 14) / 2, "Clear all stats?", 1);
            DrawMacRoundRectButtonFB(b9x, b9y, b9w, b9h, "Cancel", hoveredWristButtonIndex == 9);
            DrawMacRoundRectButtonFB(b8x, b8y, b8w, b8h, "Reset", true);
        }
        else
        {
            DrawMacRoundRectButtonFB(b8x, b8y, b8w, b8h, "Reset Stats", hoveredWristButtonIndex == 8);
            DrawMacRoundRectButtonFB(b9x, b9y, b9w, b9h, "Close", hoveredWristButtonIndex == 9);
        }
    }

    /* ============================================================================
     * CUSTOM MAZE PAGE (wrist map): Rows / Columns steppers, then one row of radio
     * choices per feature, Cancel / Create. Ported from the 2D game's Custom... dialog.
     * ============================================================================ */
    // One row per AmazingMazeData.CustomSettings.ChoiceKeys entry, in the same order.
    private static readonly string[] CUSTOM_CHOICE_LABELS =
        { "Twists", "Route", "Loops", "Crossroads", "Covered tunnels", "Strange tunnels", "Upper walkways", "Ramps", "Upper tunnels" };
    private static readonly string[][] CUSTOM_CHOICE_OPTIONS =
    {
        new[] { "Low", "Medium", "High" },
        new[] { "Short", "Normal", "Long" },
        new[] { "None", "Few", "Many" },
        new[] { "Off", "Few", "Many" },
        new[] { "Off", "Few", "Many" },
        new[] { "Off", "Few", "Some", "Many" },
        new[] { "Off", "Some", "Lots", "Mostly" },
        new[] { "Few", "Some", "Many" },
        new[] { "Off", "On" },
    };
    private const int CUSTOM_ROW_H = 22;
    private const int CUSTOM_ARROW_SIZE = 20;
    private const int CUSTOM_BTN_SIZE_FIRST = 14;   // 14..17 = Rows -, Rows +, Columns -, Columns +
    private const int CUSTOM_BTN_CHOICE_FIRST = 40; // 40 + row * 4 + option

    // Ramps and Upper tunnels only mean something with upper walkways on
    bool CustomChoiceEnabled(int row) => row < 7 || customDraft.upper > 0;

    void GetCustomModalRect(out int x0, out int y0, out int w, out int h)
    {
        w = Mathf.Min(468, fbWidth - 12);
        h = Mathf.Min(336, fbHeight - 16);
        x0 = (fbWidth - w) / 2;
        y0 = (fbHeight - h) / 2;
    }

    // which: 0 = Rows down, 1 = Rows up, 2 = Columns down, 3 = Columns up
    void GetCustomSizeArrowBox(int which, out int x0, out int y0, out int size, out int valueFieldX, out int valueFieldW)
    {
        GetCustomModalRect(out int mx, out int my, out int mw, out int mh);
        size = CUSTOM_ARROW_SIZE;
        y0 = my + 24 + 10;
        string label = which < 2 ? "Rows" : "Columns";
        int labelX = which < 2 ? mx + 14 : mx + mw / 2;
        int firstBox = labelX + MeasureChicagoText(label) + 8;
        valueFieldW = 30;
        valueFieldX = firstBox + size;
        x0 = ((which & 1) == 0) ? firstBox : firstBox + size + valueFieldW;
    }

    void GetCustomChoiceLayout(out int labelX, out int optX0, out int pitch, out int rowY0)
    {
        GetCustomModalRect(out int mx, out int my, out int mw, out int mh);
        int labelW = 0;
        foreach (string l in CUSTOM_CHOICE_LABELS) labelW = Mathf.Max(labelW, MeasureChicagoText(l));
        labelX = mx + 14;
        optX0 = labelX + labelW + 12;
        pitch = Mathf.Max(40, (mx + mw - 10 - optX0) / 4);
        rowY0 = my + 24 + 10 + CUSTOM_ARROW_SIZE + 12;
    }

    void OpenCustomPage()
    {
        customDraft = customSettings;
        showingStatsPage = false;
        confirmingStatsReset = false;
        showingCustomPage = true;
        PlayClickBlipSound();
        RenderEntireMaze2D();
    }

    int HitTestCustomPage(int fbX, int fbY)
    {
        for (int i = 12; i <= 13; i++)
        {
            GetWristButtonRect(i, out int bx, out int by, out int bw, out int bh);
            if (fbX >= bx && fbX < bx + bw && fbY >= by && fbY < by + bh) return i;
        }
        for (int a = 0; a < 4; a++)
        {
            GetCustomSizeArrowBox(a, out int ax, out int ay, out int asz, out _, out _);
            if (fbX >= ax - 2 && fbX < ax + asz + 2 && fbY >= ay - 2 && fbY < ay + asz + 2) return CUSTOM_BTN_SIZE_FIRST + a;
        }
        GetCustomChoiceLayout(out _, out int optX0, out int pitch, out int rowY0);
        if (fbX >= optX0 && fbY >= rowY0)
        {
            int row = (fbY - rowY0) / CUSTOM_ROW_H;
            int opt = (fbX - optX0) / pitch;
            if (row < CUSTOM_CHOICE_OPTIONS.Length && opt < CUSTOM_CHOICE_OPTIONS[row].Length && CustomChoiceEnabled(row))
                return CUSTOM_BTN_CHOICE_FIRST + row * 4 + opt;
        }
        return -1;
    }

    void ExecuteCustomPageAction(int btnIndex)
    {
        if (btnIndex == 13)
        {
            // Create: builds the maze (BuildCustomMaze plays the click)
            showingCustomPage = false;
            BuildCustomMaze(customDraft);
            return;
        }
        if (btnIndex == 12)
        {
            showingCustomPage = false;
        }
        else if (btnIndex >= CUSTOM_BTN_SIZE_FIRST && btnIndex < CUSTOM_BTN_SIZE_FIRST + 4)
        {
            int a = btnIndex - CUSTOM_BTN_SIZE_FIRST;
            int delta = (a & 1) == 0 ? -1 : +1;
            if (a < 2) customDraft.rows = Mathf.Clamp(customDraft.rows + delta, AmazingMazeData.CUSTOM_MIN_SIZE, AmazingMazeData.CUSTOM_MAX_ROWS);
            else customDraft.cols = Mathf.Clamp(customDraft.cols + delta, AmazingMazeData.CUSTOM_MIN_SIZE, AmazingMazeData.CUSTOM_MAX_COLS);
        }
        else if (btnIndex >= CUSTOM_BTN_CHOICE_FIRST)
        {
            int row = (btnIndex - CUSTOM_BTN_CHOICE_FIRST) / 4;
            int opt = (btnIndex - CUSTOM_BTN_CHOICE_FIRST) % 4;
            if (row < CUSTOM_CHOICE_OPTIONS.Length && opt < CUSTOM_CHOICE_OPTIONS[row].Length && CustomChoiceEnabled(row))
                customDraft.SetChoice(row, opt);
        }
        else
        {
            return;
        }
        PlayClickBlipSound();
        RenderEntireMaze2D();
    }

    /* ============================================================================
     * SPACE PAGE (wrist map): curved-space view settings, applied live.
     * Opened by the globe button in the top bar. Choices are remembered (PlayerPrefs).
     * ============================================================================ */
    private const int SPACE_BTN_OPEN = 18;
    private const int SPACE_BTN_DONE = 19;
    private const int SPACE_BTN_CHOICE_FIRST = 100; // 100 + row * 8 + option
    private const int SPACE_ROW_H = 26;
    private static readonly string[] SPACE_LABELS = { "Shape", "Curve", "Bend", "Axis" };
    private static readonly string[][] SPACE_OPTIONS =
    {
        new[] { "Flat", "Cylinder", "Sphere", "Torus" },
        new[] { "Slight", "Gentle", "Medium", "Strong", "Wild" },
        new[] { "Up", "Down" },
        new[] { "Long side", "N-S", "E-W" },
    };
    // Degrees of the surface the maze's long side covers
    private static readonly float[] SPACE_COVERAGE_PRESETS = { 30f, 60f, 120f, 180f, 270f };

    private static readonly string[] GLOBE_ICON_14X14 = new string[]
    {
        "....######....",
        "..##..##..##..",
        ".#...#..#...#.",
        ".#..#....#..#.",
        "#...#....#...#",
        "#..#......#..#",
        "##############",
        "#..#......#..#",
        "#...#....#...#",
        ".#..#....#..#.",
        ".#...#..#...#.",
        "..##..##..##..",
        "....######....",
        "..............",
    };

    static int NearestPreset(float[] presets, float value)
    {
        int best = 0;
        for (int i = 1; i < presets.Length; i++)
            if (Mathf.Abs(presets[i] - value) < Mathf.Abs(presets[best] - value)) best = i;
        return best;
    }

    int GetSpaceChoice(int row)
    {
        switch (row)
        {
            case 0: return Mathf.Max(0, Array.IndexOf(A3DWorldCurve.CycleOrder, curvedSpaceMode));
            case 1: return NearestPreset(SPACE_COVERAGE_PRESETS, curvedSpaceCoverageDegrees);
            case 2: return curvedSpaceBendDown ? 1 : 0;
            default: return (int)curvedSpaceAxis;
        }
    }

    void SetSpaceChoice(int row, int opt)
    {
        switch (row)
        {
            case 0: curvedSpaceMode = A3DWorldCurve.CycleOrder[opt]; break;
            case 1: curvedSpaceCoverageDegrees = SPACE_COVERAGE_PRESETS[opt]; break;
            case 2: curvedSpaceBendDown = opt == 1; break;
            default: curvedSpaceAxis = (A3DWorldCurve.CurveAxis)opt; break;
        }
    }

    // Curve settings mean nothing while flat; the axis only applies to the cylinder and torus
    bool SpaceChoiceEnabled(int row)
    {
        if (row == 0) return true;
        if (curvedSpaceMode == A3DWorldCurve.CurveMode.Off) return false;
        if (row == 3) return curvedSpaceMode != A3DWorldCurve.CurveMode.Sphere;
        return true;
    }

    void GetSpaceModalRect(out int x0, out int y0, out int w, out int h)
    {
        w = Mathf.Min(468, fbWidth - 12);
        h = Mathf.Min(24 + 12 + SPACE_LABELS.Length * SPACE_ROW_H + 12 + 46, fbHeight - 16);
        x0 = (fbWidth - w) / 2;
        y0 = (fbHeight - h) / 2;
    }

    void GetSpaceRowLayout(int row, out int labelX, out int optX0, out int pitch, out int rowY)
    {
        GetSpaceModalRect(out int mx, out int my, out int mw, out int mh);
        int labelW = 0;
        foreach (string l in SPACE_LABELS) labelW = Mathf.Max(labelW, MeasureChicagoText(l));
        labelX = mx + 14;
        optX0 = labelX + labelW + 12;
        pitch = Mathf.Max(40, (mx + mw - 10 - optX0) / SPACE_OPTIONS[row].Length);
        rowY = my + 24 + 12 + row * SPACE_ROW_H;
    }

    void OpenSpacePage()
    {
        showingStatsPage = false;
        confirmingStatsReset = false;
        showingCustomPage = false;
        showingSpacePage = true;
        PlayClickBlipSound();
        RenderEntireMaze2D();
    }

    int HitTestSpacePage(int fbX, int fbY)
    {
        GetWristButtonRect(SPACE_BTN_DONE, out int dx, out int dy, out int dw, out int dh);
        if (fbX >= dx && fbX < dx + dw && fbY >= dy && fbY < dy + dh) return SPACE_BTN_DONE;

        for (int row = 0; row < SPACE_OPTIONS.Length; row++)
        {
            GetSpaceRowLayout(row, out _, out int optX0, out int pitch, out int ry);
            if (fbY < ry || fbY >= ry + SPACE_ROW_H || fbX < optX0) continue;
            int opt = (fbX - optX0) / pitch;
            if (opt < SPACE_OPTIONS[row].Length && SpaceChoiceEnabled(row))
                return SPACE_BTN_CHOICE_FIRST + row * 8 + opt;
            return -1;
        }

        GetSpaceModalRect(out int mx, out int my, out int mw, out int mh);
        if (fbX < mx || fbX >= mx + mw || fbY < my || fbY >= my + mh)
            return SPACE_BTN_DONE; // click outside closes
        return -1;
    }

    void ExecuteSpacePageAction(int btnIndex)
    {
        if (btnIndex == SPACE_BTN_DONE)
        {
            showingSpacePage = false;
        }
        else if (btnIndex >= SPACE_BTN_CHOICE_FIRST)
        {
            int row = (btnIndex - SPACE_BTN_CHOICE_FIRST) / 8;
            int opt = (btnIndex - SPACE_BTN_CHOICE_FIRST) % 8;
            if (row >= SPACE_OPTIONS.Length || opt >= SPACE_OPTIONS[row].Length || !SpaceChoiceEnabled(row)) return;
            if (GetSpaceChoice(row) == opt) return;
            SetSpaceChoice(row, opt);
            OnCurvedSpaceChanged();
        }
        else
        {
            return;
        }
        PlayClickBlipSound();
        RenderEntireMaze2D();
    }

    void DrawSpaceModalOverlay2D()
    {
        if (!showingSpacePage) return;

        GetSpaceModalRect(out int mx, out int my, out int mw, out int mh);

        // Drop shadow + white interior + 2px black border
        FillRectFB(mx + 4, my + 4, mw, mh, 1);
        FillRectFB(mx, my, mw, mh, 0);
        FillRectFB(mx, my, mw, 2, 1);
        FillRectFB(mx, my + mh - 2, mw, 2, 1);
        FillRectFB(mx, my, 2, mh, 1);
        FillRectFB(mx + mw - 2, my, 2, mh, 1);

        // Pinstripe title bar
        int titleH = 24;
        for (int y = my + 3; y < my + titleH - 2; y += 2)
            FillRectFB(mx + 4, y, mw - 8, 1, 1);
        FillRectFB(mx, my + titleH, mw, 2, 1);
        string title = "Space";
        int titleW = MeasureChicagoText(title);
        int titleX = mx + (mw - titleW) / 2;
        FillRectFB(titleX - 8, my + 3, titleW + 16, titleH - 4, 0);
        DrawChicagoTextFB(titleX, my + (titleH - 14) / 2, title, 1);

        for (int row = 0; row < SPACE_OPTIONS.Length; row++)
        {
            GetSpaceRowLayout(row, out int labelX, out int optX0, out int pitch, out int ry);
            int textY = ry + (SPACE_ROW_H - 14) / 2;
            bool enabled = SpaceChoiceEnabled(row);
            int picked = GetSpaceChoice(row);
            DrawChicagoTextFB(labelX, textY, SPACE_LABELS[row], 1);
            string[] opts = SPACE_OPTIONS[row];
            for (int o = 0; o < opts.Length; o++)
            {
                int ox = optX0 + o * pitch;
                bool hovered = enabled && hoveredWristButtonIndex == SPACE_BTN_CHOICE_FIRST + row * 8 + o;
                DrawRadioButtonPrimitiveFB(ox + 8, ry + SPACE_ROW_H / 2, o == picked, hovered);
                DrawChicagoTextFB(ox + 20, textY, opts[o], 1);
            }
            if (!enabled) GrayOutRectFB(labelX, ry, mx + mw - 10 - labelX, SPACE_ROW_H);
        }

        // Footer: Done (the default button)
        GetWristButtonRect(SPACE_BTN_DONE, out int kx, out int ky, out int kw, out int kh);
        FillRectFB(mx + 12, ky - 8, mw - 24, 1, 1);
        string info = "Only the view bends.";
        if (curvedSpaceMode != A3DWorldCurve.CurveMode.Off)
        {
            var sh = CurrentCurveShape();
            info = curvedSpaceMode == A3DWorldCurve.CurveMode.Torus
                ? $"Radius {Mathf.Abs(sh.radius):0} m, tube {Mathf.Abs(sh.tube):0} m"
                : $"Radius {Mathf.Abs(sh.radius):0} m";
        }
        DrawChicagoTextFB(mx + 14, ky + (kh - 14) / 2, info, 1);
        DrawMacRoundRectButtonFB(kx, ky, kw, kh, "Done", hoveredWristButtonIndex == SPACE_BTN_DONE);
        FillRectFB(kx - 3, ky - 3, kw + 6, 1, 1);
        FillRectFB(kx - 3, ky + kh + 2, kw + 6, 1, 1);
        FillRectFB(kx - 3, ky - 3, 1, kh + 6, 1);
        FillRectFB(kx + kw + 2, ky - 3, 1, kh + 6, 1);
    }

    /* ============================================================================
     * WALLS PAGE (wrist map): pick the wall architecture style while playing.
     * Opened by the arch button in the top bar (desktop: Tab cycles). The choice is
     * remembered (PlayerPrefs) and is a per-player view setting (not synced in multiplayer).
     * To add a style: add it to WallArchitectureStyle, then add a line to ARCH_STYLES / NAMES / NOTES.
     * ============================================================================ */
    private const int ARCH_BTN_OPEN = 20;
    private const int ARCH_BTN_DONE = 21;
    private const int ARCH_BTN_CHOICE_FIRST = 300; // 300 + style index
    private const int ARCH_ROW_H = 30;
    private static readonly WallArchitectureStyle[] ARCH_STYLES =
    {
        WallArchitectureStyle.FlatEdgedMac1Bit,
        WallArchitectureStyle.CycladicRounded,
    };
    private static readonly string[] ARCH_NAMES = { "Mac", "Cycladic" };
    private static readonly string[] ARCH_NOTES = { "Flat walls, crisp black edges", "Rounded whitewashed walls" };

    private static readonly string[] ARCH_ICON_14X14 = new string[]
    {
        "..............",
        "....######....",
        "..##......##..",
        ".#..........#.",
        ".#...####...#.",
        "#...#....#...#",
        "#..#......#..#",
        "#..#......#..#",
        "#..#......#..#",
        "#..#......#..#",
        "#..#......#..#",
        "#..#......#..#",
        "####......####",
        "..............",
    };

    void LoadArchitectureStyle()
    {
        int a = PlayerPrefs.GetInt(PREFS_PREFIX + "Architecture", -1);
        if (Enum.IsDefined(typeof(WallArchitectureStyle), a)) architectureStyle = (WallArchitectureStyle)a;
    }

    // Switches the wall style now (rebuilds the maze meshes; the maze itself and the player stay put) and remembers it.
    public void SetArchitectureStyle(WallArchitectureStyle style)
    {
        if (style == architectureStyle) return;
        architectureStyle = style;
        PlayerPrefs.SetInt(PREFS_PREFIX + "Architecture", (int)style);
        PlayerPrefs.Save();
        Debug.Log($"[Architecture] {style}");
        // While a maze is building, the Update check (architectureStyle != lastBuiltStyle) picks it up afterwards
        if (MazeData == null || isGeneratingMaze) return;
        RebuildMazeGeometryOnly();
        IgnoreStairFloorCollisionsForPlayer();
        UpdateNonEuclideanTunnelState();
        UpdateBreadcrumbsAnd2DMap();
    }

    void GetArchitectureModalRect(out int x0, out int y0, out int w, out int h)
    {
        w = Mathf.Min(468, fbWidth - 12);
        h = Mathf.Min(24 + 12 + ARCH_STYLES.Length * ARCH_ROW_H + 12 + 46, fbHeight - 16);
        x0 = (fbWidth - w) / 2;
        y0 = (fbHeight - h) / 2;
    }

    int GetArchitectureRowY(int i)
    {
        GetArchitectureModalRect(out int mx, out int my, out int mw, out int mh);
        return my + 24 + 12 + i * ARCH_ROW_H;
    }

    void OpenArchitecturePage()
    {
        showingStatsPage = false;
        confirmingStatsReset = false;
        showingCustomPage = false;
        showingSpacePage = false;
        showingArchitecturePage = true;
        PlayClickBlipSound();
        RenderEntireMaze2D();
    }

    int HitTestArchitecturePage(int fbX, int fbY)
    {
        GetWristButtonRect(ARCH_BTN_DONE, out int dx, out int dy, out int dw, out int dh);
        if (fbX >= dx && fbX < dx + dw && fbY >= dy && fbY < dy + dh) return ARCH_BTN_DONE;

        GetArchitectureModalRect(out int mx, out int my, out int mw, out int mh);
        if (fbX < mx || fbX >= mx + mw || fbY < my || fbY >= my + mh)
            return ARCH_BTN_DONE; // click outside closes

        for (int i = 0; i < ARCH_STYLES.Length; i++)
        {
            int ry = GetArchitectureRowY(i);
            if (fbY >= ry && fbY < ry + ARCH_ROW_H) return ARCH_BTN_CHOICE_FIRST + i; // whole row is the target
        }
        return -1;
    }

    void ExecuteArchitecturePageAction(int btnIndex)
    {
        if (btnIndex == ARCH_BTN_DONE)
        {
            showingArchitecturePage = false;
        }
        else if (btnIndex >= ARCH_BTN_CHOICE_FIRST && btnIndex < ARCH_BTN_CHOICE_FIRST + ARCH_STYLES.Length)
        {
            WallArchitectureStyle style = ARCH_STYLES[btnIndex - ARCH_BTN_CHOICE_FIRST];
            if (style == architectureStyle) return;
            PlayClickBlipSound();
            SetArchitectureStyle(style);
            RenderEntireMaze2D();
            return;
        }
        else
        {
            return;
        }
        PlayClickBlipSound();
        RenderEntireMaze2D();
    }

    void DrawArchitectureModalOverlay2D()
    {
        if (!showingArchitecturePage) return;

        GetArchitectureModalRect(out int mx, out int my, out int mw, out int mh);

        // Drop shadow + white interior + 2px black border
        FillRectFB(mx + 4, my + 4, mw, mh, 1);
        FillRectFB(mx, my, mw, mh, 0);
        FillRectFB(mx, my, mw, 2, 1);
        FillRectFB(mx, my + mh - 2, mw, 2, 1);
        FillRectFB(mx, my, 2, mh, 1);
        FillRectFB(mx + mw - 2, my, 2, mh, 1);

        // Pinstripe title bar
        int titleH = 24;
        for (int y = my + 3; y < my + titleH - 2; y += 2)
            FillRectFB(mx + 4, y, mw - 8, 1, 1);
        FillRectFB(mx, my + titleH, mw, 2, 1);
        string title = "Walls";
        int titleW = MeasureChicagoText(title);
        int titleX = mx + (mw - titleW) / 2;
        FillRectFB(titleX - 8, my + 3, titleW + 16, titleH - 4, 0);
        DrawChicagoTextFB(titleX, my + (titleH - 14) / 2, title, 1);

        int nameW = 0;
        foreach (string n in ARCH_NAMES) nameW = Mathf.Max(nameW, MeasureChicagoText(n));
        int labelX = mx + 14;
        int noteX = labelX + 20 + nameW + 16;
        for (int i = 0; i < ARCH_STYLES.Length; i++)
        {
            int ry = GetArchitectureRowY(i);
            int textY = ry + (ARCH_ROW_H - 14) / 2;
            bool hovered = hoveredWristButtonIndex == ARCH_BTN_CHOICE_FIRST + i;
            DrawRadioButtonPrimitiveFB(labelX + 8, ry + ARCH_ROW_H / 2, ARCH_STYLES[i] == architectureStyle, hovered);
            DrawChicagoTextFB(labelX + 20, textY, i < ARCH_NAMES.Length ? ARCH_NAMES[i] : ARCH_STYLES[i].ToString(), 1);
            if (i < ARCH_NOTES.Length) DrawChicagoTextFB(noteX, textY, ARCH_NOTES[i], 1);
        }

        // Footer: Done (the default button)
        GetWristButtonRect(ARCH_BTN_DONE, out int kx, out int ky, out int kw, out int kh);
        FillRectFB(mx + 12, ky - 8, mw - 24, 1, 1);
        DrawChicagoTextFB(mx + 14, ky + (kh - 14) / 2, "Same maze, new walls.", 1);
        DrawMacRoundRectButtonFB(kx, ky, kw, kh, "Done", hoveredWristButtonIndex == ARCH_BTN_DONE);
        FillRectFB(kx - 3, ky - 3, kw + 6, 1, 1);
        FillRectFB(kx - 3, ky + kh + 2, kw + 6, 1, 1);
        FillRectFB(kx - 3, ky - 3, 1, kh + 6, 1);
        FillRectFB(kx + kw + 2, ky - 3, 1, kh + 6, 1);
    }

    // 1984 Mac "disabled" look: knock out every other black pixel in a checkerboard.
    void GrayOutRectFB(int x0, int y0, int w, int h)
    {
        for (int y = Mathf.Max(0, y0); y < Mathf.Min(fbHeight, y0 + h); y++)
            for (int x = Mathf.Max(0, x0); x < Mathf.Min(fbWidth, x0 + w); x++)
                if (((x + y) & 1) == 0) fbPixels[y * fbWidth + x] = 0;
    }

    void DrawCustomModalOverlay2D()
    {
        if (!showingCustomPage) return;

        GetCustomModalRect(out int mx, out int my, out int mw, out int mh);

        // Drop shadow + white interior + 2px black border
        FillRectFB(mx + 4, my + 4, mw, mh, 1);
        FillRectFB(mx, my, mw, mh, 0);
        FillRectFB(mx, my, mw, 2, 1);
        FillRectFB(mx, my + mh - 2, mw, 2, 1);
        FillRectFB(mx, my, 2, mh, 1);
        FillRectFB(mx + mw - 2, my, 2, mh, 1);

        // Pinstripe title bar
        int titleH = 24;
        for (int y = my + 3; y < my + titleH - 2; y += 2)
            FillRectFB(mx + 4, y, mw - 8, 1, 1);
        FillRectFB(mx, my + titleH, mw, 2, 1);
        string title = "Custom Maze";
        int titleW = MeasureChicagoText(title);
        int titleX = mx + (mw - titleW) / 2;
        FillRectFB(titleX - 8, my + 3, titleW + 16, titleH - 4, 0);
        DrawChicagoTextFB(titleX, my + (titleH - 14) / 2, title, 1);

        // Rows [<] 13 [>]     Columns [<] 21 [>]
        for (int half = 0; half < 2; half++)
        {
            GetCustomSizeArrowBox(half * 2, out int bx, out int by, out int bs, out int fx, out int fw);
            int value = half == 0 ? customDraft.rows : customDraft.cols;
            int max = half == 0 ? AmazingMazeData.CUSTOM_MAX_ROWS : AmazingMazeData.CUSTOM_MAX_COLS;
            string label = half == 0 ? "Rows" : "Columns";
            int textY = by + (bs - 14) / 2;
            DrawChicagoTextFB(bx - 8 - MeasureChicagoText(label), textY, label, 1);
            for (int b = 0; b < 2; b++)
            {
                GetCustomSizeArrowBox(half * 2 + b, out int ax, out int ay, out int asz, out _, out _);
                bool enabled = b == 0 ? value > AmazingMazeData.CUSTOM_MIN_SIZE : value < max;
                bool hovered = enabled && hoveredWristButtonIndex == CUSTOM_BTN_SIZE_FIRST + half * 2 + b;
                DrawScrollArrowBoxFB(ax, ay, asz, b == 1, hovered, enabled);
            }
            string vStr = value.ToString();
            DrawChicagoTextFB(fx + (fw - MeasureChicagoText(vStr)) / 2, textY, vStr, 1);
        }

        // One row of radio choices per feature
        GetCustomChoiceLayout(out int labelX, out int optX0, out int pitch, out int rowY0);
        FillRectFB(mx + 12, rowY0 - 7, mw - 24, 1, 1);
        for (int row = 0; row < CUSTOM_CHOICE_OPTIONS.Length; row++)
        {
            int ry = rowY0 + row * CUSTOM_ROW_H;
            int textY = ry + (CUSTOM_ROW_H - 14) / 2;
            bool enabled = CustomChoiceEnabled(row);
            int picked = customDraft.GetChoice(row);
            DrawChicagoTextFB(labelX, textY, CUSTOM_CHOICE_LABELS[row], 1);
            string[] opts = CUSTOM_CHOICE_OPTIONS[row];
            for (int o = 0; o < opts.Length; o++)
            {
                int ox = optX0 + o * pitch;
                bool hovered = enabled && hoveredWristButtonIndex == CUSTOM_BTN_CHOICE_FIRST + row * 4 + o;
                DrawRadioButtonPrimitiveFB(ox + 8, ry + CUSTOM_ROW_H / 2, o == picked, hovered);
                DrawChicagoTextFB(ox + 20, textY, opts[o], 1);
            }
            if (!enabled) GrayOutRectFB(labelX, ry, mx + mw - 10 - labelX, CUSTOM_ROW_H);
        }

        // Footer: Cancel and Create (the default button) on the right
        GetWristButtonRect(12, out int cx, out int cy, out int cw, out int ch);
        GetWristButtonRect(13, out int kx, out int ky, out int kw, out int kh);
        FillRectFB(mx + 12, cy - 8, mw - 24, 1, 1);
        DrawMacRoundRectButtonFB(cx, cy, cw, ch, "Cancel", hoveredWristButtonIndex == 12);
        DrawMacRoundRectButtonFB(kx, ky, kw, kh, "Create", hoveredWristButtonIndex == 13);
        // Default-button ring, as on a 1984 Mac dialog
        FillRectFB(kx - 3, ky - 3, kw + 6, 1, 1);
        FillRectFB(kx - 3, ky + kh + 2, kw + 6, 1, 1);
        FillRectFB(kx - 3, ky - 3, 1, kh + 6, 1);
        FillRectFB(kx + kw + 2, ky - 3, 1, kh + 6, 1);
    }

    void RenderEntireMaze2D()
    {
        BuildSolutionDotsMap();
        FillGrayRectFB(0, 0, fbWidth, fbHeight);

        for (int r = 1; r <= MazeData.MaxRow; r++)
            for (int c = 1; c <= MazeData.MaxCol; c++)
                DrawSquare2D(r, c);

        DrawMazeOutlineFrame2D();

        DrawVictoryPenguinOverlay2D();
        DrawTopStatsBar2D();
        DrawBottomButtonsBar2D();
        DrawStatsModalOverlay2D();
        DrawCustomModalOverlay2D();
        DrawSpaceModalOverlay2D();
        DrawArchitectureModalOverlay2D();

        FlushFramebufferWithPlayerWedge();
    }

    static float EdgeCross(Vector2 a, Vector2 b, Vector2 p)
    {
        return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
    }

    static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = EdgeCross(a, b, p);
        float d2 = EdgeCross(b, c, p);
        float d3 = EdgeCross(c, a, p);
        bool hasNeg = (d1 < 0f) || (d2 < 0f) || (d3 < 0f);
        bool hasPos = (d1 > 0f) || (d2 > 0f) || (d3 > 0f);
        return !(hasNeg && hasPos);
    }

    void FlushFramebufferWithPlayerWedge()
    {
        if (mac2DMapTex == null) return;

        Color32 white = new Color32(255, 255, 255, 255);
        Color32 black = new Color32(0, 0, 0, 255);

        for (int y = 0; y < fbHeight; y++)
        {
            int srcRow = y * fbWidth;
            int dstRow = (fbHeight - 1 - y) * fbWidth;
            for (int x = 0; x < fbWidth; x++)
            {
                fbColors[dstRow + x] = fbPixels[srcRow + x] != 0 ? black : white;
            }
        }

        bool wedgeHidden = (mazeSolvedState && showVictoryPenguin) || showingStatsPage || showingCustomPage || showingSpacePage || showingArchitecturePage;
        if (!isGeneratingMaze && !wedgeHidden && raceWinnerColor.HasValue)
            DrawRaceWinnerEndBox();
        if (!isGeneratingMaze && !wedgeHidden && OtherPlayersOnMap.Count > 0)
            DrawOtherPlayersOnMap();
        if (activePlayerHeadOrBody != null && !isGeneratingMaze && !wedgeHidden)
        {
            Vector3 wp = activePlayerHeadOrBody.position;
            float z = mapZoom;
            float exactMapX = mazeOffsetX + (7.5f + (wp.x / cellSize) * TILE_STRIDE) * z;
            float exactMapY = mazeOffsetY + (7.5f + (-wp.z / cellSize) * TILE_STRIDE) * z;
            Vector2 center = new Vector2(exactMapX, exactMapY);

            float rad = activePlayerHeadOrBody.eulerAngles.y * Mathf.Deg2Rad;
            Vector2 fwd = new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
            Vector2 right = new Vector2(-fwd.y, fwd.x);

            Vector2 tip       = center + fwd * 5.2f * z;
            Vector2 leftWing  = center - fwd * 3.8f * z - right * 3.8f * z;
            Vector2 rightWing = center - fwd * 3.8f * z + right * 3.8f * z;
            Vector2 notch     = center - fwd * 1.5f * z;

            int pr = MazeData.PlayerPos.r;
            int pc = MazeData.PlayerPos.c;
            bool cellOccupied = (MazeData.GetSquare(pr, pc, MazeData.PlayerPos.layer) & 0x30) != 0;
            Color32 fg   = cellOccupied ? white : black;
            Color32 halo = cellOccupied ? black : white;

            int reach = Mathf.CeilToInt(7f * z);
            int minX = Mathf.Max(0, Mathf.FloorToInt(exactMapX) - reach);
            int maxX = Mathf.Min(fbWidth - 1, Mathf.CeilToInt(exactMapX) + reach);
            int minY = Mathf.Max(TOP_BAR_HEIGHT, Mathf.FloorToInt(exactMapY) - reach);
            int maxY = Mathf.Min(fbHeight - BOT_BAR_HEIGHT - 1, Mathf.CeilToInt(exactMapY) + reach);

            for (int py = minY; py <= maxY; py++)
            {
                for (int px = minX; px <= maxX; px++)
                {
                    Vector2 p = new Vector2(px, py);
                    if (PointInTriangle(p, tip, leftWing, notch) || PointInTriangle(p, tip, notch, rightWing))
                    {
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int hx = px + dx;
                                int hy = py + dy;
                                if (hx >= 0 && hx < fbWidth && hy >= TOP_BAR_HEIGHT && hy < fbHeight - BOT_BAR_HEIGHT)
                                    fbColors[(fbHeight - 1 - hy) * fbWidth + hx] = halo;
                            }
                        }
                    }
                }
            }

            for (int py = minY; py <= maxY; py++)
            {
                for (int px = minX; px <= maxX; px++)
                {
                    Vector2 p = new Vector2(px, py);
                    if (PointInTriangle(p, tip, leftWing, notch) || PointInTriangle(p, tip, notch, rightWing))
                    {
                        fbColors[(fbHeight - 1 - py) * fbWidth + px] = fg;
                    }
                }
            }
        }

        if (isRunMode && fbWidth > 36 && fbHeight > 12)
        {
            for (int by = TOP_BAR_HEIGHT + 1; by <= TOP_BAR_HEIGHT + 7; by++)
            {
                for (int bx = fbWidth - 25; bx <= fbWidth - 2; bx++)
                {
                    bool border = (by == TOP_BAR_HEIGHT + 1 || by == TOP_BAR_HEIGHT + 7 || bx == fbWidth - 25 || bx == fbWidth - 2);
                    fbColors[(fbHeight - 1 - by) * fbWidth + bx] = border ? white : black;
                }
            }
        }

        mac2DMapTex.SetPixels32(fbColors);
        mac2DMapTex.Apply();
    }

    // Multiplayer: each other player is the same arrow as yours, in their colour, with a black halo.
    void DrawOtherPlayersOnMap()
    {
        float z = mapZoom;
        Color32 halo = new Color32(0, 0, 0, 255);
        foreach (var (pos, yaw, color) in OtherPlayersOnMap)
        {
            float cx = mazeOffsetX + (7.5f + (pos.x / cellSize) * TILE_STRIDE) * z;
            float cy = mazeOffsetY + (7.5f + (-pos.z / cellSize) * TILE_STRIDE) * z;
            Vector2 center = new Vector2(cx, cy);
            float rad = yaw * Mathf.Deg2Rad;
            Vector2 fwd = new Vector2(Mathf.Sin(rad), -Mathf.Cos(rad));
            Vector2 right = new Vector2(-fwd.y, fwd.x);
            Vector2 tip       = center + fwd * 5.2f * z;
            Vector2 leftWing  = center - fwd * 3.8f * z - right * 3.8f * z;
            Vector2 rightWing = center - fwd * 3.8f * z + right * 3.8f * z;
            Vector2 notch     = center - fwd * 1.5f * z;

            int reach = Mathf.CeilToInt(7f * z);
            int minX = Mathf.Max(0, Mathf.FloorToInt(cx) - reach);
            int maxX = Mathf.Min(fbWidth - 1, Mathf.CeilToInt(cx) + reach);
            int minY = Mathf.Max(TOP_BAR_HEIGHT, Mathf.FloorToInt(cy) - reach);
            int maxY = Mathf.Min(fbHeight - BOT_BAR_HEIGHT - 1, Mathf.CeilToInt(cy) + reach);

            for (int pass = 0; pass < 2; pass++) // 0: halo, 1: arrow
            {
                for (int py = minY; py <= maxY; py++)
                {
                    for (int px = minX; px <= maxX; px++)
                    {
                        Vector2 pt = new Vector2(px, py);
                        if (!PointInTriangle(pt, tip, leftWing, notch) && !PointInTriangle(pt, tip, notch, rightWing)) continue;
                        if (pass == 1) { fbColors[(fbHeight - 1 - py) * fbWidth + px] = color; continue; }
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int hx = px + dx, hy = py + dy;
                                if (hx >= 0 && hx < fbWidth && hy >= TOP_BAR_HEIGHT && hy < fbHeight - BOT_BAR_HEIGHT)
                                    fbColors[(fbHeight - 1 - hy) * fbWidth + hx] = halo;
                            }
                    }
                }
            }
        }
    }

    // Multiplayer race: the map's end box in the winner's colour (black outline).
    void DrawRaceWinnerEndBox()
    {
        if (MazeData == null) return;
        float z = mapZoom;
        Color32 fill = raceWinnerColor.Value;
        Color32 edge = new Color32(0, 0, 0, 255);
        int x0 = Mathf.FloorToInt(mazeOffsetX + ((MazeData.EndPos.c - 1) * TILE_STRIDE + 3) * z);
        int y0 = Mathf.FloorToInt(mazeOffsetY + ((MazeData.EndPos.r - 1) * TILE_STRIDE + 3) * z);
        int size = Mathf.RoundToInt(10 * z);
        for (int py = y0; py < y0 + size; py++)
        {
            if (py < TOP_BAR_HEIGHT || py >= fbHeight - BOT_BAR_HEIGHT) continue;
            for (int px = x0; px < x0 + size; px++)
            {
                if (px < 0 || px >= fbWidth) continue;
                bool border = py == y0 || py == y0 + size - 1 || px == x0 || px == x0 + size - 1;
                fbColors[(fbHeight - 1 - py) * fbWidth + px] = border ? edge : fill;
            }
        }
    }

    static bool HasCommandLineSwitch(string name)
    {
        foreach (string arg in Environment.GetCommandLineArgs())
            if (string.Equals(arg, name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    // -novr: shut the XR loader down so the headset stops rendering and the game draws to the desktop window.
    static void StopXRHeadset()
    {
        try
        {
            var manager = UnityEngine.XR.Management.XRGeneralSettings.Instance != null
                ? UnityEngine.XR.Management.XRGeneralSettings.Instance.Manager : null;
            if (manager != null && manager.isInitializationComplete)
            {
                manager.StopSubsystems();
                manager.DeinitializeLoader();
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[AmazingMaze] -novr: could not stop XR: " + ex.Message);
        }
    }

    // Is an XR display (headset) actually rendering? False in the editor when Quest Link / OpenXR runtime isn't connected.
    static bool IsXRHeadsetRunning()
    {
        var displays = new List<UnityEngine.XR.XRDisplaySubsystem>();
        SubsystemManager.GetInstances(displays);
        foreach (var d in displays)
            if (d != null && d.running) return true;
        return false;
    }

    // Desktop play without a headset: keep the rig's camera (moved out of the rig, head tracking off) for the
    // desktop walker, and switch the rest of the rig off so its locomotion and rays don't fight the walker.
    void SwitchXRRigOffForDesktopPlay()
    {
        Debug.Log("[AmazingMaze] No XR headset running: desktop controls (mouse look, WASD, Shift = run, Esc = free cursor).");
        Camera rigCam = xrRigRoot.GetComponentInChildren<Camera>(true);
        if (rigCam != null)
        {
            foreach (var mb in rigCam.GetComponents<MonoBehaviour>())
                if (mb != null && mb.GetType().Name.Contains("TrackedPoseDriver")) mb.enabled = false;
            rigCam.transform.SetParent(null, true);
            rigCam.gameObject.tag = "MainCamera";
            rigCam.gameObject.SetActive(true);
            rigCam.enabled = true;
        }
        xrRigRoot.gameObject.SetActive(false);
        xrRigRoot = null;
    }

    void SpawnSimpleDesktopPlayer()
    {
        GameObject playerObject = new GameObject("DesktopPlayer");
        CharacterController cc = playerObject.AddComponent<CharacterController>();
        cc.radius = 0.35f;
        cc.height = 1.7f;
        cc.center = new Vector3(0f, 0.85f, 0f);
        cc.stepOffset = 0.50f;
        cc.slopeLimit = 60f;

        float startY = GetLayerBaseFloorY(MazeData.StartPos.layer);
        playerObject.transform.position = CellToWorldCenter(MazeData.StartPos.r, MazeData.StartPos.c, startY + 0.05f);

        byte startMask = MazeData.GetSquare(MazeData.StartPos.r, MazeData.StartPos.c, MazeData.StartPos.layer);
        float startYaw = 0f;
        if ((startMask & (1 << AmazingMazeData.DIR_RIGHT)) != 0) startYaw = 90f;
        else if ((startMask & (1 << AmazingMazeData.DIR_DOWN)) != 0) startYaw = 180f;
        else if ((startMask & (1 << AmazingMazeData.DIR_LEFT)) != 0) startYaw = -90f;
        playerObject.transform.eulerAngles = new Vector3(0f, startYaw, 0f);
        Physics.SyncTransforms(); // make the CharacterController start at the spawn point, not the origin

        Camera cam = Camera.main;
        if (cam != null)
        {
            cam.transform.SetParent(playerObject.transform, false);
            cam.transform.localPosition = new Vector3(0f, 1.55f, 0f);
            cam.transform.localRotation = Quaternion.identity;
        }

        activePlayerHeadOrBody = playerObject.transform;
        playerObject.AddComponent<SimpleDesktopMazeWalker>().Init(this, cc, cam != null ? cam.transform : null);
    }

    float GetDesktopHudMapScale()
    {
        if (mac2DMapTex == null || mac2DMapTex.width <= 0 || mac2DMapTex.height <= 0)
            return Mathf.Max(1f, hudMapScale);
        float maxFit = Mathf.Min((Screen.width * 0.45f) / mac2DMapTex.width, (Screen.height * 0.58f) / mac2DMapTex.height);
        return Mathf.Max(1, Mathf.FloorToInt(maxFit * hudMapScale));
    }

    // The on-screen map in GUI coordinates (top-left origin)
    Rect GetDesktopHudMapRect()
    {
        float s = GetDesktopHudMapScale();
        return new Rect(12, 12, mac2DMapTex.width * s, mac2DMapTex.height * s);
    }

    // Is the mouse over the on-screen map? Clicks there press map buttons and must not grab the mouse for looking.
    public bool IsPointerOverDesktopHudMap()
    {
        if (!showDesktopHudMap || mac2DMapTex == null) return false;
        Vector2 p = DesktopInput.MousePosition();
        return GetDesktopHudMapRect().Contains(new Vector2(p.x, Screen.height - p.y));
    }

    void OnGUI()
    {
        if (showDesktopHudMap && mac2DMapTex != null)
        {
            float s = GetDesktopHudMapScale();
            Rect mapRect = GetDesktopHudMapRect();
            GUI.DrawTexture(mapRect, mac2DMapTex);

            Event ev = Event.current;
            if (ev != null && ev.type == EventType.MouseDown && ev.button == 0 && mapRect.Contains(ev.mousePosition))
            {
                int fbX = Mathf.Clamp(Mathf.FloorToInt((ev.mousePosition.x - mapRect.x) / s), 0, fbWidth - 1);
                int fbY = Mathf.Clamp(Mathf.FloorToInt((ev.mousePosition.y - mapRect.y) / s), 0, fbHeight - 1);
                int hitBtn = HitTestWristButton(fbX, fbY);
                if (hitBtn != -1)
                {
                    ExecuteWristButtonAction(hitBtn);
                    ev.Use();
                }
            }
        }
    }
}

public class SimpleDesktopMazeWalker : MonoBehaviour
{
    private AmazingMazeBuilder3D builder;
    private CharacterController cc;
    private Transform camTransform;
#pragma warning disable 0414
    private float pitch = 0f;
#pragma warning restore 0414

    public void Init(AmazingMazeBuilder3D builder, CharacterController cc, Transform cam)
    {
        this.builder = builder;
        this.cc = cc;
        this.camTransform = cam;
        LockCursor();
    }

    void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    void Update()
    {
        if (DesktopInput.KeyDown(KeyCode.Escape))
        {
            if (Cursor.lockState == CursorLockMode.Locked) UnlockCursor();
            else LockCursor();
        }
        else if (DesktopInput.LeftClickDown() && Cursor.lockState != CursorLockMode.Locked && !builder.IsPointerOverDesktopHudMap())
        {
            LockCursor();
        }

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            Vector2 look = DesktopInput.MouseLook();
            float mx = look.x * 2.2f;
            float my = look.y * 2.2f;
            transform.Rotate(0f, mx, 0f);
            pitch = Mathf.Clamp(pitch - my, -80f, 80f);
            if (camTransform != null) camTransform.localEulerAngles = new Vector3(pitch, 0f, 0f);
        }

        // Mouse-look stays live while a new maze is being built; walking is paused
        if (builder.IsGeneratingMaze) return;

        float speed = builder.isRunMode ? builder.runSpeed : builder.walkSpeed;
        Vector2 walk = DesktopInput.MoveAxes();
        float h = walk.x;
        float v = walk.y;
        Vector3 move = (transform.right * h + transform.forward * v).normalized * speed;
        cc.Move(move * Time.deltaTime);

        float targetY = builder.GetTargetPlayerFloorY(transform.position) + 0.05f;
        Vector3 pos = transform.position;
        float nextY = Mathf.Lerp(pos.y, targetY, Mathf.Clamp01(Time.deltaTime * 18f));
        if (Mathf.Abs(nextY - pos.y) > 0.0005f)
        {
            pos.y = nextY;
            cc.enabled = false;
            transform.position = pos;
            Physics.SyncTransforms();
            cc.enabled = true;
        }
    }
}

// Desktop keyboard and mouse for both input backends. The project's Active Input Handling (Project Settings >
// Player) is set to the new Input System only, which compiles out every legacy UnityEngine.Input call, so the
// desktop walker and hotkeys must read Keyboard/Mouse from the Input System. Legacy Input is still used if that
// is the only backend enabled.
public static class DesktopInput
{
    public static bool KeyDown(KeyCode k)
    {
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null)
        {
            var key = Map(k);
            if (key != UnityEngine.InputSystem.Key.None && kb[key].wasPressedThisFrame) return true;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetKeyDown(k)) return true;
#endif
        return false;
    }

    // Mouse position in screen pixels (bottom-left origin, like legacy Input.mousePosition)
    public static Vector2 MousePosition()
    {
#if ENABLE_INPUT_SYSTEM
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse != null) return mouse.position.ReadValue();
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.mousePosition;
#else
        return Vector2.zero;
#endif
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern short GetKeyState(int nVirtKey);
#endif

    // The Caps Lock light (on / off). False = can't be read here (not Windows).
    public static bool CapsLockState(out bool on)
    {
        on = false;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        try
        {
            on = (GetKeyState(0x14) & 1) != 0; // VK_CAPITAL, low bit = toggled
            return true;
        }
        catch (Exception)
        {
            return false;
        }
#else
        return false;
#endif
    }

    public static bool LeftClickDown()
    {
#if ENABLE_INPUT_SYSTEM
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame) return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if (Input.GetMouseButtonDown(0)) return true;
#endif
        return false;
    }

    // Mouse movement this frame, scaled like the legacy "Mouse X" / "Mouse Y" axes (0.1 per pixel)
    public static Vector2 MouseLook()
    {
#if ENABLE_INPUT_SYSTEM
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (mouse != null) return mouse.delta.ReadValue() * 0.1f;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        return new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));
#else
        return Vector2.zero;
#endif
    }

    // WASD / arrow keys as x = strafe, y = forward, each -1..1
    public static Vector2 MoveAxes()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null)
        {
            float x = 0f, y = 0f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) x += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) x -= 1f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) y += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) y -= 1f;
            return new Vector2(x, y);
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        return new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
#else
        return Vector2.zero;
#endif
    }

#if ENABLE_INPUT_SYSTEM
    static UnityEngine.InputSystem.Key Map(KeyCode k)
    {
        switch (k)
        {
            case KeyCode.Tab: return UnityEngine.InputSystem.Key.Tab;
            case KeyCode.LeftShift: return UnityEngine.InputSystem.Key.LeftShift;
            case KeyCode.CapsLock: return UnityEngine.InputSystem.Key.CapsLock;
            case KeyCode.RightShift: return UnityEngine.InputSystem.Key.RightShift;
            case KeyCode.LeftBracket: return UnityEngine.InputSystem.Key.LeftBracket;
            case KeyCode.RightBracket: return UnityEngine.InputSystem.Key.RightBracket;
            case KeyCode.Return: return UnityEngine.InputSystem.Key.Enter;
            case KeyCode.KeypadEnter: return UnityEngine.InputSystem.Key.NumpadEnter;
            case KeyCode.Escape: return UnityEngine.InputSystem.Key.Escape;
            case KeyCode.N: return UnityEngine.InputSystem.Key.N;
            case KeyCode.M: return UnityEngine.InputSystem.Key.M;
            case KeyCode.H: return UnityEngine.InputSystem.Key.H;
            case KeyCode.R: return UnityEngine.InputSystem.Key.R;
            case KeyCode.C: return UnityEngine.InputSystem.Key.C;
            case KeyCode.B: return UnityEngine.InputSystem.Key.B;
            case KeyCode.X: return UnityEngine.InputSystem.Key.X;
            case KeyCode.Minus: return UnityEngine.InputSystem.Key.Minus;
            case KeyCode.Equals: return UnityEngine.InputSystem.Key.Equals;
            case KeyCode.F1: return UnityEngine.InputSystem.Key.F1;
            default: return UnityEngine.InputSystem.Key.None;
        }
    }
#endif
}
