/*
 For the record, yes this is mostly AI. 
Proceedural Generation at this level is genuinely a herculean task that I don't have time to implement by hand.
 */

using System.Collections.Generic;
using UnityEngine;

public class StageGenerator : MonoBehaviour
{
    [Header("Room Settings")]
    public Room roomPrefab;
    public int roomCount = 12;
    [Tooltip("Half the width/height of a room, in world units.")]
    public Vector2 roomHalfSize = new Vector2(10f, 10f);
    [Tooltip("Measure the room prefab's renderers and overwrite Room Half Size with the result.")]
    public bool autoMeasureRoomSize = true;

    [Header("Seed")]
    public bool useFixedSeed = false;
    public int seed = 12345;
    [Tooltip("If a layout ends up with unreachable rooms, retry with seed+1, seed+2, ...")]
    public int maxGenerationAttempts = 10;

    [Header("Placement Settings")]
    public float gridSpacing = 30f;
    public int placementAttempts = 100;

    [Header("Connection Settings")]
    [Range(0f, 1f)]
    public float loopChance = 0.15f;

    [Header("Corridor Settings")]
    public GameObject corridorPrefab;
    public GameObject cornerPrefab;
    [Tooltip("Base orientation: arms West, East and South (missing side = North), like a T.")]
    public GameObject junctionTPrefab;
    [Tooltip("4-way intersection. Placed without rotation.")]
    public GameObject junctionCrossPrefab;
    [Tooltip("How far the corner piece extends from its centre along each arm (usually half the corridor width).")]
    public float cornerHalfExtent = 5f;
    [Tooltip("Same, for the T and 4-way pieces.")]
    public float junctionHalfExtent = 5f;
    public float corridorSegmentLength = 10f;
    public float corridorStubLength = 5f;
    public Transform corridorParent;

    [Header("Pathfinding Settings")]
    [Tooltip("Gate positions should be multiples of this.")]
    public float pathfindingCellSize = 2f;
    [Tooltip("Keep >= half the corridor width plus a little.")]
    public float roomClearance = 4f;
    public float turnPenalty = 10f;
    public float pathSearchMargin = 40f;
    [Tooltip("Cost of stepping along an already-built corridor (normal step = 1).")]
    public float existingCorridorCost = 0.2f;
    [Tooltip("Width of one corridor in world units. Routes won't run closer than this to another corridor unless they share it.")]
    public float corridorWidth = 8f;
    [Tooltip("Extra cost per cell for running alongside an existing corridor without merging into it.")]
    public float parallelPenalty = 4f;
    [Tooltip("Facing gates closer together than this (rooms touching or nearly touching) get no direct connector; the connection is routed around instead.")]
    public float minDirectLinkLength = 8f;

    [Header("Overlap Repair")]
    [Tooltip("After routing, double-check every corner/junction/corridor for overlaps and re-route the offenders.")]
    public bool repairOverlaps = true;
    [Tooltip("How many repair rounds to run before giving up.")]
    public int maxRepairPasses = 6;
    [Tooltip("If overlaps remain after repairing, treat the seed as broken and try the next one.")]
    public bool rejectSeedOnOverlap = false;

    // ------------------------------------------------------------------
    // Data
    // ------------------------------------------------------------------

    private struct Edge
    {
        public int roomA;
        public int roomB;
        public float distance;
    }

    private class GateConnection
    {
        public Gate gateA;
        public Gate gateB;
        public int roomA;
        public int roomB;

        // Every network edge this connection added (used to remove / re-route it).
        public readonly List<CellEdge> edges = new List<CellEdge>();
    }

    private readonly List<Room> placedRooms = new List<Room>();
    private readonly List<Edge> connections = new List<Edge>();
    private readonly List<GateConnection> gateConnections = new List<GateConnection>();

    // Corridor network in integer grid cells: cell -> neighbouring cells.
    private readonly Dictionary<Vector2Int, HashSet<Vector2Int>> network =
        new Dictionary<Vector2Int, HashSet<Vector2Int>>();

    // Cells that are close to a corridor but not part of it. Running here makes
    // two corridors overlap or sit side by side with a wall between them.
    private readonly HashSet<Vector2Int> nearZone = new HashSet<Vector2Int>();

    // How many connections use each network edge (edges can be shared).
    private readonly Dictionary<CellEdge, int> edgeUsage = new Dictionary<CellEdge, int>();

    // While a route is being built, every edge it adds is recorded here.
    private List<CellEdge> currentEdges;

    // Order matters: opposite of index i is (i ^ 1).
    private static readonly Vector2Int[] Dirs =
    {
        Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right
    };

    private int corridorObjectCount;
    private bool spacingChecked;

    // ------------------------------------------------------------------
    // Entry point
    // ------------------------------------------------------------------

    private void Start()
    {
        GenerateDungeon();
    }

    [ContextMenu("Regenerate")]
    public void GenerateDungeon()
    {
        if (roomPrefab == null)
        {
            Debug.LogError("Room prefab is not assigned.");
            return;
        }

        if (corridorPrefab == null)
        {
            Debug.LogError("Corridor prefab is not assigned.");
            return;
        }

        if (roomCount < 4)
        {
            Debug.LogError("Room count must be at least 4 (Spawn, Shop, Boss + 1 Combat).");
            return;
        }

        spacingChecked = false;

        int baseSeed = useFixedSeed ? seed : System.Environment.TickCount;
        int attempts = Mathf.Max(1, maxGenerationAttempts);

        for (int attempt = 0; attempt < attempts; attempt++)
        {
            int usedSeed = baseSeed + attempt;

            if (TryGenerate(usedSeed))
            {
                Debug.Log($"Dungeon generated with seed {usedSeed} (attempt {attempt + 1}).");
                return;
            }

            Debug.LogWarning($"Seed {usedSeed} produced a broken dungeon.");
        }

        Debug.LogError($"No fully connected dungeon after {attempts} attempts; showing the last one.");
    }

    private bool TryGenerate(int usedSeed)
    {
        ClearExisting();
        Random.InitState(usedSeed);

        // Special rooms first: indices 0, 1, 2 are Spawn, Shop, Boss.
        SpawnRoom(Room.RoomType.Spawn);
        SpawnRoom(Room.RoomType.Shop);
        SpawnRoom(Room.RoomType.Boss);

        for (int i = 0; i < roomCount - 3; i++)
            SpawnRoom(Room.RoomType.Combat);

        if (!PositionRooms())
            return false;

        foreach (Room room in placedRooms)
            room.Initialize();

        MeasureRoomSize();

        if (!spacingChecked)
        {
            spacingChecked = true;
            CheckSpacing();
        }

        BuildConnections();
        AssignConnectedGates();
        GenerateCorridors();

        bool connected = ValidateConnectivity();

        // Double-check for overlaps and repair them before anything is built.
        bool clean = RepairOverlaps();

        // Repairs must never break connectivity.
        if (connected)
            connected = ComputeReachedRooms().Count == placedRooms.Count;

        // Final safety net: only gates that actually have a corridor stay "connected".
        PruneUnroutedGates();

        foreach (Room room in placedRooms)
            room.FixGates();   // second pass, now that connectedGates is final

        BuildCorridorObjects();   // only after the network is final

        return connected && (clean || !rejectSeedOnOverlap);
    }

    private void ClearExisting()
    {
        foreach (Room room in placedRooms)
        {
            if (room != null)
                Destroy(room.gameObject);
        }

        placedRooms.Clear();
        connections.Clear();
        gateConnections.Clear();
        network.Clear();
        nearZone.Clear();
        edgeUsage.Clear();
        corridorObjectCount = 0;

        if (corridorParent == null)
        {
            GameObject parent = new GameObject("Generated Corridors");
            parent.transform.SetParent(transform);
            corridorParent = parent.transform;
        }

        for (int i = corridorParent.childCount - 1; i >= 0; i--)
            Destroy(corridorParent.GetChild(i).gameObject);
    }

    // Reads the real room size from the prefab's renderers so the pathfinder
    // blocks exactly the area the room (walls included) really occupies.
    private void MeasureRoomSize()
    {
        if (!autoMeasureRoomSize || placedRooms.Count == 0)
            return;

        Room sample = placedRooms[0];
        bool any = false;
        Bounds bounds = new Bounds();

        foreach (Renderer r in sample.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r.bounds.size.sqrMagnitude <= 0f)
                continue;

            if (!any)
            {
                bounds = r.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        if (!any)
        {
            Debug.LogWarning("Auto Measure Room Size found no renderers; using the manual Room Half Size.");
            return;
        }

        roomHalfSize = new Vector2(bounds.extents.x, bounds.extents.y);

        Vector2 offset = (Vector2)bounds.center - (Vector2)sample.transform.position;
        if (offset.magnitude > 0.5f)
        {
            Debug.LogWarning(
                $"Room visuals are off-center from the room's pivot by {offset}. " +
                "Pathfinding assumes the pivot is the room's center.");
        }

        Debug.Log(
            $"Measured room half size: {roomHalfSize}. " +
            "Turn off 'Auto Measure Room Size' if this looks wrong.");
    }

    private void CheckSpacing()
    {
        float gapX = gridSpacing - roomHalfSize.x * 2f;
        float gapY = gridSpacing - roomHalfSize.y * 2f;
        float gap = Mathf.Min(gapX, gapY);

        if (gap <= 0f)
        {
            Debug.LogError(
                $"Rooms overlap or touch: gridSpacing {gridSpacing} but rooms are " +
                $"{roomHalfSize.x * 2f} x {roomHalfSize.y * 2f}. Increase gridSpacing.");
            return;
        }

        float corridorNeeds = Mathf.Max(corridorWidth, roomClearance * 2f);

        if (gap < corridorNeeds)
        {
            Debug.Log(
                $"Gap between adjacent rooms is {gap:F1}, narrower than a corridor ({corridorNeeds:F1}). " +
                "Corridors will route around adjacent rooms; those rooms can only connect through facing gates. " +
                "Increase gridSpacing if you want corridors to pass between rooms.");
        }
    }

    // ------------------------------------------------------------------
    // Rooms
    // ------------------------------------------------------------------

    private void SpawnRoom(Room.RoomType type)
    {
        Room room = Instantiate(roomPrefab, transform);
        room.roomType = type;
        placedRooms.Add(room);
    }

    private bool PositionRooms()
    {
        HashSet<Vector2Int> occupied = new HashSet<Vector2Int>();

        foreach (Room room in placedRooms)
        {
            Vector2Int position = Vector2Int.zero;
            bool found = false;

            for (int attempt = 0; attempt < placementAttempts; attempt++)
            {
                position = new Vector2Int(Random.Range(-5, 6), Random.Range(-5, 6));

                if (occupied.Add(position))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                Debug.LogError("Could not find an available room position.");
                return false;
            }

            room.transform.position = new Vector3(
                position.x * gridSpacing,
                position.y * gridSpacing,
                0f);
        }

        return true;
    }

    // ------------------------------------------------------------------
    // Room graph
    // ------------------------------------------------------------------

    private void BuildConnections()
    {
        connections.Clear();

        const int firstCombatIdx = 3;
        int lastCombatIdx = placedRooms.Count - 1;

        // Nearest-neighbour chain through all Combat rooms (guarantees connectivity).
        List<int> unvisited = new List<int>();
        for (int i = firstCombatIdx; i <= lastCombatIdx; i++)
            unvisited.Add(i);

        int current = unvisited[0];
        unvisited.RemoveAt(0);

        while (unvisited.Count > 0)
        {
            int closest = -1;
            float minDistance = float.MaxValue;

            foreach (int candidate in unvisited)
            {
                float d = RoomDistance(current, candidate);
                if (d < minDistance)
                {
                    minDistance = d;
                    closest = candidate;
                }
            }

            AddConnection(current, closest);
            unvisited.Remove(closest);
            current = closest;
        }

        // Spawn, Shop and Boss each hang off the nearest Combat room with a free gate.
        AttachLeaf(0, firstCombatIdx, lastCombatIdx);
        AttachLeaf(1, firstCombatIdx, lastCombatIdx);
        AttachLeaf(2, firstCombatIdx, lastCombatIdx);

        // Optional loops between Combat rooms with spare gates.
        for (int i = firstCombatIdx; i <= lastCombatIdx; i++)
        {
            for (int j = i + 1; j <= lastCombatIdx; j++)
            {
                if (HasConnection(i, j))
                    continue;

                if (GetConnectionCount(i) >= MaxConnections(i) ||
                    GetConnectionCount(j) >= MaxConnections(j))
                    continue;

                if (Random.value < loopChance)
                    AddConnection(i, j);
            }
        }

        Debug.Log($"Generated {connections.Count} room connections.");
    }

    private void AttachLeaf(int leafIdx, int firstIdx, int lastIdx)
    {
        int closestRoom = -1;
        float minDistance = float.MaxValue;

        for (int i = firstIdx; i <= lastIdx; i++)
        {
            if (GetConnectionCount(i) >= MaxConnections(i))
                continue;

            float d = RoomDistance(leafIdx, i);
            if (d < minDistance)
            {
                minDistance = d;
                closestRoom = i;
            }
        }

        if (closestRoom == -1)
        {
            Debug.LogError($"No available gates for {placedRooms[leafIdx].roomType} room.");
            return;
        }

        AddConnection(leafIdx, closestRoom);
    }

    private void AddConnection(int a, int b)
    {
        connections.Add(new Edge
        {
            roomA = a,
            roomB = b,
            distance = RoomDistance(a, b)
        });
    }

    private float RoomDistance(int a, int b)
    {
        return Vector2.Distance(
            placedRooms[a].transform.position,
            placedRooms[b].transform.position);
    }

    private int MaxConnections(int roomIdx)
    {
        Room room = placedRooms[roomIdx];
        return room.gates != null ? room.gates.Length : 4;
    }

    private int GetConnectionCount(int roomIdx)
    {
        int count = 0;
        foreach (Edge edge in connections)
        {
            if (edge.roomA == roomIdx || edge.roomB == roomIdx)
                count++;
        }
        return count;
    }

    private bool HasConnection(int a, int b)
    {
        foreach (Edge edge in connections)
        {
            if ((edge.roomA == a && edge.roomB == b) ||
                (edge.roomA == b && edge.roomB == a))
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------
    // Gates
    // ------------------------------------------------------------------

    private void AssignConnectedGates()
    {
        gateConnections.Clear();

        foreach (Room room in placedRooms)
            room.connectedGates.Clear();

        foreach (Edge edge in connections)
        {
            Room roomA = placedRooms[edge.roomA];
            Room roomB = placedRooms[edge.roomB];

            if (!TryPickGatePair(roomA, roomB, out Gate gateA, out Gate gateB))
            {
                Debug.LogError(
                    $"Could not find available gates between {roomA.name} and {roomB.name}");
                continue;
            }

            roomA.connectedGates.Add(gateA);
            roomB.connectedGates.Add(gateB);

            gateConnections.Add(new GateConnection
            {
                gateA = gateA,
                gateB = gateB,
                roomA = edge.roomA,
                roomB = edge.roomB
            });
        }
    }

    // Picks the best free gate on each room jointly, instead of each room
    // greedily taking its own closest gate. Gates that face away from the
    // other room are penalised.
    private bool TryPickGatePair(Room roomA, Room roomB, out Gate bestA, out Gate bestB)
    {
        bestA = null;
        bestB = null;
        float best = float.MaxValue;

        foreach (Gate gateA in roomA.gates)
        {
            if (gateA == null || roomA.connectedGates.Contains(gateA))
                continue;

            Vector2 posA = gateA.transform.position;
            Vector2 outA = (Vector2)ToCardinal(gateA.transform.up);

            foreach (Gate gateB in roomB.gates)
            {
                if (gateB == null || roomB.connectedGates.Contains(gateB))
                    continue;

                Vector2 posB = gateB.transform.position;
                Vector2 outB = (Vector2)ToCardinal(gateB.transform.up);
                Vector2 ab = posB - posA;

                float cost = ab.magnitude;

                if (!IsDirectLink(gateA, gateB))
                {
                    if (Vector2.Dot(outA, ab) < 0f) cost += gridSpacing;
                    if (Vector2.Dot(outB, -ab) < 0f) cost += gridSpacing;

                    // A gate pointing straight into a neighbouring room has no room
                    // for a stub, so only use it as a last resort.
                    if (IsStubBlocked(gateA)) cost += gridSpacing * 10f;
                    if (IsStubBlocked(gateB)) cost += gridSpacing * 10f;
                }

                if (cost < best)
                {
                    best = cost;
                    bestA = gateA;
                    bestB = gateB;
                }
            }
        }

        return bestA != null;
    }

    // ------------------------------------------------------------------
    // Corridor routing (all in integer grid cells)
    // ------------------------------------------------------------------

    private void GenerateCorridors()
    {
        network.Clear();
        nearZone.Clear();
        edgeUsage.Clear();

        int success = 0;
        int failed = 0;

        List<GateConnection> failedConnections = new List<GateConnection>();

        foreach (GateConnection connection in gateConnections)
        {
            if (RouteCorridor(connection))
            {
                success++;
            }
            else
            {
                failed++;
                failedConnections.Add(connection);
            }
        }

        // A gate only counts as connected if its corridor really exists.
        // Free the gates of failed routes so they can be reused for bridging.
        foreach (GateConnection f in failedConnections)
        {
            placedRooms[f.roomA].connectedGates.Remove(f.gateA);
            placedRooms[f.roomB].connectedGates.Remove(f.gateB);
            gateConnections.Remove(f);
        }

        Debug.Log(
            $"Gate connections: {gateConnections.Count} | Routed: {success} | " +
            $"Failed: {failed} | Network cells: {network.Count}");
    }

    // Removes gates from connectedGates that have no corridor attached.
    private void PruneUnroutedGates()
    {
        foreach (Room room in placedRooms)
        {
            room.connectedGates.RemoveAll(
                g => g == null || !network.ContainsKey(WorldToGrid(g.transform.position)));
        }
    }

    // Flood-fills the built corridor network starting from the Spawn room and
    // reports any room that can't be reached.
    private HashSet<int> ComputeReachedRooms()
    {
        HashSet<int> reachedRooms = new HashSet<int> { 0 };
        HashSet<Vector2Int> reachedCells = new HashSet<Vector2Int>();
        bool changed = true;

        while (changed)
        {
            changed = false;
            Queue<Vector2Int> queue = new Queue<Vector2Int>();

            // Every gate of a reached room is a starting point (you can walk through a room).
            foreach (int roomIdx in reachedRooms)
            {
                foreach (Gate gate in placedRooms[roomIdx].connectedGates)
                {
                    Vector2Int cell = WorldToGrid(gate.transform.position);

                    if (network.ContainsKey(cell) && reachedCells.Add(cell))
                        queue.Enqueue(cell);
                }
            }

            while (queue.Count > 0)
            {
                Vector2Int current = queue.Dequeue();

                foreach (Vector2Int neighbor in network[current])
                {
                    if (reachedCells.Add(neighbor))
                        queue.Enqueue(neighbor);
                }
            }

            for (int i = 0; i < placedRooms.Count; i++)
            {
                if (reachedRooms.Contains(i))
                    continue;

                foreach (Gate gate in placedRooms[i].connectedGates)
                {
                    if (reachedCells.Contains(WorldToGrid(gate.transform.position)))
                    {
                        reachedRooms.Add(i);
                        changed = true;
                        break;
                    }
                }
            }
        }

        return reachedRooms;
    }

    // Checks that every room is reachable from Spawn. If some aren't, tries to
    // bridge them to the main network with extra corridors before giving up.
    private bool ValidateConnectivity()
    {
        HashSet<(int, int)> failedPairs = new HashSet<(int, int)>();
        HashSet<int> reached = ComputeReachedRooms();

        while (reached.Count < placedRooms.Count)
        {
            int src = -1;
            int dst = -1;
            float best = float.MaxValue;

            foreach (int r in reached)
            {
                for (int m = 0; m < placedRooms.Count; m++)
                {
                    if (reached.Contains(m) || failedPairs.Contains((r, m)))
                        continue;

                    float d = RoomDistance(r, m);
                    if (d < best)
                    {
                        best = d;
                        src = r;
                        dst = m;
                    }
                }
            }

            if (src == -1)
                break;

            if (!TryPickGatePair(placedRooms[src], placedRooms[dst], out Gate gateA, out Gate gateB))
            {
                failedPairs.Add((src, dst));
                continue;
            }

            GateConnection extra = new GateConnection
            {
                gateA = gateA,
                gateB = gateB,
                roomA = src,
                roomB = dst
            };

            if (!RouteCorridor(extra))
            {
                failedPairs.Add((src, dst));
                continue;
            }

            placedRooms[src].connectedGates.Add(gateA);
            placedRooms[dst].connectedGates.Add(gateB);
            gateConnections.Add(extra);

            Debug.Log(
                $"Added extra corridor {placedRooms[src].name} -> {placedRooms[dst].name} " +
                "to bridge a disconnected group.");

            reached = ComputeReachedRooms();
        }

        if (reached.Count == placedRooms.Count)
            return true;

        List<string> missing = new List<string>();
        for (int i = 0; i < placedRooms.Count; i++)
        {
            if (!reached.Contains(i))
                missing.Add($"{placedRooms[i].name} ({placedRooms[i].roomType})");
        }

        Debug.LogWarning(
            $"{missing.Count} room(s) not connected to Spawn: {string.Join(", ", missing)}");

        return false;
    }

    private bool RouteCorridor(GateConnection c, bool strict = false)
    {
        c.edges.Clear();
        currentEdges = c.edges;

        bool ok = RouteCorridorInternal(c, strict);

        currentEdges = null;
        return ok;
    }

    // strict = repair mode: never relaxes the minimum run, keeps new corners and
    // junctions out of other pieces' footprints, and stays quiet on failure.
    private bool RouteCorridorInternal(GateConnection c, bool strict)
    {
        WarnIfOffGrid(c.gateA);
        WarnIfOffGrid(c.gateB);

        Vector2Int cellA = WorldToGrid(c.gateA.transform.position);
        Vector2Int cellB = WorldToGrid(c.gateB.transform.position);
        Vector2Int dirA = ToCardinal(c.gateA.transform.up);
        Vector2Int dirB = ToCardinal(c.gateB.transform.up);

        // Gates directly facing each other with a sensible gap: straight corridor.
        if (IsDirectLink(c.gateA, c.gateB))
        {
            AddLine(cellA, cellB);
            return true;
        }

        // Otherwise: stub out of each gate, then A* between the stubs.
        int fullStub = StubCells();

        // A stub that runs into another room can't be fixed by routing; fail
        // so a different gate pair gets chosen instead of cutting through it.
        if (IsStubBlocked(c.gateA) || IsStubBlocked(c.gateB))
        {
            if (!strict)
            {
                Debug.LogWarning(
                    $"Stub blocked: {placedRooms[c.roomA].name}/{c.gateA.name} -> " +
                    $"{placedRooms[c.roomB].name}/{c.gateB.name}");
            }
            return false;
        }

        // Minimum straight run between two turns so corner/junction pieces never overlap.
        int runCells = Mathf.CeilToInt(
            Mathf.Max(cornerHalfExtent, junctionHalfExtent) * 2f / pathfindingCellSize);
        int[] minRuns = strict ? new[] { runCells } : new[] { runCells, 0 };

        // Never squeeze closer than half a corridor width to a room.
        float minClearance = corridorWidth * 0.5f;
        float[] clearances = { Mathf.Max(roomClearance, minClearance), minClearance };
        float[] margins = { pathSearchMargin, pathSearchMargin * 3f };

        HashSet<Vector2Int> avoid = strict ? BuildAnchorZone() : null;

        Vector2Int stubA = cellA + dirA * fullStub;
        Vector2Int stubB = cellB + dirB * fullStub;
        int endDir = DirIndex(-dirB); // direction of travel from stubB toward gate B

        foreach (int minRun in minRuns)
        {
            foreach (float clearance in clearances)
            {
                foreach (float margin in margins)
                {
                    List<Vector2Int> path =
                        FindPath(stubA, stubB, DirIndex(dirA), endDir, minRun, clearance, margin, avoid);

                    if (path == null)
                        continue;

                    AddLine(cellA, stubA);

                    for (int i = 0; i < path.Count - 1; i++)
                        AddLine(path[i], path[i + 1]);

                    AddLine(stubB, cellB);
                    return true;
                }
            }
        }

        if (!strict)
        {
            Debug.LogWarning(
                $"Pathfinding failed: {placedRooms[c.roomA].name}/{c.gateA.name} -> " +
                $"{placedRooms[c.roomB].name}/{c.gateB.name} | " +
                $"start stub {stubA} (inside: {BlockingRoom(stubA)}) | " +
                $"end stub {stubB} (inside: {BlockingRoom(stubB)})");
        }

        return false;
    }

    private List<Vector2Int> FindPath(
        Vector2Int start, Vector2Int end, int startDir, int endDir,
        int minRun, float clearance, float searchMargin, HashSet<Vector2Int> avoid)
    {
        int marginCells = Mathf.CeilToInt(searchMargin / pathfindingCellSize);
        Vector2Int margin = new Vector2Int(marginCells, marginCells);

        Vector2Int min = Vector2Int.Min(start, end) - margin;
        Vector2Int max = Vector2Int.Max(start, end) + margin;

        int w = max.x - min.x + 1;
        int h = max.y - min.y + 1;

        int R = Mathf.Max(0, minRun);
        int runStates = R + 1;
        int stateCount = w * h * 4 * runStates;

        float[] g = new float[stateCount];
        int[] parent = new int[stateCount];
        bool[] closed = new bool[stateCount];

        for (int i = 0; i < stateCount; i++)
        {
            g[i] = float.PositiveInfinity;
            parent[i] = -1;
        }

        // state = ((cellIndex * 4) + dir) * runStates + run
        int Index(Vector2Int cell, int dir, int run)
        {
            int cellIndex = (cell.y - min.y) * w + (cell.x - min.x);
            return (cellIndex * 4 + dir) * runStates + run;
        }

        Vector2Int CellOf(int state)
        {
            int cellIndex = (state / runStates) >> 2;
            return new Vector2Int(cellIndex % w + min.x, cellIndex / w + min.y);
        }

        MinHeap open = new MinHeap();
        int startState = Index(start, startDir, R); // the stub already counts as a full run
        g[startState] = 0f;
        open.Push(startState, Heuristic(start, end));

        while (open.Count > 0)
        {
            int state = open.Pop();

            if (closed[state])
                continue;

            closed[state] = true;

            Vector2Int cell = CellOf(state);
            int run = state % runStates;
            int dir = (state / runStates) & 3;

            if (cell == end && (dir == endDir || run >= R))
            {
                List<Vector2Int> path = new List<Vector2Int>();
                for (int s = state; s != -1; s = parent[s])
                    path.Add(CellOf(s));
                path.Reverse();
                return path;
            }

            for (int d = 0; d < 4; d++)
            {
                if (d == (dir ^ 1))
                    continue; // no U-turns

                bool turning = d != dir;

                if (turning && run < R)
                    continue; // too soon after the last turn

                Vector2Int neighbor = cell + Dirs[d];

                if (neighbor.x < min.x || neighbor.x > max.x ||
                    neighbor.y < min.y || neighbor.y > max.y)
                    continue;

                // Stub cells are always allowed; everything else respects room clearance.
                if (neighbor != end && neighbor != start && IsBlocked(neighbor, clearance))
                    continue;

                bool newEdge = !HasEdge(cell, neighbor);

                // Repair mode: a new cell, a join or a branch inside another
                // corner/junction's footprint would make the pieces overlap.
                if (avoid != null && newEdge && neighbor != end && neighbor != start)
                {
                    if (avoid.Contains(neighbor))
                        continue;

                    if (cell != start && cell != end &&
                        network.ContainsKey(cell) && avoid.Contains(cell))
                        continue;
                }

                int nextRun = turning ? Mathf.Min(1, R) : Mathf.Min(run + 1, R);
                int next = Index(neighbor, d, nextRun);

                if (closed[next])
                    continue;

                float cost;

                if (!newEdge)
                    cost = existingCorridorCost;   // merge into / follow an existing corridor
                else if (IsNearCorridor(neighbor))
                    cost = 1f + parallelPenalty * (avoid != null ? 3f : 1f);   // would run alongside one
                else
                    cost = 1f;

                if (turning)
                    cost += turnPenalty;

                float tentative = g[state] + cost;

                if (tentative < g[next])
                {
                    g[next] = tentative;
                    parent[next] = state;
                    open.Push(next, tentative + Heuristic(neighbor, end));
                }
            }
        }

        return null;
    }

    private bool IsBlocked(Vector2Int cell, float clearance)
    {
        Vector2 p = GridToWorld(cell);

        foreach (Room room in placedRooms)
        {
            Vector2 c = room.transform.position;

            if (Mathf.Abs(p.x - c.x) < roomHalfSize.x + clearance &&
                Mathf.Abs(p.y - c.y) < roomHalfSize.y + clearance)
                return true;
        }

        return false;
    }

    private int StubCells()
    {
        return Mathf.Max(
            Mathf.CeilToInt(corridorStubLength / pathfindingCellSize),
            Mathf.CeilToInt(roomClearance / pathfindingCellSize) + 2);
    }

    // True if the straight run leaving this gate hits another room's interior.
    private bool IsStubBlocked(Gate gate)
    {
        Vector2Int cell = WorldToGrid(gate.transform.position);
        Vector2Int dir = ToCardinal(gate.transform.up);
        int n = StubCells();

        for (int i = 1; i <= n; i++)
        {
            if (IsBlocked(cell + dir * i, 0f))
                return true;
        }

        return false;
    }

    // Two gates that face each other on one axis and are close enough for a straight corridor.
    private bool IsDirectLink(Gate a, Gate b)
    {
        Vector2Int cellA = WorldToGrid(a.transform.position);
        Vector2Int cellB = WorldToGrid(b.transform.position);
        Vector2Int dirA = ToCardinal(a.transform.up);
        Vector2Int dirB = ToCardinal(b.transform.up);
        Vector2Int delta = cellB - cellA;

        bool facing =
            dirB == -dirA &&
            ((dirA.x != 0 && delta.y == 0 && Mathf.Clamp(delta.x, -1, 1) == dirA.x) ||
             (dirA.y != 0 && delta.x == 0 && Mathf.Clamp(delta.y, -1, 1) == dirA.y));

        float length = delta.magnitude * pathfindingCellSize;

        // Too short (rooms touching or almost touching): no direct connector.
        if (!(facing && length <= gridSpacing && length >= minDirectLinkLength))
            return false;

        // The straight line must not pass through a room that sits in between.
        // (Gates can sit slightly inside their wall, so ignore the outer two cells.)
        Vector2Int step = new Vector2Int(Mathf.Clamp(delta.x, -1, 1), Mathf.Clamp(delta.y, -1, 1));
        int cellCount = Mathf.Abs(delta.x) + Mathf.Abs(delta.y);

        for (int i = 1; i < cellCount; i++)
        {
            if (IsBlocked(cellA + step * i, -pathfindingCellSize * 2f))
                return false;
        }

        return true;
    }

    private string BlockingRoom(Vector2Int cell)
    {
        Vector2 p = GridToWorld(cell);

        foreach (Room room in placedRooms)
        {
            Vector2 c = room.transform.position;

            if (Mathf.Abs(p.x - c.x) < roomHalfSize.x &&
                Mathf.Abs(p.y - c.y) < roomHalfSize.y)
                return room.name;
        }

        return "nothing";
    }

    // Plain Manhattan distance. Slightly inadmissible because existing
    // corridors are cheaper than 1, but it keeps the search fast and the
    // routes look fine for a dungeon.
    private static float Heuristic(Vector2Int a, Vector2Int b)
    {
        return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);
    }

    // ------------------------------------------------------------------
    // Network helpers
    // ------------------------------------------------------------------

    private bool HasEdge(Vector2Int a, Vector2Int b)
    {
        return network.TryGetValue(a, out HashSet<Vector2Int> set) && set.Contains(b);
    }

    private void AddEdge(Vector2Int a, Vector2Int b)
    {
        if (a == b)
            return;

        if (!network.TryGetValue(a, out HashSet<Vector2Int> setA))
        {
            network[a] = setA = new HashSet<Vector2Int>();
            MarkNearZone(a);
        }

        if (!network.TryGetValue(b, out HashSet<Vector2Int> setB))
        {
            network[b] = setB = new HashSet<Vector2Int>();
            MarkNearZone(b);
        }

        setA.Add(b);
        setB.Add(a);

        CellEdge edge = new CellEdge(a, b);
        edgeUsage.TryGetValue(edge, out int uses);
        edgeUsage[edge] = uses + 1;

        if (currentEdges != null)
            currentEdges.Add(edge);
    }

    // Cells closer to a corridor than one corridor width.
    private void MarkNearZone(Vector2Int center)
    {
        int r = Mathf.Max(0, Mathf.CeilToInt(MinCorridorSeparation() / pathfindingCellSize) - 1);

        for (int dx = -r; dx <= r; dx++)
        {
            for (int dy = -r; dy <= r; dy++)
                nearZone.Add(new Vector2Int(center.x + dx, center.y + dy));
        }
    }

    private bool IsNearCorridor(Vector2Int cell)
    {
        return nearZone.Contains(cell) && !network.ContainsKey(cell);
    }

    // Adds unit edges from -> to, moving along X first, then Y.
    private void AddLine(Vector2Int from, Vector2Int to)
    {
        Vector2Int current = from;

        while (current.x != to.x)
        {
            Vector2Int next = new Vector2Int(current.x + (to.x > current.x ? 1 : -1), current.y);
            AddEdge(current, next);
            current = next;
        }

        while (current.y != to.y)
        {
            Vector2Int next = new Vector2Int(current.x, current.y + (to.y > current.y ? 1 : -1));
            AddEdge(current, next);
            current = next;
        }
    }

    private bool IsStraight(Vector2Int cell, HashSet<Vector2Int> neighbors)
    {
        if (neighbors.Count != 2)
            return false;

        Vector2Int sum = Vector2Int.zero;
        foreach (Vector2Int n in neighbors)
            sum += n - cell;

        return sum == Vector2Int.zero;
    }

    // Runs start and end at dead ends, corners and junctions.
    private bool IsAnchor(Vector2Int cell)
    {
        return !IsStraight(cell, network[cell]);
    }

    private readonly struct CellEdge : System.IEquatable<CellEdge>
    {
        public readonly Vector2Int a;
        public readonly Vector2Int b;

        public CellEdge(Vector2Int p, Vector2Int q)
        {
            if (p.x < q.x || (p.x == q.x && p.y <= q.y))
            {
                a = p;
                b = q;
            }
            else
            {
                a = q;
                b = p;
            }
        }

        public bool Equals(CellEdge other) => a == other.a && b == other.b;
        public override bool Equals(object obj) => obj is CellEdge other && Equals(other);
        public override int GetHashCode() => (a.GetHashCode() * 397) ^ b.GetHashCode();
    }

    // ------------------------------------------------------------------
    // Overlap repair
    // ------------------------------------------------------------------

    // Double-checks the finished network for three kinds of overlap and tries to
    // fix them by re-routing the connections involved with stricter rules:
    //   1. Corner / junction pieces whose footprints overlap each other.
    //   2. Corridors running closer than one corridor width without being the same corridor.
    //   3. Corridor cells deep inside a room.
    // A re-route is only kept if it lowers the total number of overlaps.
    private bool RepairOverlaps()
    {
        if (!repairOverlaps)
            return true;

        HashSet<Vector2Int> offending = new HashSet<Vector2Int>();
        int before = FindOverlaps(offending, out int pieces0, out int parallel0, out int rooms0);

        if (before == 0)
        {
            Debug.Log("Overlap check: no overlaps found.");
            return true;
        }

        Debug.Log(
            $"Overlap check found {before} problem(s): {pieces0} overlapping corner/junction pieces, " +
            $"{parallel0} cells too close to another corridor, {rooms0} cells inside rooms. Repairing...");

        for (int pass = 0; pass < maxRepairPasses && before > 0; pass++)
        {
            // Connections touching an overlap, worst offenders first.
            List<(GateConnection conn, int hits)> candidates = new List<(GateConnection conn, int hits)>();

            foreach (GateConnection conn in gateConnections)
            {
                if (IsDirectLink(conn.gateA, conn.gateB))
                    continue; // a straight line can't be routed any better

                int hits = 0;
                foreach (CellEdge e in conn.edges)
                {
                    if (offending.Contains(e.a) || offending.Contains(e.b))
                        hits++;
                }

                if (hits > 0)
                    candidates.Add((conn, hits));
            }

            candidates.Sort((x, y) => y.hits.CompareTo(x.hits));

            bool improved = false;
            int tries = Mathf.Min(candidates.Count, 12);

            for (int i = 0; i < tries; i++)
            {
                GateConnection conn = candidates[i].conn;
                List<CellEdge> saved = new List<CellEdge>(conn.edges);

                RemoveRoute(conn);

                bool routed = RouteCorridor(conn, true);
                int after = int.MaxValue;
                HashSet<Vector2Int> newOffending = new HashSet<Vector2Int>();

                if (routed)
                    after = FindOverlaps(newOffending, out _, out _, out _);

                if (after < before)
                {
                    before = after;
                    offending = newOffending;
                    improved = true;
                    break;
                }

                // Not better: put the old route back exactly as it was.
                if (routed)
                    RemoveRoute(conn);

                RestoreRoute(conn, saved);
            }

            // Two corridors that overlap each other often both have to move.
            if (!improved)
            {
                int top = Mathf.Min(candidates.Count, 6);

                for (int i = 0; i < top && !improved; i++)
                {
                    for (int j = i + 1; j < top && !improved; j++)
                    {
                        GateConnection c1 = candidates[i].conn;
                        GateConnection c2 = candidates[j].conn;
                        List<CellEdge> saved1 = new List<CellEdge>(c1.edges);
                        List<CellEdge> saved2 = new List<CellEdge>(c2.edges);

                        RemoveRoute(c1);
                        RemoveRoute(c2);

                        bool ok1 = RouteCorridor(c1, true);
                        bool ok2 = ok1 && RouteCorridor(c2, true);

                        int after = int.MaxValue;
                        HashSet<Vector2Int> newOffending = new HashSet<Vector2Int>();

                        if (ok2)
                            after = FindOverlaps(newOffending, out _, out _, out _);

                        if (after < before)
                        {
                            before = after;
                            offending = newOffending;
                            improved = true;
                        }
                        else
                        {
                            if (ok2) RemoveRoute(c2);
                            if (ok1) RemoveRoute(c1);
                            RestoreRoute(c1, saved1);
                            RestoreRoute(c2, saved2);
                        }
                    }
                }
            }

            if (!improved)
                break;
        }

        if (before == 0)
        {
            Debug.Log("Overlap repair: all overlaps fixed.");
            return true;
        }

        Debug.LogWarning(
            $"Overlap repair finished with {before} problem(s) left. " +
            "Increase gridSpacing, or tick 'Reject Seed On Overlap' to retry with another seed.");

        LogRemainingOverlaps();
        return false;
    }

    // Counts overlaps in the current network and collects the cells involved.
    private int FindOverlaps(
        HashSet<Vector2Int> offending, out int pieceHits, out int parallelHits, out int roomHits)
    {
        offending.Clear();
        pieceHits = 0;
        parallelHits = 0;
        roomHits = 0;

        // 1. Corner / junction pieces overlapping each other.
        List<Vector2Int> pieces = new List<Vector2Int>();
        foreach (Vector2Int cell in network.Keys)
        {
            if (PieceHalfExtent(cell) > 0f)
                pieces.Add(cell);
        }

        for (int i = 0; i < pieces.Count; i++)
        {
            for (int j = i + 1; j < pieces.Count; j++)
            {
                Vector2Int a = pieces[i];
                Vector2Int b = pieces[j];
                float reach = PieceHalfExtent(a) + PieceHalfExtent(b) - 0.01f;

                if (Mathf.Abs(a.x - b.x) * pathfindingCellSize < reach &&
                    Mathf.Abs(a.y - b.y) * pathfindingCellSize < reach)
                {
                    pieceHits++;
                    offending.Add(a);
                    offending.Add(b);
                }
            }
        }

        // 2. Two corridor cells closer than one corridor width that aren't
        //    part of the same corridor (not reachable within a short walk).
        int sep = Mathf.Max(1, Mathf.CeilToInt(MinCorridorSeparation() / pathfindingCellSize));
        int r = sep - 1;

        if (r > 0)
        {
            foreach (Vector2Int c in network.Keys)
            {
                HashSet<Vector2Int> reach = ReachWithin(c, 2 * r);
                bool bad = false;

                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dy = -r; dy <= r; dy++)
                    {
                        if (dx == 0 && dy == 0)
                            continue;

                        Vector2Int d = new Vector2Int(c.x + dx, c.y + dy);

                        if (network.ContainsKey(d) && !reach.Contains(d))
                        {
                            bad = true;
                            offending.Add(d);
                        }
                    }
                }

                if (bad)
                {
                    parallelHits++;
                    offending.Add(c);
                }
            }
        }

        // 3. Corridor cells inside a room. Gates may sit a little inside the
        //    wall, so only count cells clearly past it.
        float inset = pathfindingCellSize * 2f;
        foreach (Vector2Int c in network.Keys)
        {
            if (IsBlocked(c, -inset))
            {
                roomHits++;
                offending.Add(c);
            }
        }

        return pieceHits + parallelHits + roomHits;
    }

    // Parallel corridors must be at least as far apart as the widest corner/junction
    // piece, otherwise their corner pieces overlap even when their walls just touch.
    private float MinCorridorSeparation()
    {
        float piece = 0f;

        if (cornerPrefab != null)
            piece = Mathf.Max(piece, cornerHalfExtent * 2f);

        if (junctionTPrefab != null || junctionCrossPrefab != null)
            piece = Mathf.Max(piece, junctionHalfExtent * 2f);

        return Mathf.Max(corridorWidth, piece);
    }

    private void LogRemainingOverlaps()
    {
        HashSet<Vector2Int> offending = new HashSet<Vector2Int>();
        FindOverlaps(offending, out int pieces, out int parallel, out int rooms);

        List<string> spots = new List<string>();
        foreach (Vector2Int cell in offending)
        {
            if (spots.Count >= 12)
                break;

            Vector2 w = GridToWorld(cell);
            spots.Add($"({w.x:F0},{w.y:F0}) deg {network[cell].Count}");
        }

        Debug.LogWarning(
            $"Remaining overlaps: {pieces} piece, {parallel} parallel, {rooms} in-room. " +
            $"Effective min corridor separation {MinCorridorSeparation():F1}. " +
            $"Cells (world pos, neighbours): {string.Join(" | ", spots)}");
    }

    // Half size of the corner/junction piece at this cell, or 0 if there isn't one.
    private float PieceHalfExtent(Vector2Int cell)
    {
        HashSet<Vector2Int> n = network[cell];

        switch (n.Count)
        {
            case 2: return !IsStraight(cell, n) && cornerPrefab != null ? cornerHalfExtent : 0f;
            case 3: return junctionTPrefab != null ? junctionHalfExtent : 0f;
            case 4: return junctionCrossPrefab != null ? junctionHalfExtent : 0f;
            default: return 0f;
        }
    }

    // Every network cell reachable from start within 'depth' steps.
    private HashSet<Vector2Int> ReachWithin(Vector2Int start, int depth)
    {
        HashSet<Vector2Int> seen = new HashSet<Vector2Int> { start };
        List<Vector2Int> frontier = new List<Vector2Int> { start };

        for (int step = 0; step < depth && frontier.Count > 0; step++)
        {
            List<Vector2Int> next = new List<Vector2Int>();

            foreach (Vector2Int cell in frontier)
            {
                foreach (Vector2Int n in network[cell])
                {
                    if (seen.Add(n))
                        next.Add(n);
                }
            }

            frontier = next;
        }

        return seen;
    }

    // Cells where a new corner/junction/branch would overlap an existing piece.
    private HashSet<Vector2Int> BuildAnchorZone()
    {
        HashSet<Vector2Int> zone = new HashSet<Vector2Int>();
        float half = Mathf.Max(cornerHalfExtent, junctionHalfExtent);
        int r = Mathf.Max(0, Mathf.CeilToInt(half * 2f / pathfindingCellSize) - 1);

        foreach (Vector2Int cell in network.Keys)
        {
            if (PieceHalfExtent(cell) <= 0f)
                continue;

            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                    zone.Add(new Vector2Int(cell.x + dx, cell.y + dy));
            }
        }

        return zone;
    }

    // Removes a connection's corridor. Edges shared with other connections stay.
    private void RemoveRoute(GateConnection c)
    {
        foreach (CellEdge e in c.edges)
        {
            if (!edgeUsage.TryGetValue(e, out int uses))
                continue;

            if (uses <= 1)
            {
                edgeUsage.Remove(e);
                RemoveNetworkEdge(e.a, e.b);
            }
            else
            {
                edgeUsage[e] = uses - 1;
            }
        }

        c.edges.Clear();

        nearZone.Clear();
        foreach (Vector2Int cell in network.Keys)
            MarkNearZone(cell);
    }

    private void RestoreRoute(GateConnection c, List<CellEdge> saved)
    {
        c.edges.Clear();
        currentEdges = c.edges;

        foreach (CellEdge e in saved)
            AddEdge(e.a, e.b);

        currentEdges = null;
    }

    private void RemoveNetworkEdge(Vector2Int a, Vector2Int b)
    {
        if (network.TryGetValue(a, out HashSet<Vector2Int> setA))
        {
            setA.Remove(b);
            if (setA.Count == 0)
                network.Remove(a);
        }

        if (network.TryGetValue(b, out HashSet<Vector2Int> setB))
        {
            setB.Remove(a);
            if (setB.Count == 0)
                network.Remove(b);
        }
    }

    // ------------------------------------------------------------------
    // Building corridor objects from the network
    // ------------------------------------------------------------------

    private void BuildCorridorObjects()
    {
        HashSet<CellEdge> visited = new HashSet<CellEdge>();

        // Straight runs between anchors.
        foreach (KeyValuePair<Vector2Int, HashSet<Vector2Int>> entry in network)
        {
            Vector2Int anchor = entry.Key;

            if (!IsAnchor(anchor))
                continue;

            foreach (Vector2Int neighbor in entry.Value)
            {
                if (!visited.Add(new CellEdge(anchor, neighbor)))
                    continue;

                Vector2Int previous = anchor;
                Vector2Int current = neighbor;

                while (!IsAnchor(current))
                {
                    Vector2Int next = OtherNeighbor(network[current], previous);
                    visited.Add(new CellEdge(current, next));
                    previous = current;
                    current = next;
                }

                // Stop each run at the edge of the corner/junction piece instead of
                // its centre, otherwise the hallway walls poke into the piece.
                Vector2 segStart = GridToWorld(anchor);
                Vector2 segEnd = GridToWorld(current);
                Vector2 runDir = (segEnd - segStart).normalized;

                segStart += runDir * AnchorTrim(anchor);
                segEnd -= runDir * AnchorTrim(current);

                if (Vector2.Dot(segEnd - segStart, runDir) > 0.01f)
                    CreateCorridorSegment(segStart, segEnd);
            }
        }

        // Corner pieces at every degree-2 turn.
        foreach (KeyValuePair<Vector2Int, HashSet<Vector2Int>> entry in network)
        {
            if (entry.Value.Count != 2 || IsStraight(entry.Key, entry.Value))
                continue;

            Vector2Int armA = Vector2Int.zero;
            Vector2Int armB = Vector2Int.zero;
            bool first = true;

            foreach (Vector2Int n in entry.Value)
            {
                if (first) { armA = n - entry.Key; first = false; }
                else armB = n - entry.Key;
            }

            CreateCorner(GridToWorld(entry.Key), armA, armB);
        }

        // T and 4-way intersections.
        int tCount = 0;
        int crossCount = 0;

        foreach (KeyValuePair<Vector2Int, HashSet<Vector2Int>> entry in network)
        {
            if (entry.Value.Count == 3)
            {
                tCount++;
                CreateTJunction(entry.Key, entry.Value);
            }
            else if (entry.Value.Count == 4)
            {
                crossCount++;
                CreateCrossJunction(entry.Key);
            }
        }

        Debug.Log($"Junctions found: {tCount} T, {crossCount} 4-way.");

        if (tCount > 0 && junctionTPrefab == null)
            Debug.LogWarning("T junctions exist but 'Junction T Prefab' is not assigned on StageGenerator.");

        if (crossCount > 0 && junctionCrossPrefab == null)
            Debug.LogWarning("4-way junctions exist but 'Junction Cross Prefab' is not assigned on StageGenerator.");
    }

    // How far a run must stop short of an anchor cell so it doesn't overlap the piece there.
    private float AnchorTrim(Vector2Int cell)
    {
        switch (network[cell].Count)
        {
            case 2: return cornerPrefab != null ? cornerHalfExtent : 0f;
            case 3: return junctionTPrefab != null ? junctionHalfExtent : 0f;
            case 4: return junctionCrossPrefab != null ? junctionHalfExtent : 0f;
            default: return 0f; // dead end / gate
        }
    }

    private void CreateTJunction(Vector2Int cell, HashSet<Vector2Int> neighbors)
    {
        if (junctionTPrefab == null)
            return;

        // The one direction with no corridor is the "missing" side.
        Vector2Int missing = Vector2Int.up;
        foreach (Vector2Int d in Dirs)
        {
            if (!neighbors.Contains(cell + d))
            {
                missing = d;
                break;
            }
        }

        // Base prefab has its missing side facing North (up).
        float angle = Vector2.SignedAngle(Vector2.up, (Vector2)missing);

        Instantiate(
            junctionTPrefab,
            GridToWorld(cell),
            Quaternion.Euler(0f, 0f, angle),
            corridorParent);

        corridorObjectCount++;
    }

    private void CreateCrossJunction(Vector2Int cell)
    {
        if (junctionCrossPrefab == null)
            return;

        Instantiate(
            junctionCrossPrefab,
            GridToWorld(cell),
            Quaternion.identity,
            corridorParent);

        corridorObjectCount++;
    }

    private static Vector2Int OtherNeighbor(HashSet<Vector2Int> neighbors, Vector2Int exclude)
    {
        foreach (Vector2Int n in neighbors)
        {
            if (n != exclude)
                return n;
        }
        return exclude;
    }

    private void CreateCorridorSegment(Vector2 start, Vector2 end)
    {
        Vector2 difference = end - start;
        float length = difference.magnitude;

        if (length < 0.01f)
            return;

        Vector2 direction = difference / length;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;

        // Split into equal pieces so no tiny squashed sliver is left at the end.
        int count = Mathf.Max(1, Mathf.CeilToInt(length / corridorSegmentLength - 0.001f));
        float segmentLength = length / count;

        for (int i = 0; i < count; i++)
        {
            Vector2 position = start + direction * (segmentLength * (i + 0.5f));

            GameObject corridor = Instantiate(
                corridorPrefab,
                position,
                Quaternion.Euler(0f, 0f, angle),
                corridorParent);

            corridor.transform.localScale = new Vector3(
                segmentLength / corridorSegmentLength, 1f, 1f);

            corridorObjectCount++;
        }
    }

    // armA / armB are the unit directions from the corner towards its two neighbours.
    // Orientation math is the same as your original (incoming = -armA, outgoing = armB)
    // and gives identical results regardless of which arm is called A or B.
    private void CreateCorner(Vector2 position, Vector2Int armA, Vector2Int armB)
    {
        if (cornerPrefab == null)
            return;

        Vector2 incoming = -(Vector2)armA;
        Vector2 outgoing = (Vector2)armB;

        float angle = Vector2.SignedAngle(Vector2.up, incoming);
        bool leftTurn = Vector2.SignedAngle(incoming, outgoing) > 0f;

        GameObject corner = Instantiate(
            cornerPrefab,
            position,
            Quaternion.Euler(0f, 0f, angle),
            corridorParent);

        if (leftTurn)
            corner.transform.localScale = new Vector3(-1f, 1f, 1f);

        corridorObjectCount++;
    }

    // ------------------------------------------------------------------
    // Grid / direction utilities
    // ------------------------------------------------------------------

    private Vector2Int WorldToGrid(Vector2 position)
    {
        return new Vector2Int(
            Mathf.RoundToInt(position.x / pathfindingCellSize),
            Mathf.RoundToInt(position.y / pathfindingCellSize));
    }

    private Vector2 GridToWorld(Vector2Int cell)
    {
        return new Vector2(cell.x * pathfindingCellSize, cell.y * pathfindingCellSize);
    }

    private void WarnIfOffGrid(Gate gate)
    {
        Vector2 p = gate.transform.position;
        Vector2 snapped = GridToWorld(WorldToGrid(p));

        if (Vector2.Distance(p, snapped) > 0.05f)
        {
            Debug.LogWarning(
                $"Gate '{gate.name}' at {p} is not on the pathfinding grid " +
                $"(cell size {pathfindingCellSize}); its corridor will be offset by " +
                $"{Vector2.Distance(p, snapped):F2}. Change pathfindingCellSize so it divides gate positions evenly.");
        }
    }

    private static Vector2Int ToCardinal(Vector2 direction)
    {
        if (Mathf.Abs(direction.x) > Mathf.Abs(direction.y))
            return direction.x > 0f ? Vector2Int.right : Vector2Int.left;

        return direction.y > 0f ? Vector2Int.up : Vector2Int.down;
    }

    private static int DirIndex(Vector2Int dir)
    {
        if (dir == Vector2Int.up) return 0;
        if (dir == Vector2Int.down) return 1;
        if (dir == Vector2Int.left) return 2;
        return 3;
    }

    // ------------------------------------------------------------------
    // Minimal binary min-heap for A*
    // ------------------------------------------------------------------

    private sealed class MinHeap
    {
        private readonly List<(int state, float priority)> items =
            new List<(int state, float priority)>();

        public int Count => items.Count;

        public void Push(int state, float priority)
        {
            items.Add((state, priority));
            int i = items.Count - 1;

            while (i > 0)
            {
                int parent = (i - 1) / 2;

                if (items[parent].priority <= items[i].priority)
                    break;

                (items[parent], items[i]) = (items[i], items[parent]);
                i = parent;
            }
        }

        public int Pop()
        {
            int result = items[0].state;
            int last = items.Count - 1;

            items[0] = items[last];
            items.RemoveAt(last);

            int i = 0;
            int n = items.Count;

            while (true)
            {
                int left = 2 * i + 1;
                int right = left + 1;
                int smallest = i;

                if (left < n && items[left].priority < items[smallest].priority)
                    smallest = left;

                if (right < n && items[right].priority < items[smallest].priority)
                    smallest = right;

                if (smallest == i)
                    break;

                (items[smallest], items[i]) = (items[i], items[smallest]);
                i = smallest;
            }

            return result;
        }
    }
}