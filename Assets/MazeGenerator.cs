using System.Collections.Generic;
using UnityEngine;

public class MazeGenerator : MonoBehaviour
{
    // Etapy curriculum
    public enum CurriculumStage
    {
        Empty,
        Straight,
        TwoTurns,
        WideEasy,
        WideMedium,
        RoomsLite,
        ImperfectEasy,
        ImperfectMedium,
        Full
    }

    [Header("Grid")]
    [Min(5)] public int width = 31;    // nieparzyste
    [Min(5)] public int height = 31;   // nieparzyste
    [Min(0.5f)] public float cellSize = 1.0f;
    public Vector3 origin = Vector3.zero;

    [Header("Prefabs / Scene refs")]
    public GameObject wallPrefab;      // prefab ściany, na warstwie Wall
    public Transform wallsParent;      // parent na ściany (np. "Walls")
    public MeshRenderer floorRenderer; // opcjonalnie podłoga //do usunięcia

    [Header("Random")]
    public int seed = 0;
    public bool randomSeedEachRun = true;

    [Header("Start behavior")]
    [Tooltip("Jeśli true, wygeneruje mapę w Start(). Jeśli false, generuj z Agenta (polecane).")]
    public bool generateOnStart = false;
    public CurriculumStage startStage = CurriculumStage.Full;

    // true = przejście (wolne), false = ściana
    public bool[,] walkable; // [x,z]

    private readonly Vector2Int[] dirs2 = { new(0, 2), new(0, -2), new(2, 0), new(-2, 0) };
    private System.Random rng;

    // ---------------- DEBUG ----------------
    [Header("Debug: Gizmos")]
    public bool debugDrawGizmos = true;
    public bool debugDrawOnlyWalls = true;
    public Color gizmoWallColor = Color.red;

    [Header("Debug: Validate logic vs physics")]
    [Tooltip("Jeśli true, po każdym AfterBuild odpali ValidateWalkableVsWorld().")]
    public bool debugValidateWalkableVsWorld = false;

    [Min(1)] public int debugValidationSamples = 200;

    [Tooltip("Warstwa ścian (LayerMask) używana do CheckBox.")]
    public LayerMask wallMask;

    [Tooltip("Y środka CheckBox (w świecie) względem CellCenterWorld(). 0.5 zwykle pasuje do cube 1m wysokości na y=0.5.")]
    public float validateCenterYOffset = 0.5f;

    [Tooltip("Half-extents dla CheckBox. Ustawiamy mniejsze niż cellSize/2 żeby nie łapać sąsiednich ścian.")]
    public Vector3 validateHalfExtents = new Vector3(0.20f, 0.49f, 0.20f);

    [Tooltip("Jeśli true, loguje każdą niezgodność w konsoli.")]
    public bool debugLogMismatches = true;

    // ---------------- WALL POOLING ----------------
    [Header("Performance / Safety")]
    [Tooltip("Jeśli true, w PlayMode NIE używamy Destroy() na ścianach - tylko pooling.")]
    public bool useWallPoolingInPlayMode = true;

    private readonly List<GameObject> wallPool = new(); //nie wiedziałem że istnieje funckja pod to w nowych wersjach :P
    private int poolCursor = 0;

    // ---------------- UNITY ----------------

    private void Awake()
    {
        InitRng();
    }

    private void Start()
    {
        if (generateOnStart)
            Regenerate(startStage);
    }

    private void OnDestroy()
    {
        // W edit mode posprzątaj twardo
        if (!Application.isPlaying)
            ClearWalls(immediate: true);
    }

    private void InitRng()
    {
        if (randomSeedEachRun) seed = UnityEngine.Random.Range(int.MinValue, int.MaxValue);
        rng = new System.Random(seed);
    }

    private void OnDrawGizmos()
    {
        if (!debugDrawGizmos) return;
        if (walkable == null) return;

        Gizmos.color = gizmoWallColor;

        for (int x = 0; x < width; x++)
            for (int z = 0; z < height; z++)
            {
                bool isWall = !walkable[x, z];
                if (debugDrawOnlyWalls && !isWall) continue;

                if (isWall)
                {
                    Vector3 c = CellCenterWorld(new Vector2Int(x, z), y: 0.5f);
                    Gizmos.DrawWireCube(c, Vector3.one * cellSize);
                }
            }
    }

    // ---------------- PUBLIC API ----------------

    public void Regenerate() => Regenerate(CurriculumStage.Full);

    public void Regenerate(CurriculumStage stage)
    {
        InitRng();
        ClearAndInitGrid();

        if (stage == CurriculumStage.Empty) { BuildEmpty(); AfterBuild(); return; }
        if (stage == CurriculumStage.Straight) { BuildStraightCorridor(); AfterBuild(); return; }
        if (stage == CurriculumStage.TwoTurns) { BuildTwoTurns(); AfterBuild(); return; }
        if (stage == CurriculumStage.WideEasy) { BuildWideEasyMap(); AfterBuild(); return; }

        var profile = GetProfile(stage);

        RegenerateFullCore();

        if (profile.rooms > 0) Post_Rooms(profile.rooms, profile.roomSizeMin, profile.roomSizeMax);
        if (profile.widen > 0) Post_Widen(profile.widen);
        if (profile.randomBreaks > 0) Post_RandomBreaks(profile.randomBreaks);

        AfterBuild();
    }

    // ---------------- PROFILES ----------------

    private struct MazeProfile
    {
        public int widen;
        public int randomBreaks;
        public int rooms;
        public int roomSizeMin;
        public int roomSizeMax;
    }

    private MazeProfile GetProfile(CurriculumStage stage)
    {
        switch (stage)
        {
            case CurriculumStage.WideMedium:
                return new MazeProfile { widen = 2, randomBreaks = 20, rooms = 0, roomSizeMin = 0, roomSizeMax = 0 };

            case CurriculumStage.RoomsLite:
                return new MazeProfile { widen = 1, randomBreaks = 12, rooms = 4, roomSizeMin = 3, roomSizeMax = 7 };

            case CurriculumStage.ImperfectEasy:
                return new MazeProfile { widen = 0, randomBreaks = 18, rooms = 0, roomSizeMin = 0, roomSizeMax = 0 };

            case CurriculumStage.ImperfectMedium:
                return new MazeProfile { widen = 0, randomBreaks = 8, rooms = 0, roomSizeMin = 0, roomSizeMax = 0 };

            case CurriculumStage.Full:
            default:
                return new MazeProfile { widen = 0, randomBreaks = 0, rooms = 0, roomSizeMin = 0, roomSizeMax = 0 };
        }
    }

    // ---------------- BUILD PIPELINE ----------------

    private void AfterBuild()
    {
        BuildWallsFromWalkable();
        UpdateFloorScale();

        Physics.SyncTransforms();

        if (debugValidateWalkableVsWorld)
            ValidateWalkableVsWorld(debugValidationSamples);
    }

    private void ClearAndInitGrid()
    {
        ClearWalls(immediate: !Application.isPlaying);

        if (width % 2 == 0) width++;
        if (height % 2 == 0) height++;

        walkable = new bool[width, height];
    }

    private void ClearWalls(bool immediate)
    {
        if (wallsParent == null) return;

        // PLAY MODE: pooling
        if (Application.isPlaying && useWallPoolingInPlayMode && !immediate)
        {
            for (int i = 0; i < wallPool.Count; i++)
                if (wallPool[i] != null)
                    wallPool[i].SetActive(false);

            poolCursor = 0;
            return;
        }

        // EDIT MODE / immediate: kasuje
        for (int i = wallsParent.childCount - 1; i >= 0; i--)
        {
            var go = wallsParent.GetChild(i).gameObject;
            if (immediate) DestroyImmediate(go);
            else Destroy(go);
        }

        if (!Application.isPlaying)
        {
            wallPool.Clear();
            poolCursor = 0;
        }
    }

    private void BuildWallsFromWalkable()
    {
        if (wallPrefab == null || wallsParent == null)
        {
            Debug.LogError("[MazeGenerator] Brak wallPrefab albo wallsParent.");
            return;
        }

        if (Application.isPlaying && useWallPoolingInPlayMode)
            poolCursor = 0;

        for (int x = 0; x < width; x++)
            for (int z = 0; z < height; z++)
            {
                if (walkable[x, z]) continue;

                Vector3 pos = CellCenterWorld(new Vector2Int(x, z), y: 0.5f);

                if (Application.isPlaying && useWallPoolingInPlayMode)
                {
                    GameObject w;

                    if (poolCursor < wallPool.Count && wallPool[poolCursor] != null)
                    {
                        w = wallPool[poolCursor];
                        w.transform.SetParent(wallsParent, true);
                        w.transform.SetPositionAndRotation(pos, Quaternion.identity);
                        w.SetActive(true);
                    }
                    else
                    {
                        w = Instantiate(wallPrefab, pos, Quaternion.identity, wallsParent);
                        wallPool.Add(w);
                    }

                    poolCursor++;
                }
                else
                {
                    Instantiate(wallPrefab, pos, Quaternion.identity, wallsParent);
                }
            }

        if (Application.isPlaying && useWallPoolingInPlayMode)
        {
            for (int i = poolCursor; i < wallPool.Count; i++)
                if (wallPool[i] != null)
                    wallPool[i].SetActive(false);
        }
    }

    private void UpdateFloorScale()
    {
        if (!floorRenderer) return;

        float sizeX = width * cellSize;
        float sizeZ = height * cellSize;

        Vector3 pos = origin + new Vector3(sizeX * 0.5f, floorRenderer.transform.position.y, sizeZ * 0.5f);
        floorRenderer.transform.position = pos;

        var s = floorRenderer.transform.localScale;
        floorRenderer.transform.localScale = new Vector3(sizeX, s.y, sizeZ);
    }

    // ---------------- MAZE GEN ----------------

    private void RegenerateFullCore()
    {
        var start = new Vector2Int(1, 1);
        walkable[start.x, start.y] = true;

        var stack = new Stack<Vector2Int>();
        stack.Push(start);

        while (stack.Count > 0)
        {
            var cur = stack.Peek();
            Shuffle(dirs2);

            bool carved = false;
            foreach (var d in dirs2)
            {
                var nxt = cur + d;
                if (!Inside(nxt) || walkable[nxt.x, nxt.y]) continue;

                var mid = cur + new Vector2Int(d.x / 2, d.y / 2);
                walkable[mid.x, mid.y] = true;
                walkable[nxt.x, nxt.y] = true;

                stack.Push(nxt);
                carved = true;
                break;
            }
            if (!carved) stack.Pop();
        }
    }

    private void BuildEmpty()
    {
        for (int x = 0; x < width; x++)
            for (int z = 0; z < height; z++)
                walkable[x, z] = true;
    }

    private void BuildStraightCorridor()
    {
        for (int x = 0; x < width; x++)
            for (int z = 0; z < height; z++)
                walkable[x, z] = false;

        bool horizontal = rng.NextDouble() < 0.5;
        int thick = (rng.Next(3, 6)) | 1;

        int mid = horizontal
            ? Mathf.Clamp((height / 2) | 1, 1, height - 2)
            : Mathf.Clamp((width / 2) | 1, 1, width - 2);

        if (horizontal)
        {
            for (int x = 1; x < width - 1; x++)
            {
                int jitter = rng.Next(-1, 2);
                for (int dz = -(thick / 2); dz <= (thick / 2); dz++)
                {
                    int z = Mathf.Clamp(mid + dz + jitter, 1, height - 2);
                    walkable[x, z] = true;
                }
            }
        }
        else
        {
            for (int z = 1; z < height - 1; z++)
            {
                int jitter = rng.Next(-1, 2);
                for (int dx = -(thick / 2); dx <= (thick / 2); dx++)
                {
                    int x = Mathf.Clamp(mid + dx + jitter, 1, width - 2);
                    walkable[x, z] = true;
                }
            }
        }
    }

    private void BuildTwoTurns()
    {
        for (int x = 0; x < width; x++)
            for (int z = 0; z < height; z++)
                walkable[x, z] = false;

        int turns = rng.Next(1, 4);
        int thick = 3;

        Vector2Int p = new Vector2Int(1, (height / 2) | 1);
        Vector2Int dir = rng.NextDouble() < 0.5 ? new(1, 0) : new(0, 1);

        void CarveBox(int cx, int cz)
        {
            for (int dx = -(thick / 2); dx <= (thick / 2); dx++)
                for (int dz = -(thick / 2); dz <= (thick / 2); dz++)
                {
                    int xx = Mathf.Clamp(cx + dx, 1, width - 2);
                    int zz = Mathf.Clamp(cz + dz, 1, height - 2);
                    walkable[xx, zz] = true;
                }
        }

        for (int seg = 0; seg < turns + 1; seg++)
        {
            int len = rng.Next(width / 4, width / 2);
            for (int i = 0; i < len; i++)
            {
                p += dir;
                if (!Inside(p)) break;
                CarveBox(p.x, p.y);
            }

            dir = (dir.x != 0)
                ? (rng.NextDouble() < 0.5 ? new(0, 1) : new(0, -1))
                : (rng.NextDouble() < 0.5 ? new(1, 0) : new(-1, 0));
        }
    }

    private void BuildWideEasyMap()
    {
        for (int x = 0; x < width; x++)
            for (int z = 0; z < height; z++)
                walkable[x, z] = true;

        int blocks = Mathf.Max(5, (width + height) / 6);
        for (int b = 0; b < blocks; b++)
        {
            int w = rng.Next(3, 7);
            int h = rng.Next(3, 7);
            int x0 = rng.Next(2, Mathf.Max(3, width - w - 2));
            int z0 = rng.Next(2, Mathf.Max(3, height - h - 2));

            for (int x = x0; x < x0 + w; x++)
                for (int z = z0; z < z0 + h; z++)
                    if (Inside(new Vector2Int(x, z)))
                        walkable[x, z] = false;
        }
    }

    // ---------------- POST PROCESS ----------------

    private void Post_Widen(int iterations)
    {
        for (int it = 0; it < iterations; it++)
        {
            var next = (bool[,])walkable.Clone();

            for (int x = 1; x < width - 1; x++)
                for (int z = 1; z < height - 1; z++)
                {
                    if (walkable[x, z]) continue;

                    int n = 0;
                    if (walkable[x + 1, z]) n++;
                    if (walkable[x - 1, z]) n++;
                    if (walkable[x, z + 1]) n++;
                    if (walkable[x, z - 1]) n++;

                    bool alongEW = walkable[x - 1, z] ^ walkable[x + 1, z];
                    bool alongNS = walkable[x, z - 1] ^ walkable[x, z + 1];

                    if ((alongEW ^ alongNS) && n == 1)
                    {
                        if (((x + z) & 1) == 0)
                            next[x, z] = true;
                    }
                }

            walkable = next;
        }
    }

    private void Post_RandomBreaks(int breaks)
    {
        var candidates = new List<Vector2Int>();

        for (int x = 1; x < width - 1; x++)
            for (int z = 1; z < height - 1; z++)
            {
                if (walkable[x, z]) continue;
                bool ns = walkable[x, z - 1] && walkable[x, z + 1] && !walkable[x - 1, z] && !walkable[x + 1, z];
                bool ew = walkable[x - 1, z] && walkable[x + 1, z] && !walkable[x, z - 1] && !walkable[x, z + 1];
                if (ns || ew) candidates.Add(new Vector2Int(x, z));
            }

        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }

        int take = Mathf.Min(breaks, candidates.Count);
        for (int i = 0; i < take; i++)
            walkable[candidates[i].x, candidates[i].y] = true;
    }

    private void Post_Rooms(int count, int sizeMin, int sizeMax)
    {
        sizeMin = Mathf.Max(3, sizeMin | 1);
        sizeMax = Mathf.Max(sizeMin, sizeMax | 1);

        for (int r = 0; r < count; r++)
        {
            int w = rng.Next(sizeMin, sizeMax + 1) | 1;
            int h = rng.Next(sizeMin, sizeMax + 1) | 1;
            int x0 = rng.Next(1, Mathf.Max(2, width - w - 1)) | 1;
            int z0 = rng.Next(1, Mathf.Max(2, height - h - 1)) | 1;

            for (int x = x0; x < x0 + w; x++)
                for (int z = z0; z < z0 + h; z++)
                    if (Inside(new Vector2Int(x, z)))
                        walkable[x, z] = true;
        }
    }

    // ---------------- GRID HELPERS ----------------

    public bool Inside(Vector2Int c) => c.x >= 0 && c.x < width && c.y >= 0 && c.y < height;
    public bool IsWalkable(Vector2Int c) => Inside(c) && walkable != null && walkable[c.x, c.y];

    public Vector3 WorldFromCell(Vector2Int c)
        => origin + new Vector3((c.x + 0.5f) * cellSize, 0f, (c.y + 0.5f) * cellSize);

    public Vector3 CellCenterWorld(Vector2Int c, float y = 0.5f)
        => WorldFromCell(c) + Vector3.up * y;

    public Vector2Int CellFromWorld(Vector3 w)
    {
        var local = w - origin;
        int x = Mathf.FloorToInt(local.x / cellSize);
        int z = Mathf.FloorToInt(local.z / cellSize);
        x = Mathf.Clamp(x, 0, width - 1);
        z = Mathf.Clamp(z, 0, height - 1);
        return new Vector2Int(x, z);
    }

    public Vector3 SnapWorldToCellCenter(Vector3 w, float y = 0.5f)
    {
        var c = CellFromWorld(w);
        return CellCenterWorld(c, y);
    }

    public Vector2Int GetRandomFreeCell()
    {
        for (int i = 0; i < 4000; i++)
        {
            int x = rng.Next(1, width - 1);
            int z = rng.Next(1, height - 1);
            if (walkable[x, z]) return new Vector2Int(x, z);
        }
        return new Vector2Int(1, 1);
    }

    private Vector2Int GetRandomFreeCellOdd()
    {
        for (int i = 0; i < 4000; i++)
        {
            int x = rng.Next(1, width - 1);
            int z = rng.Next(1, height - 1);
            if ((x & 1) == 1 && (z & 1) == 1 && walkable[x, z]) return new Vector2Int(x, z);
        }
        return new Vector2Int(1, 1);
    }

    // ---------------- SPAWN PAIRS ----------------

    public bool TryPickAgentAndGoal(int minManhattan, int straightLength, int maxAttempts,
        out Vector3 agentPos, out Vector3 goalPos)
    {
        if (straightLength >= 2 &&
            TryGetPairWithStraightStart(minManhattan, straightLength, maxAttempts, out agentPos, out goalPos))
            return true;

        return TryGetRandomReachablePair(minManhattan, maxAttempts, out agentPos, out goalPos);
    }

    public bool TryGetPairWithStraightStart(int minManhattan, int straightLength, int maxAttempts,
        out Vector3 agentPos, out Vector3 goalPos)
    {
        agentPos = goalPos = Vector3.zero;

        if (straightLength < 2)
            return TryGetRandomReachablePair(minManhattan, maxAttempts, out agentPos, out goalPos);

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            var aCell = GetRandomFreeCellOdd();
            if (!IsWalkable(aCell)) continue;

            var dir2 = PickDirectionForStraight(aCell, straightLength);
            if (dir2 == Vector2Int.zero) continue;

            
            if (!TryAdvanceAlongExistingCorridor(aCell, dir2, straightLength, out var endCell))
                continue;

            //próbuj znaleźć cel dalej w tym samym kierunku, ale bez ruszania walkable
            Vector2Int gCell = TryFindGoalAlongExistingLine(endCell, dir2, minManhattan) ?? GetRandomFreeCell();

            if (Manhattan(aCell, gCell) < minManhattan) continue;
            if (!Reachable(aCell, gCell)) continue;

            agentPos = CellCenterWorld(aCell, 0.5f);
            goalPos = CellCenterWorld(gCell, 0.5f);
            return true;
        }

        var fa = new Vector2Int(1, 1);
        var fg = new Vector2Int(width - 2, height - 2);
        agentPos = CellCenterWorld(fa, 0.5f);
        goalPos = CellCenterWorld(fg, 0.5f);
        return false;
    }

    public bool TryGetRandomReachablePair(int minManhattan, int maxAttempts,
        out Vector3 agentPos, out Vector3 goalPos)
    {
        agentPos = goalPos = Vector3.zero;
        minManhattan = Mathf.Clamp(minManhattan, 2, width + height - 4);

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            var a = GetRandomFreeCell();

            Vector2Int g;
            int inner = 0;
            do
            {
                g = GetRandomFreeCell();
                inner++;
                if (inner > 4000) break;
            } while (Manhattan(a, g) < minManhattan);

            if (Reachable(a, g))
            {
                agentPos = CellCenterWorld(a, 0.5f);
                goalPos = CellCenterWorld(g, 0.5f);
                return true;
            }
        }

        var fa = new Vector2Int(1, 1);
        var fg = new Vector2Int(width - 2, height - 2);
        agentPos = CellCenterWorld(fa, 0.5f);
        goalPos = CellCenterWorld(fg, 0.5f);
        return false;
    }

    // ---------------- GEODESIC / BFS ----------------

    public bool Reachable(Vector2Int start, Vector2Int goal)
    {
        if (!IsWalkable(start) || !IsWalkable(goal)) return false;
        var q = new Queue<Vector2Int>();
        var seen = new bool[width, height];
        q.Enqueue(start);
        seen[start.x, start.y] = true;

        var nbs = new Vector2Int[] { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };
        while (q.Count > 0)
        {
            var p = q.Dequeue();
            if (p == goal) return true;
            foreach (var d in nbs)
            {
                var s = p + d;
                if (!Inside(s) || seen[s.x, s.y] || !walkable[s.x, s.y]) continue;
                seen[s.x, s.y] = true;
                q.Enqueue(s);
            }
        }
        return false;
    }

    private int Manhattan(Vector2Int a, Vector2Int b) => Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);

    private void Shuffle(Vector2Int[] a)
    {
        for (int i = a.Length - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (a[i], a[j]) = (a[j], a[i]);
        }
    }

    private Vector2Int PickDirectionForStraight(Vector2Int start, int steps2)
    {
        var cand = new List<Vector2Int> { new(2, 0), new(-2, 0), new(0, 2), new(0, -2) };
        for (int i = cand.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (cand[i], cand[j]) = (cand[j], cand[i]);
        }

        foreach (var d in cand)
        {
            if (TryAdvanceAlongExistingCorridor(start, d, steps2, out _))
                return d;
        }
        return Vector2Int.zero;
    }

    //sprawdza czy da się iść prosto po ISTNIEJĄCYCH przejściach (bez carve)
    private bool TryAdvanceAlongExistingCorridor(Vector2Int start, Vector2Int dir2, int steps2, out Vector2Int endCell)
    {
        endCell = start;
        var cur = start;

        for (int i = 0; i < steps2; i++)
        {
            var mid = cur + new Vector2Int(dir2.x / 2, dir2.y / 2);
            var nxt = cur + dir2;

            if (!Inside(mid) || !Inside(nxt)) return false;
            if (!IsWalkable(mid) || !IsWalkable(nxt)) return false;

            cur = nxt;
        }

        endCell = cur;
        return true;
    }

    //próbuje znaleźć sensowny cel "dalej w linii" po istniejących przejściach
    private Vector2Int? TryFindGoalAlongExistingLine(Vector2Int from, Vector2Int dir2, int minManhattan)
    {
        int extra = Mathf.Max(2, minManhattan / 2);
        var cur = from;

        //idziemy do przodu dopóki jest przejście; wybieramy najdalszy punkt spełniający dystans
        Vector2Int? best = null;

        for (int i = 0; i < extra; i++)
        {
            var mid = cur + new Vector2Int(dir2.x / 2, dir2.y / 2);
            var nxt = cur + dir2;

            if (!Inside(mid) || !Inside(nxt)) break;
            if (!IsWalkable(mid) || !IsWalkable(nxt)) break;

            cur = nxt;
            best = cur;
        }

        return best;
    }

    // ---------------- DEBUG VALIDATION ----------------

    public void ValidateWalkableVsWorld(int samples = 200)
    {
        if (walkable == null)
        {
            Debug.LogWarning("[WALKABLE VALIDATION] walkable==null");
            return;
        }

        int errors = 0;

        for (int i = 0; i < samples; i++)
        {
            int x = Random.Range(0, width);
            int z = Random.Range(0, height);
            var c = new Vector2Int(x, z);

            bool logicWalkable = IsWalkable(c);

            Vector3 center = CellCenterWorld(c, y: validateCenterYOffset);

            bool physicsWall = Physics.CheckBox(
                center,
                validateHalfExtents,
                Quaternion.identity,
                wallMask,
                QueryTriggerInteraction.Ignore
            );

            // mismatch:
            // logicWalkable==true AND physicsWall==true (logika mówi wolne, świat mówi ściana)
            // logicWalkable==false AND physicsWall==false (logika mówi ściana, świat mówi wolne)
            if (logicWalkable == physicsWall)
            {
                errors++;
                if (debugLogMismatches)
                {
                    Debug.LogError($"[WALKABLE MISMATCH] cell={c} logicWalkable={logicWalkable} physicsWall={physicsWall}");
                }
            }
        }

        if (errors == 0)
            Debug.Log("[WALKABLE VALIDATION] OK – logic == world");
        else
            Debug.LogError($"[WALKABLE VALIDATION] ERRORS = {errors}/{samples}");
    }
}
