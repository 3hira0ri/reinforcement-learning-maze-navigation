using System.Collections.Generic;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

public class MoveToGoalAgent1 : Agent
{
    [Header("Debug")]
    public bool debugDrawCasts = false;
    public bool debugLogMoves = false;
    public bool debugSpawnChecks = false;

    [Header("Ray Debug (extended)")]
    [SerializeField] private bool debugDrawRayOriginMarkers = true;
    [SerializeField, Min(0f)] private float debugRayDrawDuration = 0.05f;
    [SerializeField] private bool debugWarnIfRayMaskEmpty = true;
    [SerializeField] private bool debugLogRayHitsOccasionally = false;
    [SerializeField, Min(1)] private int debugLogRayEveryNSteps = 100;

    [Header("Wall collision (physics validation)")]
    [SerializeField] private LayerMask wallMaskForOverlap;
    [SerializeField] private Vector3 agentHalfExtents = new Vector3(0.23f, 0.49f, 0.23f);
    [SerializeField] private float checkCenterYOffset = 0.5f;   // używane do boxcast/overlap
    [SerializeField] private float castSkin = 0.02f;

    [Header("Scene refs")]
    [SerializeField] private Transform targetTransform; // Tag: Finish
    [SerializeField] private MeshRenderer floorMeshRenderer;
    [SerializeField] private Material winMaterial;
    [SerializeField] private Material loseMaterial;
    [SerializeField] private Material defaultMaterial;

    [Header("Maze")]
    [SerializeField] private MazeGenerator maze;
    [SerializeField, Min(2)] private int minManhattanDistance = 12;
    [SerializeField, Min(0)] private int regenerateEveryNEpisodes = 25;

    private int episodeCounter = 0;

    public enum DifficultyMode { Auto, Forced }

    [Header("Difficulty control")]
    [SerializeField] private DifficultyMode difficultyMode = DifficultyMode.Auto;
    [SerializeField] private MazeGenerator.CurriculumStage forcedStage = MazeGenerator.CurriculumStage.Full;

    [Header("Auto-difficulty (SR-gated)")]
    [SerializeField, Range(0.0f, 1.0f)] private float promoteAtSR = 0.92f;
    [SerializeField, Range(0.0f, 1.0f)] private float demoteAtSR = 0.30f;
    [SerializeField, Min(10)] private int minEpisodesPerStage = 80;
    [SerializeField, Min(1)] private int srWindow = 200;
    [SerializeField] private bool allowDemotion = true;
    [SerializeField, Min(0)] private int stageChangeCooldown = 100;
    [SerializeField, Min(1)] private int recentWindow = 100;

    private readonly Queue<int> srQueue = new();
    private readonly Queue<int> recentSR = new();
    private float rollingSR = 0f;
    private int episodesSinceStageChange = 0;
    private int episodesOnStage = 0;
    private int successesOnStage = 0;

    private static readonly MazeGenerator.CurriculumStage[] StageOrder = new[]
    {
        MazeGenerator.CurriculumStage.Empty,
        MazeGenerator.CurriculumStage.Straight,
        MazeGenerator.CurriculumStage.TwoTurns,
        MazeGenerator.CurriculumStage.WideEasy,
        MazeGenerator.CurriculumStage.WideMedium,
        MazeGenerator.CurriculumStage.RoomsLite,
        MazeGenerator.CurriculumStage.ImperfectEasy,
        MazeGenerator.CurriculumStage.ImperfectMedium,
        MazeGenerator.CurriculumStage.Full
    };

    [Header("Warmup")]
    [SerializeField, Min(0)] private int warmupEpisodes = 200;
    [SerializeField, Range(0.1f, 1f)] private float warmupDifficulty = 0.5f;
    [SerializeField, Min(0)] private int straightStartLength = 6;

    [Header("Gridworld")]
    [SerializeField] private float floorY = 0f;
    [SerializeField] private float agentYOffset = 0.5f;
    [SerializeField] private float finishYOffset = 0.5f;

    [Header("Rewards")]
    [SerializeField] private float winReward = 10.0f;
    [SerializeField] private float stepPenalty = -0.0002f;
    [SerializeField] private float bumpPenalty = -0.01f;

    [Header("Episode limit")]
    [SerializeField] private int maxStepsPerEpisode = 0;
    [SerializeField] private int maxStepsCeiling = 1600;

    [Header("Local map obs")]
    [SerializeField, Range(1, 4)] private int localObsRadius = 4;

    // ---------------- PARTIAL OBS: RAYS ----------------
    [Header("Rays (partial observability)")]
    [SerializeField, Min(1)] private int rayCount = 8;
    [SerializeField, Min(0.1f)] private float rayMaxDist = 10f;

    [Tooltip("Maska warstw używana TYLKO do raycastów (sensing).")]
    [SerializeField] private LayerMask wallMaskForRays;

    [Tooltip("Wysokość startu promieni względem środka collidera (bounds.center).")]
    [SerializeField] private float rayOriginYOffset = 0.0f;

    [Tooltip("Jeśli true – promienie obracają się wraz z agentem. Jeśli false – są w układzie świata.")] //tylko do debuggingu, podstawowo false
    [SerializeField] private bool raysUseAgentRotation = false;

    [Tooltip("Jeśli true – w debug na chwilę ignoruje maskę i sprawdza hit bez maski (debugging).")]
    [SerializeField] private bool debugRaycastWithoutMask = false;

    // ---------------- EXPLORATION (windowed) ----------------
    [Header("Exploration (episode + recent window)")]
    [Tooltip("Bonus za pierwszą wizytę w nowej komórce w tym epizodzie.")]
    [SerializeField] private float newCellBonus = 0.0010f;

    [Tooltip("Rozmiar okna 'ostatnich kroków' – tylko w nim karzemy powtórki.")]
    [SerializeField, Min(10)] private int revisitWindow = 80;

    [Tooltip("Kara za powtórki w oknie (narasta: -(revisitPenaltyRecent * (countInWindow-1))).")]
    [SerializeField] private float revisitPenaltyRecent = 0.0003f;

    [Tooltip("Czy oznaczać startową komórkę jako odwiedzoną (bez bonusa).")]
    [SerializeField] private bool markStartCellVisited = true;

    private HashSet<Vector2Int> everVisitedThisEpisode;
    private Queue<Vector2Int> recentCells;
    private Dictionary<Vector2Int, int> recentCounts;

    // ---------------- ANTI-LOOP: BACKTRACK ----------------
    [Header("Anti-loop (backtrack A↔B)")]
    [Tooltip("Kara gdy agent natychmiast wraca do poprzedniej komórki (A->B->A).")]
    [SerializeField] private float backtrackPenalty = 0.0004f;

    private Vector2Int prevCell;
    // ------------------------------------------------------

    // ---------------- ANTI-STALL (no new cells) ----------------
    [Header("Anti-stall (no exploration progress)")]
    [Tooltip("Po ilu krokach bez wejścia w nową komórkę dać karę. 0 = wyłącz.")]
    [SerializeField] private int noNewCellSteps = 120;

    [Tooltip("Kara gdy przez noNewCellSteps nie odkrył nowej komórki.")]
    [SerializeField] private float noNewCellPenalty = 0.0025f;

    private int stepsSinceNewCell = 0;
    // -----------------------------------------------------------

    private int curStageIndex = 0;
    private bool forceRegenNextEpisode = false;

    private Vector2Int lastMoveDir = Vector2Int.zero;

    private int runtimeMaxSteps = 800;
    private int stepsThisEpisode = 0;

    private Collider cachedCollider;
    private int globalStepCounter = 0;

    public override void Initialize()
    {
        EnsureTarget(true);

        cachedCollider = GetComponent<Collider>();

        var rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.isKinematic = true;
            rb.useGravity = false;
        }

        if (debugWarnIfRayMaskEmpty && wallMaskForRays.value == 0)
        {
            Debug.LogWarning("[Rays] wallMaskForRays jest pusty. Raycasty będą zawsze zwracać 'brak trafienia' (norm=1).");
        }
    }

    public override void OnEpisodeBegin()
    {
        EnsureTarget(true);

        if (maze == null)
        {
            Debug.LogError("[Agent] maze == null (przypnij MazeGenerator w Inspector).");
            return;
        }

        if (targetTransform == null)
        {
            Debug.LogError("[Agent] Brak obiektu z Tag=Finish.");
            return;
        }

        if (defaultMaterial && floorMeshRenderer) floorMeshRenderer.material = defaultMaterial;

        episodeCounter++;
        episodesSinceStageChange++;

        var stage = (difficultyMode == DifficultyMode.Forced)
            ? forcedStage
            : StageOrder[Mathf.Clamp(curStageIndex, 0, StageOrder.Length - 1)];

        Academy.Instance.StatsRecorder.Add("curriculum/stage", (float)(int)stage);
        Academy.Instance.StatsRecorder.Add("curriculum/stage_index", curStageIndex);
        Academy.Instance.StatsRecorder.Add("curriculum/episodes_on_stage", episodesOnStage);

        bool needRegen =
            forceRegenNextEpisode ||
            (regenerateEveryNEpisodes > 0 && (episodeCounter % regenerateEveryNEpisodes == 1));

        if (needRegen)
        {
            maze.Regenerate(stage);
            forceRegenNextEpisode = false;
            Physics.SyncTransforms();
        }

        int baseMin = MinDistForStage(stage);
        int dynMinDist = baseMin;

        if (episodeCounter <= warmupEpisodes && warmupEpisodes > 0)
        {
            float t = Mathf.Clamp01(episodeCounter / (float)warmupEpisodes);
            float k = Mathf.Lerp(warmupDifficulty, 1f, t);
            dynMinDist = Mathf.Max(2, Mathf.RoundToInt(baseMin * k));
        }

        Vector3 apos, gpos;
        bool ok = maze.TryPickAgentAndGoal(
            dynMinDist,
            (episodeCounter <= warmupEpisodes) ? straightStartLength : 0,
            600,
            out apos, out gpos);

        if (!ok)
        {
            apos = maze.CellCenterWorld(new Vector2Int(1, 1), y: agentYOffset);
            gpos = maze.CellCenterWorld(new Vector2Int(maze.width - 2, maze.height - 2), y: finishYOffset);
        }

        apos.y = floorY + agentYOffset;
        gpos.y = floorY + finishYOffset;

        transform.position = maze.SnapWorldToCellCenter(apos, apos.y);
        targetTransform.position = maze.SnapWorldToCellCenter(gpos, gpos.y);

        ForceNotInsideWall(transform, isTarget: false);
        ForceNotInsideWall(targetTransform, isTarget: true);

        lastMoveDir = Vector2Int.zero;

        int geoStart = GeodesicDistanceCells(
            maze.CellFromWorld(transform.position),
            maze.CellFromWorld(targetTransform.position));

        runtimeMaxSteps = (maxStepsPerEpisode > 0)
            ? maxStepsPerEpisode
            : ((geoStart > 0) ? Mathf.Clamp(geoStart * 7, 600, maxStepsCeiling) : 1200);

        stepsThisEpisode = 0;

        // exploration init
        everVisitedThisEpisode = new HashSet<Vector2Int>(512);
        recentCells = new Queue<Vector2Int>(revisitWindow + 4);
        recentCounts = new Dictionary<Vector2Int, int>(256);

        var startCell = maze.CellFromWorld(transform.position);
        if (markStartCellVisited)
        {
            everVisitedThisEpisode.Add(startCell);
            recentCells.Enqueue(startCell);
            recentCounts[startCell] = 1;
        }

        prevCell = startCell;
        stepsSinceNewCell = 0;
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        if (maze == null || maze.walkable == null || targetTransform == null)
        {
            int occ = (2 * localObsRadius + 1) * (2 * localObsRadius + 1);
            sensor.AddObservation(new float[4 + rayCount + occ]);
            return;
        }

        var a = maze.CellFromWorld(transform.position);
        var g = maze.CellFromWorld(targetTransform.position);

        var d = g - a;
        sensor.AddObservation(new Vector2(d.x, d.y));

        sensor.AddObservation(new Vector2(lastMoveDir.x, lastMoveDir.y));

        AddWallRays(sensor, rayCount, rayMaxDist);

        AddLocalOccupancy(sensor, a);
    }

    private void AddWallRays(VectorSensor sensor, int count, float maxDist)
    {
        Vector3 baseOrigin = cachedCollider != null ? cachedCollider.bounds.center : transform.position;
        Vector3 origin = baseOrigin + Vector3.up * rayOriginYOffset;

        if (debugDrawCasts && debugDrawRayOriginMarkers)
        {
            Debug.DrawLine(transform.position, origin, Color.yellow, debugRayDrawDuration);

            float s = 0.15f;
            Debug.DrawLine(origin + Vector3.right * s, origin - Vector3.right * s, Color.cyan, debugRayDrawDuration);
            Debug.DrawLine(origin + Vector3.forward * s, origin - Vector3.forward * s, Color.cyan, debugRayDrawDuration);
            Debug.DrawLine(origin + Vector3.up * s, origin - Vector3.up * s, Color.cyan, debugRayDrawDuration);
        }

        Quaternion frameRot = raysUseAgentRotation ? transform.rotation : Quaternion.identity;

        LayerMask usedMask = wallMaskForRays.value != 0 ? wallMaskForRays : wallMaskForOverlap;

        bool useMask = !(debugRaycastWithoutMask && debugDrawCasts);

        bool anyHit = false;

        for (int i = 0; i < count; i++)
        {
            float ang = i * (360f / count);
            Vector3 dirLocal = Quaternion.Euler(0f, ang, 0f) * Vector3.forward;
            Vector3 dir = frameRot * dirLocal;

            float norm = 1f;

            RaycastHit hit;
            bool didHit = false;

            if (useMask)
            {
                if (Physics.Raycast(origin, dir, out hit, maxDist, usedMask, QueryTriggerInteraction.Ignore))
                {
                    didHit = true;
                    norm = hit.distance / maxDist;
                }
            }
            else
            {
                // DIAG: bez maski
                if (Physics.Raycast(origin, dir, out hit, maxDist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    didHit = true;
                    norm = hit.distance / maxDist;
                }
            }

            sensor.AddObservation(norm);

            if (debugDrawCasts)
            {
                // czerwony jeśli hit, zielony jeśli brak
                Color c = didHit ? Color.red : Color.green;
                Debug.DrawLine(origin, origin + dir * maxDist, c, debugRayDrawDuration);

                //pokaż punkt trafienia
                if (didHit)
                {
                    anyHit = true;
                    float p = 0.08f;
                    Debug.DrawLine(hit.point + Vector3.up * p, hit.point - Vector3.up * p, Color.magenta, debugRayDrawDuration);
                    Debug.DrawLine(hit.point + Vector3.right * p, hit.point - Vector3.right * p, Color.magenta, debugRayDrawDuration);
                }
            }
        }

        // opcjonalny log: czy w ogóle coś trafia (pomaga wykryć złą maskę / złą wysokość)
        if (debugLogRayHitsOccasionally)
        {
            globalStepCounter++;
            if (globalStepCounter % debugLogRayEveryNSteps == 0)
            {
                Debug.Log($"[Rays] anyHit={anyHit}, origin={origin}, maskUsed={(useMask ? usedMask.value : "NO_MASK")}, useAgentRot={raysUseAgentRotation}");
            }
        }
    }

    private void AddLocalOccupancy(VectorSensor sensor, Vector2Int center)
    {
        for (int dz = -localObsRadius; dz <= localObsRadius; dz++)
            for (int dx = -localObsRadius; dx <= localObsRadius; dx++)
            {
                var p = new Vector2Int(center.x + dx, center.y + dz);
                float occ = (maze.Inside(p) && maze.IsWalkable(p)) ? 0f : 1f;
                sensor.AddObservation(occ);
            }
    }

    public override void WriteDiscreteActionMask(IDiscreteActionMask actionMask)
    {
        if (maze == null || maze.walkable == null) return;

        var cur = maze.CellFromWorld(transform.position);

        Vector2Int up = cur + new Vector2Int(0, 1);
        Vector2Int down = cur + new Vector2Int(0, -1);
        Vector2Int left = cur + new Vector2Int(-1, 0);
        Vector2Int right = cur + new Vector2Int(1, 0);

        if (!maze.Inside(up) || !maze.IsWalkable(up)) actionMask.SetActionEnabled(0, 0, false);
        if (!maze.Inside(down) || !maze.IsWalkable(down)) actionMask.SetActionEnabled(0, 1, false);
        if (!maze.Inside(left) || !maze.IsWalkable(left)) actionMask.SetActionEnabled(0, 2, false);
        if (!maze.Inside(right) || !maze.IsWalkable(right)) actionMask.SetActionEnabled(0, 3, false);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        if (maze == null || maze.walkable == null || targetTransform == null)
        {
            AddReward(stepPenalty);
            return;
        }

        stepsThisEpisode++;

        if (Academy.Instance.IsCommunicatorOn)
            AddReward(stepPenalty);

        int act = actions.DiscreteActions[0];
        Vector2Int dir = act switch
        {
            0 => new Vector2Int(0, 1),
            1 => new Vector2Int(0, -1),
            2 => new Vector2Int(-1, 0),
            3 => new Vector2Int(1, 0),
            _ => Vector2Int.zero
        };
        lastMoveDir = dir;

        var cur = maze.CellFromWorld(transform.position);
        var nxt = cur + dir;

        bool moved = TryMoveToCell(cur, nxt);
        if (!moved)
        {
            if (Academy.Instance.IsCommunicatorOn)
                AddReward(bumpPenalty);
        }
        else
        {
            var newCell = maze.CellFromWorld(transform.position);

            if (Academy.Instance.IsCommunicatorOn && backtrackPenalty > 0f && newCell == prevCell)
                AddReward(-backtrackPenalty);

            prevCell = cur;

            bool wasNewCell = ApplyVisitationWindowed(newCell);

            if (Academy.Instance.IsCommunicatorOn && noNewCellSteps > 0 && noNewCellPenalty > 0f)
            {
                if (wasNewCell) stepsSinceNewCell = 0;
                else stepsSinceNewCell++;

                if (stepsSinceNewCell >= noNewCellSteps)
                {
                    AddReward(-noNewCellPenalty);
                    stepsSinceNewCell = 0;
                }
            }
        }

        var goal = maze.CellFromWorld(targetTransform.position);
        var agentCell = maze.CellFromWorld(transform.position);

        if (agentCell == goal)
        {
            if (Academy.Instance.IsCommunicatorOn)
                AddReward(winReward);

            if (winMaterial && floorMeshRenderer) floorMeshRenderer.material = winMaterial;
            RecordSR(true);
            EndEpisode();
            return;
        }

        if (stepsThisEpisode >= runtimeMaxSteps)
        {
            if (loseMaterial && floorMeshRenderer) floorMeshRenderer.material = loseMaterial;
            RecordSR(false);
            EndEpisode();
            return;
        }
    }

    private bool ApplyVisitationWindowed(Vector2Int cell)
    {
        if (!Academy.Instance.IsCommunicatorOn) return false;

        if (everVisitedThisEpisode == null) everVisitedThisEpisode = new HashSet<Vector2Int>(512);
        if (recentCells == null) recentCells = new Queue<Vector2Int>(revisitWindow + 4);
        if (recentCounts == null) recentCounts = new Dictionary<Vector2Int, int>(256);

        bool isNew = everVisitedThisEpisode.Add(cell);
        if (isNew && newCellBonus != 0f) AddReward(newCellBonus);

        recentCells.Enqueue(cell);
        if (recentCounts.TryGetValue(cell, out int c)) recentCounts[cell] = c + 1;
        else recentCounts[cell] = 1;

        while (recentCells.Count > revisitWindow)
        {
            var old = recentCells.Dequeue();
            int oc = recentCounts[old] - 1;
            if (oc <= 0) recentCounts.Remove(old);
            else recentCounts[old] = oc;
        }

        if (revisitPenaltyRecent != 0f)
        {
            int countHere = recentCounts[cell];
            if (countHere >= 2)
                AddReward(-revisitPenaltyRecent * (countHere - 1));
        }

        return isNew;
    }

    private bool TryMoveToCell(Vector2Int cur, Vector2Int nxt)
    {
        if (!maze.Inside(nxt) || !maze.IsWalkable(nxt))
        {
            if (debugLogMoves) Debug.Log($"BLOCK(grid) cur={cur} nxt={nxt}");
            return false;
        }

        Vector3 from = maze.CellCenterWorld(cur, floorY + agentYOffset);
        Vector3 to = maze.CellCenterWorld(nxt, floorY + agentYOffset);

        if (wallMaskForOverlap.value != 0)
        {
            Vector3 castFrom = from + Vector3.up * checkCenterYOffset;
            Vector3 castTo = to + Vector3.up * checkCenterYOffset;

            Vector3 castDir = castTo - castFrom;
            float castDist = castDir.magnitude;
            if (castDist < 1e-6f) return false;
            castDir /= castDist;

            bool hitWall = Physics.BoxCast(
                castFrom,
                agentHalfExtents,
                castDir,
                out RaycastHit hit,
                Quaternion.identity,
                castDist + castSkin,
                wallMaskForOverlap,
                QueryTriggerInteraction.Ignore
            );

            if (hitWall)
            {
                if (debugLogMoves) Debug.Log($"BLOCK(physics) hit={hit.collider.name} cur={cur} nxt={nxt}");
                return false;
            }
        }

        transform.position = to;

        if (wallMaskForOverlap.value != 0 && IsOverlappingWall(to))
        {
            transform.position = from;
            if (debugLogMoves) Debug.Log($"BLOCK(overlap) cur={cur} nxt={nxt}");
            return false;
        }

        return true;
    }

    private bool IsOverlappingWall(Vector3 agentPos)
    {
        Vector3 center = agentPos + Vector3.up * checkCenterYOffset;
        return Physics.CheckBox(center, agentHalfExtents, Quaternion.identity, wallMaskForOverlap, QueryTriggerInteraction.Ignore);
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var da = actionsOut.DiscreteActions;

        if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) da[0] = 0;
        else if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) da[0] = 1;
        else if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) da[0] = 2;
        else if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) da[0] = 3;
        else da[0] = Random.Range(0, 4);
    }

    private void ForceNotInsideWall(Transform tr, bool isTarget)
    {
        if (maze == null || maze.walkable == null || tr == null) return;
        if (wallMaskForOverlap.value == 0) return;

        float y = isTarget ? (floorY + finishYOffset) : (floorY + agentYOffset);
        var c = maze.CellFromWorld(tr.position);

        if (!IsOverlappingWall(tr.position)) return;

        if (debugSpawnChecks) Debug.Log($"[Spawn] overlap at {c}, searching nearest...");

        int maxR = Mathf.Max(maze.width, maze.height);
        for (int r = 1; r < maxR; r++)
            for (int dx = -r; dx <= r; dx++)
            {
                int dz1 = r - Mathf.Abs(dx);
                int dz2 = -dz1;

                var c1 = new Vector2Int(c.x + dx, c.y + dz1);
                var c2 = new Vector2Int(c.x + dx, c.y + dz2);

                if (maze.Inside(c1) && maze.IsWalkable(c1))
                {
                    var p = maze.CellCenterWorld(c1, y);
                    if (!IsOverlappingWall(p)) { tr.position = p; return; }
                }
                if (maze.Inside(c2) && maze.IsWalkable(c2))
                {
                    var p = maze.CellCenterWorld(c2, y);
                    if (!IsOverlappingWall(p)) { tr.position = p; return; }
                }
            }
    }

    private int GeodesicDistanceCells(Vector2Int start, Vector2Int goal)
    {
        if (maze == null || maze.walkable == null) return -1;
        if (!maze.IsWalkable(start) || !maze.IsWalkable(goal)) return -1;
        if (start == goal) return 0;

        var q = new Queue<Vector2Int>();
        var seen = new bool[maze.width, maze.height];
        q.Enqueue(start);
        seen[start.x, start.y] = true;

        int dist = 0;
        int[] dx = { 1, -1, 0, 0 };
        int[] dz = { 0, 0, 1, -1 };

        while (q.Count > 0)
        {
            int layer = q.Count;
            while (layer-- > 0)
            {
                var p = q.Dequeue();
                if (p == goal) return dist;

                for (int i = 0; i < 4; i++)
                {
                    var n = new Vector2Int(p.x + dx[i], p.y + dz[i]);
                    if (maze.Inside(n) && !seen[n.x, n.y] && maze.IsWalkable(n))
                    {
                        seen[n.x, n.y] = true;
                        q.Enqueue(n);
                    }
                }
            }
            dist++;
        }
        return -1;
    }

    private int MinDistForStage(MazeGenerator.CurriculumStage stage)
    {
        return stage switch
        {
            MazeGenerator.CurriculumStage.Empty => 6,
            MazeGenerator.CurriculumStage.Straight => 8,
            MazeGenerator.CurriculumStage.TwoTurns => 10,
            MazeGenerator.CurriculumStage.WideEasy => 10,
            MazeGenerator.CurriculumStage.WideMedium => 12,
            MazeGenerator.CurriculumStage.RoomsLite => 14,
            MazeGenerator.CurriculumStage.ImperfectEasy => 14,
            MazeGenerator.CurriculumStage.ImperfectMedium => 16,
            MazeGenerator.CurriculumStage.Full => 18,
            _ => minManhattanDistance
        };
    }

    private void RecordSR(bool success)
    {
        srQueue.Enqueue(success ? 1 : 0);
        if (srQueue.Count > srWindow) srQueue.Dequeue();

        int sum = 0;
        foreach (var v in srQueue) sum += v;
        rollingSR = srQueue.Count > 0 ? (float)sum / srQueue.Count : 0f;

        recentSR.Enqueue(success ? 1 : 0);
        if (recentSR.Count > recentWindow) recentSR.Dequeue();

        float recent = 0f;
        foreach (var v in recentSR) recent += v;
        recent = recentSR.Count > 0 ? recent / recentSR.Count : 0f;

        episodesOnStage += 1;
        if (success) successesOnStage += 1;

        Academy.Instance.StatsRecorder.Add("curriculum/rolling_success_rate", rollingSR);
        Academy.Instance.StatsRecorder.Add("curriculum/recent_sr", recent);

        MaybeChangeStage(rollingSR, recent);
    }

    private void MaybeChangeStage(float sr, float recent)
    {
        if (difficultyMode == DifficultyMode.Forced) return;

        bool canChange = episodesOnStage >= minEpisodesPerStage &&
                         episodesSinceStageChange >= stageChangeCooldown;

        float promote = promoteAtSR;
        float recentNeed = promoteAtSR - 0.05f;

        if (curStageIndex == StageOrder.Length - 2)
        {
            promote = 0.82f;
            recentNeed = 0.80f;
        }

        if (canChange && sr >= promote && recent >= recentNeed && curStageIndex < StageOrder.Length - 1)
        {
            curStageIndex++;
            ResetStageStats();
            Debug.Log($"[Curriculum] Promote -> {StageOrder[curStageIndex]} (SR={sr:0.00}, recent={recent:0.00})");
        }
        else if (allowDemotion && canChange &&
                 sr < demoteAtSR && recent < (demoteAtSR + 0.05f) && curStageIndex > 0)
        {
            curStageIndex--;
            ResetStageStats();
            Debug.Log($"[Curriculum] Demote -> {StageOrder[curStageIndex]} (SR={sr:0.00}, recent={recent:0.00})");
        }
    }

    private void ResetStageStats()
    {
        episodesOnStage = 0;
        successesOnStage = 0;
        srQueue.Clear();
        recentSR.Clear();
        episodesSinceStageChange = 0;
        forceRegenNextEpisode = true;
    }

    private void EnsureTarget(bool warnIfMany = false)
    {
        if (targetTransform != null) return;
        var all = GameObject.FindGameObjectsWithTag("Finish");
        if (all != null && all.Length > 0)
        {
            targetTransform = all[0].transform;
            if (warnIfMany && all.Length > 1)
                Debug.LogWarning($"Znaleziono {all.Length} obiektów Finish – używam pierwszego: {targetTransform.name}"); //nie powinno nigdy się wydarzyć
        }
    }
}
