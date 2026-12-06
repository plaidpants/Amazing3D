using System;
using System.Collections.Generic;
using UnityEngine;

public class AmazingMazeData
{
    public const int DIR_LEFT  = 0; // West  (-X / col - 1)
    public const int DIR_DOWN  = 1; // South (-Z / row + 1)
    public const int DIR_RIGHT = 2; // East  (+X / col + 1)
    public const int DIR_UP    = 3; // North (+Z / row - 1)

    public const int LAYER_WIDE_BASE     = 1;
    public const int LAYER_WIDE_BRIDGE   = 2;
    public const int LAYER_NARROW_BASE   = 3;
    public const int LAYER_NARROW_BRIDGE = 4;

    [Serializable]
    public struct SkillConfig
    {
        public int rows, cols;
        public bool allowWideBridges, allowNarrowPlane, allowNarrowBridges;
        public float walksPer100;        // carving walks per 100 cells (fill / branchiness)
        public float rampChance;         // chance a possible ramp is preferred
        public float rampPressure;       // chance of forcing a ramp after 5 steps on one plane
        public float rampFallback;       // chance an unwanted ramp is still offered as a low-priority move (1 = original game)
        public float bridgeChance;       // ground-plane tunnel crossing preference
        public float narrowBridgeChance; // upper-walkway tunnel crossing preference
        public int maxBridgeSpan;        // longest run of consecutive tunnel crossings (1..3)
        public int burstSteps;           // corridor run length before a new branch starts
        public float turnBonus;          // twistiness: preference for turning
        public float minMult;            // min solution moves = (rows + cols) * minMult
        public int crossTunnels;         // solution must pass through at least this many tunnel cells (either plane)
        public int crossRamps;           // ...and climb at least this many ramps
        public int crossUpperTunnels;    // ...and pass at least this many upper-walkway tunnel cells
        public int loops;                // extra openings that make more than one route
        public int normalTunnels;        // ordinary (Euclidean) covered 2-, 3- or 4-way tunnel cells on the ground
        public int crossNormalTunnels;   // ...of which at least this many sit on the solution route
        public float upperShare;         // most of the grid that may carry upper walkways (1 = no limit)
        public float upperHeavyChance;   // chance a maze is instead built mostly up on the walkways (little ground)
        public int crossroads;           // 3-way junctions opened into covered 4-way crossroads (levels: 1 once covered tunnels arrive)
        public bool keepRoute;           // custom mazes: loops and crossroads come after Start/End and may not cut the route short
        public string label;             // short name shown on the wrist map
        public string intro;             // one-line note shown the first time this level is played (null = none)
    }

    // crossroads < 0 means the level default: one crossroads once a level has 2 or more covered tunnels.
    static SkillConfig L(int rows, int cols, float walksPer100, int burst, float turn, float minMult, int loops,
                         float bridge = 0f, int span = 0, float upper = 0f, float ramp = 0f, float pressure = 0f, float fallback = 1f,
                         int crossT = 0, int crossR = 0, int crossU = 0, int normal = 0, int crossN = 0,
                         float share = 1f, float heavy = 0f, string label = "", string intro = null,
                         int crossroads = -1, bool keepRoute = false)
    {
        return new SkillConfig
        {
            rows = rows, cols = cols,
            allowWideBridges = bridge > 0f,
            allowNarrowPlane = ramp > 0f || pressure > 0f,
            allowNarrowBridges = upper > 0f,
            walksPer100 = walksPer100, burstSteps = burst, turnBonus = turn, minMult = minMult, loops = loops,
            bridgeChance = bridge, narrowBridgeChance = upper, maxBridgeSpan = span,
            rampChance = ramp, rampPressure = pressure, rampFallback = fallback,
            crossTunnels = crossT, crossRamps = crossR, crossUpperTunnels = crossU,
            normalTunnels = normal, crossNormalTunnels = crossN, upperShare = share, upperHeavyChance = heavy,
            crossroads = crossroads >= 0 ? crossroads : (normal >= 2 ? 1 : 0), keepRoute = keepRoute,
            label = label, intro = intro
        };
    }

    // 24 levels: Level 1 is a tiny flat maze, Level 24 matches the original 4-level game's Hard setting.
    // Each new feature arrives on a small maze and grows only a little within its stage; the big mazes
    // (19x31 and up) are saved for the final levels. Sizes up to 11x14 are drawn zoomed on the wrist map.
    public static readonly SkillConfig[] SKILL_CONFIGS = new SkillConfig[]
    {
        // Flat ground
        //  rows cols walks burst turn  minMult loops
        L( 5,  9, 40f, 999, 0.05f, 0.60f, 1, label: "First steps",
           intro: "Find your way from the dot to the square."),
        L( 7,  7, 40f, 999, 0.05f, 0.60f, 2, label: "Square"),

        // Covered tunnels (ordinary)
        L( 7, 11, 40f, 999, 0.05f, 0.60f, 2, normal: 2, crossN: 1, label: "Covered tunnels",
           intro: "New: covered tunnels. Some are crossroads."),
        L( 9,  9, 40f, 999, 0.05f, 0.60f, 2, normal: 3, crossN: 1, label: "More covered"),
        L( 9, 13, 40f, 999, 0.08f, 0.65f, 2, normal: 3, crossN: 1, label: "Bigger"),

        // Non-Euclidean crossings
        L( 7, 11, 35f, 22, 0.10f, 0.75f, 2, bridge: 0.25f, span: 1, crossT: 1, normal: 2, label: "Strange tunnels",
           intro: "New: some tunnels cross a path without meeting it."),
        L( 9,  9, 35f, 22, 0.10f, 0.75f, 2, bridge: 0.40f, span: 1, crossT: 1, normal: 2, label: "Square"),
        L( 9, 13, 35f, 22, 0.10f, 0.75f, 1, bridge: 0.50f, span: 2, crossT: 1, normal: 2, label: "Longer tunnels"),
        L(11, 11, 35f, 22, 0.10f, 0.75f, 1, bridge: 0.60f, span: 3, crossT: 1, normal: 2, label: "Square"),
        L(11, 14, 35f, 22, 0.10f, 0.75f, 1, bridge: 0.65f, span: 3, crossT: 1, normal: 3, label: "More tunnels"),

        // Upper walkways and straight ramps
        L( 9,  9, 40f, 18, 0.15f, 0.85f, 1, bridge: 0.30f, span: 3, ramp: 0.015f, pressure: 0.05f, fallback: 0.15f, crossR: 1, normal: 2, share: 0.15f, heavy: 0.35f, label: "Upper walkways",
           intro: "New: upper walkways. Ramps climb straight up to them."),
        L( 9, 13, 40f, 18, 0.15f, 0.85f, 1, bridge: 0.45f, span: 3, ramp: 0.025f, pressure: 0.10f, fallback: 0.25f, crossR: 1, normal: 2, share: 0.25f, heavy: 0.35f, label: "More ramps"),
        L(11, 11, 40f, 18, 0.15f, 0.85f, 0, bridge: 0.55f, span: 3, ramp: 0.04f, pressure: 0.15f, fallback: 0.40f, crossR: 1, normal: 2, share: 0.35f, heavy: 0.30f, label: "Square"),
        L(11, 14, 40f, 18, 0.15f, 0.85f, 0, bridge: 0.60f, span: 3, ramp: 0.06f, pressure: 0.22f, fallback: 0.55f, crossR: 1, normal: 3, share: 0.45f, heavy: 0.30f, label: "Busier"),

        // Tunnels on the upper walkways
        L( 9, 13, 53f, 14, 0.18f, 0.85f, 0, bridge: 0.55f, span: 3, upper: 0.50f, ramp: 0.08f, pressure: 0.30f, fallback: 0.70f, crossU: 1, normal: 2, share: 0.40f, label: "Upper tunnels",
           intro: "New: tunnels on the upper walkways too."),
        L(11, 11, 53f, 14, 0.18f, 0.85f, 0, bridge: 0.60f, span: 3, upper: 0.60f, ramp: 0.10f, pressure: 0.35f, fallback: 0.85f, crossU: 1, normal: 2, share: 0.55f, label: "Square"),
        L(11, 14, 53f, 14, 0.18f, 0.85f, 0, bridge: 0.65f, span: 3, upper: 0.65f, ramp: 0.12f, pressure: 0.40f, crossU: 1, normal: 3, share: 0.70f, label: "Busier"),

        // Everything, growing to full size
        L(13, 13, 65f, 14, 0.20f, 0.95f, 0, bridge: 0.70f, span: 3, upper: 0.70f, ramp: 0.16f, pressure: 0.45f, crossT: 1, crossR: 1, normal: 3, share: 0.85f, label: "Mixed"),
        L(13, 21, 65f, 14, 0.20f, 0.95f, 0, bridge: 0.72f, span: 3, upper: 0.72f, ramp: 0.16f, pressure: 0.45f, crossT: 1, crossR: 1, normal: 3, label: "Wider"),
        L(15, 25, 65f, 14, 0.20f, 0.95f, 0, bridge: 0.78f, span: 3, upper: 0.78f, ramp: 0.18f, pressure: 0.45f, crossT: 1, crossR: 1, normal: 3, label: "Bigger"),
        L(17, 17, 81f, 14, 0.22f, 0.98f, 0, bridge: 0.82f, span: 3, upper: 0.82f, ramp: 0.20f, pressure: 0.45f, crossT: 2, crossR: 2, normal: 3, label: "Denser"),
        L(19, 31, 81f, 14, 0.22f, 1.02f, 0, bridge: 0.86f, span: 3, upper: 0.86f, ramp: 0.21f, pressure: 0.45f, crossT: 2, crossR: 2, normal: 4, label: "Full size"),
        L(24, 24, 81f, 14, 0.22f, 1.02f, 0, bridge: 0.90f, span: 3, upper: 0.90f, ramp: 0.22f, pressure: 0.45f, crossT: 2, crossR: 2, normal: 4, label: "Big square"),
        L(20, 32, 81.25f, 14, 0.18f, 1.05f, 0, bridge: 0.92f, span: 3, upper: 0.92f, ramp: 0.24f, pressure: 0.45f, crossT: 2, crossR: 2, normal: 4, label: "Hard"),
    };

    public static int LevelCount => SKILL_CONFIGS.Length;

    // ---------------------------------------------------------------------------------------------
    // Custom maze (the wrist map's Custom... page), ported from the 2D game's Custom maze dialog.
    // Every setting is a small option index, so it can be saved as it is:
    //   twist 0..2 (Low/Medium/High), route 0..2 (Short/Normal/Long), loops 0..2 (None/Few/Many),
    //   crossroads 0..2 (Off/Few/Many), covered 0..2 (Off/Few/Many ordinary covered tunnels, 3D only),
    //   over 0..3 (Off/Few/Some/Many non-Euclidean crossings), upper 0..3 (Off/Some/Lots/Mostly walkways),
    //   ramps 0..2 (Few/Some/Many), upperOver 0/1 (tunnels on the upper walkways)
    // Sizes stop at 24 x 32 (the ladder's biggest mazes) to keep Quest build times and frame rate sane.
    // ---------------------------------------------------------------------------------------------
    public const int CUSTOM_MIN_SIZE = 5;
    public const int CUSTOM_MAX_ROWS = 24;
    public const int CUSTOM_MAX_COLS = 32;

    [Serializable]
    public struct CustomSettings
    {
        public int rows, cols, twist, route, loops, crossroads, covered, over, upper, ramps, upperOver;

        public static CustomSettings Defaults => new CustomSettings
        {
            rows = 13, cols = 21, twist = 1, route = 1, loops = 0, crossroads = 1, covered = 1,
            over = 2, upper = 0, ramps = 1, upperOver = 0
        };

        public CustomSettings Normalized()
        {
            var s = this;
            s.rows = Mathf.Clamp(s.rows, CUSTOM_MIN_SIZE, CUSTOM_MAX_ROWS);
            s.cols = Mathf.Clamp(s.cols, CUSTOM_MIN_SIZE, CUSTOM_MAX_COLS);
            s.twist = Mathf.Clamp(s.twist, 0, 2);
            s.route = Mathf.Clamp(s.route, 0, 2);
            s.loops = Mathf.Clamp(s.loops, 0, 2);
            s.crossroads = Mathf.Clamp(s.crossroads, 0, 2);
            s.covered = Mathf.Clamp(s.covered, 0, 2);
            s.over = Mathf.Clamp(s.over, 0, 3);
            s.upper = Mathf.Clamp(s.upper, 0, 3);
            s.ramps = Mathf.Clamp(s.ramps, 0, 2);
            s.upperOver = Mathf.Clamp(s.upperOver, 0, 1);
            return s;
        }

        // Choice rows (rows and columns are steppers): get/set by row index, for the wrist page.
        public static readonly string[] ChoiceKeys = { "twist", "route", "loops", "crossroads", "covered", "over", "upper", "ramps", "upperOver" };

        public int GetChoice(int i)
        {
            switch (i)
            {
                case 0: return twist; case 1: return route; case 2: return loops; case 3: return crossroads;
                case 4: return covered; case 5: return over; case 6: return upper; case 7: return ramps;
                default: return upperOver;
            }
        }

        public void SetChoice(int i, int v)
        {
            switch (i)
            {
                case 0: twist = v; break; case 1: route = v; break; case 2: loops = v; break; case 3: crossroads = v; break;
                case 4: covered = v; break; case 5: over = v; break; case 6: upper = v; break; case 7: ramps = v; break;
                default: upperOver = v; break;
            }
        }
    }

    static T Pick<T>(T[] arr, int i) => arr[Mathf.Clamp(i, 0, arr.Length - 1)];

    public static SkillConfig BuildCustomConfig(CustomSettings settings)
    {
        var s = settings.Normalized();
        int cells = s.rows * s.cols;
        int upper = s.upper, over = s.over;
        bool upperOver = upper > 0 && s.upperOver == 1;
        // Below about 80 cells an all-upper maze can split apart, so tiny "Mostly" mazes get "Lots" instead
        bool mostlyUpper = upper == 3 && cells >= 80;
        float walks = 40f + (upper > 0 ? 13f : 0f) + (upperOver ? 13f : 0f) + (over > 0 && upper > 0 ? 15f : 0f);
        // Counts scale with the maze, with a floor so they still show on a small one
        int loops = Pick(new[] { 0, Mathf.Max(3, Mathf.RoundToInt(cells / 80f)), Mathf.Max(6, Mathf.RoundToInt(cells / 25f)) }, s.loops);
        int crossroads = Pick(new[] { 0, Mathf.Max(2, Mathf.RoundToInt(cells / 150f)), Mathf.Max(4, Mathf.RoundToInt(cells / 60f)) }, s.crossroads);
        // Covered tunnels: with crossings on, about as many ordinary ones are added anyway (so they can't be told
        // apart from outside), so Many has to be well above that to show.
        int covered = Pick(new[] { 0, Mathf.Max(2, Mathf.RoundToInt(cells / 60f)), Mathf.Max(6, Mathf.RoundToInt(cells / 10f)) }, s.covered);
        // Route: longer carving runs make one long winding way through (Long) instead of many short
        // branches (Short). Twists: how often a corridor turns (Low = long straight runs). A crossing can only
        // go under a straight stretch, so with crossings on, High turns a little less and leaves stretches to cross.
        float highTwist = over > 0 ? 0.2f : 0.45f;
        return L(s.rows, s.cols, walks, Pick(new[] { 16, 30, 999 }, s.route), Pick(new[] { -0.4f, 0.1f, highTwist }, s.twist),
                 Pick(new[] { 0.6f, 0.85f, 1.02f }, s.route), loops,
                 bridge: Pick(new[] { 0f, 0.3f, 0.6f, 0.9f }, over), span: Pick(new[] { 1, 1, 2, 3 }, over), crossT: over > 0 ? 1 : 0,
                 upper: upperOver ? 0.7f : 0f, crossU: upperOver ? 1 : 0,
                 ramp: upper > 0 ? Pick(new[] { 0.02f, 0.08f, 0.18f }, s.ramps) : 0f,
                 pressure: upper > 0 ? Pick(new[] { 0.05f, 0.25f, 0.45f }, s.ramps) : 0f,
                 fallback: upper > 0 ? Pick(new[] { 0.2f, 0.7f, 1f }, s.ramps) : 1f,
                 crossR: upper > 0 ? 1 : 0,
                 normal: covered, crossN: covered > 0 ? 1 : 0,
                 share: Pick(new[] { 1f, 0.25f, 0.6f, mostlyUpper ? 1f : 0.6f }, upper), heavy: mostlyUpper ? 1f : 0f,
                 label: "Custom", crossroads: crossroads, keepRoute: true);
    }

    // Chance per maze of preferring a back-to-back or in-sight Start/End pair when one is long enough.
    public const double SURPRISE_PAIR_CHANCE = 0.45;
    public const float UPPER_HEAVY_GROUND_SHARE = 0.30f; // ground kept in a "mostly upper" maze
    public const float NORMAL_PER_CROSSING = 0.8f;        // ordinary covered tunnels per non-Euclidean crossing cell
    public const float SURPRISE_MIN_SHARE = 0.70f;   // a surprise pair's route is at least this share of the maze's longest

    public struct NodePos : IEquatable<NodePos>
    {
        public int r, c, layer;
        public NodePos(int r, int c, int layer) { this.r = r; this.c = c; this.layer = layer; }
        public bool Equals(NodePos other) => r == other.r && c == other.c && layer == other.layer;
    }

    public struct StepInfo
    {
        public int r, c, layer, entryLayer;
    }

    public int SkillLevel { get; private set; } = 0;
    public int MaxRow { get; private set; } = 19;
    public int MaxCol { get; private set; } = 31;

    // gMaze[r, c, subLayer] and gNibMask[r, c, subLayer]
    public byte[,,] Maze { get; private set; }
    public byte[,,] NibMask { get; private set; }

    public NodePos StartPos { get; private set; }
    public NodePos EndPos { get; private set; }
    public NodePos PlayerPos { get; private set; }
    public List<NodePos> PathHistory { get; private set; } = new List<NodePos>();
    public bool GameWon { get; private set; }

    private System.Random rng = new System.Random();

    // The seed the last maze was made from (multiplayer: every device builds the same maze from the
    // same level/custom settings + seed, so only those few numbers cross the network).
    public int Seed { get; private set; }

    // A fresh random seed (never 0, which MakeMaze reads as "pick one").
    public static int NewSeed()
    {
        int s;
        do { s = System.Guid.NewGuid().GetHashCode(); } while (s == 0);
        return s;
    }

    void Reseed(int seed)
    {
        if (seed == 0) seed = NewSeed();
        Seed = seed;
        rng = new System.Random(seed);
        layoutHashValid = false;
    }

    // A fingerprint of the maze's passages (open-side bits of every cell and layer, plus start and end).
    // Multiplayer players compare it to check that the same seed really built the same maze everywhere.
    public int LayoutHash
    {
        get
        {
            if (layoutHashValid || Maze == null) return layoutHash;
            uint h = 2166136261;
            void Mix(int v) { h = (h ^ (uint)(v & 0xFF)) * 16777619; }
            Mix(MaxRow); Mix(MaxCol);
            int n0 = Maze.GetLength(0), n1 = Maze.GetLength(1), n2 = Maze.GetLength(2);
            for (int r = 0; r < n0; r++)
                for (int c = 0; c < n1; c++)
                    for (int l = 0; l < n2; l++)
                        Mix(Maze[r, c, l] & 0x0F);
            Mix(StartPos.r); Mix(StartPos.c); Mix(StartPos.layer);
            Mix(EndPos.r); Mix(EndPos.c); Mix(EndPos.layer);
            layoutHash = (int)h;
            layoutHashValid = true;
            return layoutHash;
        }
    }
    int layoutHash;
    bool layoutHashValid;

    public void AllocateGrid(int rows, int cols)
    {
        MaxRow = rows;
        MaxCol = cols;
        Maze = new byte[rows + 2, cols + 2, 5];
        NibMask = new byte[rows + 2, cols + 2, 5];
    }

    public byte GetSquare(int r, int c, int layer)
    {
        if (r < 0 || r > MaxRow + 1 || c < 0 || c > MaxCol + 1) return 0x0F;
        return Maze[r, c, layer];
    }

    public void PutSquare(int r, int c, int layer, int val)
    {
        if (r >= 0 && r <= MaxRow + 1 && c >= 0 && c <= MaxCol + 1)
            Maze[r, c, layer] = (byte)(val & 0xFF);
    }

    public void MarkSquare(int r, int c, int layer, int bitIndex)
    {
        PutSquare(r, c, layer, GetSquare(r, c, layer) | (1 << bitIndex));
    }

    public bool MemberOf(int bitIndex, int r, int c, int layer)
    {
        return (GetSquare(r, c, layer) & (1 << bitIndex)) != 0;
    }

    public static bool IsWideSubLayer(int layer) => layer == LAYER_WIDE_BASE || layer == LAYER_WIDE_BRIDGE;
    public static int BaseLayerOfPlane(int layer) => IsWideSubLayer(layer) ? LAYER_WIDE_BASE : LAYER_NARROW_BASE;
    public static int BridgeLayerOfPlane(int layer) => IsWideSubLayer(layer) ? LAYER_WIDE_BRIDGE : LAYER_NARROW_BRIDGE;
    public static int DirOpp(int dir) => (dir + 2) & 3;

    public static (int r, int c) StepCoord(int r, int c, int dir)
    {
        switch (dir)
        {
            case DIR_LEFT:  return (r, c - 1);
            case DIR_DOWN:  return (r + 1, c);
            case DIR_RIGHT: return (r, c + 1);
            case DIR_UP:    return (r - 1, c);
            default:        return (r, c);
        }
    }

    public bool SquareFree(int r, int c, int layer)
    {
        if (r < 1 || r > MaxRow || c < 1 || c > MaxCol) return false;
        return (GetSquare(r, c, layer) & 0x8F) == 0;
    }

    // Bit 6 of a ground (wide base) cell marks an ordinary covered tunnel: it is walked like any open cell,
    // but the 3D builder puts the archway roof over it so it looks like a non-Euclidean crossing from outside.
    public const int COVERED_TUNNEL_BIT = 6;

    public bool IsCoveredTunnel(int r, int c)
    {
        if (r < 1 || r > MaxRow || c < 1 || c > MaxCol) return false;
        return MemberOf(COVERED_TUNNEL_BIT, r, c, LAYER_WIDE_BASE);
    }

    public bool IsRamp(int r, int c)
    {
        if (r < 1 || r > MaxRow || c < 1 || c > MaxCol) return false;
        return MemberOf(7, r, c, LAYER_WIDE_BASE) || MemberOf(7, r, c, LAYER_NARROW_BASE);
    }

    public bool IsBridge(int r, int c, int baseLayer, int moveDir)
    {
        if (r <= 1 || r >= MaxRow || c <= 1 || c >= MaxCol) return false;
        if (IsRamp(r, c)) return false;
        int bridgeLayer = BridgeLayerOfPlane(baseLayer);
        if (!SquareFree(r, c, bridgeLayer)) return false;

        int sq = GetSquare(r, c, baseLayer) & 0x0F;
        if (moveDir == DIR_LEFT || moveDir == DIR_RIGHT)
            return sq == ((1 << DIR_UP) | (1 << DIR_DOWN));
        else
            return sq == ((1 << DIR_LEFT) | (1 << DIR_RIGHT));
    }

    private class GenMove
    {
        public string type;
        public int dir, nr, nc, nl, bridgeLayer;
        public List<(int r, int c)> mids;
        public float priority;
    }

    // Custom mazes: decides whether a new opening between two ground cells would cut the Start-End route short.
    enum RouteVerdict { Ok, Check, Reject }

    sealed class RouteGuard
    {
        public Func<int, int, int, int, RouteVerdict> JudgeFn;
        public Func<bool> CheckFn;
        public Action OpenedFn;
        public RouteVerdict Judge(int ar, int ac, int br, int bc) => JudgeFn(ar, ac, br, bc);
        public bool Check() => CheckFn();
        public void Opened() => OpenedFn();
    }

    private bool buildUpperHeavy;

    public void MakeMaze(int skillLevel = 0, int seed = 0)
    {
        Reseed(seed);
        SkillLevel = Mathf.Clamp(skillLevel, 0, SKILL_CONFIGS.Length - 1);
        MakeMazeFromConfig(SKILL_CONFIGS[SkillLevel], 0);
    }

    // A custom maze (SkillLevel reads -1 while one is loaded).
    public void MakeCustomMaze(CustomSettings settings, int seed = 0)
    {
        Reseed(seed);
        SkillLevel = -1;
        MakeMazeFromConfig(BuildCustomConfig(settings), 0);
    }

    void MakeMazeFromConfig(SkillConfig cfg, int retryDepth)
    {
        AllocateGrid(cfg.rows, cfg.cols);
        GameWon = false;

        bool IsCellCompletelyEmpty(int r, int c) =>
            r >= 1 && r <= MaxRow && c >= 1 && c <= MaxCol &&
            !IsRamp(r, c) &&
            GetSquare(r, c, LAYER_WIDE_BASE) == 0 &&
            GetSquare(r, c, LAYER_WIDE_BRIDGE) == 0 &&
            GetSquare(r, c, LAYER_NARROW_BASE) == 0 &&
            GetSquare(r, c, LAYER_NARROW_BRIDGE) == 0;

        bool IsPlaneBaseFree(int r, int c, int baseLayer)
        {
            if (r < 1 || r > MaxRow || c < 1 || c > MaxCol || IsRamp(r, c)) return false;
            int bridgeLayer = BridgeLayerOfPlane(baseLayer);
            return GetSquare(r, c, baseLayer) == 0 && GetSquare(r, c, bridgeLayer) == 0;
        }

        GenMove FindSamePlaneBridgeMove(int r, int c, int baseLayer, int dir)
        {
            if (baseLayer == LAYER_WIDE_BASE && !cfg.allowWideBridges) return null;
            if (baseLayer == LAYER_NARROW_BASE && !cfg.allowNarrowBridges) return null;

            int bridgeLayer = BridgeLayerOfPlane(baseLayer);
            var mids = new List<(int r, int c)>();
            (int r, int c) cur = (r, c);

            int maxSpan = Mathf.Clamp(cfg.maxBridgeSpan, 1, 3);
            for (int span = 1; span <= maxSpan; span++)
            {
                var mid = StepCoord(cur.r, cur.c, dir);
                if (!IsBridge(mid.r, mid.c, baseLayer, dir)) break;
                mids.Add(mid);
                var land = StepCoord(mid.r, mid.c, dir);
                if (IsPlaneBaseFree(land.r, land.c, baseLayer))
                {
                    return new GenMove
                    {
                        type = "bridge",
                        dir = dir,
                        mids = new List<(int r, int c)>(mids),
                        nr = land.r,
                        nc = land.c,
                        bridgeLayer = bridgeLayer,
                        nl = baseLayer
                    };
                }
                cur = mid;
            }
            return null;
        }

        // Early upper-walkway levels keep the upper plane to a small part of the maze.
        // ...or, sometimes, the other way round: a "mostly upper" maze climbs early and keeps only a little ground.
        // Decided once per maze, so a rebuild (retry) keeps the same kind of maze.
        if (retryDepth == 0) buildUpperHeavy = cfg.upperHeavyChance > 0f && rng.NextDouble() < cfg.upperHeavyChance;
        // A mostly-upper maze that keeps failing to leave two clean ground dead ends for Start and End
        // gives up on being mostly upper, so it never ends up with Start or End upstairs.
        if (retryDepth >= 12) buildUpperHeavy = false;
        bool upperHeavy = buildUpperHeavy;
        float rampChance = upperHeavy ? Mathf.Max(cfg.rampChance, 0.35f) : cfg.rampChance;
        float rampPressure = upperHeavy ? Mathf.Max(cfg.rampPressure, 0.60f) : cfg.rampPressure;
        float rampFallback = upperHeavy ? 1f : cfg.rampFallback;
        int groundCellLimit = Mathf.Max(8, Mathf.RoundToInt(UPPER_HEAVY_GROUND_SHARE * cfg.rows * cfg.cols));
        bool GroundPlaneFull()
        {
            if (!upperHeavy) return false;
            int n = 0;
            for (int gr = 1; gr <= MaxRow; gr++)
                for (int gc = 1; gc <= MaxCol; gc++)
                    if ((GetSquare(gr, gc, LAYER_WIDE_BASE) & 0x0F) != 0) n++;
            return n >= groundCellLimit;
        }

        int upperCellLimit = Mathf.Max(4, Mathf.RoundToInt(cfg.upperShare * cfg.rows * cfg.cols));
        bool UpperPlaneFull()
        {
            if (upperHeavy || cfg.upperShare >= 1f) return false;
            int n = 0;
            for (int ur = 1; ur <= MaxRow; ur++)
                for (int uc = 1; uc <= MaxCol; uc++)
                    if ((GetSquare(ur, uc, LAYER_NARROW_BASE) & 0x0F) != 0 || (GetSquare(ur, uc, LAYER_NARROW_BRIDGE) & 0x0F) != 0) n++;
            return n >= upperCellLimit;
        }

        List<GenMove> GetAvailableMoves(int r, int c, int l, int lastDir, int stepsOnCurrentPlane)
        {
            int otherPlaneBase = (l == LAYER_WIDE_BASE) ? LAYER_NARROW_BASE : LAYER_WIDE_BASE;
            var moves = new List<GenMove>();
            bool curIsRamp = IsRamp(r, c);
            // Once the upper plane has its share, stop climbing and stop extending walkways (except to land off a ramp).
            bool upperFull = UpperPlaneFull();
            bool groundFull = GroundPlaneFull();
            bool blockUpperGrowth = (upperFull && l == LAYER_NARROW_BASE || groundFull && l == LAYER_WIDE_BASE) && !curIsRamp;
            int rampEntryMask = curIsRamp ? (GetSquare(r, c, otherPlaneBase) & 0x0F) : 0;

            int[] dirs = { 0, 1, 2, 3 };
            for (int i = 0; i < 4; i++)
            {
                int swap = rng.Next(i, 4);
                (dirs[i], dirs[swap]) = (dirs[swap], dirs[i]);
            }

            foreach (int dir in dirs)
            {
                // Always force stairs/ramps to go straight through (exit direction must be opposite the ramp entry side)
                if (curIsRamp && (rampEntryMask & (1 << DirOpp(dir))) == 0) continue;
                var (nr, nc) = StepCoord(r, c, dir);
                if (nr < 1 || nr > MaxRow || nc < 1 || nc > MaxCol) continue;

                if (IsPlaneBaseFree(nr, nc, l) && !blockUpperGrowth)
                {
                    float turnBonus = (dir != lastDir) ? cfg.turnBonus : 0f;
                    float weaveBonus = (l == LAYER_NARROW_BASE && GetSquare(nr, nc, LAYER_WIDE_BASE) != 0) ? 0.25f : 0f;
                    moves.Add(new GenMove
                    {
                        type = "flat", dir = dir, nr = nr, nc = nc, nl = l,
                        priority = (float)rng.NextDouble() + turnBonus + weaveBonus
                    });
                }

                var br = blockUpperGrowth ? null : FindSamePlaneBridgeMove(r, c, l, dir);
                if (br != null)
                {
                    float chance = (l == LAYER_WIDE_BASE) ? cfg.bridgeChance : cfg.narrowBridgeChance;
                    float bridgeBoost = (rng.NextDouble() < chance) ? 1.35f : 0.40f;
                    br.priority = (float)rng.NextDouble() + bridgeBoost;
                    moves.Add(br);
                }

                if (cfg.allowNarrowPlane && !curIsRamp && !(upperFull && l == LAYER_WIDE_BASE) && !(groundFull && l == LAYER_NARROW_BASE) &&
                    nr > 1 && nr < MaxRow && nc > 1 && nc < MaxCol &&
                    IsCellCompletelyEmpty(nr, nc))
                {
                    var after = StepCoord(nr, nc, dir);
                    bool canExitRamp = IsPlaneBaseFree(after.r, after.c, otherPlaneBase) ||
                                       FindSamePlaneBridgeMove(nr, nc, otherPlaneBase, dir) != null;

                    if (canExitRamp)
                    {
                        bool shouldRamp = (groundFull && l == LAYER_WIDE_BASE) ||
                                          (rng.NextDouble() < rampChance) ||
                                          (stepsOnCurrentPlane >= 5 && rng.NextDouble() < rampPressure);
                        float rampBoost = shouldRamp ? 0.90f : -0.30f;
                        if (shouldRamp || rng.NextDouble() < rampFallback)
                        moves.Add(new GenMove
                        {
                            type = "ramp_step", dir = dir, nr = nr, nc = nc, nl = otherPlaneBase,
                            priority = (float)rng.NextDouble() + rampBoost
                        });
                    }
                }
            }
            return moves;
        }

        var activeNodes = new List<NodePos>();
        var allCarvedNodes = new List<NodePos>();

        int seedR = 1, seedC = rng.Next(3, MaxCol - 2);
        var seedNode = new NodePos(seedR, seedC, LAYER_WIDE_BASE);
        activeNodes.Add(seedNode);
        allCarvedNodes.Add(seedNode);

        int maxStepsPerBurst = Mathf.Max(1, cfg.burstSteps);
        int numWalks = Mathf.Max(6, Mathf.RoundToInt(cfg.walksPer100 * cfg.rows * cfg.cols / 100f));

        for (int walkIdx = 0; walkIdx < numWalks && activeNodes.Count > 0; walkIdx++)
        {
            int pickIdx = rng.Next(activeNodes.Count);
            NodePos origin = activeNodes[pickIdx];
            int r = origin.r, c = origin.c, l = origin.layer;

            if (IsRamp(r, c) &&
                (GetSquare(r, c, LAYER_WIDE_BASE) & 0x0F) != 0 &&
                (GetSquare(r, c, LAYER_NARROW_BASE) & 0x0F) != 0)
            {
                activeNodes.RemoveAt(pickIdx);
                continue;
            }

            int lastDir = -1, stepsOnCurrentPlane = 0, burstSteps = 0;

            while (burstSteps < maxStepsPerBurst || IsRamp(r, c))
            {
                var moves = GetAvailableMoves(r, c, l, lastDir, stepsOnCurrentPlane);
                if (moves.Count == 0)
                {
                    if (IsRamp(r, c) && (GetSquare(r, c, l) & 0x0F) == 0)
                    {
                        PutSquare(r, c, LAYER_WIDE_BASE, GetSquare(r, c, LAYER_WIDE_BASE) & ~0x80);
                        PutSquare(r, c, LAYER_NARROW_BASE, GetSquare(r, c, LAYER_NARROW_BASE) & ~0x80);
                    }
                    activeNodes.RemoveAll(n => n.r == r && n.c == c && n.layer == l);
                    break;
                }

                moves.Sort((a, b) => b.priority.CompareTo(a.priority));
                GenMove pick = moves[0];
                lastDir = pick.dir;
                burstSteps++;

                if (pick.type == "flat")
                {
                    MarkSquare(r, c, l, pick.dir);
                    MarkSquare(pick.nr, pick.nc, pick.nl, DirOpp(pick.dir));
                    r = pick.nr; c = pick.nc; l = pick.nl;
                    stepsOnCurrentPlane++;
                    var node = new NodePos(r, c, l);
                    activeNodes.Add(node);
                    allCarvedNodes.Add(node);
                }
                else if (pick.type == "ramp_step")
                {
                    MarkSquare(r, c, l, pick.dir);
                    MarkSquare(pick.nr, pick.nc, l, DirOpp(pick.dir));
                    MarkSquare(pick.nr, pick.nc, LAYER_WIDE_BASE, 7);
                    MarkSquare(pick.nr, pick.nc, LAYER_NARROW_BASE, 7);
                    r = pick.nr; c = pick.nc; l = pick.nl;
                    stepsOnCurrentPlane = 0;
                }
                else if (pick.type == "bridge")
                {
                    MarkSquare(r, c, l, pick.dir);
                    foreach (var mid in pick.mids)
                    {
                        MarkSquare(mid.r, mid.c, pick.bridgeLayer, DirOpp(pick.dir));
                        MarkSquare(mid.r, mid.c, pick.bridgeLayer, pick.dir);
                    }
                    MarkSquare(pick.nr, pick.nc, pick.nl, DirOpp(pick.dir));
                    r = pick.nr; c = pick.nc; l = pick.nl;
                    stepsOnCurrentPlane += pick.mids.Count + 1;
                    var node = new NodePos(r, c, l);
                    activeNodes.Add(node);
                    allCarvedNodes.Add(node);
                }
            }
        }

        // Loops: open a few walls between plain ground cells that are far apart along the maze,
        // so early levels have more than one route and a wrong turn is not a long backtrack.
        // Custom mazes (keepRoute) open theirs after Start and End are placed, and only where the route stays long.
        bool IsPlainGround(int r, int c) =>
            r >= 1 && r <= MaxRow && c >= 1 && c <= MaxCol && !IsRamp(r, c) &&
            (GetSquare(r, c, LAYER_WIDE_BASE) & 0x0F) != 0 &&
            GetSquare(r, c, LAYER_WIDE_BRIDGE) == 0 &&
            GetSquare(r, c, LAYER_NARROW_BASE) == 0 &&
            GetSquare(r, c, LAYER_NARROW_BRIDGE) == 0;

        // Is b at most `limit` moves from a? (a search that stops at that depth, so it stays cheap)
        bool ReachableWithin(NodePos a, NodePos b, int limit)
        {
            var seen = new HashSet<(int, int, int)> { (a.r, a.c, a.layer) };
            var frontier = new List<NodePos> { a };
            for (int depth = 0; depth < limit && frontier.Count > 0; depth++)
            {
                var next = new List<NodePos>();
                foreach (var cur in frontier)
                    for (int dir = 0; dir < 4; dir++)
                    {
                        var stepOpt = CanMove(cur.r, cur.c, cur.layer, dir);
                        if (!stepOpt.HasValue) continue;
                        var s = stepOpt.Value;
                        if (s.r == b.r && s.c == b.c && s.layer == b.layer) return true;
                        if (seen.Add((s.r, s.c, s.layer))) next.Add(new NodePos(s.r, s.c, s.layer));
                    }
                frontier = next;
            }
            return false;
        }

        bool IsEndCell(int r, int c) => (r == StartPos.r && c == StartPos.c) || (r == EndPos.r && c == EndPos.c);

        void OpenLoops(int count, RouteGuard guard)
        {
            var wallCandidates = new List<(int r, int c, int d)>();
            for (int r = 1; r <= MaxRow; r++)
                for (int c = 1; c <= MaxCol; c++)
                {
                    if (!IsPlainGround(r, c) || (guard != null && IsEndCell(r, c))) continue;
                    foreach (int d in new[] { DIR_RIGHT, DIR_DOWN })
                    {
                        var (nr, nc) = StepCoord(r, c, d);
                        if (guard != null && IsEndCell(nr, nc)) continue;
                        if (IsPlainGround(nr, nc) && !MemberOf(d, r, c, LAYER_WIDE_BASE))
                            wallCandidates.Add((r, c, d));
                    }
                }

            int minLoopLen = Mathf.Max(6, (MaxRow + MaxCol) / 3);
            int opened = 0, attempts = 0;
            while (opened < count && wallCandidates.Count > 0 && attempts < Mathf.Max(60, count * 15))
            {
                attempts++;
                int idx = rng.Next(wallCandidates.Count);
                var w = wallCandidates[idx];
                wallCandidates.RemoveAt(idx);
                var (nr, nc) = StepCoord(w.r, w.c, w.d);
                if (ReachableWithin(new NodePos(w.r, w.c, LAYER_WIDE_BASE), new NodePos(nr, nc, LAYER_WIDE_BASE), minLoopLen - 1)) continue;
                // Cheap test first: Ok leaves the route as it is, Reject would cut it too short
                var verdict = guard != null ? guard.Judge(w.r, w.c, nr, nc) : RouteVerdict.Ok;
                if (verdict == RouteVerdict.Reject) continue;
                MarkSquare(w.r, w.c, LAYER_WIDE_BASE, w.d);
                MarkSquare(nr, nc, LAYER_WIDE_BASE, DirOpp(w.d));
                if (verdict == RouteVerdict.Check && !guard.Check())
                {
                    PutSquare(w.r, w.c, LAYER_WIDE_BASE, GetSquare(w.r, w.c, LAYER_WIDE_BASE) & ~(1 << w.d));
                    PutSquare(nr, nc, LAYER_WIDE_BASE, GetSquare(nr, nc, LAYER_WIDE_BASE) & ~(1 << DirOpp(w.d)));
                    continue;
                }
                guard?.Opened();
                opened++;
            }
        }

        if (cfg.loops > 0 && !cfg.keepRoute) OpenLoops(cfg.loops, null);

        // Does the route from a to b pass through the features this level is meant to teach?
        bool MeetsCrossingRequirement(NodePos a, NodePos b)
        {
            if (cfg.crossTunnels <= 0 && cfg.crossRamps <= 0 && cfg.crossUpperTunnels <= 0) return true;
            var path = FindShortestPath(a, b);
            var tunnelCells = new HashSet<(int, int)>();
            var upperTunnelCells = new HashSet<(int, int)>();
            var rampCells = new HashSet<(int, int)>();
            foreach (var n in path)
            {
                if (IsRamp(n.r, n.c)) { rampCells.Add((n.r, n.c)); continue; }
                int baseL = BaseLayerOfPlane(n.layer);
                int bridgeL = BridgeLayerOfPlane(n.layer);
                bool isTunnel = (GetSquare(n.r, n.c, baseL) & 0x0F) != 0 && (GetSquare(n.r, n.c, bridgeL) & 0x0F) != 0;
                if (!isTunnel) continue;
                tunnelCells.Add((n.r, n.c));
                if (baseL == LAYER_NARROW_BASE) upperTunnelCells.Add((n.r, n.c));
            }
            return tunnelCells.Count >= cfg.crossTunnels &&
                   rampCells.Count >= cfg.crossRamps &&
                   upperTunnelCells.Count >= cfg.crossUpperTunnels;
        }

        // The player spawns at Start facing out of its dead end. Is End within 3 cells straight ahead (at most
        // one cell off to the side)? The maze walls are low, so it can be seen over them.
        bool EndInSightAhead(NodePos start, NodePos end)
        {
            int m = GetSquare(start.r, start.c, LAYER_WIDE_BASE) & 0x0F;
            int d = (m == 1) ? 0 : (m == 2) ? 1 : (m == 4) ? 2 : (m == 8) ? 3 : -1;
            if (d < 0) return false;
            var (fr, fc) = StepCoord(0, 0, d);
            int dr = end.r - start.r, dc = end.c - start.c;
            int ahead = dr * fr + dc * fc;
            int side = Mathf.Abs(dr * fc - dc * fr);
            return ahead >= 1 && ahead <= 3 && side <= 1;
        }

        bool IsSurprisePair(NodePos a, NodePos b)
        {
            bool backToBack = Mathf.Abs(a.r - b.r) + Mathf.Abs(a.c - b.c) == 1;
            return backToBack || EndInSightAhead(a, b) || EndInSightAhead(b, a);
        }

        // Select Start (●) and End (■) dead-ends
        List<NodePos> CollectCleanWideDeadEnds()
        {
            var list = new List<NodePos>();
            for (int r = 1; r <= MaxRow; r++)
            {
                for (int c = 1; c <= MaxCol; c++)
                {
                    if (IsRamp(r, c)) continue;
                    if ((GetSquare(r, c, LAYER_WIDE_BRIDGE) & 0x0F) != 0) continue;
                    if ((GetSquare(r, c, LAYER_NARROW_BASE) & 0x0F) != 0) continue;
                    if ((GetSquare(r, c, LAYER_NARROW_BRIDGE) & 0x0F) != 0) continue;
                    int mask = GetSquare(r, c, LAYER_WIDE_BASE) & 0x0F;
                    if (mask == 1 || mask == 2 || mask == 4 || mask == 8)
                        list.Add(new NodePos(r, c, LAYER_WIDE_BASE));
                }
            }
            return list;
        }

        var wideDeadEnds = CollectCleanWideDeadEnds();

        // Ported from the 2D Android build: if dense bridges/ramps left fewer than 2
        // unobstructed dead ends, carve clean 1-cell dead-end spurs into empty cells
        // instead of falling back to non-dead-end Start/End squares.
        if (wideDeadEnds.Count < 2)
        {
            var spurCandidates = new List<(int r, int c, int d, int nr, int nc)>();
            for (int r = 1; r <= MaxRow; r++)
            {
                for (int c = 1; c <= MaxCol; c++)
                {
                    if (IsRamp(r, c)) continue;
                    if ((GetSquare(r, c, LAYER_WIDE_BASE) & 0x0F) == 0) continue;
                    for (int d = 0; d < 4; d++)
                    {
                        var (nr, nc) = StepCoord(r, c, d);
                        if (IsCellCompletelyEmpty(nr, nc))
                            spurCandidates.Add((r, c, d, nr, nc));
                    }
                }
            }
            while (wideDeadEnds.Count < 2 && spurCandidates.Count > 0)
            {
                int idx = rng.Next(spurCandidates.Count);
                var pick = spurCandidates[idx];
                spurCandidates.RemoveAt(idx);
                if (!IsCellCompletelyEmpty(pick.nr, pick.nc)) continue;
                MarkSquare(pick.r, pick.c, LAYER_WIDE_BASE, pick.d);
                MarkSquare(pick.nr, pick.nc, LAYER_WIDE_BASE, DirOpp(pick.d));
                wideDeadEnds = CollectCleanWideDeadEnds();
            }
        }

        Dictionary<(int r, int c, int layer), int> ComputeMoveDistancesFrom(NodePos origin)
        {
            var distMap = new Dictionary<(int r, int c, int layer), int>();
            distMap[(origin.r, origin.c, origin.layer)] = 0;
            var q = new Queue<(NodePos pos, int d)>();
            q.Enqueue((origin, 0));
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                for (int dir = 0; dir < 4; dir++)
                {
                    var stepOpt = CanMove(cur.pos.r, cur.pos.c, cur.pos.layer, dir);
                    if (!stepOpt.HasValue) continue;
                    var step = stepOpt.Value;
                    var key = (step.r, step.c, step.layer);
                    if (!distMap.ContainsKey(key))
                    {
                        distMap[key] = cur.d + 1;
                        q.Enqueue((new NodePos(step.r, step.c, step.layer), cur.d + 1));
                    }
                }
            }
            return distMap;
        }

        int minSolutionMoves = Mathf.Max(8, Mathf.FloorToInt((MaxRow + MaxCol) * cfg.minMult));
        bool useFarthestGround = false;

        if (wideDeadEnds.Count >= 2)
        {
            var longPairs = new List<(NodePos a, NodePos b, int moves, int score)>();
            (NodePos a, NodePos b, int moves, int score) bestPair = default;
            int bestMoves = -1;

            for (int i = 0; i < wideDeadEnds.Count; i++)
            {
                NodePos a = wideDeadEnds[i];
                var distMap = ComputeMoveDistancesFrom(a);
                for (int j = i + 1; j < wideDeadEnds.Count; j++)
                {
                    NodePos b = wideDeadEnds[j];
                    if (!distMap.TryGetValue((b.r, b.c, b.layer), out int moves)) continue;
                    bool aBorder = (a.r <= 2 || a.r >= MaxRow - 1 || a.c <= 2 || a.c >= MaxCol - 1);
                    bool bBorder = (b.r <= 2 || b.r >= MaxRow - 1 || b.c <= 2 || b.c >= MaxCol - 1);
                    int score = moves + (aBorder ? 4 : 0) + (bBorder ? 4 : 0);
                    if (moves > bestMoves || (moves == bestMoves && score > bestPair.score))
                    {
                        bestMoves = moves;
                        bestPair = (a, b, moves, score);
                    }
                    if (moves >= minSolutionMoves)
                    {
                        longPairs.Add((a, b, moves, score));
                    }
                }
            }

            if (longPairs.Count == 0 && retryDepth < 20)
            {
                MakeMazeFromConfig(cfg, retryDepth + 1);
                return;
            }

            var chosen = bestPair;
            if (longPairs.Count > 0)
            {
                longPairs.Sort((p, q) => q.score.CompareTo(p.score));
                int topCount = Mathf.Max(1, Mathf.CeilToInt(longPairs.Count * 0.35f));

                // Start and End close together are only fun when the way between them is long: never use one
                // whose route is short compared with the longest route in this maze.
                int longSurpriseMoves = Mathf.Max(minSolutionMoves, Mathf.CeilToInt(bestMoves * SURPRISE_MIN_SHARE));
                longPairs.RemoveAll(p => p.moves < longSurpriseMoves && IsSurprisePair(p.a, p.b));
                if (longPairs.Count == 0) longPairs.Add(bestPair);

                // Prefer a top pair whose route uses this level's features; then any long pair; else rebuild.
                // (The removal above can leave fewer pairs than topCount.)
                topCount = Mathf.Min(topCount, longPairs.Count);
                var order = new List<int>();
                for (int i = 0; i < topCount; i++) order.Add(i);
                for (int i = order.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (order[i], order[j]) = (order[j], order[i]); }
                for (int i = topCount; i < longPairs.Count; i++) order.Add(i);

                // Sometimes favour a "surprise" pair: Start and End back to back across one wall, or End in
                // sight just ahead of where the player spawns, with the long way round between them.
                if (rng.NextDouble() < SURPRISE_PAIR_CHANCE)
                {
                    var special = new List<int>();
                    for (int i = 0; i < longPairs.Count; i++)
                        if (longPairs[i].moves >= longSurpriseMoves && IsSurprisePair(longPairs[i].a, longPairs[i].b)) special.Add(i);
                    for (int i = special.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (special[i], special[j]) = (special[j], special[i]); }
                    var specialSet = new HashSet<int>(special);
                    order.RemoveAll(i => specialSet.Contains(i));
                    order.InsertRange(0, special);
                }

                int found = -1, checks = 0;
                foreach (int i in order)
                {
                    if (checks++ >= 150) break;
                    if (MeetsCrossingRequirement(longPairs[i].a, longPairs[i].b)) { found = i; break; }
                }
                if (found < 0 && retryDepth < 20)
                {
                    MakeMazeFromConfig(cfg, retryDepth + 1);
                    return;
                }
                chosen = longPairs[found >= 0 ? found : rng.Next(topCount)];
            }

            if (bestMoves >= 0 || longPairs.Count > 0)
            {
                bool flip = rng.NextDouble() < 0.5;
                // If End can be seen straight ahead from one of the two ends, start there.
                bool aSeesB = EndInSightAhead(chosen.a, chosen.b);
                bool bSeesA = EndInSightAhead(chosen.b, chosen.a);
                if (aSeesB != bSeesA) flip = bSeesA;
                StartPos = flip ? chosen.b : chosen.a;
                EndPos = flip ? chosen.a : chosen.b;
            }
            else
            {
                // No two dead ends are joined (a maze that split apart): use the last resort below
                useFarthestGround = true;
            }
        }
        else if (retryDepth < 20)
        {
            MakeMazeFromConfig(cfg, retryDepth + 1);
            return;
        }
        else
        {
            useFarthestGround = true;
        }
        if (useFarthestGround)
        {
            // Last resort: the two ground cells (nothing overhead, not a ramp) farthest apart.
            // Start and End always stay on the ground.
            var ground = new HashSet<(int r, int c, int layer)>();
            for (int r = 1; r <= MaxRow; r++)
                for (int c = 1; c <= MaxCol; c++)
                    if (!IsRamp(r, c) && (GetSquare(r, c, LAYER_WIDE_BASE) & 0x0F) != 0
                        && (GetSquare(r, c, LAYER_WIDE_BRIDGE) & 0x0F) == 0
                        && (GetSquare(r, c, LAYER_NARROW_BASE) & 0x0F) == 0
                        && (GetSquare(r, c, LAYER_NARROW_BRIDGE) & 0x0F) == 0)
                        ground.Add((r, c, LAYER_WIDE_BASE));

            NodePos FarthestGround(NodePos from)
            {
                NodePos best = from; int bestD = -1;
                foreach (var kv in ComputeMoveDistancesFrom(from))
                    if (kv.Value > bestD && ground.Contains(kv.Key)) { bestD = kv.Value; best = new NodePos(kv.Key.r, kv.Key.c, kv.Key.layer); }
                return best;
            }

            // The farthest-apart pair in each connected part of the maze; the longest of those wins.
            NodePos bestA = default, bestB = default;
            int bestD = 0;
            var visited = new HashSet<(int r, int c, int layer)>();
            foreach (var g in ground)
            {
                if (visited.Contains(g)) continue;
                var origin = new NodePos(g.r, g.c, g.layer);
                foreach (var k in ComputeMoveDistancesFrom(origin).Keys) visited.Add(k);
                visited.Add(g);
                NodePos a = FarthestGround(origin);
                NodePos b = FarthestGround(a);
                ComputeMoveDistancesFrom(a).TryGetValue((b.r, b.c, b.layer), out int d);
                if (d > bestD) { bestD = d; bestA = a; bestB = b; }
            }
            if (bestD > 0)
            {
                StartPos = bestA;
                EndPos = bestB;
            }
            else if (retryDepth < 60)
            {
                // No two ground cells are joined at all: keep trying for a usable maze
                MakeMazeFromConfig(cfg, retryDepth + 1);
                return;
            }
            else
            {
                StartPos = seedNode;
                EndPos = allCarvedNodes[allCarvedNodes.Count - 1];
            }
        }

        // Custom mazes: loops and crossroads come after Start and End, and are kept only where the route
        // stays at least 85% as long as before (otherwise they turn a long route into a short cut).
        RouteGuard routeGuard = null;
        if (cfg.keepRoute)
        {
            int routeBefore = FindShortestPath(StartPos, EndPos).Count - 1;
            int routeFloor = Mathf.Max(minSolutionMoves, Mathf.CeilToInt(routeBefore * 0.85f));
            // Move counts from Start and from End; a new opening between cells a and b can only shorten
            // the route if Start -> a -> b -> End (or the reverse) is shorter than it.
            Dictionary<(int r, int c, int layer), int> distS = null, distE = null;
            int routeNow = 0;
            void Refresh()
            {
                distS = ComputeMoveDistancesFrom(StartPos);
                distE = ComputeMoveDistancesFrom(EndPos);
                distS.TryGetValue((EndPos.r, EndPos.c, EndPos.layer), out routeNow);
            }
            Refresh();
            int Far(Dictionary<(int r, int c, int layer), int> m, int r, int c) =>
                m.TryGetValue((r, c, LAYER_WIDE_BASE), out int v) ? v : 1000000000;
            routeGuard = new RouteGuard
            {
                JudgeFn = (ar, ac, br, bc) =>
                {
                    int via = Mathf.Min(Far(distS, ar, ac) + 1 + Far(distE, br, bc), Far(distS, br, bc) + 1 + Far(distE, ar, ac));
                    if (via >= routeNow) return RouteVerdict.Ok;
                    return via < routeFloor ? RouteVerdict.Reject : RouteVerdict.Check;
                },
                CheckFn = () => FindShortestPath(StartPos, EndPos).Count - 1 >= routeFloor && MeetsCrossingRequirement(StartPos, EndPos),
                OpenedFn = Refresh
            };
            if (cfg.loops > 0) OpenLoops(cfg.loops, routeGuard);
        }

        int OpenCount(int m) => ((m >> 0) & 1) + ((m >> 1) & 1) + ((m >> 2) & 1) + ((m >> 3) & 1);
        bool Eligible(int r, int c) =>
            r >= 1 && r <= MaxRow && c >= 1 && c <= MaxCol && !IsRamp(r, c) && !IsCoveredTunnel(r, c) &&
            OpenCount(GetSquare(r, c, LAYER_WIDE_BASE) & 0x0F) >= 2 &&
            (GetSquare(r, c, LAYER_WIDE_BRIDGE) & 0x0F) == 0 &&
            (GetSquare(r, c, LAYER_NARROW_BASE) & 0x0F) == 0 &&
            (GetSquare(r, c, LAYER_NARROW_BRIDGE) & 0x0F) == 0;
        bool Eligible1(int r, int c) =>
            r >= 1 && r <= MaxRow && c >= 1 && c <= MaxCol && !IsRamp(r, c) && !IsCoveredTunnel(r, c) &&
            (GetSquare(r, c, LAYER_WIDE_BASE) & 0x0F) != 0 &&
            (GetSquare(r, c, LAYER_WIDE_BRIDGE) & 0x0F) == 0 &&
            (GetSquare(r, c, LAYER_NARROW_BASE) & 0x0F) == 0 &&
            (GetSquare(r, c, LAYER_NARROW_BRIDGE) & 0x0F) == 0;
        bool NextToCovered(int r, int c)
        {
            for (int d = 0; d < 4; d++) { var (nr, nc) = StepCoord(r, c, d); if (IsCoveredTunnel(nr, nc)) return true; }
            return false;
        }

        // Tree mazes almost never have 4-way junctions, so make covered crossroads by opening the missing
        // side of a 3-way junction onto a plain ground neighbour (never Start or End). Levels make one;
        // custom mazes may ask for several (each is kept only if the route stays right).
        int crossTries = cfg.crossroads <= 1 ? cfg.crossroads : cfg.crossroads * 4;
        for (int made = 0, tries = 0; made < cfg.crossroads && tries < crossTries; tries++)
        {
            var threeWays = new List<(int r, int c, int d)>();
            for (int r = 1; r <= MaxRow; r++)
                for (int c = 1; c <= MaxCol; c++)
                {
                    if (!Eligible(r, c) || NextToCovered(r, c)) continue;
                    int m = GetSquare(r, c, LAYER_WIDE_BASE) & 0x0F;
                    if (OpenCount(m) != 3) continue;
                    int d = 0; while ((m & (1 << d)) != 0) d++;
                    var (nr, nc) = StepCoord(r, c, d);
                    if (!Eligible1(nr, nc)) continue;
                    if ((nr == StartPos.r && nc == StartPos.c) || (nr == EndPos.r && nc == EndPos.c)) continue;
                    threeWays.Add((r, c, d));
                }
            if (threeWays.Count == 0) break;
            var t = threeWays[rng.Next(threeWays.Count)];
            var (tr, tc) = StepCoord(t.r, t.c, t.d);
            var verdict = routeGuard != null ? routeGuard.Judge(t.r, t.c, tr, tc) : RouteVerdict.Check;
            if (verdict == RouteVerdict.Reject) continue;
            MarkSquare(t.r, t.c, LAYER_WIDE_BASE, t.d);
            MarkSquare(tr, tc, LAYER_WIDE_BASE, DirOpp(t.d));
            // Keep it only if the route still teaches this level's features and stays long enough.
            bool kept = routeGuard != null
                ? (verdict == RouteVerdict.Ok || routeGuard.Check())
                : (MeetsCrossingRequirement(StartPos, EndPos) && FindShortestPath(StartPos, EndPos).Count - 1 >= minSolutionMoves);
            if (kept)
            {
                MarkSquare(t.r, t.c, LAYER_WIDE_BASE, COVERED_TUNNEL_BIT);
                made++;
                routeGuard?.Opened();
            }
            else
            {
                PutSquare(t.r, t.c, LAYER_WIDE_BASE, GetSquare(t.r, t.c, LAYER_WIDE_BASE) & ~(1 << t.d));
                PutSquare(tr, tc, LAYER_WIDE_BASE, GetSquare(tr, tc, LAYER_WIDE_BASE) & ~(1 << DirOpp(t.d)));
            }
        }

        // Ordinary covered tunnels over plain ground cells (2-, 3- or 4-way, corners included).
        // Crossroads are favoured because they are rare; some are placed on the route so the player meets them.
        if (cfg.normalTunnels > 0)
        {
            // Once non-Euclidean crossings exist, keep about as many ordinary covered tunnels, so from outside the
            // player can't tell which kind is ahead.
            int crossingCells = 0;
            for (int r = 1; r <= MaxRow; r++)
                for (int c = 1; c <= MaxCol; c++)
                    if ((GetSquare(r, c, LAYER_WIDE_BRIDGE) & 0x0F) != 0) crossingCells++;
            int normalTarget = Mathf.Max(cfg.normalTunnels, Mathf.RoundToInt(crossingCells * NORMAL_PER_CROSSING));
            int normalOnRoute = Mathf.Min(normalTarget, Mathf.Max(cfg.crossNormalTunnels, crossingCells > 0 ? 1 : 0));

            void PlaceFrom(List<(int r, int c)> pool, int count)
            {
                int placed = 0;
                while (placed < count && pool.Count > 0)
                {
                    // Weighted pick: 4-way x4, 3-way x2, 2-way x1
                    int total = 0;
                    foreach (var p in pool) total += 1 << (OpenCount(GetSquare(p.r, p.c, LAYER_WIDE_BASE) & 0x0F) - 2);
                    int pick = rng.Next(total), idx = 0;
                    for (; idx < pool.Count; idx++)
                    {
                        pick -= 1 << (OpenCount(GetSquare(pool[idx].r, pool[idx].c, LAYER_WIDE_BASE) & 0x0F) - 2);
                        if (pick < 0) break;
                    }
                    var cell = pool[Mathf.Min(idx, pool.Count - 1)];
                    pool.RemoveAt(Mathf.Min(idx, pool.Count - 1));
                    if (!Eligible(cell.r, cell.c) || NextToCovered(cell.r, cell.c)) continue;
                    MarkSquare(cell.r, cell.c, LAYER_WIDE_BASE, COVERED_TUNNEL_BIT);
                    placed++;
                }
            }

            var routePool = new List<(int r, int c)>();
            foreach (var n in FindShortestPath(StartPos, EndPos))
                if (n.layer == LAYER_WIDE_BASE && Eligible(n.r, n.c) && !routePool.Contains((n.r, n.c)))
                    routePool.Add((n.r, n.c));
            PlaceFrom(routePool, normalOnRoute);

            var allPool = new List<(int r, int c)>();
            for (int r = 1; r <= MaxRow; r++)
                for (int c = 1; c <= MaxCol; c++)
                    if (Eligible(r, c)) allPool.Add((r, c));
            int already = 0;
            for (int r = 1; r <= MaxRow; r++)
                for (int c = 1; c <= MaxCol; c++)
                    if (IsCoveredTunnel(r, c)) already++;
            PlaceFrom(allPool, normalTarget - already);
        }

        PlayerPos = StartPos;
        PathHistory.Clear();
        PathHistory.Add(StartPos);
        SyncGridWithPathHistory(4);
    }

    public StepInfo? CanMove(int r, int c, int layer, int dir)
    {
        var (nr, nc) = StepCoord(r, c, dir);
        if (nr < 1 || nr > MaxRow || nc < 1 || nc > MaxCol) return null;
        int oppDir = DirOpp(dir);

        int baseL = BaseLayerOfPlane(layer);
        int otherPlaneBase = (baseL == LAYER_WIDE_BASE) ? LAYER_NARROW_BASE : LAYER_WIDE_BASE;

        int exitSubLayer = 0;
        if (MemberOf(dir, r, c, layer))
            exitSubLayer = layer;
        else if (IsRamp(r, c) && MemberOf(dir, r, c, otherPlaneBase))
            exitSubLayer = otherPlaneBase;
        else
            return null;

        int exitPlaneBase = BaseLayerOfPlane(exitSubLayer);
        int exitPlaneBridge = BridgeLayerOfPlane(exitSubLayer);

        // If moving along a bridge (or entering a bridge), check if the next cell continues the bridge on exitPlaneBridge first!
        if (!IsRamp(nr, nc) && MemberOf(oppDir, nr, nc, exitPlaneBridge))
        {
            return new StepInfo { r = nr, c = nc, layer = exitPlaneBridge, entryLayer = exitPlaneBridge };
        }

        // Otherwise check if the next cell connects on the plane's Base layer (1 or 3)
        if (MemberOf(oppDir, nr, nc, exitPlaneBase))
        {
            int landedLayer = exitPlaneBase;
            if (IsRamp(nr, nc))
            {
                int rampTargetBase = (exitPlaneBase == LAYER_WIDE_BASE) ? LAYER_NARROW_BASE : LAYER_WIDE_BASE;
                if ((GetSquare(nr, nc, rampTargetBase) & 0x0F) != 0)
                    landedLayer = rampTargetBase;
            }
            return new StepInfo { r = nr, c = nc, layer = landedLayer, entryLayer = exitPlaneBase };
        }

        return null;
    }

    // Call this when the player walks into an adjacent (targetR, targetC) cell in 3D space
    public bool TryStepToAdjacentCell(int targetR, int targetC)
    {
        int dr = targetR - PlayerPos.r;
        int dc = targetC - PlayerPos.c;
        if (Mathf.Abs(dr) + Mathf.Abs(dc) != 1) return false;

        int dir = -1;
        if (dc == -1) dir = DIR_LEFT;
        else if (dr == 1) dir = DIR_DOWN;
        else if (dc == 1) dir = DIR_RIGHT;
        else if (dr == -1) dir = DIR_UP;

        var stepOpt = CanMove(PlayerPos.r, PlayerPos.c, PlayerPos.layer, dir);
        if (!stepOpt.HasValue) return false;
        StepInfo step = stepOpt.Value;

        var nextNode = new NodePos(step.r, step.c, step.layer);

        // Once the maze is solved, allow the player to keep moving around without altering the winning breadcrumb trail!
        if (GameWon)
        {
            PlayerPos = nextNode;
            return true;
        }

        // Backtracking check: if stepping back into an earlier cell on our path, unwind the breadcrumb!
        int existingIdx = PathHistory.IndexOf(nextNode);
        if (existingIdx != -1)
        {
            PathHistory.RemoveRange(existingIdx + 1, PathHistory.Count - (existingIdx + 1));
            PlayerPos = nextNode;
        }
        else
        {
            PlayerPos = nextNode;
            PathHistory.Add(PlayerPos);
        }

        SyncGridWithPathHistory(4);
        if (PlayerPos.Equals(EndPos)) GameWon = true;
        return true;
    }

    public void SyncGridWithPathHistory(int flagBit = 4)
    {
        for (int r = 1; r <= MaxRow; r++)
            for (int c = 1; c <= MaxCol; c++)
                for (int l = 1; l <= 4; l++)
                {
                    Maze[r, c, l] &= unchecked((byte)~0x30);
                    NibMask[r, c, l] = 0;
                }

        for (int i = 0; i < PathHistory.Count - 1; i++)
        {
            NodePos curr = PathHistory[i];
            NodePos next = PathHistory[i + 1];
            int dir = -1;
            if (next.c == curr.c - 1) dir = DIR_LEFT;
            else if (next.r == curr.r + 1) dir = DIR_DOWN;
            else if (next.c == curr.c + 1) dir = DIR_RIGHT;
            else if (next.r == curr.r - 1) dir = DIR_UP;

            if (dir != -1)
            {
                var stepOpt = CanMove(curr.r, curr.c, curr.layer, dir);
                if (stepOpt.HasValue)
                {
                    StepInfo step = stepOpt.Value;
                    int otherPlaneBase = (BaseLayerOfPlane(curr.layer) == LAYER_WIDE_BASE) ? LAYER_NARROW_BASE : LAYER_WIDE_BASE;
                    int outLayer = MemberOf(dir, curr.r, curr.c, curr.layer) ? curr.layer : otherPlaneBase;

                    MarkSquare(curr.r, curr.c, outLayer, flagBit);
                    NibMask[curr.r, curr.c, outLayer] |= (byte)(1 << dir);
                    if (IsRamp(curr.r, curr.c))
                    {
                        MarkSquare(curr.r, curr.c, LAYER_WIDE_BASE, flagBit);
                        MarkSquare(curr.r, curr.c, LAYER_NARROW_BASE, flagBit);
                    }

                    int inLayer = step.entryLayer;
                    MarkSquare(step.r, step.c, inLayer, flagBit);
                    NibMask[step.r, step.c, inLayer] |= (byte)(1 << DirOpp(dir));
                    if (IsRamp(step.r, step.c))
                    {
                        MarkSquare(step.r, step.c, LAYER_WIDE_BASE, flagBit);
                        MarkSquare(step.r, step.c, LAYER_NARROW_BASE, flagBit);
                    }
                }
            }
        }
    }

    public List<NodePos> FindShortestPathToEnd()
    {
        var fullSolution = FindShortestPath(StartPos, EndPos);
        if (fullSolution.Count == 0 || PathHistory.Count == 0)
            return fullSolution;

        var indexMap = new Dictionary<NodePos, int>(fullSolution.Count);
        for (int i = 0; i < fullSolution.Count; i++)
            indexMap[fullSolution[i]] = i;

        for (int k = PathHistory.Count - 1; k >= 0; k--)
        {
            if (indexMap.TryGetValue(PathHistory[k], out int solIdx))
                return fullSolution.GetRange(solIdx, fullSolution.Count - solIdx);
        }
        return fullSolution;
    }

    public List<NodePos> FindShortestPath(NodePos fromNode, NodePos toNode)
    {
        var visited = new HashSet<NodePos>();
        var parentMap = new Dictionary<NodePos, NodePos>();
        var queue = new Queue<NodePos>();

        visited.Add(fromNode);
        queue.Enqueue(fromNode);

        bool found = false;
        while (queue.Count > 0)
        {
            NodePos cur = queue.Dequeue();
            if (cur.Equals(toNode))
            {
                found = true;
                break;
            }

            for (int dir = 0; dir < 4; dir++)
            {
                var stepOpt = CanMove(cur.r, cur.c, cur.layer, dir);
                if (stepOpt.HasValue)
                {
                    NodePos next = new NodePos(stepOpt.Value.r, stepOpt.Value.c, stepOpt.Value.layer);
                    if (visited.Add(next))
                    {
                        parentMap[next] = cur;
                        queue.Enqueue(next);
                    }
                }
            }
        }

        var path = new List<NodePos>();
        if (!found) return path;

        NodePos trace = toNode;
        while (!trace.Equals(fromNode))
        {
            path.Add(trace);
            trace = parentMap[trace];
        }
        path.Add(fromNode);
        path.Reverse();
        return path;
    }
}