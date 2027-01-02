using LlmRpg.Core.Combat;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Dungeons;

// Dungeon generation (spec Appendix A.1 / §12.2): the carve pipeline —
// main path → branches/dead ends → features → rooms → dead-end top-up →
// join pass → tile painting → BFS validation with retry. Algorithm
// research: docs/research/tunneler-algorithms.md (v3 corridor walk, capped
// joins, coverage floor). Invariant: every phase's rng draw order is part
// of the determinism contract — changing it changes every generated map.

/// <summary>A 2D grid coordinate (x = column, y = row).</summary>
public readonly record struct Point(int X, int Y);

/// <summary>The orthogonal walk directions, in the N/E/S/W order the candidate enumeration uses.</summary>
internal enum Dir
{
    North = 0,
    East = 1,
    South = 2,
    West = 3,
}

/// <summary>Thrown when GenerateFloorWithRetry exhausts every attempt without producing a floor that passes ValidateFloor — the §12.2 step 6 safety net (structurally unreachable given the carve guarantees: the carved network is connected by construction).</summary>
public sealed class MapGenerationException(string message) : Exception(message);

/// <summary>A dungeon-generation request — the input of Generate. The defaults are the §12.1 values (24×24 floor, encounter rate 12 — engine-side, never LLM-chosen); the floor count must lie in 1..4 (§12.1).</summary>
public record DungeonRequest(
    string Id,
    string ThemeId,
    int Floors,
    int Level,
    long Seed,
    string? Name = null,
    int Width = 24,
    int Height = 24,
    int EncounterRate = 12,
    int CreatedDay = 1);

/// <summary>The path-crawling dungeon generator (spec Appendix A.1 / §12.2). All randomness comes from the caller's SeededRng, so a given seed always produces the same map (deterministic, replayable).</summary>
public static class DungeonGenerator
{
    /// <summary>The default floor width (tunable; §12.1).</summary>
    internal const int DefaultWidth = 24;

    /// <summary>The default floor height (tunable; §12.1).</summary>
    internal const int DefaultHeight = 24;

    /// <summary>The inclusive lower bound of the main-path run length — the corridor walker commits to a straight run of rng.NextInt(MinRunSteps, MaxRunSteps + 1) cells; bends happen only at run boundaries, never mid-run (winding-hallway grammar, docs/research/tunneler-algorithms.md §4).</summary>
    internal const int MinRunSteps = 4;

    /// <summary>The inclusive upper bound of the main-path run length (see MinRunSteps).</summary>
    internal const int MaxRunSteps = 12;

    /// <summary>The probability that a run-end junction continues straight instead of turning 90° — straight segments average runMean / (1 − p) cells.</summary>
    internal const double ContinueStraightChance = 0.4;

    /// <summary>The probability that a branch takes its one stylistic 90° bend — at most one bend per branch; forced blocked turns do not consume the roll.</summary>
    internal const double BranchBendChance = 0.5;

    /// <summary>The probability that a 90° turn takes a candidate that reduces the Manhattan distance to the beacon (a seeded pick among several such candidates); the alternatives are otherwise picked uniformly.</summary>
    private const double DistanceReducingTurnChance = 0.8;

    /// <summary>The minimum main-path length in cells — whole walk attempts shorter than this are retried, up to MaxCarveAttempts attempts.</summary>
    internal const int MinPathCells = 60;

    /// <summary>Maximum whole carve attempts per CarveMainPath call: attempt 0 uses the caller's rng, attempts 1..7 derive theirs via Mix. The first attempt reaching MinPathCells wins; otherwise the longest path wins (ties → lowest attempt index).</summary>
    internal const int MaxCarveAttempts = 8;

    /// <summary>The probability that a branch walk spawns at a cadence hit (§12.2 step 2).</summary>
    internal const double BranchChance = 0.5;

    /// <summary>The minimum number of dead ends per floor (walkable cells with exactly one walkable orthogonal neighbor, excluding entrance and exit). The generator never throws when the top-up falls short — downstream validation fails loudly instead.</summary>
    internal const int MinDeadEnds = 3;

    /// <summary>The inclusive branch-step range (3, 10), split into two consts because a const cannot be a tuple: a spawned branch walks at most rng.NextInt(MinBranchSteps, MaxBranchSteps + 1) steps, ending early when fully stuck.</summary>
    internal const int MinBranchSteps = 3;

    /// <summary>The inclusive upper bound of the branch-step range (see MinBranchSteps).</summary>
    internal const int MaxBranchSteps = 10;

    /// <summary>The maximum number of COUNTED force-spawn top-up attempts in CarveBranches — only attempts whose walk paints ≥ 1 cell count; an attempt with no viable step is a free retry (bounded by MaxConsecutiveFreeRetries). After the cap the loop ends and the deterministic pocket-stub pass tries to reach the bound without draws.</summary>
    internal const int MaxForceSpawns = 20;

    /// <summary>The maximum number of CONSECUTIVE empty (0-painted) force-spawn attempts in CarveBranches and EnsureMinimumDeadEnds — termination guard: the dead-end churn protection can swallow every root's viable steps (the root filter is weaker than the walk's viability predicate), leaving every attempt a free retry that never advances the counted cap. The guard consumes no rng draws — healthy runs reset the streak on every counted attempt and never approach the bound.</summary>
    internal const int MaxConsecutiveFreeRetries = 50;

    /// <summary>The maximum number of RE-validation retries in GenerateFloorWithRetry (spec Appendix A.1 step 6: "retry (≤3) on failure"): the initial attempt plus up to this many derived-seed regenerations before throwing MapGenerationException.</summary>
    internal const int MaxValidateRetries = 3;

    /// <summary>The inclusive lower bound of the floor count (§12.1: "floors 1–4") — the Floors guard of Generate.</summary>
    internal const int MinFloors = 1;

    /// <summary>The inclusive upper bound of the floor count (see MinFloors).</summary>
    internal const int MaxFloors = 4;

    /// <summary>The structural minimum number of <c>monster_party</c> features in a generated dungeon file (all floors combined). Enforced per floor by <see cref="EnsureMinimumMonsterParties"/> at <see cref="MinimumMonsterPartiesForFloor"/> per floor, which sums to at least this total for every floor count — never by raising the dead-end roll probability.</summary>
    public const int MinimumMonsterPartiesPerDungeon = 8;

    /// <summary>Derived-stream index for the monster-party deficit fill. The fill uses its own RNG stream (<c>Mix(floorSeed, MonsterPartyFillStreamIndex)</c>), so the carve/feature/hazard draw order is untouched and every fill is deterministic per (floorSeed, dungeonSeed).</summary>
    internal const long MonsterPartyFillStreamIndex = 8181;

    /// <summary>The exclusive upper bound of the dead-end feature roll — one rng.NextInt(0, FeatureRollMax) draw per dead end maps onto the weighted table of PlaceDeadEndFeatures.</summary>
    internal const int FeatureRollMax = 100;

    /// <summary>The monster-spawn roll bound (exclusive): rolls [0, 40) — 40% of the table.</summary>
    internal const int MonsterRollUpperExclusive = 40;

    /// <summary>The chest roll bound (exclusive): rolls [40, 65) — 25% of the table.</summary>
    internal const int ChestRollUpperExclusive = 65;

    /// <summary>The locked-door roll bound (exclusive): rolls [65, 80) — 15% of the table.</summary>
    internal const int DoorRollUpperExclusive = 80;

    /// <summary>The teleport roll bound (exclusive): rolls [80, 90) — 10% of the table.</summary>
    internal const int TeleportRollUpperExclusive = 90;

    /// <summary>The inclusive room-interval range (10, 16), split into two consts because a const cannot be a tuple: rooms spawn unconditionally every rng.NextInt(RoomIntervalMinSteps, RoomIntervalMaxSteps + 1) main-path steps (spec Appendix A.1 step 4).</summary>
    internal const int RoomIntervalMinSteps = 10;

    /// <summary>The inclusive upper bound of the room-interval range (see RoomIntervalMinSteps).</summary>
    internal const int RoomIntervalMaxSteps = 16;

    /// <summary>Per-tip probability that the join pass opens a loop link. ONE Chance roll per tip in row-major order — consumed even when it fails; rolling stops once MaxJoins links are open.</summary>
    internal const double JoinChance = 0.15;

    /// <summary>The maximum loops (join links) per floor — a near-tree with a few shortcuts, never a web of connections.</summary>
    internal const int MaxJoins = 3;

    /// <summary>The inclusive lower bound of the join look-ahead band (Chebyshev distance from the tip to the link target); a band of ≥ 2 also guarantees the target is never orthogonally adjacent to the tip (already connected — no loop needed).</summary>
    internal const int JoinLookaheadMin = 3;

    /// <summary>The inclusive upper bound of the join look-ahead band (see JoinLookaheadMin).</summary>
    internal const int JoinLookaheadMax = 4;

    /// <summary>Derived-stream index for the impassable-floor hazard pass. Hazards use their own RNG stream so the existing carve/feature/join draw order stays untouched; themes without ImpassableFloors skip the pass entirely (legacy floors stay byte-identical).</summary>
    internal const long ImpassableFloorStreamIndex = 5151;

    /// <summary>Per-room chance that a room hosts an impassable floor hazard (water, sewage, pit, lava, mire or void) when the theme declares hazards. The pass also attempts a deterministic fallback placement so a hazard-bearing theme always gets at least one hazard per floor when a safe room cell exists.</summary>
    internal const double ImpassableFloorChance = 0.6;

    /// <summary>The coverage floor, in percent of floor cells: a floor whose walkable share is below this fails GenerateFloorWithRetry's validation and regenerates with a derived sub-seed (Cogmind's openness test / rot.js dugPercentage: 0.2 — docs/research/tunneler-algorithms.md §4). Integer percent — the check is walkable * 100 &lt; percent * width * height (no float boundary).</summary>
    internal const int CoverageFloorPercent = 20;

    /// <summary>The four directions in N/E/S/W order (the candidate enumeration order).</summary>
    private static readonly Dir[] AllDirs = [Dir.North, Dir.East, Dir.South, Dir.West];

    /// <summary>Carves the main path (spec §12.2 step 1) into grid: picks a seeded random edge cell as the entrance, then runs the beacon-guided corridor walk (see WalkMainPath) with an anti-trap turn filter, retrying until the path reaches MinPathCells cells. Every walked cell is painted Floor; the exit is selected after the walk (see SelectExit).</summary>
    public static (Point Entrance, Point Exit) CarveMainPath(Grid grid, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);

        var (entrance, exit, _) = CarveMainPathWithOrder(grid, rng);
        return (entrance, exit);
    }

    /// <summary>Same as CarveMainPath, but also returns the walked cells in visit order (entrance first).</summary>
    public static (Point Entrance, Point Exit, IReadOnlyList<Point> PathOrder) CarveMainPathWithOrder(
        Grid grid, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);

        long originalSeed = rng.Seed;

        SeededRng bestRng = rng;
        Point bestEntrance = default;
        Point bestBeacon = default;
        (int xLo, int xHi, int yLo, int yHi) bestQuadrant = default;
        List<Point> bestPath = [];

        for (int attempt = 0; attempt < MaxCarveAttempts; attempt++)
        {
            SeededRng attemptRng = attempt == 0
                ? rng
                : new SeededRng(SeededRng.Mix(originalSeed, attempt));

            Point entrance = PickEntrance(grid, attemptRng);
            (int xLo, int xHi, int yLo, int yHi) quadrant = FarthestQuadrant(grid, entrance);
            Point beacon = PickQuadrantCell(grid, attemptRng, quadrant);
            List<Point> path = WalkMainPath(grid, attemptRng, entrance, beacon);

            if (path.Count >= MinPathCells)
            {
                bestRng = attemptRng;
                bestEntrance = entrance;
                bestBeacon = beacon;
                bestQuadrant = quadrant;
                bestPath = path;
                break; // the first attempt reaching the bound wins
            }

            if (attempt == 0 || path.Count > bestPath.Count)
            {
                bestRng = attemptRng;
                bestEntrance = entrance;
                bestBeacon = beacon;
                bestQuadrant = quadrant;
                bestPath = path;
            }
        }

        foreach (Point cell in bestPath)
        {
            grid.Set(cell.X, cell.Y, TileCode.Floor);
        }

        Point exit = SelectExit(bestRng, bestEntrance, bestBeacon, bestQuadrant, bestPath);
        return (bestEntrance, exit, bestPath);
    }

    /// <summary>Picks the entrance: a uniformly seeded edge cell. The edge cells are enumerated deterministically — top row, bottom row, then the left and right column interiors (a corner is listed exactly once, in the top/bottom row).</summary>
    internal static Point PickEntrance(Grid grid, SeededRng rng)
    {
        var edges = new List<Point>();
        for (int x = 0; x < grid.Width; x++)
        {
            edges.Add(new Point(x, 0));
        }
        for (int x = 0; x < grid.Width; x++)
        {
            edges.Add(new Point(x, grid.Height - 1));
        }
        for (int y = 1; y < grid.Height - 1; y++)
        {
            edges.Add(new Point(0, y));
        }
        for (int y = 1; y < grid.Height - 1; y++)
        {
            edges.Add(new Point(grid.Width - 1, y));
        }
        return rng.Pick(edges);
    }

    /// <summary>The quadrant farthest from entrance: the grid quarter containing the farthest corner (maximum squared Euclidean distance, ties broken by the fixed corner order top-left → top-right → bottom-left → bottom-right). The x halves split at Width / 2, the y halves at Height / 2.</summary>
    internal static (int xLo, int xHi, int yLo, int yHi) FarthestQuadrant(Grid grid, Point entrance)
    {
        (int X, int Y)[] corners =
        [
            (0, 0),
            (grid.Width - 1, 0),
            (0, grid.Height - 1),
            (grid.Width - 1, grid.Height - 1),
        ];

        int bestDistanceSquared = -1;
        (int X, int Y) farthest = corners[0];
        foreach ((int cx, int cy) in corners)
        {
            int dx = cx - entrance.X;
            int dy = cy - entrance.Y;
            int distanceSquared = dx * dx + dy * dy;
            if (distanceSquared > bestDistanceSquared) // strict > keeps the earlier corner on ties
            {
                bestDistanceSquared = distanceSquared;
                farthest = (cx, cy);
            }
        }

        int xLo = farthest.X < grid.Width / 2 ? 0 : grid.Width / 2;
        int xHi = farthest.X < grid.Width / 2 ? grid.Width / 2 : grid.Width;
        int yLo = farthest.Y < grid.Height / 2 ? 0 : grid.Height / 2;
        int yHi = farthest.Y < grid.Height / 2 ? grid.Height / 2 : grid.Height;

        return (xLo, xHi, yLo, yHi);
    }

    /// <summary>Picks a uniformly seeded cell inside the given quadrant (row-major enumeration) — the walk's beacon, and the exit's fallback pool when the beacon was not walked.</summary>
    internal static Point PickQuadrantCell(Grid grid, SeededRng rng, (int xLo, int xHi, int yLo, int yHi) quadrant)
    {
        var cells = new List<Point>();
        for (int y = quadrant.yLo; y < quadrant.yHi; y++)
        {
            for (int x = quadrant.xLo; x < quadrant.xHi; x++)
            {
                cells.Add(new Point(x, y));
            }
        }
        return rng.Pick(cells);
    }

    /// <summary>The initial walk direction: away from the border the entrance sits on. A corner entrance sits on two borders → two inward candidates, resolved by a seeded tie-break pick.</summary>
    internal static Dir? InitialDirection(Grid grid, IReadOnlySet<Point> visited, Point entrance, SeededRng rng)
    {
        var inward = new List<Dir>();
        if (entrance.Y == 0) { inward.Add(Dir.South); }
        if (entrance.Y == grid.Height - 1) { inward.Add(Dir.North); }
        if (entrance.X == 0) { inward.Add(Dir.East); }
        if (entrance.X == grid.Width - 1) { inward.Add(Dir.West); }

        var viable = inward.Where(d => Viable(grid, visited, entrance, d)).ToList();
        return viable.Count == 0 ? null : rng.Pick(viable);
    }

    /// <summary>Runs one main-path walk attempt (v3 corridor walk): a self-avoiding walker from entrance guided toward beacon (a seeded cell in the quadrant farthest from the entrance). It commits to straight runs of rng.NextInt(MinRunSteps, MaxRunSteps + 1) cells and bends only at run boundaries — the winding-hallway grammar (docs/research/tunneler-algorithms.md §4).</summary>
    internal static List<Point> WalkMainPath(Grid grid, SeededRng rng, Point entrance, Point beacon)
    {
        var visited = new HashSet<Point> { entrance };
        var path = new List<Point> { entrance };

        Dir? dir = InitialDirection(grid, visited, entrance, rng);

        Point current = entrance;
        int runLeft = 0; // 0 → the first iteration must (re)choose a direction
        int maxSteps = grid.Width * grid.Height; // hard safety cap — the candidate scan should never exhaust it

        for (int step = 0; step < maxSteps; step++)
        {
            bool dirViable = dir is not null && Viable(grid, visited, current, dir.Value);
            if (runLeft <= 0 || !dirViable)
            {
                var candidates = new List<Dir>();
                foreach (Dir candidate in AllDirs)
                {
                    if (Viable(grid, visited, current, candidate))
                    {
                        candidates.Add(candidate);
                    }
                }
                if (candidates.Count == 0)
                {
                    break;
                }

                if (dir is not null && candidates.Contains(dir.Value) && rng.Chance(ContinueStraightChance))
                {
                    runLeft = rng.NextInt(MinRunSteps, MaxRunSteps + 1);
                }
                else
                {
                    var alternatives = new List<Dir>();
                    foreach (Dir candidate in candidates)
                    {
                        if (candidate != dir)
                        {
                            alternatives.Add(candidate);
                        }
                    }

                    if (alternatives.Count == 0)
                    {
                        if (dir is null)
                        {
                            break; // degenerate grid: no direction and no candidates — stuck
                        }

                        // The only viable direction is the current one — keep going.
                        runLeft = rng.NextInt(MinRunSteps, MaxRunSteps + 1);
                    }
                    else
                    {
                        // Anti-trap filter (v2 semantics, scoped to turns): keep
                        // only candidates whose target cell has ≥ 1 unvisited
                        // neighbor other than the current cell — i.e. avoid
                        // turning into a cell fully enclosed by the walk's own
                        // trail. Used only when the filtered set is non-empty.
                        var escaped = new List<Dir>();
                        foreach (Dir candidate in alternatives)
                        {
                            if (HasEscape(grid, visited, current, Step(current, candidate)))
                            {
                                escaped.Add(candidate);
                            }
                        }

                        if (escaped.Count > 0)
                        {
                            alternatives = escaped;
                        }

                        dir = PickTurn(current, beacon, alternatives, rng);
                        runLeft = rng.NextInt(MinRunSteps, MaxRunSteps + 1);
                    }
                }
            }

            Point target = Step(current, dir!.Value);
            visited.Add(target);
            path.Add(target);
            current = target;
            runLeft--;
        }

        return path;
    }

    /// <summary>Picks the new direction for a turn among alternatives (the candidates other than the current direction). When at least one alternative reduces the Manhattan distance to beacon, the DistanceReducingTurnChance roll is made: pass → seeded pick among the distance-reducing members; fail → seeded uniform pick over all alternatives.</summary>
    internal static Dir PickTurn(Point current, Point beacon, List<Dir> alternatives, SeededRng rng)
    {
        int currentDistance = Manhattan(current, beacon);
        var reducing = new List<Dir>();
        foreach (Dir option in alternatives)
        {
            if (Manhattan(Step(current, option), beacon) < currentDistance)
            {
                reducing.Add(option);
            }
        }

        if (reducing.Count > 0)
        {
            return rng.Chance(DistanceReducingTurnChance)
                ? rng.Pick(reducing)
                : rng.Pick(alternatives);
        }

        return rng.Pick(alternatives);
    }

    /// <summary>Selects the exit after the walk: The beacon was walked → exit = beacon. Else walked cells inside the far quadrant exist → seeded uniform pick among them (continuing the winning attempt's rng stream).</summary>
    internal static Point SelectExit(
        SeededRng rng, Point entrance, Point beacon, (int xLo, int xHi, int yLo, int yHi) quadrant,
        IReadOnlyList<Point> path)
    {
        if (beacon != entrance && path.Contains(beacon))
        {
            return beacon;
        }

        var quadrantCells = new List<Point>();
        foreach (Point cell in path)
        {
            if (cell != entrance
                && cell.X >= quadrant.xLo && cell.X < quadrant.xHi
                && cell.Y >= quadrant.yLo && cell.Y < quadrant.yHi)
            {
                quadrantCells.Add(cell);
            }
        }
        if (quadrantCells.Count > 0)
        {
            return rng.Pick(quadrantCells);
        }

        Point farthest = entrance;
        int bestDistanceSquared = -1;
        foreach (Point cell in path)
        {
            if (cell == entrance) { continue; }
            int dx = cell.X - entrance.X;
            int dy = cell.Y - entrance.Y;
            int distanceSquared = dx * dx + dy * dy;
            if (distanceSquared > bestDistanceSquared)
            {
                bestDistanceSquared = distanceSquared;
                farthest = cell;
            }
        }
        return farthest; // degenerate single-cell path: the entrance itself
    }

    /// <summary>The direction opposite dir (N↔S, E↔W).</summary>
    internal static Dir Opposite(Dir dir) => (Dir)(((int)dir + 2) & 3);

    /// <summary>The (dx, dy) offset of dir (N = −y, E = +x, S = +y, W = −x).</summary>
    internal static (int dx, int dy) Delta(Dir dir) => dir switch
    {
        Dir.North => (0, -1),
        Dir.East => (1, 0),
        Dir.South => (0, 1),
        _ => (-1, 0),
    };

    /// <summary>The cell one step of dir from from.</summary>
    internal static Point Step(Point from, Dir dir)
    {
        (int dx, int dy) = Delta(dir);
        return new Point(from.X + dx, from.Y + dy);
    }

    /// <summary>True when stepping from from in dir lands in bounds on a not-yet-visited cell. On a freshly carved grid every cell is Wall until the walk paints it, so "not yet visited" ⇔ "still wall" — the visited set is the walkability criterion (§12.2: never revisit).</summary>
    internal static bool Viable(Grid grid, IReadOnlySet<Point> visited, Point from, Dir dir)
    {
        Point target = Step(from, dir);
        return grid.InBounds(target.X, target.Y) && !visited.Contains(target);
    }

    /// <summary>True when target has at least one in-bounds neighbor that is neither current nor already visited — the anti-trap filter's criterion. Walls count as unvisited (visited-set semantics, no tile reads): only candidates whose every other neighbor is an already-visited path cell are excluded.</summary>
    internal static bool HasEscape(Grid grid, IReadOnlySet<Point> visited, Point current, Point target)
    {
        foreach (Dir candidate in AllDirs)
        {
            Point neighbor = Step(target, candidate);
            if (neighbor == current) { continue; }
            if (!grid.InBounds(neighbor.X, neighbor.Y)) { continue; }
            if (!visited.Contains(neighbor)) { return true; }
        }
        return false;
    }

    /// <summary>The Manhattan distance between two cells.</summary>
    internal static int Manhattan(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>Carves branches and dead ends (spec §12.2 step 2) onto the carved main path: every 4–8 path steps (seeded cadence) a branch walk spawns with probability BranchChance from the current path cell; branches terminate in dead ends. After the natural branches, the dead-end count is topped up to MinDeadEnds with force-spawns; returns the dead-end cells in row-major grid-scan order.</summary>
    public static IReadOnlyList<Point> CarveBranches(
        Grid grid, SeededRng rng, IReadOnlyList<Point> pathOrder, Point exit, HashSet<Point> visited)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(pathOrder);
        ArgumentNullException.ThrowIfNull(visited);
        if (pathOrder.Count == 0)
        {
            throw new ArgumentException("The path order must contain at least the entrance.", nameof(pathOrder));
        }

        Point entrance = pathOrder[0];

        // Natural branches: walk the path in order (index 0 — the entrance —
        // is skipped); each walk protects the dead ends existing at its
        // start (churn protection).
        int stepsSinceBranch = 0;
        int threshold = rng.NextInt(4, 9); // 4–8 path steps between cadence hits
        for (int i = 1; i < pathOrder.Count; i++)
        {
            stepsSinceBranch++;
            if (stepsSinceBranch < threshold)
            {
                continue;
            }

            stepsSinceBranch = 0;
            threshold = rng.NextInt(4, 9);
            if (rng.Chance(BranchChance))
            {
                WalkBranch(grid, rng, pathOrder[i], visited, DeadEndSnapshot(grid, entrance, exit));
            }
        }

        List<Point> deadEnds = CollectDeadEnds(grid, entrance, exit);

        // Force-spawn top-up: while below MinDeadEnds, spawn extra branches
        // from seeded random Floor cells — see CarveBranches for
        // the root filter, churn protection and cap policies.
        int forceSpawns = 0;
        int freeStreak = 0; // consecutive 0-painted attempts — reset by every counted attempt
        while (deadEnds.Count < MinDeadEnds && forceSpawns < MaxForceSpawns)
        {
            var roots = new List<Point>();
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    Point cell = new Point(x, y);
                    if (cell == entrance || cell == exit) { continue; }
                    if (grid.Get(x, y) != TileCode.Floor) { continue; }
                    if (!HasUnvisitedNeighbor(grid, visited, cell)) { continue; }
                    roots.Add(cell);
                }
            }
            if (roots.Count == 0)
            {
                break; // nothing left to spawn from — accept what we have
            }

            Point root = rng.Pick(roots); // one uniform index draw, then the walk draws
            int paintedBefore = visited.Count;
            WalkBranch(grid, rng, root, visited, DeadEndSnapshot(grid, entrance, exit));
            if (visited.Count == paintedBefore)
            {
                freeStreak++;
                if (freeStreak >= MaxConsecutiveFreeRetries)
                {
                    break; // streak cap — churn protection swallows every root's steps
                }

                continue; // empty spawn (no viable step) — free retry, no cap cost
            }

            freeStreak = 0;
            forceSpawns++;
            deadEnds = CollectDeadEnds(grid, entrance, exit); // full rescan each counted attempt
        }

        // Pocket-stub pass: deterministic no-draw repair when the loop ended
        // below the bound (see CarveBranches).
        while (deadEnds.Count < MinDeadEnds)
        {
            Point? stub = FindPocketStub(grid, deadEnds);
            if (stub is null) { break; }

            grid.Set(stub.Value.X, stub.Value.Y, TileCode.Floor);
            visited.Add(stub.Value); // the carved-set invariant: visited == every Floor cell
            deadEnds = CollectDeadEnds(grid, entrance, exit);
        }

        return deadEnds;
    }

    /// <summary>Builds a normal-party roster at creation time: one size roll
    /// <c>NextInt(party.MinSize, party.MaxSize + 1)</c> (the caller has
    /// already picked the template), then members cycle
    /// <see cref="PartyDef.Species"/> as <c>Species[i % Species.Count]</c>.
    /// No other draws.</summary>
    internal static PartyRoster BuildNormalRoster(SeededRng rng, PartyDef party, int dungeonLevel, string instanceId)
    {
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(party);
        ArgumentException.ThrowIfNullOrEmpty(instanceId);
        int size = rng.NextInt(party.MinSize, party.MaxSize + 1);
        var members = new List<RosterMember>(size);
        for (int i = 0; i < size; i++)
        {
            members.Add(new RosterMember(party.Species[i % party.Species.Count], IsBoss: false));
        }
        return new PartyRoster(instanceId, party.Id, dungeonLevel, members);
    }

    /// <summary>Builds a boss roster: slot 0 is the boss
    /// (<see cref="RosterMember.IsBoss"/> set, name from the
    /// <see cref="BossDef"/> when known, otherwise the boss id), followed by
    /// minions cycling <see cref="BossDef.MinionSpecies"/> in order.
    /// Draw order: the caller has already resolved the boss (a catalog
    /// lookup, no draw); when the boss declares minions, the next draw on
    /// <paramref name="rng"/> is the minion count,
    /// <c>NextInt(MinionCountMin, MinionCountMax + 1)</c> — exactly one draw,
    /// immediately after the boss pick. When <paramref name="boss"/> is null
    /// or declares no minions (<see cref="BossDef.MinionSpecies"/> null/empty
    /// or <see cref="BossDef.MinionCountMax"/> == 0), the roster stays
    /// boss-only and no draw is consumed.</summary>
    internal static PartyRoster BuildBossRoster(SeededRng rng, BossDef? boss, string bossId, int dungeonLevel, string instanceId)
    {
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentException.ThrowIfNullOrEmpty(bossId);
        ArgumentException.ThrowIfNullOrEmpty(instanceId);
        var members = new List<RosterMember>
        {
            new(boss?.Name ?? bossId, IsBoss: true),
        };
        if (boss is not null
            && boss.MinionSpecies is { Count: > 0 }
            && boss.MinionCountMax != 0)
        {
            int minionCount = rng.NextInt(boss.MinionCountMin, boss.MinionCountMax + 1);
            for (int i = 0; i < minionCount; i++)
            {
                members.Add(new RosterMember(boss.MinionSpecies[i % boss.MinionSpecies.Count], IsBoss: false));
            }
        }
        return new PartyRoster(instanceId, "boss_" + bossId, dungeonLevel, members);
    }

    /// <summary>Pre-rolls affixes for every member of a creation-time
    /// roster (Phase 4) and returns a NEW roster with
    /// <see cref="RosterMember.AffixIds"/> filled: each member rolls via
    /// <see cref="Affixes.RollIds"/> seeded from <paramref name="dungeonSeed"/>
    /// + the roster's instance id (stable FNV-1a hash) + the member's
    /// ordinal (<see cref="AffixSpawnIndex"/>), with the Boss class for
    /// the boss slot and Normal for every other member. Unmodified
    /// members get an EMPTY list (never null — see
    /// <see cref="Affixes.RollIds"/>). The seed base is
    /// <paramref name="dungeonSeed"/> ONLY: the campaign seed is not
    /// available when a dungeon is generated or bound, so production
    /// call sites pass <c>dungeon.Seed</c> / <c>req.Seed</c> and never a
    /// campaign seed. This consumes NO draws from any generation stream
    /// (Affixes.Roll builds its own SeededRng), so the carve/feature
    /// draw order — and every generated map — is unchanged apart from
    /// the stored AffixIds.</summary>
    internal static PartyRoster PreRollAffixes(PartyRoster roster, string themeId, long dungeonSeed)
    {
        ArgumentNullException.ThrowIfNull(roster);
        ArgumentException.ThrowIfNullOrEmpty(themeId);
        var members = new RosterMember[roster.Members.Count];
        for (int i = 0; i < roster.Members.Count; i++)
        {
            RosterMember member = roster.Members[i];
            members[i] = member with
            {
                AffixIds = Affixes.RollIds(
                    themeId,
                    dungeonSeed,
                    AffixSpawnIndex(dungeonSeed, roster.InstanceId, i),
                    member.IsBoss ? AffixSpawnClass.Boss : AffixSpawnClass.Normal),
            };
        }
        return roster with { Members = members };
    }

    /// <summary>Deterministic non-negative spawn index for one member of
    /// a roster instance: FNV-1a over the instance id, Mix-chained with
    /// the dungeon seed and the member ordinal — stable per instance
    /// (never StepsTaken or battleSeed) and distinct per ordinal.</summary>
    private static int AffixSpawnIndex(long dungeonSeed, string instanceId, int ordinal)
    {
        ulong hash = 14695981039346656037UL;
        foreach (byte b in System.Text.Encoding.UTF8.GetBytes(instanceId))
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        long mixed = SeededRng.Mix(SeededRng.Mix(dungeonSeed, (long)hash), ordinal);
        return unchecked((int)(mixed & 0x7FFFFFFFL));
    }

    /// <summary>The legacy per-dungeon band: <c>clamp(dungeonLevel / 10, 0, 2)</c>. Retained as the floor-0 band and for floor-less draws (the encounter pool); tile parties use the floor-aware <see cref="EffectiveBandIndex"/> instead.</summary>
    public static int BaseBandIndex(int dungeonLevel) => Math.Clamp(dungeonLevel / 10, 0, 2);

    /// <summary>Floor-aware effective band for tile parties: <c>clamp(BaseBandIndex(dungeonLevel) + floorIndex, 0, 2)</c>. Floor 0 keeps the legacy dungeon band, each deeper floor steps up one band until the cap — weaker parties on lower floors, harder parties deeper in. <see cref="MonsterStats.ForRoster"/> resolves the archetype from the roster's template (its band), so a roster built from this band fights at this band's stats; the roster's <c>Level</c> stays the dungeon level.</summary>
    public static int EffectiveBandIndex(int dungeonLevel, int floorIndex) =>
        Math.Clamp(BaseBandIndex(dungeonLevel) + Math.Max(0, floorIndex), 0, 2);

    /// <summary>Per-floor share of <see cref="MinimumMonsterPartiesPerDungeon"/>: <c>ceil(8 / floorCount)</c> (1→8, 2→4, 3→3, 4→2, 5→2). The sum over all floors is always ≥ 8.</summary>
    public static int MinimumMonsterPartiesForFloor(int floorCount)
    {
        if (floorCount < 1)
        {
            throw new ArgumentException($"Floor count must be ≥ 1, got {floorCount}.", nameof(floorCount));
        }
        return (MinimumMonsterPartiesPerDungeon + floorCount - 1) / floorCount;
    }

    /// <summary>Places features at the carved dead ends (spec Appendix A.1 step 3): per dead end, ONE roll draw rng.NextInt(0, FeatureRollMax) maps onto the weighted table (monster spawn 40% · chest 25% · locked door 15% · teleport 10% · decor 10%), then the category-specific draw(s): monster → one pick over the <see cref="EffectiveBandIndex"/> band's parties then one size roll building the persisted roster (affixes pre-rolled from <paramref name="dungeonSeed"/> — the dungeon seed only, never the campaign seed — via <see cref="PreRollAffixes"/>); chest → one pick over the merged chest pool (ItemPool ++ the effective band's GearPools ladder); door/teleport/ decor → none. Every dead-end cell is painted its category tile; dead-end cells stay walkable under the feature tiles, no other cell is touched, and no visited set is read or mutated. Monster rosters carry instance id <c>f{floorIndex}_{x}_{y}</c>. This weighted pass alone guarantees no count — the structural ≥8 guarantee is <see cref="EnsureMinimumMonsterParties"/>'s job, run later in <see cref="GenerateFloor"/>.</summary>
    public static IReadOnlyList<FeatureEntry> PlaceDeadEndFeatures(
        Grid grid, IReadOnlyList<Point> deadEnds, SeededRng rng, ThemeDef theme, int dungeonLevel, int floorIndex = 0, long dungeonSeed = 0)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(deadEnds);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(theme);

        int bandIndex = EffectiveBandIndex(dungeonLevel, floorIndex);

        // Chest pool = ItemPool ++ band gear ladder; still one Pick per chest.
        IReadOnlyList<string> chestPool = [.. theme.ItemPool, .. ResolveGearPool(theme, bandIndex)];

        var features = new List<FeatureEntry>();
        foreach (Point deadEnd in deadEnds)
        {
            int roll = rng.NextInt(0, FeatureRollMax);
            if (roll < MonsterRollUpperExclusive)
            {
                ThemeBand band = ResolveBand(theme, bandIndex);
                PartyDef party = rng.Pick(band.Parties);
                // Affix seed base: dungeon.Seed only (passed in by the
                // caller — campaignSeed is unavailable at generation).
                PartyRoster roster = PreRollAffixes(BuildNormalRoster(rng, party, dungeonLevel,
                    $"f{floorIndex}_{deadEnd.X}_{deadEnd.Y}"), theme.Id, dungeonSeed);
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.MonsterSpawn);
                features.Add(new FeatureEntry(
                    "monster_party", deadEnd.X, deadEnd.Y,
                    Level: dungeonLevel, PartyId: party.Id, ItemId: null, Roster: roster));
            }
            else if (roll < ChestRollUpperExclusive)
            {
                string item = rng.Pick(chestPool);
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.Chest);
                features.Add(new FeatureEntry(
                    "chest", deadEnd.X, deadEnd.Y,
                    Level: null, PartyId: null, ItemId: item));
            }
            else if (roll < DoorRollUpperExclusive)
            {
                // Locked door: tile only — no feature entry (§12.7).
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.LockedDoor);
            }
            else if (roll < TeleportRollUpperExclusive)
            {
                // Teleport: tile only — no feature entry (§12.7).
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.Teleport);
            }
            else
            {
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.Decor);
                features.Add(new FeatureEntry(
                    "decor", deadEnd.X, deadEnd.Y,
                    Level: null, PartyId: null, ItemId: null));
            }
        }

        return features;
    }

    /// <summary>Structural ≥8 guarantee, per floor: after all carving (stairs and hazards included), tops this floor's <c>monster_party</c> count up to <see cref="MinimumMonsterPartiesForFloor"/> (which sums to ≥ <see cref="MinimumMonsterPartiesPerDungeon"/> over a dungeon) by converting safe plain-Floor cells on a dedicated RNG stream (<c>Mix(floorSeed, MonsterPartyFillStreamIndex)</c> — the carve/feature draw order is untouched, and the same floorSeed always fills identically, including under <see cref="GenerateFloorWithRetry"/> retries). Tier order, each tier shuffled on the fill stream: (1) plain Floor degree-1 cells (dead ends the feature pass never assigned — rooms/joins/top-up created them after placement), (2) other plain Floor cells, (3) last resort — Wall cells with exactly one walkable neighbor, carved to a new reachable dead end. Original dead-end features (chest/decor/door/teleport) are NEVER converted: QuestBinder chest binding needs degree-1 feature cells as its override pool, and destroying loot for the guarantee would be worse than adding monsters on empty floor. Every conversion paints <see cref="TileCode.MonsterSpawn"/> (walkable, like every other feature tile), so connectivity is preserved; entrance/exit/stairs/hazards/feature tiles are never candidates (tiers only match Floor/Wall). Filled rosters use the <see cref="EffectiveBandIndex"/> band, roster level = dungeon level, instance id <c>f{floorIndex}_{x}_{y}</c>, affixes pre-rolled from <paramref name="dungeonSeed"/> only. When the floor already meets its minimum, returns <paramref name="features"/> untouched and consumes no draws. On a degenerate floor with fewer safe cells than the deficit, fills best-effort rather than throwing — standard 24×24 floors always have ample candidates.</summary>
    public static IReadOnlyList<FeatureEntry> EnsureMinimumMonsterParties(
        Grid grid, IReadOnlyList<FeatureEntry> features, int floorIndex, int floorCount,
        ThemeDef theme, int dungeonLevel, long floorSeed, long dungeonSeed)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(theme);

        int target = MinimumMonsterPartiesForFloor(floorCount);
        int existing = features.Count(f => f.Kind == "monster_party");
        if (existing >= target)
        {
            return features;
        }

        var fillRng = new SeededRng(SeededRng.Mix(floorSeed, MonsterPartyFillStreamIndex));
        int bandIndex = EffectiveBandIndex(dungeonLevel, floorIndex);

        bool HasFeatureAt(Point cell) =>
            features.Any(f => f.X == cell.X && f.Y == cell.Y);

        var floorDeadEnds = new List<Point>();
        var floorCells = new List<Point>();
        var pocketStubs = new List<Point>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                Point cell = new Point(x, y);
                switch (grid.Get(x, y))
                {
                    case TileCode.Floor when !HasFeatureAt(cell):
                        int degree = 0;
                        foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                        {
                            if (grid.IsWalkable(nx, ny)) { degree++; }
                        }
                        (degree == 1 ? floorDeadEnds : floorCells).Add(cell);
                        break;
                    case TileCode.Wall:
                    {
                        int walkableNeighbors = 0;
                        foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                        {
                            if (grid.IsWalkable(nx, ny)) { walkableNeighbors++; }
                        }
                        if (walkableNeighbors == 1) { pocketStubs.Add(cell); }
                        break;
                    }
                }
            }
        }

        var tiers = new List<List<Point>> { floorDeadEnds, floorCells, pocketStubs };
        foreach (List<Point> tier in tiers)
        {
            fillRng.Shuffle(tier);
        }

        var result = new List<FeatureEntry>(features);
        int deficit = target - existing;
        foreach (List<Point> tier in tiers)
        {
            foreach (Point cell in tier)
            {
                if (deficit == 0) { break; }
                if (grid.Get(cell.X, cell.Y) == TileCode.MonsterSpawn) { continue; }
                PartyDef party = fillRng.Pick(ResolveBand(theme, bandIndex).Parties);
                PartyRoster roster = PreRollAffixes(
                    BuildNormalRoster(fillRng, party, dungeonLevel, $"f{floorIndex}_{cell.X}_{cell.Y}"),
                    theme.Id, dungeonSeed);
                result.RemoveAll(f => f.X == cell.X && f.Y == cell.Y);
                grid.Set(cell.X, cell.Y, TileCode.MonsterSpawn);
                result.Add(new FeatureEntry(
                    "monster_party", cell.X, cell.Y,
                    Level: dungeonLevel, PartyId: party.Id, ItemId: null, Roster: roster));
                deficit--;
            }
            if (deficit == 0) { break; }
        }
        return result;
    }

    /// <summary>The theme band whose LevelBandIndex equals bandIndex. Throws InvalidOperationException when the theme lacks that band index (the v1 themes always have bands 0..2).</summary>
    internal static ThemeBand ResolveBand(ThemeDef theme, int bandIndex) =>
        theme.Bands.FirstOrDefault(b => b.LevelBandIndex == bandIndex)
            ?? throw new InvalidOperationException(
                $"Theme '{theme.Id}' has no band with LevelBandIndex {bandIndex}.");

    /// <summary>The gear ladder for bandIndex — the chest draw's equipment half. Throws InvalidOperationException when the theme lacks the band's gear pool.</summary>
    internal static IReadOnlyList<string> ResolveGearPool(ThemeDef theme, int bandIndex)
    {
        if (bandIndex < 0 || bandIndex >= theme.GearPools.Count)
        {
            throw new InvalidOperationException(
                $"Theme '{theme.Id}' has no gear pool for band {bandIndex}.");
        }

        return theme.GearPools[bandIndex];
    }

    /// <summary>Carves 3×3 rooms along the main path (spec Appendix A.1 step 4: "at intervals the walk clears a 3×3 room"): at seeded 10–16 path-step intervals, a room clears a 3×3 block centered on the current path cell. Spawning is UNCONDITIONAL every N steps — no probability roll (unlike CarveBranches's cadence).</summary>
    public static IReadOnlyList<Point> CarveRooms(Grid grid, SeededRng rng, IReadOnlyList<Point> pathOrder)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(pathOrder);
        if (pathOrder.Count == 0)
        {
            throw new ArgumentException("The path order must contain at least the entrance.", nameof(pathOrder));
        }

        var centers = new List<Point>();
        int stepsSinceRoom = 0;
        int threshold = rng.NextInt(RoomIntervalMinSteps, RoomIntervalMaxSteps + 1);
        for (int i = 0; i < pathOrder.Count; i++)
        {
            stepsSinceRoom++;
            if (stepsSinceRoom < threshold)
            {
                continue;
            }

            stepsSinceRoom = 0;
            CarveRoomBlock(grid, pathOrder[i]);
            centers.Add(pathOrder[i]);
            threshold = rng.NextInt(RoomIntervalMinSteps, RoomIntervalMaxSteps + 1);
        }

        return centers;
    }

    /// <summary>Paints theme-declared impassable floor hazards (water, sewage, pits, lava, mire, void) into room pockets. Only plain Floor cells that are not on pathCells and not entrance are candidates: the main path, stairs, features, exit and entrance are never overwritten.</summary>
    public static int PaintImpassableFloors(
        Grid grid,
        SeededRng rng,
        IReadOnlyList<Point> roomCenters,
        IReadOnlySet<Point> pathCells,
        Point entrance,
        IReadOnlyList<TileCode> hazards)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(roomCenters);
        ArgumentNullException.ThrowIfNull(pathCells);
        ArgumentNullException.ThrowIfNull(hazards);
        if (hazards.Count == 0)
        {
            return 0;
        }

        // Validate hazard codes up front (defensive: the theme loader only
        // ever supplies impassable floor tiles).
        foreach (TileCode hazard in hazards)
        {
            if (!TileRules.IsImpassableFloor(hazard))
            {
                throw new ArgumentException(
                    $"Tile {hazard} is not an impassable floor hazard.", nameof(hazards));
            }
        }

        int painted = 0;

        foreach (Point center in roomCenters)
        {
            bool rollPass = rng.Chance(ImpassableFloorChance);
            TileCode hazard = rollPass ? rng.Pick(hazards) : default;
            if (!rollPass)
            {
                continue; // deterministic fallback handles the empty case below
            }

            foreach (Point candidate in RoomCells(grid, center))
            {
                if (!IsHazardCandidate(grid, candidate, pathCells, entrance))
                {
                    continue;
                }

                if (TryPaintHazard(grid, candidate, hazard, entrance))
                {
                    painted++;
                    break;
                }
            }
        }

        if (painted == 0)
        {
            // Deterministic fallback (zero extra draws): paint the first safe
            // room-pocket candidate with the first declared hazard.
            TileCode fallbackHazard = hazards[0];
            foreach (Point center in roomCenters)
            {
                foreach (Point candidate in RoomCells(grid, center))
                {
                    if (IsHazardCandidate(grid, candidate, pathCells, entrance)
                        && TryPaintHazard(grid, candidate, fallbackHazard, entrance))
                    {
                        painted++;
                        break;
                    }
                }
                if (painted > 0)
                {
                    break;
                }
            }
        }

        return painted;
    }

    /// <summary>The clipped 3×3 room block cells around center, row-major.</summary>
    private static IEnumerable<Point> RoomCells(Grid grid, Point center)
    {
        for (int y = center.Y - 1; y <= center.Y + 1; y++)
        {
            for (int x = center.X - 1; x <= center.X + 1; x++)
            {
                if (grid.InBounds(x, y))
                {
                    yield return new Point(x, y);
                }
            }
        }
    }

    /// <summary>A hazard candidate is a plain Floor cell off the main path, not the entrance, and with at least two walkable orthogonal neighbors (never an existing dead end — hazards must not erase dead-end features).</summary>
    private static bool IsHazardCandidate(
        Grid grid, Point cell, IReadOnlySet<Point> pathCells, Point entrance)
    {
        if (cell == entrance || pathCells.Contains(cell))
        {
            return false;
        }
        if (grid.Get(cell.X, cell.Y) != TileCode.Floor)
        {
            return false;
        }

        int degree = 0;
        foreach ((int nx, int ny) in grid.Neighbors4(cell.X, cell.Y))
        {
            if (grid.IsWalkable(nx, ny))
            {
                degree++;
            }
        }
        return degree >= 2;
    }

    /// <summary>Paints hazard at cell only when every other walkable cell on the grid stays reachable from entrance (4-neighbor BFS over IsWalkable). Reverts and returns false otherwise.</summary>
    private static bool TryPaintHazard(Grid grid, Point cell, TileCode hazard, Point entrance)
    {
        grid.Set(cell.X, cell.Y, hazard);
        if (AllWalkableCellsReachable(grid, entrance))
        {
            return true;
        }
        grid.Set(cell.X, cell.Y, TileCode.Floor);
        return false;
    }

    private static bool AllWalkableCellsReachable(Grid grid, Point root)
    {
        if (!grid.InBounds(root.X, root.Y) || !grid.IsWalkable(root.X, root.Y))
        {
            return false;
        }

        int totalWalkable = 0;
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.IsWalkable(x, y))
                {
                    totalWalkable++;
                }
            }
        }

        var seen = new HashSet<Point> { root };
        var queue = new Queue<Point>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            Point current = queue.Dequeue();
            foreach ((int nx, int ny) in grid.Neighbors4(current.X, current.Y))
            {
                if (!grid.IsWalkable(nx, ny))
                {
                    continue;
                }
                if (seen.Add(new Point(nx, ny)))
                {
                    queue.Enqueue(new Point(nx, ny));
                }
            }
        }
        return seen.Count == totalWalkable;
    }

    /// <summary>Clears the 3×3 block centered on center (clipped at the grid borders): every Wall cell becomes Floor; every other tile is left untouched. The visited set is never read or mutated here — see CarveRooms.</summary>
    internal static void CarveRoomBlock(Grid grid, Point center)
    {
        for (int y = center.Y - 1; y <= center.Y + 1; y++)
        {
            for (int x = center.X - 1; x <= center.X + 1; x++)
            {
                if (grid.InBounds(x, y) && grid.Get(x, y) == TileCode.Wall)
                {
                    grid.Set(x, y, TileCode.Floor);
                }
            }
        }
    }

    /// <summary>Post-room dead-end top-up: repairs the §21.1 acceptance bound (≥ MinDeadEnds dead ends per floor) after CarveRooms churned dead ends away — rooms destroy dead ends by design (a 3×3 block adjacent to a degree-1 cell raises its degree). Runs AFTER CarveRooms in floor assembly and re-spawns branches until the degree-1 count reaches minimum — or accepts what it has after MaxForceSpawns counted attempts, no qualifying roots, or a MaxConsecutiveFreeRetries streak of empty spawns, with the deterministic pocket-stub pass as the final no-draws repair (the generator never throws here; downstream validation fails loudly).</summary>
    public static IReadOnlyList<Point> EnsureMinimumDeadEnds(
        Grid grid, SeededRng rng, Point entrance, Point exit, int minimum)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);

        List<Point> deadEnds = CollectDeadEnds(grid, entrance, exit);
        if (deadEnds.Count >= minimum)
        {
            return deadEnds; // already sufficient — no rng draws, no mutation
        }

        int countedAttempts = 0;
        int freeStreak = 0; // consecutive 0-painted attempts — reset by every counted attempt
        while (deadEnds.Count < minimum && countedAttempts < MaxForceSpawns)
        {
            var roots = new List<Point>();
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    Point cell = new Point(x, y);
                    if (cell == entrance || cell == exit) { continue; }
                    if (grid.Get(x, y) != TileCode.Floor) { continue; }

                    int wallNeighbors = 0;
                    int degree = 0;
                    foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                    {
                        if (grid.Get(nx, ny) == TileCode.Wall) { wallNeighbors++; }
                        if (grid.IsWalkable(nx, ny)) { degree++; }
                    }
                    if (wallNeighbors == 0 || degree < 2) { continue; }
                    roots.Add(cell);
                }
            }
            if (roots.Count == 0)
            {
                break; // no qualifying roots — accept what we have (guard)
            }

            Point root = rng.Pick(roots); // one uniform index draw, then the walk draws
            int painted = WalkTopUpBranch(grid, rng, root, new HashSet<Point>(deadEnds));
            if (painted == 0)
            {
                freeStreak++;
                if (freeStreak >= MaxConsecutiveFreeRetries)
                {
                    break; // streak cap — churn protection swallows every root's steps
                }

                continue; // empty spawn (no viable step) — free retry, no cap cost
            }

            freeStreak = 0;
            countedAttempts++;
            deadEnds = CollectDeadEnds(grid, entrance, exit); // full rescan each counted attempt
        }

        // Pocket-stub pass: deterministic no-draw repair when the loop ended
        // below the minimum (same policy as CarveBranches').
        while (deadEnds.Count < minimum)
        {
            Point? stub = FindPocketStub(grid, deadEnds);
            if (stub is null) { break; }

            grid.Set(stub.Value.X, stub.Value.Y, TileCode.Floor);
            deadEnds = CollectDeadEnds(grid, entrance, exit);
        }

        return deadEnds;
    }

    /// <summary>Walks one post-room top-up branch from root: length rng.NextInt(MinBranchSteps, MaxBranchSteps + 1) steps, each step a seeded uniform pick among the current cell's in-bounds WALL neighbors (post-room invariant: Wall == uncarved) MINUS cells adjacent to protectedDeadEnds (churn protection). Every stepped cell is painted Floor; the walk ends early when no viable candidate remains.</summary>
    internal static int WalkTopUpBranch(
        Grid grid, SeededRng rng, Point root, IReadOnlySet<Point> protectedDeadEnds)
    {
        int length = rng.NextInt(MinBranchSteps, MaxBranchSteps + 1);
        int painted = 0;
        Point current = root;
        for (int step = 0; step < length; step++)
        {
            var candidates = new List<Point>();
            foreach ((int x, int y) in grid.Neighbors4(current.X, current.Y))
            {
                Point candidate = new Point(x, y);
                if (grid.Get(x, y) != TileCode.Wall) { continue; }                  // Wall == uncarved (post-room)
                if (IsAdjacentToAny(candidate, protectedDeadEnds)) { continue; }   // churn protection
                candidates.Add(candidate);
            }
            if (candidates.Count == 0)
            {
                break;
            }

            Point next = rng.Pick(candidates);
            grid.Set(next.X, next.Y, TileCode.Floor);
            painted++;
            current = next;
        }
        return painted;
    }

    /// <summary>The pocket-stub scan (deterministic, NO rng draws): the first row-major Wall cell whose only walkable orthogonal neighbor is not an existing dead end. Painting it creates exactly one degree-1 cell and can never destroy one (the stub is a protected dead end immediately; every orthogonal neighbor of it counts it in its own walkable set, so such a neighbor either has the stub as its sole walkable neighbor — excluded by the deadEnds filter — or already has ≥ 2 walkable neighbors).</summary>
    private static Point? FindPocketStub(Grid grid, IReadOnlyList<Point> deadEnds)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) != TileCode.Wall) { continue; }

                Point? soleNeighbor = null;
                int walkableNeighbors = 0;
                foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                {
                    if (!grid.IsWalkable(nx, ny)) { continue; }
                    walkableNeighbors++;
                    soleNeighbor = new Point(nx, ny);
                    if (walkableNeighbors >= 2) { break; }
                }

                if (walkableNeighbors != 1 || soleNeighbor is null) { continue; }

                bool isProtectedDeadEnd = false;
                foreach (Point deadEnd in deadEnds)
                {
                    if (deadEnd == soleNeighbor) { isProtectedDeadEnd = true; break; }
                }

                if (!isProtectedDeadEnd) { return new Point(x, y); }
            }
        }

        return null;
    }

    /// <summary>Opens up to MaxJoins loop links between degree-1 tips and nearby walkable cells (near-tree with shortcuts). One Chance roll per tip, consumed even on failure; the L-path (horizontal first) must be all Wall or the join is skipped without re-roll.</summary>
    public static int CarveJoins(Grid grid, SeededRng rng, Point entrance, Point exit)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);

        List<Point> tips = CollectDeadEnds(grid, entrance, exit);

        int loops = 0;
        foreach (Point tip in tips)
        {
            if (loops >= MaxJoins)
            {
                break; // cap — no further rolls
            }

            if (!rng.Chance(JoinChance))
            {
                continue; // the roll is consumed either way (documented draw order)
            }

            Point? target = PickJoinTarget(grid, tip, entrance, exit);
            if (target is null)
            {
                continue; // no eligible target — the roll stands, no retry
            }

            if (TryCarveJoinPath(grid, tip, target.Value))
            {
                loops++;
            }

        }

        return loops;
    }

    /// <summary>The join link target for tip: the walkable cell (excluding entrance, exit and the tip itself) whose Chebyshev distance from the tip lies in [JoinLookaheadMin, JoinLookaheadMax] and that is NOT orthogonally adjacent to the tip (already connected — no loop needed). Nearest by Manhattan distance, ties → row-major enumeration order (strict &lt; keeps the earlier cell).</summary>
    internal static Point? PickJoinTarget(Grid grid, Point tip, Point entrance, Point exit)
    {
        Point? best = null;
        int bestManhattan = int.MaxValue;

        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                Point candidate = new Point(x, y);
                if (candidate == tip || candidate == entrance || candidate == exit) { continue; }
                if (!grid.IsWalkable(x, y)) { continue; }

                int chebyshev = Math.Max(Math.Abs(x - tip.X), Math.Abs(y - tip.Y));
                if (chebyshev < JoinLookaheadMin || chebyshev > JoinLookaheadMax) { continue; }
                if (Math.Abs(x - tip.X) + Math.Abs(y - tip.Y) == 1) { continue; } // already connected

                int manhattan = Math.Abs(x - tip.X) + Math.Abs(y - tip.Y);
                if (manhattan < bestManhattan)
                {
                    bestManhattan = manhattan;
                    best = candidate;
                }
            }
        }

        return best;
    }

    /// <summary>Carves the join link between tip and target: the fixed-order L-path (horizontal leg first), exclusive of both endpoints. Degenerate cases: same column → the vertical leg only; same row → the horizontal leg only.</summary>
    internal static bool TryCarveJoinPath(Grid grid, Point tip, Point target)
    {
        bool sameColumn = target.X == tip.X;
        bool sameRow = target.Y == tip.Y;

        var link = new List<Point>();

        if (!sameColumn)
        {
            int xStep = Math.Sign(target.X - tip.X);
            for (int x = tip.X + xStep; x != target.X; x += xStep)
            {
                link.Add(new Point(x, tip.Y));
            }

            if (!sameRow)
            {
                link.Add(new Point(target.X, tip.Y)); // the corner
            }
        }

        if (!sameRow)
        {
            int yStep = Math.Sign(target.Y - tip.Y);
            for (int y = tip.Y + yStep; y != target.Y; y += yStep)
            {
                link.Add(new Point(target.X, y));
            }
        }

        foreach (Point cell in link)
        {
            if (grid.Get(cell.X, cell.Y) != TileCode.Wall)
            {
                return false;
            }
        }

        foreach (Point cell in link)
        {
            grid.Set(cell.X, cell.Y, TileCode.Floor);
        }

        return true;
    }

    /// <summary>Walks one branch from root (spec §12.2 step 2): a run-based side hall of up to rng.NextInt(MinBranchSteps, MaxBranchSteps + 1) total steps — a straight run with at most ONE stylistic 90° bend (the BranchBendChance roll, spent at most once per branch) plus forced turns when a step is blocked (forced turns do not consume the bend roll). Every step's target must be in-bounds, not-yet-visited, and not adjacent to any cell in protectedDeadEnds (churn protection — a step there would raise an existing dead end's degree and destroy it).</summary>
    internal static void WalkBranch(
        Grid grid, SeededRng rng, Point root, HashSet<Point> visited, IReadOnlySet<Point> protectedDeadEnds)
    {
        int length = rng.NextInt(MinBranchSteps, MaxBranchSteps + 1);

        Dir? dir = PickBranchDirection(grid, rng, visited, protectedDeadEnds, root);
        if (dir is null)
        {
            return; // no viable step — the branch paints nothing (free retry)
        }

        bool bendSpent = false;
        Point current = root;
        int stepsTaken = 0;
        while (stepsTaken < length)
        {
            Point target = Step(current, dir.Value);
            if (IsViableBranchStep(grid, visited, protectedDeadEnds, current, dir.Value))
            {
                grid.Set(target.X, target.Y, TileCode.Floor);
                visited.Add(target);
                current = target;
                stepsTaken++;

                if (!bendSpent && stepsTaken < length)
                {
                    bendSpent = true;
                    if (rng.Chance(BranchBendChance))
                    {
                        Dir? bent = PickBranchTurn(grid, rng, visited, protectedDeadEnds, current, dir.Value);
                        if (bent is not null)
                        {
                            dir = bent;
                        }
                    }
                }
            }
            else
            {
                Dir? turned = PickBranchTurn(grid, rng, visited, protectedDeadEnds, current, dir.Value);
                if (turned is null)
                {
                    break;
                }

                dir = turned;
            }
        }
    }

    /// <summary>The initial branch direction: a seeded uniform pick over the root's viable branch steps (in-bounds, unvisited, not adjacent to a protected dead end), N/E/S/W order; null when none exists.</summary>
    internal static Dir? PickBranchDirection(
        Grid grid, SeededRng rng, IReadOnlySet<Point> visited, IReadOnlySet<Point> protectedDeadEnds, Point root)
    {
        var options = new List<Dir>();
        foreach (Dir candidate in AllDirs)
        {
            if (IsViableBranchStep(grid, visited, protectedDeadEnds, root, candidate))
            {
                options.Add(candidate);
            }
        }

        return options.Count == 0 ? null : rng.Pick(options);
    }

    /// <summary>A 90° turn candidate for a branch walk: a seeded uniform pick over the viable directions from from other than dir — reversals are impossible (the cell the walk came from is visited). Null when none exists.</summary>
    internal static Dir? PickBranchTurn(
        Grid grid, SeededRng rng, IReadOnlySet<Point> visited, IReadOnlySet<Point> protectedDeadEnds,
        Point from, Dir dir)
    {
        var options = new List<Dir>();
        foreach (Dir candidate in AllDirs)
        {
            if (candidate == dir) { continue; }
            if (IsViableBranchStep(grid, visited, protectedDeadEnds, from, candidate))
            {
                options.Add(candidate);
            }
        }

        return options.Count == 0 ? null : rng.Pick(options);
    }

    /// <summary>True when stepping from from in dir lands in-bounds on a cell that is neither visited nor adjacent to a protected dead end — the branch walk's step criterion (the churn protection of CarveBranches).</summary>
    internal static bool IsViableBranchStep(
        Grid grid, IReadOnlySet<Point> visited, IReadOnlySet<Point> protectedDeadEnds, Point from, Dir dir)
    {
        Point target = Step(from, dir);
        if (!grid.InBounds(target.X, target.Y)) { return false; }
        if (visited.Contains(target)) { return false; }
        if (IsAdjacentToAny(target, protectedDeadEnds)) { return false; }
        return true;
    }

    /// <summary>The dead ends existing right now — CollectDeadEnds wrapped in a set — the churn-protection snapshot taken at each branch walk's start (see CarveBranches).</summary>
    internal static HashSet<Point> DeadEndSnapshot(Grid grid, Point entrance, Point exit) =>
        new(CollectDeadEnds(grid, entrance, exit));

    /// <summary>True when cell has at least one in-bounds neighbor that is not in visited — the force-spawn root filter's criterion. Walls count as unvisited (visited-set semantics, no tile reads beyond the root's own tile).</summary>
    internal static bool HasUnvisitedNeighbor(Grid grid, IReadOnlySet<Point> visited, Point cell)
    {
        foreach ((int x, int y) in grid.Neighbors4(cell.X, cell.Y))
        {
            if (!visited.Contains(new Point(x, y))) { return true; }
        }
        return false;
    }

    /// <summary>True when cell is orthogonally adjacent to any cell in protectedDeadEnds — the churn-protection filter (the protected set holds only in-bounds cells, so an out-of-bounds step target simply never matches).</summary>
    internal static bool IsAdjacentToAny(Point cell, IReadOnlySet<Point> protectedDeadEnds)
    {
        foreach (Dir dir in AllDirs)
        {
            if (protectedDeadEnds.Contains(Step(cell, dir))) { return true; }
        }
        return false;
    }

    /// <summary>Scans the whole grid for dead ends in row-major order: walkable cells with exactly one walkable orthogonal neighbor, excluding entrance and exit. The cell itself must be walkable (wall cells with a single walkable neighbor are not dead ends — see CarveBranches).</summary>
    internal static List<Point> CollectDeadEnds(Grid grid, Point entrance, Point exit)
    {
        var deadEnds = new List<Point>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                Point cell = new Point(x, y);
                if (cell == entrance || cell == exit) { continue; }
                if (!grid.IsWalkable(x, y)) { continue; }

                int degree = 0;
                foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                {
                    if (grid.IsWalkable(nx, ny)) { degree++; }
                }
                if (degree == 1) { deadEnds.Add(cell); }
            }
        }
        return deadEnds;
    }

    /// <summary>Assembles one floor (spec Appendix A.1 step 5 + design decision D5): runs the full pipeline (main path → branches + dead ends → dead-end features → rooms → post-room dead-end top-up → join pass → conditional repair top-up), paints the special tiles (E/X at the fixed entrance/exit cells, U/N stairs on seeded random path cells), and returns the A.3 FloorFile — tiles as ONE newline-joined string (Join(string, string[] over ToRowStrings) plus the feature list in its original order.</summary>
    /// <exception>Thrown when floorCount &lt; 1, floorIndex ∉ [0, floorCount−1], or width / height &lt; 1.</exception>
    /// <exception>Thrown when theme or featureRng is null.</exception>
    public static FloorFile GenerateFloor(
        int floorIndex, int floorCount, int width, int height,
        long floorSeed, ThemeDef theme, int dungeonLevel, SeededRng featureRng,
        long dungeonSeed = 0)
    {
        if (floorCount < 1)
        {
            throw new ArgumentException($"Floor count must be ≥ 1, got {floorCount}.", nameof(floorCount));
        }
        if (floorIndex < 0 || floorIndex >= floorCount)
        {
            throw new ArgumentException(
                $"Floor index {floorIndex} must lie in [0, {floorCount - 1}].", nameof(floorIndex));
        }
        if (width < 1)
        {
            throw new ArgumentException($"Width must be ≥ 1, got {width}.", nameof(width));
        }
        if (height < 1)
        {
            throw new ArgumentException($"Height must be ≥ 1, got {height}.", nameof(height));
        }
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentNullException.ThrowIfNull(featureRng);

        // The carve stream: ONE continued SeededRng(floorSeed) through
        // carve → branches → rooms → top-up → joins → (conditional repair
        // top-up), in that phase order (v3).
        var mainRng = new SeededRng(floorSeed);
        var grid = new Grid(width, height);

        var (entrance, exit, pathOrder) = CarveMainPathWithOrder(grid, mainRng);

        var visited = new HashSet<Point>(pathOrder);
        IReadOnlyList<Point> deadEnds = CarveBranches(grid, mainRng, pathOrder, exit, visited);

        // Dead-end features (the ONLY consumer of featureRng).
        // dungeonSeed (the dungeon's seed, not floorSeed) is the affix
        // pre-roll base; production callers pass it via Generate.
        IReadOnlyList<FeatureEntry> features =
            PlaceDeadEndFeatures(grid, deadEnds, featureRng, theme, dungeonLevel, floorIndex, dungeonSeed);

        // Rooms, then the post-room dead-end top-up (same stream).
        IReadOnlyList<Point> roomCenters = CarveRooms(grid, mainRng, pathOrder);
        EnsureMinimumDeadEnds(grid, mainRng, entrance, exit, MinDeadEnds);

        // v3 join pass (loops — CarveJoins): open up to MaxJoins shortcuts
        // between the floor's tips (dead ends) and nearby walkable cells. A
        // join raises the tip's degree (it stops being a dead end) and can
        // raise the degree of cells adjacent to the link, so the MinDeadEnds
        // bound is re-checked afterwards and repaired with the SAME top-up
        // when the pass churned the count below it (the repair draws from
        // mainRng only when triggered — documented in the determinism
        // contract above).
        CarveJoins(grid, mainRng, entrance, exit);
        if (CollectDeadEnds(grid, entrance, exit).Count < MinDeadEnds)
        {
            EnsureMinimumDeadEnds(grid, mainRng, entrance, exit, MinDeadEnds);
        }

        if (floorIndex == 0)
        {
            grid.Set(entrance.X, entrance.Y, TileCode.Entrance);
        }
        grid.Set(exit.X, exit.Y, TileCode.Exit);

        // Candidate stair cells: path cells minus entrance/exit and minus any
        // cell carrying a feature tile (safety check — features live on branch
        // cells, so this should never trigger).
        var stairCandidates = new List<Point>();
        foreach (Point cell in pathOrder)
        {
            if (cell == entrance || cell == exit) { continue; }
            TileCode tile = grid.Get(cell.X, cell.Y);
            if (tile is TileCode.MonsterSpawn or TileCode.Chest or TileCode.LockedDoor
                    or TileCode.Teleport or TileCode.Decor) { continue; }
            stairCandidates.Add(cell);
        }

        if (floorIndex > 0)
        {
            PaintRandomStair(grid, mainRng, stairCandidates, TileCode.StairsUp);
        }
        if (floorIndex < floorCount - 1)
        {
            PaintRandomStair(grid, mainRng, stairCandidates, TileCode.StairsDown);
        }

        // Impassable floor hazards (theme-declared: water / sewage / pit /
        // lava / mire / void): only for themes that declare them, on a
        // derived RNG stream so legacy themes and existing draw order are
        // untouched. Hazards are placed in room pockets off the main path,
        // never on stairs/features/entrance/exit, and only when the whole
        // floor stays connected.
        if (theme.ImpassableFloors is { Count: > 0 } hazards)
        {
            var hazardRng = new SeededRng(SeededRng.Mix(floorSeed, ImpassableFloorStreamIndex));
            PaintImpassableFloors(grid, hazardRng, roomCenters, new HashSet<Point>(pathOrder), entrance, hazards);
        }

        // Monster-party guarantee (structural, dedicated stream): top this
        // floor up to its per-floor minimum so every dungeon holds ≥ 8
        // monster parties. Runs last — stairs and hazards are already
        // painted, and the fill only matches its own safe tiles.
        features = EnsureMinimumMonsterParties(
            grid, features, floorIndex, floorCount, theme, dungeonLevel, floorSeed, dungeonSeed);

        // A.3 shape: ONE newline-joined string of row strings. Multi-tileset
        // themes add the optional tileset_cells grid from a derived RNG stream
        // (single-tileset themes leave it null — legacy-compatible maps).
        string tiles = string.Join("\n", grid.ToRowStrings());
        string? tilesetCells = DungeonTilesets.AssignCells(theme, grid, floorSeed);
        return new FloorFile(floorIndex, width, height, tiles, features, tilesetCells);
    }

    /// <summary>Draws one stair cell from candidates (ONE NextInt(int, int index draw), paints tile there and removes the drawn cell from the list — the draw-then-remove order keeps the stairs distinct (see GenerateFloor). Throws InvalidOperationException when the candidates ran out.</summary>
    internal static void PaintRandomStair(Grid grid, SeededRng rng, List<Point> candidates, TileCode tile)
    {
        if (candidates.Count == 0)
        {
            throw new InvalidOperationException(
                $"No free path cells left to place {tile} stairs — the candidate list ran out "
                + "(degenerate grid: the path holds too few cells).");
        }

        int index = rng.NextInt(0, candidates.Count);
        Point cell = candidates[index];
        grid.Set(cell.X, cell.Y, tile);
        candidates.RemoveAt(index);
    }

    /// <summary>Validates one assembled floor (spec Appendix A.1 step 6: "BFS from entrance must reach exit + every dead end"; design decision D11): parses floor's rows into a grid, BFS-searches the walkable cells from root (D11: everything but Wall — doors +/D, teleports, feature tiles and stairs are all walkable; a locked door is a runtime state, not a wall), 4-neighbors, in bounds, and asserts that every target is reached: the X cell (tile scan; no X → false); every degree-1 dead-end cell — walkable cells with exactly one walkable 4-neighbor — excluding the root cell and any E/X cell; a floor with no dead ends trivially satisfies this; every feature tile: the cell of each FeatureEntry in floor's features, PLUS a tile scan — every M/C/D/T cell on the grid must be reached (covers tile-only locked doors/teleports; Q does not exist yet in Phase 2). Returns false on any miss; true only when every target is reached.</summary>
    /// <exception cref="ArgumentException">Propagated from FromRowStrings when the Tiles string is malformed (ragged rows, unknown chars) — validation never swallows parse errors.</exception>
    public static bool ValidateFloor(FloorFile floor, Point root)
    {
        ArgumentNullException.ThrowIfNull(floor);

        Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));

        if (!grid.InBounds(root.X, root.Y))
        {
            return false;
        }
        TileCode ruleTile = floor.Index == 0 ? TileCode.Entrance : TileCode.StairsUp;
        if (grid.Get(root.X, root.Y) != ruleTile)
        {
            return false;
        }

        var reached = new HashSet<Point> { root };
        var queue = new Queue<Point>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            Point current = queue.Dequeue();
            foreach ((int nx, int ny) in grid.Neighbors4(current.X, current.Y))
            {
                if (!grid.IsWalkable(nx, ny)) { continue; }
                Point neighbor = new Point(nx, ny);
                if (reached.Add(neighbor)) { queue.Enqueue(neighbor); }
            }
        }

        Point? exit = null;
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == TileCode.Exit)
                {
                    exit = new Point(x, y);
                    break;
                }
            }
            if (exit is not null) { break; }
        }
        if (exit is null || !reached.Contains(exit.Value))
        {
            return false;
        }

        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                Point cell = new Point(x, y);
                if (cell == root) { continue; }
                TileCode tile = grid.Get(x, y);
                if (tile == TileCode.Entrance || tile == TileCode.Exit) { continue; }
                if (!grid.IsWalkable(x, y)) { continue; }

                int degree = 0;
                foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                {
                    if (grid.IsWalkable(nx, ny)) { degree++; }
                }
                if (degree == 1 && !reached.Contains(cell)) { return false; }
            }
        }

        foreach (FeatureEntry feature in floor.Features)
        {
            if (!reached.Contains(new Point(feature.X, feature.Y))) { return false; }
        }

        // (c2) Tile scan: every M/C/D/T cell must be reached (tile-only
        // locked doors/teleports included; Q does not exist yet in Phase 2).
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                TileCode tile = grid.Get(x, y);
                if (tile is TileCode.MonsterSpawn or TileCode.Chest
                        or TileCode.LockedDoor or TileCode.Teleport
                        or TileCode.QuestTrigger or TileCode.PointOfInterest)
                {
                    if (!reached.Contains(new Point(x, y))) { return false; }
                }
            }
        }

        return true;
    }

    /// <summary>The BFS validation root per the entrance rule (design decision D5): floor index 0 → the E cell; index &gt; 0 → the U cell (the first U found in row-major order — the scan stays deterministic anyway). Returns null when the rule tile is MISSING — the caller (GenerateFloorWithRetry) treats a missing root tile as a validation miss.</summary>
    internal static Point? FindValidationRoot(FloorFile floor, int floorIndex)
    {
        ArgumentNullException.ThrowIfNull(floor);

        char rootChar = floorIndex == 0
            ? TileCodeChars.ToChar(TileCode.Entrance)   // floor 1 → the entrance
            : TileCodeChars.ToChar(TileCode.StairsUp);  // floors > 1 → the up-stairs

        string[] rows = floor.Tiles.Split('\n');
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] == rootChar) { return new Point(x, y); }
            }
        }
        return null; // the rule tile is missing — the caller treats it as a miss
    }

    /// <summary>GenerateFloor wrapped in the §12.2 step 6 validation retry: generate → coverage floor (MeetsCoverageFloor, checked FIRST — the cheap rejection of degenerate sparse floors) → ValidateFloor (root per FindValidationRoot's entrance rule) → pass returns the floor; fail regenerates with a derived sub-seed, up to MaxValidateRetries retries (4 total attempts: the initial attempt + 3 retries), then throws MapGenerationException.</summary>
    /// <exception cref="MapGenerationException">Thrown when all 4 attempts fail validation.</exception>
    /// <exception>Propagated from GenerateFloor (invalid floor index / count / dimensions) on the first attempt.</exception>
    public static FloorFile GenerateFloorWithRetry(
        int floorIndex, int floorCount, int width, int height, long floorSeed, ThemeDef theme, int dungeonLevel,
        long dungeonSeed = 0)
    {
        ArgumentNullException.ThrowIfNull(theme);

        int totalAttempts = MaxValidateRetries + 1; // initial attempt + retries
        for (int attempt = 0; attempt < totalAttempts; attempt++)
        {
            long attemptSeed = attempt == 0 ? floorSeed : SeededRng.Mix(floorSeed, attempt);
            var featureRng = new SeededRng(SeededRng.Mix(attemptSeed, 7777));

            FloorFile floor = GenerateFloor(
                floorIndex, floorCount, width, height, attemptSeed, theme, dungeonLevel, featureRng, dungeonSeed);

            // Coverage floor first (cheap rejection — no BFS needed).
            if (!MeetsCoverageFloor(floor))
            {
                continue; // sparse floor — retry with the derived seed
            }

            Point? root = FindValidationRoot(floor, floorIndex);
            if (root is not null && ValidateFloor(floor, root.Value))
            {
                return floor; // valid — the retry loop ends here
            }
        }

        throw new MapGenerationException(
            $"Floor {floorIndex} of {floorCount} failed validation on all {totalAttempts} attempts "
            + $"(1 initial + {MaxValidateRetries} retries; floorSeed {floorSeed}).");
    }

    /// <summary>The coverage-floor check (Cogmind's openness test — docs/research/tunneler-algorithms.md §4/§7.5): the floor's walkable (non-Wall) cell share must reach CoverageFloorPercent percent. Integer arithmetic — walkable * 100 &lt; percent * width * height is a miss (no float boundary: the suite's hand-built positive control sits exactly at 4/20).</summary>
    public static bool MeetsCoverageFloor(FloorFile floor)
    {
        ArgumentNullException.ThrowIfNull(floor);

        string[] rows = floor.Tiles.Split('\n');
        int walkable = 0;
        foreach (string row in rows)
        {
            foreach (char ch in row)
            {
                if (TileRules.IsWalkable(TileCodeChars.FromChar(ch)))
                {
                    walkable++;
                }
            }
        }

        long cells = (long)floor.Width * floor.Height;
        return (long)walkable * 100 >= (long)CoverageFloorPercent * cells;
    }

    /// <summary>Builds the random-encounter pool for a generated dungeon on
    /// a dedicated stream (<c>new SeededRng(Mix(req.Seed, 9001))</c> —
    /// distinct from the floor seeds Mix(req.Seed, i+1) and the feature
    /// salt 7777). Size is <c>12 + 4 * Floors</c>; each entry picks a
    /// template from the dungeon's band (<c>clamp(level / 10, 0, 2)</c>),
    /// rolls a size via <see cref="BuildNormalRoster"/>, pre-rolls its
    /// affixes from <c>req.Seed</c> (dungeon seed only) via
    /// <see cref="PreRollAffixes"/> and cycles
    /// <see cref="PartyDef.Species"/>, with instance id
    /// <c>enc_{ordinal}</c> (ordinal = position before the shuffle). The
    /// pool is shuffled once at creation (Fisher-Yates on the same stream)
    /// so consumption order is not template-clustered; the pool then
    /// cycles as-is with no reshuffle. The pool is deliberately NOT
    /// depth-graded: entries are consumed in shuffled order independent of
    /// the current floor, so grading by ordinal would be destroyed by the
    /// shuffle — tile parties (dead ends + the deficit fill) carry the
    /// depth guarantee instead.</summary>
    internal static IReadOnlyList<PartyRoster> BuildEncounterPool(DungeonRequest req, ThemeDef theme)
    {
        ArgumentNullException.ThrowIfNull(req);
        ArgumentNullException.ThrowIfNull(theme);

        var rng = new SeededRng(SeededRng.Mix(req.Seed, 9001));
        int bandIndex = Math.Clamp(req.Level / 10, 0, 2);
        ThemeBand band = ResolveBand(theme, bandIndex);
        int poolSize = 12 + 4 * req.Floors;
        var pool = new List<PartyRoster>(poolSize);
        for (int ordinal = 0; ordinal < poolSize; ordinal++)
        {
            PartyDef party = rng.Pick(band.Parties);
            // Affix seed base: req.Seed (the dungeon seed) only.
            pool.Add(PreRollAffixes(BuildNormalRoster(rng, party, req.Level, $"enc_{ordinal}"),
                theme.Id, req.Seed));
        }
        rng.Shuffle(pool);
        return pool;
    }

    /// <summary>The orchestrator: assembles one full DungeonFile (spec Appendix A.3) from a DungeonRequest — resolves the theme, generates every floor through GenerateFloorWithRetry, and echoes the request's scalars into the file. Pure and deterministic (spec Appendix A.1 rule 6): the same request always produces the same file — identical per-floor Tiles strings and feature lists.</summary>
    /// <exception>Thrown when Id is empty, Floors ∉ [1, 4] (§12.1), or Width / Height &lt; 1.</exception>
    /// <exception>Propagated from ById on an unknown theme id.</exception>
    public static DungeonFile Generate(DungeonRequest req)
    {
        ArgumentNullException.ThrowIfNull(req);

        if (string.IsNullOrEmpty(req.Id))
        {
            throw new ArgumentException("The dungeon id must be non-empty.", nameof(req.Id));
        }
        if (req.Floors < MinFloors || req.Floors > MaxFloors)
        {
            throw new ArgumentException(
                $"Floor count must lie in [{MinFloors}..{MaxFloors}] (§12.1), got {req.Floors}.",
                nameof(req.Floors));
        }
        if (req.Width < 1)
        {
            throw new ArgumentException($"Width must be ≥ 1, got {req.Width}.", nameof(req.Width));
        }
        if (req.Height < 1)
        {
            throw new ArgumentException($"Height must be ≥ 1, got {req.Height}.", nameof(req.Height));
        }

        ThemeDef theme = ThemeCatalog.ById(req.ThemeId);

        string name = req.Name ?? new SeededRng(SeededRng.Mix(req.Seed, 0)).Pick(theme.NameFragments);

        var floors = new List<FloorFile>(req.Floors);
        for (int i = 0; i < req.Floors; i++)
        {
            long floorSeed = SeededRng.Mix(req.Seed, i + 1);
            // dungeonSeed = req.Seed: the affix pre-roll base (dungeon
            // seed only — the campaign seed is not in scope here).
            floors.Add(GenerateFloorWithRetry(i, req.Floors, req.Width, req.Height, floorSeed, theme, req.Level, req.Seed));
        }

        IReadOnlyList<PartyRoster> encounterPool = BuildEncounterPool(req, theme);

        return new DungeonFile(
            req.Id, name, req.ThemeId, req.Level, req.Seed, req.EncounterRate, req.CreatedDay,
            "accessible", floors, Array.Empty<FlagPlacement>(),
            EncounterPool: encounterPool, FormatVersion: 2);
    }
}
