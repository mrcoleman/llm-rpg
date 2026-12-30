using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Dungeons;

// Dungeon generation (spec Appendix A.1 / §12.2): the path-crawling carve
// algorithm. T2.1 implements step 1 (the main path) with the v2 carve
// semantics mandated by the orchestrator (superseding the initial
// exit-stopping walk): a beacon-guided self-avoiding walk that never stops
// at the exit, an anti-trap candidate filter, whole-attempt retries until
// the path reaches MinPathCells, and post-walk exit selection with
// fallbacks. T2.2 adds step 2 (branches + dead ends): cadence branch walks
// with churn protection (a branch never steps onto a cell adjacent to an
// existing dead end), and a monotone force-spawn top-up to MinDeadEnds
// (root filter + empty-spawn accounting + the consecutive-empty-spawn
// streak cap + the deterministic pocket-stub pass). T2.3 adds step 3 (dead-end
// features): the weighted category table (monster spawn 40% · chest 25% ·
// locked door 15% · teleport 10% · decor 10%) with the POC-simple band
// mapping and the theme-pool item pick. T2.4 adds step 4 (rooms): at
// seeded 10–16 path-step intervals, unconditional 3×3 room blocks centered
// on path cells (Wall → Floor only — feature tiles, Floor cells and the
// visited set are never touched) — rooms churn dead ends by design, so the
// post-room top-up (EnsureMinimumDeadEnds) repairs the §21.1 ≥ MinDeadEnds
// bound with protected Wall-only branch walks afterwards. T2.5 adds floor
// assembly (GenerateFloor): the full T2.1→T2.4 pipeline on one continued
// SeededRng(floorSeed) stream (featureRng feeds PlaceDeadEndFeatures only),
// fixed-cell E/X painting plus seeded-random U/N stairs on path cells, and
// the A.3 FloorFile return. T2.6 adds the validation phase (§12.2 step 6):
// ValidateFloor BFS-checks that the entrance-rule root reaches the exit,
// every dead end, and every feature tile (D11 walkability), and
// GenerateFloorWithRetry regenerates with derived sub-seeds up to
// MaxValidateRetries times before throwing MapGenerationException. T2.7
// completes Phase 2: the orchestrator (DungeonRequest + Generate) — guards
// (§12.1: floors 1–4, dimensions ≥ 1, non-empty id), theme resolution via
// ThemeCatalog.ById, the seeded name default (Mix(seed, 0)), per-floor seed
// derivation (Mix(seed, i + 1)) through GenerateFloorWithRetry, and the A.3
// DungeonFile assembly (status "accessible"; flags stay empty until the
// QuestBinder — T3.3 appends them). PHASE 2 COMPLETE.
//
// v3 corridor-walk upgrade (docs/research/tunneler-algorithms.md — the
// winding-hallway rewrite; supersedes the v2 per-step persistence walk whose
// output measured as blobby caves with ~10–15% floor coverage):
// WalkMainPath is now a CORRIDOR WALKER — it commits to straight runs of
// MinRunSteps..MaxRunSteps cells and bends only at run boundaries
// (ContinueStraightChance roll, beacon-biased 90° turns via PickTurn, the
// anti-trap filter scoped to turn candidates); WalkBranch walks run-based
// side halls with at most ONE stylistic bend (BranchBendChance) plus forced
// blocked turns. A new capped join pass (CarveJoins — ≤ MaxJoins loops per
// floor, Ge's comment-834 recipe) opens shortcuts between the floor's tips
// (dead ends) and nearby walkable cells after the room phase; a join raises
// the tip's degree, so GenerateFloor re-checks MinDeadEnds afterwards and
// repairs with EnsureMinimumDeadEnds when the pass churned the count below
// the bound. GenerateFloorWithRetry additionally enforces a coverage floor
// (CoverageFloorPercent — Cogmind's openness test / rot.js dugPercentage
// 0.2; integer arithmetic, checked before the BFS) with the same derived-
// seed retry budget. Two guards landed on the top-up loops during the v3
// rewrite (the dense 16×12 geometry exposed an unbounded free-retry spin —
// the root filter is weaker than the walk's viability predicate): the
// consecutive-empty-spawn streak cap (MaxConsecutiveFreeRetries — the loop
// breaks when churn protection swallows every root's viable steps) and the
// deterministic pocket-stub pass (zero draws — repairs the bound when a
// loop ends short of it). Everything else (cadence, churn protection,
// rooms, feature table, stairs, the determinism contract) is unchanged.

/// <summary>
/// A 2D grid coordinate (x = column, y = row) used by the dungeon generator.
/// NB: later phases may relocate this type out of this file.
/// </summary>
/// <param name="X">The column.</param>
/// <param name="Y">The row.</param>
public readonly record struct Point(int X, int Y);

/// <summary>
/// The orthogonal walk directions, declared in N/E/S/W order — the order the
/// candidate enumeration uses. Internal: later carve passes (branches, rooms)
/// reuse these helpers.
/// </summary>
internal enum Dir
{
    North = 0,
    East = 1,
    South = 2,
    West = 3,
}

/// <summary>
/// Thrown when <see cref="DungeonGenerator.GenerateFloorWithRetry"/> exhausts
/// every attempt — the initial attempt plus
/// <see cref="DungeonGenerator.MaxValidateRetries"/> retries (4 total) —
/// without producing a floor that passes
/// <see cref="DungeonGenerator.ValidateFloor"/>. Structurally unlikely given
/// the T2.1–T2.5 carve guarantees (the carved network is connected by
/// construction); the exception is the §12.2 step 6 safety net.
/// </summary>
/// <param name="message">
/// The failure description (floor index, floor count, attempt count).
/// </param>
public sealed class MapGenerationException(string message) : Exception(message);

/// <summary>
/// A dungeon-generation request (T2.7) — the input of
/// <see cref="DungeonGenerator.Generate"/>. The defaults are the §12.1
/// values: floor dimensions 24×24, encounter rate 12 (engine-side — never
/// LLM-chosen), created day 1; the floor count is required and validated to
/// lie in 1..4 (§12.1) by <see cref="DungeonGenerator.Generate"/>.
/// </summary>
/// <remarks>
/// Shape note (orchestrator clarification): C# default-parameter rules force
/// the defaulted parameters last, and the plan's T4.3 call site omits
/// <see cref="Name"/> — so Name sits after Seed with default null (a seeded
/// pick from the theme's name fragments when absent).
/// </remarks>
/// <param name="Id">The dungeon id — non-empty; the A.3 "id" field.</param>
/// <param name="ThemeId">A v1 theme id, resolved via <see cref="ThemeCatalog.ById"/>.</param>
/// <param name="Floors">The floor count — 1..4 (§12.1).</param>
/// <param name="Level">The dungeon level (the A.3 "level" field).</param>
/// <param name="Seed">The generation seed (the A.3 "seed" field).</param>
/// <param name="Name">The dungeon name; null → seeded pick from the theme's <see cref="ThemeDef.NameFragments"/>.</param>
/// <param name="Width">The floor width in tiles (default 24 — §12.1).</param>
/// <param name="Height">The floor height in tiles (default 24 — §12.1).</param>
/// <param name="EncounterRate">The encounter rate (default 12 — §12.1, engine-side).</param>
/// <param name="CreatedDay">The creation day (the A.3 "created_day" field).</param>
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

/// <summary>
/// The path-crawling dungeon generator (spec Appendix A.1 / §12.2): carves
/// each floor's main path with a beacon-guided self-avoiding random walk.
/// All randomness comes from the caller's <see cref="SeededRng"/>, so a
/// given seed always produces the same map (rule 6: deterministic,
/// replayable maps).
/// </summary>
public static class DungeonGenerator
{
    /// <summary>The default floor width (tunable).</summary>
    internal const int DefaultWidth = 24;

    /// <summary>The default floor height (tunable).</summary>
    internal const int DefaultHeight = 24;

    /// <summary>
    /// The inclusive lower bound of the main-path run length — the corridor
    /// walker commits to a straight run of
    /// <c>rng.NextInt(MinRunSteps, MaxRunSteps + 1)</c> cells; only at a run's
    /// end (or when blocked) may it continue straight or turn 90° — bends
    /// happen at run boundaries, never mid-run. This is the winding-hallway
    /// grammar (docs/research/tunneler-algorithms.md §4), superseding the v2
    /// per-step direction persistence (the old ~70% persistence measured as
    /// blobby caves, not corridors).
    /// </summary>
    internal const int MinRunSteps = 4;

    /// <summary>The inclusive upper bound of the main-path run length (see <see cref="MinRunSteps"/>).</summary>
    internal const int MaxRunSteps = 12;

    /// <summary>
    /// The probability that a run-end junction continues straight instead of
    /// turning 90° (the corridor walker's momentum knob: with runs of
    /// <see cref="MinRunSteps"/>..<see cref="MaxRunSteps"/> cells the straight
    /// segments average <c>runMean / (1 − p)</c> cells — e.g. 8 / 0.6 ≈ 13).
    /// </summary>
    internal const double ContinueStraightChance = 0.4;

    /// <summary>
    /// The probability that a branch takes its one stylistic 90° bend — at
    /// most one bend per branch (a branch is a straight side hall or a
    /// single-bend L-hall); blocked turns are forced reactions to walls and
    /// do not consume the bend roll.
    /// </summary>
    internal const double BranchBendChance = 0.5;

    /// <summary>
    /// The probability that a 90° turn takes a candidate that reduces the
    /// Manhattan distance to the beacon (a seeded pick among several such
    /// candidates); the alternatives are otherwise picked uniformly.
    /// </summary>
    private const double DistanceReducingTurnChance = 0.8;

    /// <summary>
    /// The minimum main-path length in cells. Whole walk attempts shorter
    /// than this are retried, up to <see cref="MaxCarveAttempts"/> attempts
    /// (orchestrator addition to the plan's tunable list — see
    /// <c>docs/plans/poc1.md</c>).
    /// </summary>
    internal const int MinPathCells = 60;

    /// <summary>
    /// The maximum number of whole carve attempts per
    /// <see cref="CarveMainPath(Grid, SeededRng)"/> call: attempt 0 uses the
    /// caller's rng, attempts 1..7 derive their rng via
    /// <see cref="SeededRng.Mix(long, long)"/>. The first attempt reaching
    /// <see cref="MinPathCells"/> wins; otherwise the longest attempt wins
    /// (ties → lowest attempt index). Orchestrator addition to the plan's
    /// tunable list.
    /// </summary>
    internal const int MaxCarveAttempts = 8;

    /// <summary>
    /// The probability that a branch walk spawns at a cadence hit (§12.2
    /// step 2: "with probability p, spawn a branch walk from the current
    /// cell").
    /// </summary>
    internal const double BranchChance = 0.5;

    /// <summary>
    /// The minimum number of dead ends per floor (walkable cells with
    /// exactly one walkable orthogonal neighbor, excluding the entrance and
    /// the exit) — the plan's MinDeadEnds tunable. Below the bound after the
    /// force-spawn top-up, <see cref="CarveBranches"/> returns what it has;
    /// downstream validation fails loudly (the generator never throws here).
    /// </summary>
    internal const int MinDeadEnds = 3;

    /// <summary>
    /// The inclusive branch-step range — the plan's BranchStepRange (3, 10),
    /// split into two consts because a const cannot be a tuple: a spawned
    /// branch walks <c>rng.NextInt(MinBranchSteps, MaxBranchSteps + 1)</c>
    /// steps at most, ending early when fully stuck.
    /// </summary>
    internal const int MinBranchSteps = 3;

    /// <summary>The inclusive upper bound of the branch-step range (see <see cref="MinBranchSteps"/>).</summary>
    internal const int MaxBranchSteps = 10;

    /// <summary>
    /// The maximum number of COUNTED force-spawn top-up attempts in
    /// <see cref="CarveBranches"/> (the T2.2 card's guard): only attempts
    /// whose walk paints ≥ 1 cell count — an attempt with no viable step
    /// paints nothing and is a free retry (bounded by
    /// <see cref="MaxConsecutiveFreeRetries"/>). After the cap the loop ends
    /// and the deterministic pocket-stub pass tries to reach the bound
    /// without draws; when that fails too, the current dead-end list is
    /// returned as-is.
    /// </summary>
    internal const int MaxForceSpawns = 20;

    /// <summary>
    /// The maximum number of CONSECUTIVE empty (0-painted) force-spawn
    /// attempts in <see cref="CarveBranches"/> and
    /// <see cref="EnsureMinimumDeadEnds"/> — the termination guard for the
    /// state where the dead-end churn protection swallows every root's
    /// viable steps: the root filter is weaker than the walk's viability
    /// predicate (a root qualifies on any unvisited/Wall neighbour, while
    /// the walk also refuses cells adjacent to an existing dead end), so a
    /// dense map can leave every root painting nothing — every attempt a
    /// free retry, the counted cap never advances and the loop would spin
    /// forever. When the streak reaches this bound the loop breaks (the same
    /// documented outcome as the no-roots guard): the deterministic
    /// pocket-stub pass then tries to reach the bound without draws, and when
    /// that fails too the current list is returned as-is (downstream
    /// validation/batch stats report the miss). Healthy runs reset the
    /// streak on every counted attempt and never approach the bound. The
    /// guard consumes no rng draws — the draw order is unchanged for every
    /// state that terminates without it.
    /// </summary>
    internal const int MaxConsecutiveFreeRetries = 50;

    /// <summary>
    /// The maximum number of RE-validation retries in
    /// <see cref="GenerateFloorWithRetry"/> (spec Appendix A.1 step 6:
    /// "retry (≤3) on failure"): the initial attempt plus up to this many
    /// derived-seed regenerations (4 total attempts) before throwing
    /// <see cref="MapGenerationException"/>. The plan's MaxValidateRetries
    /// tunable.
    /// </summary>
    internal const int MaxValidateRetries = 3;

    /// <summary>
    /// The inclusive lower bound of the floor count (§12.1: "floors 1–4") —
    /// the <see cref="DungeonRequest.Floors"/> guard of
    /// <see cref="Generate"/>.
    /// </summary>
    internal const int MinFloors = 1;

    /// <summary>The inclusive upper bound of the floor count (see <see cref="MinFloors"/>).</summary>
    internal const int MaxFloors = 4;

    /// <summary>
    /// The exclusive upper bound of the dead-end feature roll — one
    /// <c>rng.NextInt(0, <see cref="FeatureRollMax"/>)</c> draw per dead end
    /// maps onto the weighted table of <see cref="PlaceDeadEndFeatures"/>
    /// (spec Appendix A.1 step 3).
    /// </summary>
    internal const int FeatureRollMax = 100;

    /// <summary>The monster-spawn roll bound (exclusive): rolls [0, 40) — 40% of the table.</summary>
    internal const int MonsterRollUpperExclusive = 40;

    /// <summary>The chest roll bound (exclusive): rolls [40, 65) — 25% of the table.</summary>
    internal const int ChestRollUpperExclusive = 65;

    /// <summary>The locked-door roll bound (exclusive): rolls [65, 80) — 15% of the table.</summary>
    internal const int DoorRollUpperExclusive = 80;

    /// <summary>The teleport roll bound (exclusive): rolls [80, 90) — 10% of the table.</summary>
    internal const int TeleportRollUpperExclusive = 90;

    // Decor owns the remainder of the roll range — rolls [90, 100), 10% of
    // the table (no const needed: the else branch of the range chain).

    /// <summary>
    /// The inclusive room-interval range — the plan's RoomInterval tunable
    /// (10, 16), split into two consts because a const cannot be a tuple:
    /// rooms spawn unconditionally every <c>rng.NextInt(RoomIntervalMinSteps,
    /// RoomIntervalMaxSteps + 1)</c> main-path steps (T2.4, spec Appendix
    /// A.1 step 4).
    /// </summary>
    internal const int RoomIntervalMinSteps = 10;

    /// <summary>The inclusive upper bound of the room-interval range (see <see cref="RoomIntervalMinSteps"/>).</summary>
    internal const int RoomIntervalMaxSteps = 16;

    /// <summary>
    /// The per-tip probability that the join pass opens a loop link (Ge's
    /// adjustable join chance — docs/research/tunneler-algorithms.md §4/§7.2:
    /// "A map with few or no loops in its layout will require lots of
    /// backtracking, and backtracking is not fun!"). One
    /// <see cref="SeededRng.Chance(double)"/> roll per tip in row-major
    /// order — consumed even when the roll fails (documented draw order);
    /// the pass stops rolling once <see cref="MaxJoins"/> links are open.
    /// </summary>
    internal const double JoinChance = 0.15;

    /// <summary>
    /// The maximum loops (join links) per floor — a near-tree with a few
    /// shortcuts, never "nothing but a web of connections" (Ge).
    /// </summary>
    internal const int MaxJoins = 3;

    /// <summary>
    /// The inclusive lower bound of the join look-ahead band (Chebyshev
    /// distance from the tip to the link target — Ge's "look out X cells
    /// ahead"); a band of ≥ 2 also guarantees the target is never
    /// orthogonally adjacent to the tip (already connected — no loop needed).
    /// </summary>
    internal const int JoinLookaheadMin = 3;

    /// <summary>The inclusive upper bound of the join look-ahead band (see <see cref="JoinLookaheadMin"/>).</summary>
    internal const int JoinLookaheadMax = 4;

    /// <summary>
    /// Derived-stream index for the impassable-floor hazard pass. Hazards
    /// use their own RNG stream so the existing carve/feature/join draw
    /// order stays untouched; themes without <see cref="ThemeDef.ImpassableFloors"/>
    /// skip the pass entirely (legacy floors stay byte-identical).
    /// </summary>
    internal const long ImpassableFloorStreamIndex = 5151;

    /// <summary>
    /// Per-room chance that a room hosts an impassable floor hazard (water,
    /// sewage, pit, lava, mire or void) when the theme declares hazards. The pass also attempts
    /// a deterministic fallback placement so a hazard-bearing theme always
    /// gets at least one hazard per floor when a safe room cell exists.
    /// </summary>
    internal const double ImpassableFloorChance = 0.6;

    /// <summary>
    /// The coverage floor, in percent of floor cells: a floor whose walkable
    /// (non-<see cref="TileCode.Wall"/>, non-impassable-floor) share is below this fails
    /// <see cref="GenerateFloorWithRetry"/>'s validation and regenerates with
    /// a derived sub-seed (Cogmind's openness test / rot.js
    /// <c>dugPercentage: 0.2</c> — docs/research/tunneler-algorithms.md §4).
    /// Integer percent — the check is
    /// <c>walkable * 100 &lt; percent * width * height</c> (no float boundary).
    /// </summary>
    internal const int CoverageFloorPercent = 20;

    /// <summary>The four directions in N/E/S/W order (the candidate enumeration order).</summary>
    private static readonly Dir[] AllDirs = [Dir.North, Dir.East, Dir.South, Dir.West];

    /// <summary>
    /// Carves the main path (spec §12.2 step 1) into <paramref name="grid"/>:
    /// picks a seeded random edge cell as the entrance, then runs a
    /// beacon-guided corridor walk (v3 — committed straight runs of
    /// <see cref="MinRunSteps"/>..<see cref="MaxRunSteps"/> cells, bends only
    /// at run boundaries, 90° turns biased toward the beacon in the quadrant
    /// farthest from the entrance) with an anti-trap turn filter and retries
    /// until the path reaches <see cref="MinPathCells"/> cells. Every walked
    /// cell is painted <see cref="TileCode.Floor"/>; the exit is selected
    /// after the walk (beacon when visited, else a seeded pick among walked
    /// cells in the far quadrant, else the farthest walked cell).
    /// </summary>
    /// <remarks>
    /// Both special cells are left as <see cref="TileCode.Floor"/>: the
    /// caller (T2.5) paints the <c>E</c>/<c>X</c> tiles (design decision
    /// D5). The exit always lies on the carved path, so the path is a
    /// walkable connection from entrance to exit (T2.6's BFS validation
    /// relies on that).
    /// </remarks>
    public static (Point Entrance, Point Exit) CarveMainPath(Grid grid, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);

        var (entrance, exit, _) = CarveMainPathWithOrder(grid, rng);
        return (entrance, exit);
    }

    /// <summary>
    /// Same as <see cref="CarveMainPath(Grid, SeededRng)"/>, but also returns
    /// the walked cells in visit order (entrance first) — the main path the
    /// later carve passes hang off (branches spawn from it, rooms clear
    /// blocks around it).
    /// </summary>
    /// <remarks>
    /// Implementation note: the walk runs per attempt without painting; only
    /// the winning attempt's path is painted onto the grid once the retry
    /// loop settles (so rejected attempts leave no stale Floor cells behind).
    /// </remarks>
    public static (Point Entrance, Point Exit, IReadOnlyList<Point> PathOrder) CarveMainPathWithOrder(
        Grid grid, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);

        long originalSeed = rng.Seed;

        // Best attempt so far — the first attempt reaching MinPathCells wins
        // immediately; otherwise the longest path wins, ties kept at the
        // lowest attempt index (strict >).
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

        // Paint the winning attempt's path — every walked cell becomes Floor.
        foreach (Point cell in bestPath)
        {
            grid.Set(cell.X, cell.Y, TileCode.Floor);
        }

        Point exit = SelectExit(bestRng, bestEntrance, bestBeacon, bestQuadrant, bestPath);
        return (bestEntrance, exit, bestPath);
    }

    /// <summary>
    /// Picks the entrance: a uniformly seeded edge cell. The edge cells are
    /// enumerated deterministically — top row, bottom row, then the left and
    /// right column interiors (a corner belongs to two borders but is listed
    /// exactly once, in the top/bottom row).
    /// </summary>
    /// <remarks>Assumes <c>Width ≥ 2</c> and <c>Height ≥ 2</c>.</remarks>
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

    /// <summary>
    /// The quadrant farthest from <paramref name="entrance"/>: the grid
    /// quarter containing the farthest corner. The farthest corner is the one
    /// with the maximum squared Euclidean distance from the entrance, ties
    /// broken by the fixed corner order top-left → top-right → bottom-left →
    /// bottom-right; the x halves split at <c>Width / 2</c>, the y halves at
    /// <c>Height / 2</c> (x ∈ [0, W/2) vs [W/2, W), likewise for y).
    /// </summary>
    internal static (int xLo, int xHi, int yLo, int yHi) FarthestQuadrant(Grid grid, Point entrance)
    {
        // Fixed corner order: top-left, top-right, bottom-left, bottom-right.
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

    /// <summary>
    /// Picks a uniformly seeded cell inside the given quadrant (row-major
    /// enumeration) — the walk's beacon, and the exit's fallback pool when
    /// the beacon was not walked.
    /// </summary>
    internal static Point PickQuadrantCell(Grid grid, SeededRng rng, (int xLo, int xHi, int yLo, int yHi) quadrant)
    {
        // Uniform seeded pick over the quadrant's cells, enumerated row-major.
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

    /// <summary>
    /// The initial walk direction: away from the border the entrance sits on
    /// (inward). A corner entrance sits on two borders → two inward
    /// candidates, resolved by a seeded tie-break pick. Returns <c>null</c>
    /// when no inward move is viable (degenerate grids only) — the walk then
    /// falls straight through to the candidate scan.
    /// </summary>
    internal static Dir? InitialDirection(Grid grid, IReadOnlySet<Point> visited, Point entrance, SeededRng rng)
    {
        var inward = new List<Dir>();
        if (entrance.Y == 0) { inward.Add(Dir.South); }                    // top border → inward = south
        if (entrance.Y == grid.Height - 1) { inward.Add(Dir.North); }      // bottom border → north
        if (entrance.X == 0) { inward.Add(Dir.East); }                     // left border → east
        if (entrance.X == grid.Width - 1) { inward.Add(Dir.West); }        // right border → west

        var viable = inward.Where(d => Viable(grid, visited, entrance, d)).ToList();
        return viable.Count == 0 ? null : rng.Pick(viable);
    }

    /// <summary>
    /// Runs one main-path walk attempt (v3 corridor walk): a self-avoiding
    /// CORRIDOR WALKER from <paramref name="entrance"/> guided toward
    /// <paramref name="beacon"/> (a seeded cell in the quadrant farthest from
    /// the entrance). The walker commits to straight runs of
    /// <c>rng.NextInt(<see cref="MinRunSteps"/>, <see cref="MaxRunSteps"/> + 1)</c>
    /// cells; only at a run's end (or when blocked) may it continue straight
    /// (<see cref="ContinueStraightChance"/>) or turn 90° — bends happen at
    /// run boundaries, never mid-run, which is the winding-hallway grammar
    /// (docs/research/tunneler-algorithms.md §4). The walk does NOT stop at
    /// the beacon; it runs until fully stuck and returns the walked cells in
    /// visit order (entrance first) without painting anything — the retry
    /// loop paints the winning attempt's path (see
    /// <see cref="CarveMainPathWithOrder(Grid, SeededRng)"/>).
    /// </summary>
    /// <remarks>
    /// Per-junction rules (v3 corridor walk):
    /// <list type="bullet">
    /// <item>Candidates C: the in-bounds, not-yet-visited neighbors of the
    /// current cell, enumerated in N/E/S/W order. Walkability uses the
    /// visited set only (§12.2: never revisit) — the grid's tiles are never
    /// read during the walk; walls count as unvisited (no tile reads).</item>
    /// <item>Junction trigger: the current run is exhausted (runLeft ≤ 0) or
    /// the current direction is no longer viable — mid-run the walker never
    /// reconsiders (the committed run IS the hallway).</item>
    /// <item>Continue straight: when the current direction is still a
    /// candidate and the seeded roll passes
    /// (<see cref="ContinueStraightChance"/>), keep the direction and redraw
    /// the run length — the corridor continues through the junction.</item>
    /// <item>Turn otherwise: alternatives P = C \ {current direction}; with
    /// probability <see cref="DistanceReducingTurnChance"/> (0.8, seeded)
    /// take a distance-reducing-toward-the-beacon member (seeded pick among
    /// several), else a seeded uniform pick over P. The anti-trap filter
    /// (v2 semantics, SCOPED TO TURNS): candidates whose target cell has
    /// ≥ 1 unvisited neighbor other than the current cell are preferred —
    /// P is replaced by the filtered set only when the filtered set is
    /// non-empty (a straight committed run is never filtered).</item>
    /// <item>Forced straight: when P is empty (the only candidate is the
    /// current direction) keep the direction and redraw the run length.</item>
    /// <item>Stuck: when C is empty, the walk ends.</item>
    /// </list>
    /// Draw order per junction (deterministic): the continue-straight roll
    /// (evaluated only when the current direction is viable — a blocked
    /// direction short-circuits past it), then the turn picks
    /// (<see cref="PickTurn"/>'s own draws), then the run-length redraw
    /// after every direction decision.
    /// </remarks>
    internal static List<Point> WalkMainPath(Grid grid, SeededRng rng, Point entrance, Point beacon)
    {
        var visited = new HashSet<Point> { entrance };
        var path = new List<Point> { entrance };

        // The initial direction points inward from the entrance's border; it is
        // null only on degenerate grids (no inward move exists), in which case
        // the walk falls straight through to the candidate scan.
        Dir? dir = InitialDirection(grid, visited, entrance, rng);

        Point current = entrance;
        int runLeft = 0; // 0 → the first iteration must (re)choose a direction
        int maxSteps = grid.Width * grid.Height; // hard safety cap — the candidate scan should never exhaust it

        for (int step = 0; step < maxSteps; step++)
        {
            bool dirViable = dir is not null && Viable(grid, visited, current, dir.Value);
            if (runLeft <= 0 || !dirViable)
            {
                // Junction: (re)choose the corridor direction.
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
                    break; // fully stuck — the walk ends here
                }

                if (dir is not null && candidates.Contains(dir.Value) && rng.Chance(ContinueStraightChance))
                {
                    // Continue straight through the junction — a new run starts.
                    runLeft = rng.NextInt(MinRunSteps, MaxRunSteps + 1);
                }
                else
                {
                    // Turn: P = C \ {current direction} (dir null → all candidates).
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

            // dir is viable here by construction — step onto the target.
            Point target = Step(current, dir!.Value);
            visited.Add(target);
            path.Add(target);
            current = target;
            runLeft--;
        }

        return path;
    }

    /// <summary>
    /// Picks the new direction for a turn among <paramref name="alternatives"/>
    /// (v2: the candidates other than the current direction). When at least
    /// one alternative reduces the Manhattan distance to
    /// <paramref name="beacon"/>, the
    /// <see cref="DistanceReducingTurnChance"/> roll is made: pass → seeded
    /// pick among the distance-reducing members; fail → seeded uniform pick
    /// over all alternatives. When no alternative reduces the distance, a
    /// seeded uniform pick over all alternatives is made (no roll).
    /// </summary>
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
            // The 0.8 roll gates the beacon-biased branch; the uniform branch
            // picks over all alternatives.
            return rng.Chance(DistanceReducingTurnChance)
                ? rng.Pick(reducing)
                : rng.Pick(alternatives);
        }

        return rng.Pick(alternatives);
    }

    /// <summary>
    /// Selects the exit after the walk (v2):
    /// <list type="bullet">
    /// <item>The beacon was walked → exit = beacon.</item>
    /// <item>Else walked cells inside the far quadrant exist → seeded uniform
    /// pick among them (continuing the winning attempt's rng stream).</item>
    /// <item>Else (the path never entered the far quadrant) → the walked cell
    /// with the maximum squared distance from the entrance, earliest in walk
    /// order on ties.</item>
    /// </list>
    /// The entrance cell is always excluded; exit ≠ entrance whenever the
    /// grid has another cell (a degenerate single-cell grid returns the
    /// entrance itself — nothing else exists).
    /// </summary>
    internal static Point SelectExit(
        SeededRng rng, Point entrance, Point beacon, (int xLo, int xHi, int yLo, int yHi) quadrant,
        IReadOnlyList<Point> path)
    {
        // Case 1: the walk covered the beacon — the beacon is the exit.
        if (beacon != entrance && path.Contains(beacon))
        {
            return beacon;
        }

        // Case 2: seeded uniform pick among the walked cells inside the far
        // quadrant (continuing the winning attempt's rng stream).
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

        // Case 3: the path never entered the far quadrant — the farthest
        // walked cell from the entrance (squared distance); earliest in walk
        // order on ties (strict > keeps the earlier cell).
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

    /// <summary>The direction opposite <paramref name="dir"/> (N↔S, E↔W).</summary>
    internal static Dir Opposite(Dir dir) => (Dir)(((int)dir + 2) & 3);

    /// <summary>The (dx, dy) offset of <paramref name="dir"/> (N = −y, E = +x, S = +y, W = −x).</summary>
    internal static (int dx, int dy) Delta(Dir dir) => dir switch
    {
        Dir.North => (0, -1),
        Dir.East => (1, 0),
        Dir.South => (0, 1),
        _ => (-1, 0),
    };

    /// <summary>The cell one step of <paramref name="dir"/> from <paramref name="from"/>.</summary>
    internal static Point Step(Point from, Dir dir)
    {
        (int dx, int dy) = Delta(dir);
        return new Point(from.X + dx, from.Y + dy);
    }

    /// <summary>
    /// True when stepping from <paramref name="from"/> in
    /// <paramref name="dir"/> lands in bounds on a not-yet-visited cell. On a
    /// freshly carved grid every cell is <see cref="TileCode.Wall"/> until the
    /// walk paints it, so "not yet visited" ⇔ "still wall" — the visited set
    /// is the walkability criterion (§12.2: never revisit).
    /// </summary>
    internal static bool Viable(Grid grid, IReadOnlySet<Point> visited, Point from, Dir dir)
    {
        Point target = Step(from, dir);
        return grid.InBounds(target.X, target.Y) && !visited.Contains(target);
    }

    /// <summary>
    /// True when <paramref name="target"/> has at least one in-bounds
    /// neighbor that is neither <paramref name="current"/> nor already
    /// visited — the anti-trap filter's criterion (v2). Walls count as
    /// unvisited (visited-set semantics, no tile reads): a candidate next to
    /// any wall passes; the filter only excludes candidates whose every other
    /// neighbor is an already-visited path cell.
    /// </summary>
    internal static bool HasEscape(Grid grid, IReadOnlySet<Point> visited, Point current, Point target)
    {
        foreach (Dir candidate in AllDirs)
        {
            Point neighbor = Step(target, candidate);
            if (neighbor == current) { continue; }                       // the cell we stepped from does not count
            if (!grid.InBounds(neighbor.X, neighbor.Y)) { continue; }    // an out-of-bounds neighbor is not a cell
            if (!visited.Contains(neighbor)) { return true; }
        }
        return false;
    }

    /// <summary>The Manhattan distance between two cells.</summary>
    internal static int Manhattan(Point a, Point b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>
    /// Carves branches and dead ends (spec §12.2 step 2) onto the carved main
    /// path: every 4–8 path steps (seeded cadence) a branch walk spawns with
    /// probability <see cref="BranchChance"/> from the current path cell;
    /// branches terminate in dead ends (multiple per floor). After the
    /// natural branches, the dead-end count is topped up to
    /// <see cref="MinDeadEnds"/> with force-spawns from seeded random Floor
    /// cells (root filter + churn protection keep the count monotone
    /// non-decreasing; only attempts painting ≥ 1 cell count against
    /// <see cref="MaxForceSpawns"/> — after the loop ends, the deterministic
    /// pocket-stub pass tries to reach the bound without rng draws; when that
    /// also fails the current list is returned and downstream validation/batch
    /// stats report the miss). Returns the dead-end cells in row-major
    /// grid-scan order.
    /// </summary>
    /// <remarks>
    /// Signature / deviation notes (T2.2 card + orchestrator clarifications
    /// and follow-up):
    /// <list type="bullet">
    /// <item>The card's params lacked the path order and the exit point; the
    /// resolved signature takes <paramref name="pathOrder"/> (walk order,
    /// entrance first) and <paramref name="exit"/>.</item>
    /// <item><paramref name="visited"/> is MUTABLE (the card's "shared
    /// visited set"): the caller initializes it with
    /// <c>new HashSet&lt;Point&gt;(pathOrder)</c>; every branch /
    /// force-spawn cell is added here.</item>
    /// <item>Cadence: index 0 (the entrance) is skipped — branches start from
    /// index 1. The threshold is drawn once up front as
    /// <c>rng.NextInt(4, 9)</c>; on each hit the threshold is redrawn first,
    /// then the <see cref="BranchChance"/> roll decides the spawn
    /// (deterministic draw order: redraw → chance roll).</item>
    /// <item>Dead ends are walkable cells with exactly one walkable
    /// orthogonal neighbor, excluding entrance and exit. The scan also
    /// requires the cell itself to be walkable — implied by the card's own
    /// test requirement "every dead end is Floor/walkable"; a pure
    /// neighbor-degree scan would count wall cells hugging exactly one
    /// carved cell.</item>
    /// <item>A branch's final cell is intended to be a dead end, but
    /// adjacency to the main corridor or other branches can raise its
    /// degree — fine: the dead-end list is defined by the actual degree at
    /// call time, not by branch endings.</item>
    /// <item>Force-spawn root filter: roots are Floor cells with ≥ 1
    /// in-bounds unvisited (not-in-visited-set) neighbor — row-major
    /// enumeration, entrance/exit excluded, and ONE uniform
    /// <see cref="SeededRng.Pick{T}(IReadOnlyList{T})"/> draw per attempt
    /// (then the walk's own draws).</item>
    /// <item>Churn protection (ALL branch walks, natural AND force-spawn):
    /// each walk filters its candidate steps against a snapshot of the dead
    /// ends existing at its start — a branch never steps onto a cell
    /// adjacent to an existing dead end, so existing dead ends keep degree 1
    /// and the top-up's dead-end count is monotone non-decreasing.
    /// Protection preserves EXISTING dead ends only: a walk's own cells can
    /// still become dead ends (their endings). The snapshot is taken once
    /// per walk start — provably equivalent to recomputing per step while
    /// excluding the walk's own cells (painting only raises degrees, and
    /// protection keeps existing dead ends untouched); the snapshot is the
    /// simpler exact form.</item>
    /// <item>Cap policy: an attempt whose walk has no viable step paints
    /// nothing — a free retry with no cap cost (empty spawns); only counted
    /// attempts go against <see cref="MaxForceSpawns"/>. Consecutive empty
    /// spawns are bounded by MaxConsecutiveFreeRetries (the dense-map
    /// termination guard).</item>
    /// <item>Pocket-stub pass (v3): when the force-spawn loop ended below
    /// MinDeadEnds (cap / no-roots / streak), a deterministic row-major scan
    /// paints 1-cell stubs into wall pockets — a Wall cell whose ONLY
    /// walkable neighbor is not an existing dead end. Each paint creates
    /// exactly one degree-1 cell and can never destroy one (the stub is a
    /// protected dead end immediately; every neighbor of it counts it in its
    /// own walkable set, so it is either the stub's sole neighbor — excluded
    /// — or has ≥ 2 walkable neighbors — never a candidate). The pass
    /// consumes ZERO rng draws (the stream is bit-identical), rescans after
    /// every paint, stops at the bound or when no candidate remains, and
    /// adds each stub to <paramref name="visited"/> (the carved-set
    /// invariant).</item>
    /// </list>
    /// </remarks>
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
        // is skipped). On each cadence hit: redraw the threshold first, then
        // roll the spawn chance (the deterministic draw order). Each walk
        // protects the dead ends existing at its start (churn protection).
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

        // Dead-end list by the actual degree at call time.
        List<Point> deadEnds = CollectDeadEnds(grid, entrance, exit);

        // Force-spawn top-up: while below MinDeadEnds, spawn extra branches
        // from seeded random Floor cells. Roots must have ≥ 1 in-bounds
        // unvisited neighbor (row-major enumeration, one uniform draw per
        // attempt); every attempt protects the dead ends existing at its
        // start, so the count is monotone non-decreasing through this phase.
        // Only attempts painting ≥ 1 cell count against the cap; after
        // MaxForceSpawns the loop ends and the pocket-stub pass below tries
        // to reach the bound deterministically. Consecutive empty spawns are
        // additionally capped by MaxConsecutiveFreeRetries: when the churn
        // protection swallows every root's viable steps (a dense map can
        // reach this state) the streak ends the loop — the same outcome as
        // the no-roots guard.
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

        // Pocket-stub pass (v3): when the force-spawn loop ended below
        // MinDeadEnds, paint 1-cell stubs into wall pockets — deterministic,
        // ZERO rng draws (the stream is bit-identical for every state the
        // loop reaches the bound with). Row-major scan, full rescan after
        // each paint, stop at the bound or when no candidate remains (then
        // the current list is returned — the same outcome as the loop
        // guards).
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

    /// <summary>
    /// Places features at the carved dead ends (spec Appendix A.1 step 3):
    /// per dead end, ONE roll draw <c>rng.NextInt(0,
    /// <see cref="FeatureRollMax"/>)</c> maps onto the weighted table
    /// (monster spawn 40% · chest 25% · locked door 15% · teleport 10% ·
    /// decor 10%), then the category-specific draw(s) in this order:
    /// monster → one <see cref="SeededRng.Pick{T}(IReadOnlyList{T})"/> over
    /// the band's parties; chest → one pick over the merged chest pool
    /// (<see cref="ThemeDef.ItemPool"/> ++ the band's
    /// <see cref="ThemeDef.GearPools"/> ladder — M14 D14-5);
    /// door/teleport/decor → none. Every
    /// dead-end cell is painted its category tile
    /// (<see cref="TileCode.MonsterSpawn"/>, <see cref="TileCode.Chest"/>,
    /// <see cref="TileCode.LockedDoor"/>, <see cref="TileCode.Teleport"/>,
    /// <see cref="TileCode.Decor"/>); dead-end cells are already Floor and
    /// stay walkable under the feature tiles, no other cell is touched, and
    /// no visited set is read or mutated.
    /// </summary>
    /// <remarks>
    /// POC / deviation notes:
    /// <list type="bullet">
    /// <item>Band selection is POC-simple (spec §12.3 filters parties by
    /// level band; POC 1 uses <c>Math.Clamp(dungeonLevel / 10, 0, 2)</c>):
    /// the monster party comes from the theme band whose
    /// <see cref="ThemeBand.LevelBandIndex"/> equals that index —
    /// <see cref="ResolveBand"/> throws
    /// <see cref="InvalidOperationException"/> when the theme lacks it
    /// (the v1 themes always have bands 0..2).</item>
    /// <item>Doors and teleports are conveyed by tile codes alone (§12.7) —
    /// they produce no <see cref="FeatureEntry"/>. The returned list
    /// follows the given dead-end order, with gaps for door/teleport dead
    /// ends (the caller recovers those from the tiles).</item>
    /// <item>Quest-bound features are placed later by the QuestBinder
    /// (§12.6), overriding or adding to these — out of T2.3's scope.</item>
    /// </list>
    /// </remarks>
    public static IReadOnlyList<FeatureEntry> PlaceDeadEndFeatures(
        Grid grid, IReadOnlyList<Point> deadEnds, SeededRng rng, ThemeDef theme, int dungeonLevel)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(deadEnds);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(theme);

        // POC-simple band mapping: level/10 clamped to the 3 theme bands.
        int bandIndex = Math.Clamp(dungeonLevel / 10, 0, 2);

        // M14 D14-5: the chest pool is the theme ItemPool ++ the band's gear
        // ladder — STILL ONE rng.Pick per chest, so the draw ORDER is
        // unchanged (the determinism contract holds; only the picked values
        // widen to include equipment).
        IReadOnlyList<string> chestPool = [.. theme.ItemPool, .. ResolveGearPool(theme, bandIndex)];

        var features = new List<FeatureEntry>();
        foreach (Point deadEnd in deadEnds)
        {
            int roll = rng.NextInt(0, FeatureRollMax);
            if (roll < MonsterRollUpperExclusive)
            {
                // Monster spawn (40%): one extra draw — the band's party pick.
                ThemeBand band = ResolveBand(theme, bandIndex);
                PartyDef party = rng.Pick(band.Parties);
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.MonsterSpawn);
                features.Add(new FeatureEntry(
                    "monster_party", deadEnd.X, deadEnd.Y,
                    Level: dungeonLevel, PartyId: party.Id, ItemId: null));
            }
            else if (roll < ChestRollUpperExclusive)
            {
                // Chest (25%): one extra draw — the merged chest-pool pick
                // (ItemPool ++ band gear ladder, M14 D14-5).
                string item = rng.Pick(chestPool);
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.Chest);
                features.Add(new FeatureEntry(
                    "chest", deadEnd.X, deadEnd.Y,
                    Level: null, PartyId: null, ItemId: item));
            }
            else if (roll < DoorRollUpperExclusive)
            {
                // Locked door (15%): tile only — no feature entry (§12.7).
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.LockedDoor);
            }
            else if (roll < TeleportRollUpperExclusive)
            {
                // Teleport (10%): tile only — no feature entry (§12.7).
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.Teleport);
            }
            else
            {
                // Decor (10%): tile + entry; no random data beyond the roll.
                grid.Set(deadEnd.X, deadEnd.Y, TileCode.Decor);
                features.Add(new FeatureEntry(
                    "decor", deadEnd.X, deadEnd.Y,
                    Level: null, PartyId: null, ItemId: null));
            }
        }

        return features;
    }

    /// <summary>
    /// The theme band whose <see cref="ThemeBand.LevelBandIndex"/> equals
    /// <paramref name="bandIndex"/> — the POC-simple band mapping of
    /// <see cref="PlaceDeadEndFeatures"/>. Throws
    /// <see cref="InvalidOperationException"/> when the theme lacks that
    /// band index (the v1 themes always have bands 0..2).
    /// </summary>
    internal static ThemeBand ResolveBand(ThemeDef theme, int bandIndex) =>
        theme.Bands.FirstOrDefault(b => b.LevelBandIndex == bandIndex)
            ?? throw new InvalidOperationException(
                $"Theme '{theme.Id}' has no band with LevelBandIndex {bandIndex}.");

    /// <summary>
    /// The gear ladder for <paramref name="bandIndex"/> — the chest draw's
    /// equipment half (M14 D14-5), merged with <see cref="ThemeDef.ItemPool"/>
    /// by <see cref="PlaceDeadEndFeatures"/>. Throws
    /// <see cref="InvalidOperationException"/> when the theme lacks the
    /// band's gear pool (the v1 themes always hold exactly 3 lists).
    /// </summary>
    internal static IReadOnlyList<string> ResolveGearPool(ThemeDef theme, int bandIndex)
    {
        if (bandIndex < 0 || bandIndex >= theme.GearPools.Count)
        {
            throw new InvalidOperationException(
                $"Theme '{theme.Id}' has no gear pool for band {bandIndex}.");
        }

        return theme.GearPools[bandIndex];
    }

    /// <summary>
    /// Carves 3×3 rooms along the main path (spec Appendix A.1 step 4: "at
    /// intervals the walk clears a 3×3 room (set-piece battles, boss
    /// arenas)"): at seeded 10–16 path-step intervals, a room clears a 3×3
    /// block centered on the current path cell. Spawning is UNCONDITIONAL
    /// every N steps — no probability roll (unlike <see cref="CarveBranches"/>'s
    /// cadence).
    /// </summary>
    /// <remarks>
    /// T2.4 card + orchestrator clarification notes:
    /// <list type="bullet">
    /// <item>Return value (documented deviation from the card's <c>void</c>):
    /// the card also says "record room centers (for stats/debug)" — the
    /// method returns the room centers in carve order so the T2.5 stats and
    /// the tests can read them.</item>
    /// <item>Cadence (deterministic draw order): <c>stepsSinceRoom</c> starts
    /// at 0 and the threshold is drawn ONCE before the loop
    /// (<c>rng.NextInt(<see cref="RoomIntervalMinSteps"/>,
    /// <see cref="RoomIntervalMaxSteps"/> + 1)</c> — 10..16 inclusive).
    /// Every path index increments the counter, index 0 (the entrance)
    /// included — a room centered on the entrance cell is allowed (T2.5
    /// paints <c>E</c> there later). On each hit the counter resets, the
    /// room is carved, and the threshold is redrawn AFTER carving.</item>
    /// <item>Carve: the 3×3 block around the center is clipped at the grid
    /// borders; a block cell becomes <see cref="TileCode.Floor"/> only when
    /// its current tile is <see cref="TileCode.Wall"/> — feature tiles
    /// (M/C/D/T/*), existing Floor cells and anything else are never touched
    /// (E/X/stairs do not exist yet at this point — T2.5 paints them). No
    /// visited set is read or mutated: room cells become Floor but are NOT
    /// added to any visited set (tile-based later stages handle them).</item>
    /// <item>No dead-end churn protection (faithful to the card's verify —
    /// "every room center's 3×3 block contains no Wall" post-carve): a room
    /// can raise the degree of an adjacent degree-1 cell and destroy a dead
    /// end. The churn is measured by the tests, not prevented here; the
    /// acceptance policy is T5.4's call.</item>
    /// </list>
    /// </remarks>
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

    /// <summary>
    /// Paints theme-declared impassable floor hazards (water, sewage, pits,
    /// lava, mire, void) into room pockets. Only plain
    /// <see cref="TileCode.Floor"/> cells that are not
    /// on <paramref name="pathCells"/> and not <paramref name="entrance"/>
    /// are candidates: the main path, stairs, features, exit and entrance
    /// are never overwritten. A candidate is painted only when every
    /// remaining walkable cell stays reachable from the entrance (the
    /// floor's connectivity invariant is preserved by construction) — an
    /// unsafe paint is reverted. Per room center, in order: one
    /// <see cref="SeededRng.Chance(double)"/> roll; on a pass one pick from
    /// <paramref name="hazards"/>; then the room block is scanned in
    /// row-major order for the first safe candidate. If no roll passed but a
    /// safe room candidate exists, one deterministic fallback cell is
    /// painted (zero additional draws) so hazard-bearing themes always show
    /// at least one hazard when the room geometry allows it.
    /// </summary>
    /// <returns>The number of hazard cells painted.</returns>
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

    /// <summary>The clipped 3×3 room block cells around <paramref name="center"/>, row-major.</summary>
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

    /// <summary>
    /// A hazard candidate is a plain Floor cell off the main path, not the
    /// entrance, and with at least two walkable orthogonal neighbors (never
    /// an existing dead end — hazards must not erase dead-end features).
    /// </summary>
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

    /// <summary>
    /// Paints <paramref name="hazard"/> at <paramref name="cell"/> only when
    /// every other walkable cell on the grid stays reachable from
    /// <paramref name="entrance"/> (4-neighbor BFS over
    /// <see cref="Grid.IsWalkable"/>). Reverts and returns false otherwise.
    /// </summary>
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

    /// <summary>
    /// Clears the 3×3 block centered on <paramref name="center"/> (clipped
    /// at the grid borders): every <see cref="TileCode.Wall"/> cell in the
    /// block becomes <see cref="TileCode.Floor"/>; every other tile (Floor,
    /// feature tiles, …) is left untouched. The visited set is never read
    /// or mutated here — see <see cref="CarveRooms"/>.
    /// </summary>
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

    /// <summary>
    /// Post-room dead-end top-up: repairs the §21.1 acceptance bound
    /// (≥ <see cref="MinDeadEnds"/> dead ends per floor) after
    /// <see cref="CarveRooms"/> churned dead ends away. Rooms destroy dead
    /// ends by design (a 3×3 block adjacent to a degree-1 cell raises its
    /// degree); this phase runs AFTER CarveRooms in floor assembly (T2.5)
    /// and re-spawns branches until the degree-1 count reaches
    /// <paramref name="minimum"/> — or accepts what it has after
    /// <see cref="MaxForceSpawns"/> counted attempts, no qualifying roots,
    /// or a <see cref="MaxConsecutiveFreeRetries"/> streak of empty spawns,
    /// with the deterministic pocket-stub pass as the final no-draws repair
    /// attempt (the plan's guard: the generator never throws here;
    /// downstream validation fails loudly).
    /// </summary>
    /// <remarks>
    /// Post-room top-up rules (orchestrator follow-up card to T2.4):
    /// <list type="bullet">
    /// <item>Scan: dead ends = degree-1 walkable cells excluding entrance
    /// and exit (<see cref="CollectDeadEnds"/>). Count ≥ minimum → return
    /// the list unchanged with ZERO rng draws.</item>
    /// <item>Root pick: Floor cells with (a) ≥ 1 in-bounds Wall neighbor,
    /// (b) degree ≥ 2 — NEVER spawn from an existing dead-end cell, its
    /// degree would rise and destroy it — (c) not entrance/exit; row-major
    /// enumeration, ONE <see cref="SeededRng.Pick{T}(IReadOnlyList{T})"/>
    /// draw per attempt. No qualifying roots → break and return what we
    /// have (guard).</item>
    /// <item>Walk: length <c>rng.NextInt(<see cref="MinBranchSteps"/>,
    /// <see cref="MaxBranchSteps"/> + 1)</c> (3–10); step candidates =
    /// in-bounds WALL cells only (post-room invariant: Wall == uncarved;
    /// room cells are Floor and must stay pristine) MINUS cells
    /// orthogonally adjacent to any existing dead end (churn protection —
    /// the degree-1 snapshot is taken at each walk's start and stays valid
    /// within the walk: the walk never steps adjacent to a dead end and
    /// painting never lowers degrees); seeded uniform pick among
    /// candidates; empty candidates → the walk ends early there. Only Wall
    /// cells are ever painted — room cells, features, entrance and exit
    /// (all non-Wall) are untouched.</item>
    /// <item>Accounting: a walk painting 0 cells does NOT count against
    /// <see cref="MaxForceSpawns"/> (same policy as the T2.2 force-spawns —
    /// the root filter makes this rare); consecutive 0-painted walks are
    /// capped by <see cref="MaxConsecutiveFreeRetries"/> — at the bound
    /// every root's Wall steps are churn-protected (the walk cannot fix the
    /// count from this state), the loop breaks and the pocket-stub pass
    /// takes over (the same outcome chain as the no-roots guard); after
    /// each COUNTED attempt the dead-end list is re-scanned (fresh degree-1
    /// cells may appear at walk endings; existing ones are preserved by
    /// the protection).</item>
    /// <item>Pocket-stub pass (v3 — same policy as CarveBranches'): when the
    /// loop ended below the minimum, a deterministic row-major scan paints
    /// 1-cell stubs into Wall pockets (a Wall cell whose ONLY walkable
    /// neighbor is not an existing dead end); each paint creates one
    /// degree-1 cell, never destroys one, and stops at the minimum or when
    /// no candidate remains.</item>
    /// <item>Determinism — draw order per attempt: the root pick (one
    /// draw), the walk length (one draw), then the per-step picks (until
    /// the walk ends). Free (0-painted) attempts consume the root + length
    /// draws but no cap cost. The pocket-stub pass consumes ZERO draws.</item>
    /// </list>
    /// </remarks>
    public static IReadOnlyList<Point> EnsureMinimumDeadEnds(
        Grid grid, SeededRng rng, Point entrance, Point exit, int minimum)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);

        // Scan: the degree-1 list at call time (row-major order).
        List<Point> deadEnds = CollectDeadEnds(grid, entrance, exit);
        if (deadEnds.Count >= minimum)
        {
            return deadEnds; // already sufficient — no rng draws, no mutation
        }

        int countedAttempts = 0;
        int freeStreak = 0; // consecutive 0-painted attempts — reset by every counted attempt
        while (deadEnds.Count < minimum && countedAttempts < MaxForceSpawns)
        {
            // Qualifying roots (row-major): Floor cells with ≥ 1 in-bounds
            // Wall neighbor and degree ≥ 2 (never an existing dead end),
            // entrance/exit excluded.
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

        // Pocket-stub pass (v3 — same policy as CarveBranches'): when the
        // top-up loop ended below the minimum, paint 1-cell stubs into Wall
        // pockets (Wall == uncarved post-room; room cells and feature tiles
        // stay pristine). Deterministic, ZERO rng draws; row-major scan,
        // full rescan after each paint, stop at the minimum or when no
        // candidate remains (then the current list is returned — the same
        // outcome as the loop guards).
        while (deadEnds.Count < minimum)
        {
            Point? stub = FindPocketStub(grid, deadEnds);
            if (stub is null) { break; }

            grid.Set(stub.Value.X, stub.Value.Y, TileCode.Floor);
            deadEnds = CollectDeadEnds(grid, entrance, exit);
        }

        return deadEnds;
    }

    /// <summary>
    /// Walks one post-room top-up branch from <paramref name="root"/>:
    /// length <c>rng.NextInt(<see cref="MinBranchSteps"/>,
    /// <see cref="MaxBranchSteps"/> + 1)</c> steps, each step a seeded
    /// uniform pick among the current cell's in-bounds WALL neighbors
    /// (post-room invariant: Wall == uncarved) MINUS cells adjacent to
    /// <paramref name="protectedDeadEnds"/> (churn protection — the
    /// walk-start degree-1 snapshot; it stays valid within the walk because
    /// the walk never steps adjacent to a dead end and painting never
    /// lowers degrees). Every stepped cell is painted
    /// <see cref="TileCode.Floor"/>; the walk ends early when no viable
    /// candidate remains. Returns the number of painted cells (0 → the
    /// caller's free-retry accounting). The root itself is never stepped on
    /// nor painted, and its degree ≥ 2 (root filter) keeps it from becoming
    /// a dead end.
    /// </summary>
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
                break; // no viable step — the walk ends here
            }

            Point next = rng.Pick(candidates);
            grid.Set(next.X, next.Y, TileCode.Floor);
            painted++;
            current = next;
        }
        return painted;
    }

    /// <summary>
    /// The pocket-stub scan (v3 — deterministic, NO rng draws): the first
    /// row-major Wall cell whose only walkable orthogonal neighbor is not an
    /// existing dead end. Painting it creates exactly one degree-1 cell (the
    /// cell itself) and can never destroy an existing one: the painted stub
    /// is a dead end immediately (protected from the next scan), and every
    /// orthogonal neighbor of it counts it in its own walkable set — so such
    /// a neighbor either has the stub as its sole walkable neighbor (excluded
    /// by the <paramref name="deadEnds"/> filter) or already has ≥ 2
    /// walkable neighbors (never a candidate). Entrance/exit cells are Floor
    /// (never Wall), so they are skipped automatically; a stub whose sole
    /// neighbor is an entrance/exit cell is allowed (the degree-1 rule only
    /// excludes the entrance/exit cells themselves). Returns null when no
    /// candidate remains (the floor's dead ends are unfixable by stubs).
    /// </summary>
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

    /// <summary>
    /// The capped join pass (loops — docs/research/tunneler-algorithms.md
    /// §7.1 phase 5, Ge's comment-834 recipe: "A map with few or no loops in
    /// its layout will require lots of backtracking, and backtracking is not
    /// fun!"): opens up to <see cref="MaxJoins"/> extra links between the
    /// floor's tips (the degree-1 dead-end cells, row-major order) and
    /// nearby walkable cells, so the floor is a near-tree with a few
    /// shortcuts instead of a pure tree. Per tip, in row-major order:
    /// ONE <see cref="SeededRng.Chance(double)"/> roll (consumed even when
    /// the roll fails — documented draw order); on a pass, the link target
    /// is the nearest eligible walkable cell within the Chebyshev look-ahead
    /// band [<see cref="JoinLookaheadMin"/>, <see cref="JoinLookaheadMax"/>]
    /// (<see cref="PickJoinTarget"/> — no rng draw); the link is the
    /// fixed-order L-path (horizontal leg first) between tip and target,
    /// exclusive of both endpoints — every L-path cell must be
    /// <see cref="TileCode.Wall"/> (Tyrant's solid-earth check) or the join
    /// is skipped (no retry, no re-roll — the draw sequence stays stable).
    /// Painted link cells become <see cref="TileCode.Floor"/>; a join raises
    /// the tip's degree to 2 (it stops being a dead end) and can raise the
    /// degree of cells adjacent to the link, so the caller re-checks the
    /// <see cref="MinDeadEnds"/> bound afterwards and repairs with
    /// <see cref="EnsureMinimumDeadEnds"/> when the pass churned the count
    /// below it. Reachability is preserved by construction: a join only
    /// connects two already-reachable regions through solid rock.
    /// </summary>
    /// <returns>The number of links actually opened (0..<see cref="MaxJoins"/>).</returns>
    public static int CarveJoins(Grid grid, SeededRng rng, Point entrance, Point exit)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(rng);

        // Tips: the current dead ends (row-major order — CollectDeadEnds).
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

            // else: the L-path hit a non-wall cell — skipped, no retry.
        }

        return loops;
    }

    /// <summary>
    /// The join link target for <paramref name="tip"/>: the walkable cell
    /// (anything but <see cref="TileCode.Wall"/>, excluding
    /// <paramref name="entrance"/>, <paramref name="exit"/> and the tip
    /// itself) whose Chebyshev distance from the tip lies in
    /// [<see cref="JoinLookaheadMin"/>, <see cref="JoinLookaheadMax"/>] and
    /// that is NOT orthogonally adjacent to the tip (an adjacent cell is
    /// already connected — no loop needed; the band's ≥ 2 lower bound also
    /// guarantees it); nearest by Manhattan distance, ties → row-major
    /// enumeration order (strict &lt; keeps the earlier cell). No rng draw —
    /// deterministic target selection. Null when no eligible target exists.
    /// </summary>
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

    /// <summary>
    /// Carves the join link between <paramref name="tip"/> and
    /// <paramref name="target"/>: the fixed-order L-path (horizontal leg
    /// first — from the tip to the target's column at the tip's row, then
    /// the vertical leg to the target), exclusive of both endpoints.
    /// Degenerate cases: same column → the vertical leg only (the corner is
    /// the tip itself); same row → the horizontal leg only (the corner is the
    /// target itself). Every L-path cell must be <see cref="TileCode.Wall"/>
    /// (Tyrant's solid-earth check — any floor or feature tile rejects the
    /// join; the cells are axis-aligned between two in-bounds endpoints, so
    /// they are in bounds by construction). On success every L-path cell is
    /// painted <see cref="TileCode.Floor"/> and the method returns true; on
    /// rejection nothing is touched. The visited set is never read or
    /// mutated (the pass runs after all carving — Wall == uncarved).
    /// </summary>
    internal static bool TryCarveJoinPath(Grid grid, Point tip, Point target)
    {
        bool sameColumn = target.X == tip.X;
        bool sameRow = target.Y == tip.Y;

        var link = new List<Point>();

        // Horizontal leg: (x, tip.Y) strictly between the columns — plus the
        // corner (target.X, tip.Y) in the general case (it belongs to neither
        // endpoint: same column → the corner IS the tip; same row → the
        // corner IS the target).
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

        // Vertical leg: (target.X, y) strictly between the rows (same row →
        // none; same column → the whole leg between tip and target).
        if (!sameRow)
        {
            int yStep = Math.Sign(target.Y - tip.Y);
            for (int y = tip.Y + yStep; y != target.Y; y += yStep)
            {
                link.Add(new Point(target.X, y));
            }
        }

        // Solid-earth check: every link cell must be rock.
        foreach (Point cell in link)
        {
            if (grid.Get(cell.X, cell.Y) != TileCode.Wall)
            {
                return false;
            }
        }

        // All rock — paint the link.
        foreach (Point cell in link)
        {
            grid.Set(cell.X, cell.Y, TileCode.Floor);
        }

        return true;
    }

    /// <summary>
    /// Walks one branch from <paramref name="root"/> (spec §12.2 step 2): a
    /// run-based side hall (v3 corridor walk) of up to
    /// <c>rng.NextInt(<see cref="MinBranchSteps"/>, <see cref="MaxBranchSteps"/> + 1)</c>
    /// total steps (3–10) — a straight run with at most ONE stylistic 90°
    /// bend (the <see cref="BranchBendChance"/> roll, spent at most once per
    /// branch) plus forced turns when a step is blocked. Every step's target
    /// must be in-bounds, not-yet-visited, and not adjacent to any cell in
    /// <paramref name="protectedDeadEnds"/> (churn protection — a step there
    /// would raise an existing dead end's degree and destroy it; see
    /// <see cref="CarveBranches"/>). Every stepped cell is painted
    /// <see cref="TileCode.Floor"/> and added to the shared
    /// <paramref name="visited"/> set; the walk ends early when no viable
    /// candidate remains (fully stuck or fully protected) — its last cell is
    /// a dead-end candidate. The root itself is never stepped on nor counted
    /// as a branch cell — and because the root (and every carved cell) is
    /// already visited, a branch can never step back into the path or reverse
    /// onto itself.
    /// </summary>
    /// <remarks>
    /// Draw order (deterministic): the total step budget first (one
    /// <see cref="SeededRng.NextInt(int, int)"/> draw — unchanged from the
    /// pre-corridor-walk version), then the initial direction (one pick over
    /// the root's viable branches — <see cref="PickBranchDirection"/>), then
    /// per step: the bend roll (until spent), the bend's direction pick (when
    /// the roll passes and a perpendicular candidate exists), and a blocked
    /// turn's direction pick (when needed — forced turns are wall reactions,
    /// they do not consume the bend roll).
    /// </remarks>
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

                // At most one stylistic bend per branch: the roll is spent
                // whether or not it finds a perpendicular candidate.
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
                // Blocked: a forced turn when a perpendicular candidate
                // exists, otherwise the branch ends here.
                Dir? turned = PickBranchTurn(grid, rng, visited, protectedDeadEnds, current, dir.Value);
                if (turned is null)
                {
                    break; // no viable step — the branch ends here
                }

                dir = turned;
            }
        }
    }

    /// <summary>
    /// The initial branch direction: a seeded uniform pick over the root's
    /// viable branch steps (in-bounds, unvisited, not adjacent to a
    /// protected dead end), N/E/S/W order; null when none exists.
    /// </summary>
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

    /// <summary>
    /// A 90° turn candidate for a branch walk: a seeded uniform pick over
    /// the viable directions from <paramref name="from"/> other than
    /// <paramref name="dir"/> — any direction change on the orthogonal grid
    /// that is not the reverse is a 90° bend (reversals are impossible: the
    /// cell the walk came from is visited); null when none exists.
    /// </summary>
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

    /// <summary>
    /// True when stepping from <paramref name="from"/> in
    /// <paramref name="dir"/> lands in-bounds on a cell that is neither
    /// visited nor adjacent to a protected dead end — the branch walk's step
    /// criterion (the churn protection of <see cref="CarveBranches"/>).
    /// </summary>
    internal static bool IsViableBranchStep(
        Grid grid, IReadOnlySet<Point> visited, IReadOnlySet<Point> protectedDeadEnds, Point from, Dir dir)
    {
        Point target = Step(from, dir);
        if (!grid.InBounds(target.X, target.Y)) { return false; }
        if (visited.Contains(target)) { return false; }
        if (IsAdjacentToAny(target, protectedDeadEnds)) { return false; }
        return true;
    }

    /// <summary>
    /// The dead ends existing right now — <see cref="CollectDeadEnds"/>
    /// wrapped in a set — the churn-protection snapshot taken at each branch
    /// walk's start (see <see cref="CarveBranches"/>).
    /// </summary>
    internal static HashSet<Point> DeadEndSnapshot(Grid grid, Point entrance, Point exit) =>
        new(CollectDeadEnds(grid, entrance, exit));

    /// <summary>
    /// True when <paramref name="cell"/> has at least one in-bounds neighbor
    /// that is not in <paramref name="visited"/> — the force-spawn root
    /// filter's criterion. Walls count as unvisited (visited-set semantics,
    /// no tile reads beyond the root's own tile).
    /// </summary>
    internal static bool HasUnvisitedNeighbor(Grid grid, IReadOnlySet<Point> visited, Point cell)
    {
        foreach ((int x, int y) in grid.Neighbors4(cell.X, cell.Y))
        {
            if (!visited.Contains(new Point(x, y))) { return true; }
        }
        return false;
    }

    /// <summary>
    /// True when <paramref name="cell"/> is orthogonally adjacent to any
    /// cell in <paramref name="protectedDeadEnds"/> — the churn-protection
    /// filter (the protected set holds only in-bounds cells, so an
    /// out-of-bounds step target simply never matches).
    /// </summary>
    internal static bool IsAdjacentToAny(Point cell, IReadOnlySet<Point> protectedDeadEnds)
    {
        foreach (Dir dir in AllDirs)
        {
            if (protectedDeadEnds.Contains(Step(cell, dir))) { return true; }
        }
        return false;
    }

    /// <summary>
    /// Scans the whole grid for dead ends in row-major order: walkable cells
    /// with exactly one walkable orthogonal neighbor, excluding
    /// <paramref name="entrance"/> and <paramref name="exit"/>. The cell
    /// itself must be walkable (wall cells with a single walkable neighbor
    /// are not dead ends — see <see cref="CarveBranches"/>).
    /// </summary>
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

    /// <summary>
    /// Assembles one floor (spec Appendix A.1 step 5 + design decision D5):
    /// runs the full pipeline (main path → branches + dead ends →
    /// dead-end features → rooms → post-room dead-end top-up → join pass →
    /// conditional repair top-up), paints the special tiles
    /// (<c>E</c>/<c>X</c> at the fixed entrance/exit cells, <c>U</c>/<c>N</c>
    /// stairs on seeded random path cells), and returns the A.3
    /// <see cref="FloorFile"/> — tiles as ONE newline-joined string
    /// (<see cref="string.Join(string, string[])"/> over
    /// <see cref="Grid.ToRowStrings"/>) plus the feature list in its original
    /// order.
    /// </summary>
    /// <remarks>
    /// RNG streams + draw order (the determinism contract — identical
    /// arguments always produce an identical <see cref="FloorFile"/>):
    /// <list type="bullet">
    /// <item><c>mainRng = new SeededRng(floorSeed)</c> drives carve →
    /// branches → rooms → top-up → joins → (conditional repair top-up) as ONE
    /// continued stream, in that phase order (v3).</item>
    /// <item>The join pass (<see cref="CarveJoins"/>) consumes ONE
    /// <see cref="SeededRng.Chance(double)"/> roll per tip in row-major order
    /// (the roll is consumed even when it fails), stops rolling once
    /// <see cref="MaxJoins"/> links are open; the link target pick
    /// (<see cref="PickJoinTarget"/>) and the L-path check
    /// (<see cref="TryCarveJoinPath"/>) draw nothing. A join raises the tip's
    /// degree, so the <see cref="MinDeadEnds"/> bound is re-checked after the
    /// pass; the repair <see cref="EnsureMinimumDeadEnds"/> call (same stream,
    /// its own documented draw order) runs ONLY when the pass churned the
    /// count below the bound — zero draws when it does not trigger.</item>
    /// <item><paramref name="featureRng"/> is used ONLY by
    /// <see cref="PlaceDeadEndFeatures"/>.</item>
    /// <item>Stair draws happen AFTER all carving is done: the candidate list
    /// is built first, then ONE <see cref="SeededRng.NextInt(int, int)"/>
    /// index draw per required stair — up-stairs first, then down-stairs —
    /// each followed by removal of the drawn cell from the candidates
    /// (guarantees distinctness).</item>
    /// </list>
    /// Stair rules (0-based floor index, matching <see cref="FloorFile.Index"/>
    /// and A.3's <c>"index": 0</c>; spec A.1 step 5: "down-stairs on floors
    /// &lt; N, up-stairs on floors &gt; 1, entrance on floor 1"):
    /// <list type="bullet">
    /// <item>index 0: <c>E</c> at the entrance point; <c>N</c> iff
    /// <c>floorCount &gt; 1</c>; never <c>U</c>.</item>
    /// <item>0 &lt; index &lt; floorCount−1: exactly one <c>U</c> and one
    /// <c>N</c>.</item>
    /// <item>index == floorCount−1: <c>U</c>; never <c>N</c>.</item>
    /// <item>Every floor: <c>X</c> at the exit point. floorCount == 1 →
    /// index 0 gets E + X only (no U, no N).</item>
    /// </list>
    /// <c>E</c>/<c>X</c> sit at FIXED positions (the entrance / exit —
    /// <c>PathOrder[0]</c> / the carved exit); <c>U</c>/<c>N</c> sit on
    /// seeded random PATH cells: candidates = <c>pathOrder</c> minus
    /// entrance, exit and any cell carrying a feature tile (M/C/D/T/* — a
    /// safety check; features live on branch cells so it should never
    /// trigger). Painting order: E/X first, then stairs (the cells are
    /// disjoint, so the order affects nothing but the draw order).
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="floorCount"/> &lt; 1,
    /// <paramref name="floorIndex"/> ∉ [0, floorCount−1], or
    /// <paramref name="width"/> / <paramref name="height"/> &lt; 1.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="theme"/> or
    /// <paramref name="featureRng"/> is null.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a stair is required but the candidate path cells ran out
    /// (the path holds ≥ <see cref="MinPathCells"/> cells vs ≤ 2 stairs —
    /// practically impossible; only a degenerate tiny grid can trigger it).
    /// </exception>
    public static FloorFile GenerateFloor(
        int floorIndex, int floorCount, int width, int height,
        long floorSeed, ThemeDef theme, int dungeonLevel, SeededRng featureRng)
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

        // T2.1 — the main path (entrance first, exit on the path).
        var (entrance, exit, pathOrder) = CarveMainPathWithOrder(grid, mainRng);

        // T2.2 — branches + dead ends (the shared visited set starts as the path).
        var visited = new HashSet<Point>(pathOrder);
        IReadOnlyList<Point> deadEnds = CarveBranches(grid, mainRng, pathOrder, exit, visited);

        // T2.3 — dead-end features (the ONLY consumer of featureRng).
        IReadOnlyList<FeatureEntry> features =
            PlaceDeadEndFeatures(grid, deadEnds, featureRng, theme, dungeonLevel);

        // T2.4 — rooms, then the post-room dead-end top-up (same stream).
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

        // Special-tile painting (D5): E/X at the FIXED entrance/exit cells
        // first, then the seeded-random stairs (U draw first, then N).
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

        // A.3 shape: ONE newline-joined string of row strings. Multi-tileset
        // themes add the optional tileset_cells grid from a derived RNG stream
        // (single-tileset themes leave it null — legacy-compatible maps).
        string tiles = string.Join("\n", grid.ToRowStrings());
        string? tilesetCells = DungeonTilesets.AssignCells(theme, grid, floorSeed);
        return new FloorFile(floorIndex, width, height, tiles, features, tilesetCells);
    }

    /// <summary>
    /// Draws one stair cell from <paramref name="candidates"/> (ONE
    /// <see cref="SeededRng.NextInt(int, int)"/> index draw), paints
    /// <paramref name="tile"/> there and removes the drawn cell from the list
    /// — the draw-then-remove order keeps the stairs distinct (see
    /// <see cref="GenerateFloor"/>). Throws
    /// <see cref="InvalidOperationException"/> when the candidates ran out.
    /// </summary>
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

    /// <summary>
    /// Validates one assembled floor (spec Appendix A.1 step 6: "BFS from
    /// entrance must reach exit + every dead end"; design decision D11):
    /// parses <paramref name="floor"/>'s rows into a grid, BFS-searches the
    /// walkable cells from <paramref name="root"/> (D11: everything but
    /// <see cref="TileCode.Wall"/> — doors <c>+</c>/<c>D</c>, teleports,
    /// feature tiles and stairs are all walkable; a locked door is a runtime
    /// state, not a wall), 4-neighbors, in bounds, and asserts that every
    /// target is reached:
    /// <list type="bullet">
    /// <item>the <c>X</c> cell (tile scan; no <c>X</c> → false);</item>
    /// <item>every degree-1 dead-end cell — walkable cells with exactly one
    /// walkable 4-neighbor — excluding the root cell and any <c>E</c>/<c>X</c>
    /// cell (the T2.2 rule); a floor with no dead ends trivially satisfies
    /// this;</item>
    /// <item>every feature tile: the cell of each <see cref="FeatureEntry"/>
    /// in <paramref name="floor"/>'s features, PLUS a tile scan — every
    /// <c>M</c>/<c>C</c>/<c>D</c>/<c>T</c> cell on the grid must be reached
    /// (covers tile-only locked doors/teleports; <c>Q</c> does not exist yet
    /// in Phase 2).</item>
    /// </list>
    /// Returns false on any miss; true only when every target is reached.
    /// </summary>
    /// <remarks>
    /// Root contract (design decision D5): <paramref name="root"/> must be
    /// the entrance-rule tile — the <c>E</c> cell on floor 1 (index 0), the
    /// <c>U</c> cell on floors &gt; 1 (index &gt; 0; see
    /// <see cref="FindValidationRoot"/>) — so an out-of-bounds root, a root
    /// on a <see cref="TileCode.Wall"/> cell, or a root that is not the
    /// rule tile → false. In particular, when the floor's rule tile is
    /// MISSING, ValidateFloor returns false for ANY root (no cell can carry
    /// the rule tile); <see cref="GenerateFloorWithRetry"/> treats a missing
    /// root tile (<see cref="FindValidationRoot"/> → null) as a validation
    /// miss. Pure function of (floor, root): no RNG, no mutation.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Propagated from <see cref="Grid.FromRowStrings(string[])"/> when the
    /// Tiles string is malformed (ragged rows, unknown chars) — validation
    /// never swallows parse errors.
    /// </exception>
    public static bool ValidateFloor(FloorFile floor, Point root)
    {
        ArgumentNullException.ThrowIfNull(floor);

        // Parse the rows → grid (malformed input propagates FromRowStrings'
        // exception — documented).
        Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));

        // The root must be the entrance-rule tile for the floor's index
        // (D5): index 0 → 'E'; index > 0 → 'U'. Out of bounds, Wall, or any
        // other tile → false (a missing rule tile means no cell can be the
        // root).
        if (!grid.InBounds(root.X, root.Y))
        {
            return false;
        }
        TileCode ruleTile = floor.Index == 0 ? TileCode.Entrance : TileCode.StairsUp;
        if (grid.Get(root.X, root.Y) != ruleTile)
        {
            return false;
        }

        // BFS from the root over walkable cells (D11: everything but Wall),
        // 4-neighbors, in bounds.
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

        // (a) The exit cell: scan for 'X' — none → false; must be reached.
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

        // (b) Dead ends: every degree-1 walkable cell — excluding the root
        // and any E/X cell (the T2.2 rule) — must be reached.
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

        // (c1) Feature entries: every feature cell must be reached.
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

    /// <summary>
    /// The BFS validation root per the entrance rule (design decision D5):
    /// floor index 0 → the <c>E</c> cell; index &gt; 0 → the <c>U</c> cell
    /// (the first <c>U</c> found in row-major order — multiple <c>U</c> cells
    /// cannot happen per T2.5's painting rules, but the scan stays
    /// deterministic anyway). Returns null when the rule tile is MISSING —
    /// the caller (<see cref="GenerateFloorWithRetry"/>) treats a missing
    /// root tile as a validation miss.
    /// </summary>
    /// <remarks>
    /// Scans the raw Tiles chars (no grid parse — the helper runs on freshly
    /// assembled floors, whose rows are always well-formed).
    /// </remarks>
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

    /// <summary>
    /// <see cref="GenerateFloor"/> wrapped in the §12.2 step 6 validation
    /// retry: generate → coverage floor (<see cref="MeetsCoverageFloor"/>,
    /// checked FIRST — the cheap rejection of degenerate sparse floors) →
    /// <see cref="ValidateFloor"/> (root per <see cref="FindValidationRoot"/>'s
    /// entrance rule) → pass returns the floor; fail regenerates with a
    /// derived sub-seed, up to <see cref="MaxValidateRetries"/> retries
    /// (4 total attempts: the initial attempt + 3 retries), then throws
    /// <see cref="MapGenerationException"/>.
    /// </summary>
    /// <remarks>
    /// Seed derivation (deterministic — identical arguments always produce
    /// an identical floor; matches the T2.7 orchestrator convention):
    /// <list type="bullet">
    /// <item>attempt 0 → <paramref name="floorSeed"/> as-is; featureRng =
    /// <c>new SeededRng(SeededRng.Mix(floorSeed, 7777))</c> — exactly
    /// T2.5's assembly stream.</item>
    /// <item>retry attempt k (k = 1..<see cref="MaxValidateRetries"/>) →
    /// seed = <c>SeededRng.Mix(floorSeed, k)</c> (the WHOLE floor
    /// regenerates from the derived seed), featureRng =
    /// <c>new SeededRng(SeededRng.Mix(seed, 7777))</c>.</item>
    /// <item>Deviation from <see cref="GenerateFloor"/>'s signature: no
    /// <c>featureRng</c> parameter — the wrapper derives every attempt's
    /// stream itself (documented convention).</item>
    /// </list>
    /// A missing root tile counts as a validation miss (see
    /// <see cref="FindValidationRoot"/>). A floor below the coverage floor
    /// (<see cref="CoverageFloorPercent"/>) counts as a validation miss too
    /// (Cogmind's openness test — docs/research/tunneler-algorithms.md §4;
    /// the research report placed the check inside <see cref="ValidateFloor"/>,
    /// but this wrapper is where the retry budget lives and the suite's
    /// hand-built positive control sits exactly at the 4/20 boundary — the
    /// integer check here keeps <see cref="ValidateFloor"/>'s reachability
    /// contract pure). Given the T2.1–T2.5 carve guarantees the reachability
    /// retry path is structurally unreachable; the coverage gate is the
    /// active one on degenerate seeds.
    /// </remarks>
    /// <exception cref="MapGenerationException">
    /// Thrown when all 4 attempts fail validation.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Propagated from <see cref="GenerateFloor"/> (invalid floor index /
    /// count / dimensions) on the first attempt.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="theme"/> is null (checked up front).
    /// </exception>
    public static FloorFile GenerateFloorWithRetry(
        int floorIndex, int floorCount, int width, int height, long floorSeed, ThemeDef theme, int dungeonLevel)
    {
        ArgumentNullException.ThrowIfNull(theme);

        int totalAttempts = MaxValidateRetries + 1; // initial attempt + retries
        for (int attempt = 0; attempt < totalAttempts; attempt++)
        {
            long attemptSeed = attempt == 0 ? floorSeed : SeededRng.Mix(floorSeed, attempt);
            var featureRng = new SeededRng(SeededRng.Mix(attemptSeed, 7777));

            FloorFile floor = GenerateFloor(
                floorIndex, floorCount, width, height, attemptSeed, theme, dungeonLevel, featureRng);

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

    /// <summary>
    /// The coverage-floor check (Cogmind's openness test —
    /// docs/research/tunneler-algorithms.md §4/§7.5): the floor's walkable
    /// (non-<see cref="TileCode.Wall"/>) cell share must reach
    /// <see cref="CoverageFloorPercent"/> percent. Integer arithmetic —
    /// <c>walkable * 100 &lt; percent * width * height</c> is a miss (no
    /// float boundary: the suite's hand-built positive control sits exactly
    /// at 4/20). Counts every non-wall tile (features, stairs, <c>E</c>/<c>X</c>
    /// included — they sit on walkable cells). Pure function of the floor.
    /// </summary>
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

    /// <summary>
    /// The orchestrator (T2.7): assembles one full <see cref="DungeonFile"/>
    /// (spec Appendix A.3) from a <see cref="DungeonRequest"/> — resolves the
    /// theme, generates every floor through <see cref="GenerateFloorWithRetry"/>,
    /// and echoes the request's scalars into the file. Pure and deterministic
    /// (spec Appendix A.1 rule 6): the same request always produces the same
    /// file — identical per-floor Tiles strings and feature lists.
    /// </summary>
    /// <remarks>
    /// Seed derivation (the T2.7 convention — matches
    /// <see cref="GenerateFloorWithRetry"/>'s documented contract): per floor
    /// i = 0..Floors−1, <c>floorSeed = SeededRng.Mix(req.Seed, i + 1)</c>;
    /// the wrapper derives each attempt's featureRng itself
    /// (<c>new SeededRng(SeededRng.Mix(attemptSeed, 7777))</c>), so the
    /// plan's explicit featureRng construction is subsumed. The name default
    /// — <c>req.Name ?? new SeededRng(SeededRng.Mix(req.Seed, 0)).Pick(theme.NameFragments)</c>
    /// — draws from index 0, which is free (the floors consume i + 1).
    /// Assembly: status <c>"accessible"</c> (POC 1); flags empty (the
    /// QuestBinder — T3.3 — appends them later); floors carry Index
    /// 0..Floors−1.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Thrown when <c>Id</c> is empty, <c>Floors</c> ∉ [1, 4] (§12.1), or
    /// <c>Width</c> / <c>Height</c> &lt; 1.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// Propagated from <see cref="ThemeCatalog.ById"/> on an unknown theme
    /// id.
    /// </exception>
    /// <exception cref="MapGenerationException">
    /// Propagated from <see cref="GenerateFloorWithRetry"/> (all attempts
    /// fail validation — structurally unreachable given the carve
    /// guarantees).
    /// </exception>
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

        // Theme resolution — an unknown id propagates ThemeCatalog.ById's
        // KeyNotFoundException (documented failure mode).
        ThemeDef theme = ThemeCatalog.ById(req.ThemeId);

        // Name default: a seeded pick from the theme's fragments (Mix index
        // 0 — free; the floors derive theirs from i + 1).
        string name = req.Name ?? new SeededRng(SeededRng.Mix(req.Seed, 0)).Pick(theme.NameFragments);

        var floors = new List<FloorFile>(req.Floors);
        for (int i = 0; i < req.Floors; i++)
        {
            long floorSeed = SeededRng.Mix(req.Seed, i + 1);
            floors.Add(GenerateFloorWithRetry(i, req.Floors, req.Width, req.Height, floorSeed, theme, req.Level));
        }

        // A.3 assembly: status "accessible"; flags empty until the QuestBinder
        // (T3.3) appends them.
        return new DungeonFile(
            req.Id, name, req.ThemeId, req.Level, req.Seed, req.EncounterRate, req.CreatedDay,
            "accessible", floors, Array.Empty<FlagPlacement>());
    }
}