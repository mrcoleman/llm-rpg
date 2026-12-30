using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Tests;

// Suite for T2.1 (POC 2 phase 2): WalkTour — the pure planning half of the
// headless walk driver. On a generated 4-floor "crypt" dungeon (seed 5157 —
// the RunnerTests convention; 4 floors so every floor carries targets: floor
// 0 E+N, floors 1–2 U+N, floor 3 U): CollectTargets' completeness (every
// C/D/T/M/Q/N/X cell, every flag-placement cell, the U-rule negative case on
// the raw generation), its D3 order (floors ascending; within a floor the
// non-'N' targets sorted by (X, Y), then the 'N' cells sorted by (X, Y)),
// its structural dedup (a bound quest's placement cell appears exactly once
// even though its tile is already a target), and its determinism (two calls
// → identical lists). FindPath: a reachable pair (floor 0's 'E' → its 'N'
// cell — stairs sit on main-path cells, so the entrance reaches it through
// Floor cells alone) lands step-by-step without ever targeting a Wall or a
// LockedDoor (allowLocked: false), the allowLocked: true twin only asserts
// landing (plus the shortest-path bound), from == to yields the empty list,
// a hand-built walled-off pair (plus out-of-bounds targets/starts) yields
// null, and a hand-built corridor whose only connection is one planted
// LockedDoor yields null with allowLocked: false and a deterministic
// four-East sequence crossing the door with allowLocked: true.

/// <summary>
/// Suite for <see cref="WalkTour"/> (T2.1): the target collection's
/// completeness / D3 order / dedup / determinism on the generated 4-floor
/// dungeon (raw + QuestBinder-bound), and the BFS pathfinding's landing /
/// wall-and-locked-door guards / unreachable / planted-door / determinism
/// behavior.
/// </summary>
public sealed class WalkTourTests
{
    /// <summary>The shared generation seed (the RunnerTests convention: 5157).</summary>
    private const long Seed = 5157;

    /// <summary>The QuestBinder seed for the bound-dungeon scenario.</summary>
    private const long BindSeed = 424242;

    public static void Run()
    {
        CollectTargetsRawDungeonCoversEveryTargetCellInTourOrder();
        CollectTargetsBoundDungeonIncludesEveryPlacementCellExactlyOnce();
        FindPathReachablePairLandsOnTarget();
        FindPathWalledOffPairReturnsNullAndEdgeCases();
        FindPathPlantedLockedDoorRespectsAllowLocked();
    }

    // ---- CollectTargets: completeness / order / dedup / determinism ----

    /// <summary>
    /// The raw generated dungeon: every C/D/T/M/Q/N/X cell appears exactly
    /// once, no bare 'U' cell appears (the rule's negative case — generated
    /// 'U' cells carry neither flags nor features), the D3 order holds
    /// (floors ascending; within a floor the non-'N' targets sorted by (X,
    /// Y), then the 'N' cells sorted by (X, Y)), and two calls return
    /// identical lists.
    /// </summary>
    private static void CollectTargetsRawDungeonCoversEveryTargetCellInTourOrder()
    {
        DungeonFile dungeon = GenerateDungeon();
        IReadOnlyList<(int Floor, int X, int Y)> targets = WalkTour.CollectTargets(dungeon);

        AssertTourShape(dungeon, targets, "raw");

        // The U rule's negative case: no bare 'U' cell appears on the raw
        // generation (no flag placements exist, and the generator's stair
        // candidates exclude feature-tile cells — so no 'U' cell is a flag /
        // feature cell).
        for (int floor = 0; floor < dungeon.Floors.Count; floor++)
        {
            Grid grid = ParseFloor(dungeon, floor);
            foreach ((int Floor, int X, int Y) target in targets)
            {
                if (target.Floor != floor)
                {
                    continue;
                }

                Checks.True(grid.Get(target.X, target.Y) != TileCode.StairsUp,
                    $"raw: floor {floor} — no bare 'U' cell is a tour target ({target.X},{target.Y})");
            }
        }

        // Determinism: two calls → identical lists.
        IReadOnlyList<(int Floor, int X, int Y)> again = WalkTour.CollectTargets(dungeon);
        Checks.True(targets.SequenceEqual(again),
            "raw: two CollectTargets calls return identical lists");
    }

    /// <summary>
    /// The QuestBinder-bound dungeon (one FlagDecl of every purpose — chest /
    /// door / teleport / monster): every placement cell appears exactly once
    /// even though its tile is already a target (the structural dedup), and
    /// the full tour shape still holds on the bound file.
    /// </summary>
    private static void CollectTargetsBoundDungeonIncludesEveryPlacementCellExactlyOnce()
    {
        DungeonFile bound = QuestBinder.BindQuest(GenerateDungeon(), AllPurposeQuest(), new SeededRng(BindSeed));
        Checks.Equal(4, bound.Flags.Count, "the bound quest places one flag per declared purpose");

        IReadOnlyList<(int Floor, int X, int Y)> targets = WalkTour.CollectTargets(bound);
        AssertTourShape(bound, targets, "bound");

        // The dedup check, pinned per placement: the chest / door / teleport /
        // monster tiles are already target tiles, so a placement cell that
        // appeared twice (tile rule + flag rule) would show Count > 1 here.
        foreach (FlagPlacement placement in bound.Flags)
        {
            (int Floor, int X, int Y) cell = (placement.Floor, placement.X, placement.Y);
            Checks.Equal(1, targets.Count(t => t == cell),
                $"bound: the '{placement.Name}' placement cell ({cell.Floor},{cell.X},{cell.Y}) appears exactly once");
        }
    }

    // ---- FindPath: reachable / edge cases / planted locked door ----

    /// <summary>
    /// The reachable pair (floor 0's 'E' cell → its 'N' cell): the
    /// allowLocked: false sequence lands exactly on the target with every
    /// step cell walkable and none a LockedDoor (stairs sit on main-path
    /// cells, so the entrance reaches the 'N' cell through Floor cells
    /// alone), two identical calls return identical sequences, and the
    /// allowLocked: true twin lands too (never longer — more passable cells
    /// can only shorten the BFS).
    /// </summary>
    private static void FindPathReachablePairLandsOnTarget()
    {
        DungeonFile dungeon = GenerateDungeon();
        Grid grid = ParseFloor(dungeon, 0);

        (int X, int Y)? entrance = TryFindCell(grid, TileCode.Entrance);
        Checks.NotNull(entrance, "floor 0 carries an 'E' cell");
        (int X, int Y)? stairsDown = TryFindCell(grid, TileCode.StairsDown);
        Checks.NotNull(stairsDown, "floor 0 carries an 'N' cell (floorCount > 1)");
        if (entrance is null || stairsDown is null)
        {
            return;
        }

        IReadOnlyList<Direction>? path =
            WalkTour.FindPath(grid, entrance.Value, stairsDown.Value, allowLocked: false);
        Checks.NotNull(path, "the entrance reaches floor 0's 'N' cell without locked doors");
        if (path is null)
        {
            return;
        }

        // Applied step-by-step: lands exactly on the target; every step cell
        // is walkable (ApplyPath rejects Walls) and never a LockedDoor.
        Checks.True(ApplyPath(grid, entrance.Value, path) == stairsDown,
            "applying the sequence from 'E' lands exactly on floor 0's 'N' cell");
        Checks.True(NoLockedDoorStep(grid, entrance.Value, path),
            "no step cell is a LockedDoor (allowLocked: false)");

        // Determinism: two identical calls → identical sequences.
        IReadOnlyList<Direction>? again =
            WalkTour.FindPath(grid, entrance.Value, stairsDown.Value, allowLocked: false);
        Checks.True(again is not null && path.SequenceEqual(again),
            "two FindPath calls return identical sequences");

        // The allowLocked: true twin: lands too (locked doors may appear —
        // only the landing is asserted), and never lengthens the sequence.
        IReadOnlyList<Direction>? open =
            WalkTour.FindPath(grid, entrance.Value, stairsDown.Value, allowLocked: true);
        Checks.NotNull(open, "the same pair is reachable with allowLocked: true");
        Checks.True(open is not null && ApplyPath(grid, entrance.Value, open) == stairsDown,
            "the allowLocked: true sequence lands exactly on the 'N' cell");
        Checks.True(open is not null && open.Count <= path.Count,
            "allowLocked: true never lengthens the shortest path (more passable cells)");
    }

    /// <summary>
    /// The hand-built walled-off pair (a 3×3 grid: the from cell, a wall row
    /// between, the to cell) → null (both allowLocked values); the
    /// from == to edge (empty list — including the out-of-bounds pair: the
    /// equality check precedes the bounds checks); and the out-of-bounds
    /// guards (target / start → null).
    /// </summary>
    private static void FindPathWalledOffPairReturnsNullAndEdgeCases()
    {
        // All walls except the from cell (0,0) and the to cell (0,2) — row
        // y=1 stays wall, so no route exists.
        var grid = new Grid(3, 3);
        grid.Set(0, 0, TileCode.Floor);
        grid.Set(0, 2, TileCode.Floor);

        Checks.True(WalkTour.FindPath(grid, (0, 0), (0, 2), allowLocked: true) is null,
            "a walled-off pair is unreachable (null, allowLocked: true)");
        Checks.True(WalkTour.FindPath(grid, (0, 0), (0, 2), allowLocked: false) is null,
            "a walled-off pair is unreachable (null, allowLocked: false)");

        // from == to → the empty list (the card's first check), both
        // allowLocked values, a walkable and a wall cell alike — and even an
        // out-of-bounds pair (the equality check precedes the bounds checks).
        IReadOnlyList<Direction>? empty = WalkTour.FindPath(grid, (0, 0), (0, 0), allowLocked: true);
        Checks.NotNull(empty, "from == to returns an empty list (not null)");
        Checks.Equal(0, empty?.Count ?? -1, "from == to returns zero steps");
        Checks.Equal(0, WalkTour.FindPath(grid, (1, 1), (1, 1), allowLocked: false)?.Count ?? -1,
            "from == to on a wall cell returns an empty list (allowLocked: false)");
        Checks.Equal(0, WalkTour.FindPath(grid, (5, 5), (5, 5), allowLocked: true)?.Count ?? -1,
            "from == to short-circuits before the bounds checks (empty list)");

        // Out-of-bounds target → null; out-of-bounds start → null (the
        // defensive guard — the runner always stands on an in-bounds cell).
        Checks.True(WalkTour.FindPath(grid, (0, 0), (3, 0), allowLocked: true) is null,
            "an out-of-bounds target is unreachable (null)");
        Checks.True(WalkTour.FindPath(grid, (0, 0), (0, -1), allowLocked: true) is null,
            "a negative out-of-bounds target is unreachable (null)");
        Checks.True(WalkTour.FindPath(grid, (-1, 0), (0, 0), allowLocked: true) is null,
            "an out-of-bounds start is unreachable (null)");
    }

    /// <summary>
    /// The planted locked door (a hand-built 5×1 corridor: from — LockedDoor
    /// — floor — floor — to, the ONLY connection): allowLocked: false → null;
    /// allowLocked: true → the deterministic four-East sequence that lands on
    /// the target and crosses the door cell; two identical calls return
    /// identical sequences.
    /// </summary>
    private static void FindPathPlantedLockedDoorRespectsAllowLocked()
    {
        var grid = new Grid(5, 1);
        grid.Set(0, 0, TileCode.Floor);       // from
        grid.Set(1, 0, TileCode.LockedDoor);  // the planted door — the only connection
        grid.Set(2, 0, TileCode.Floor);
        grid.Set(3, 0, TileCode.Floor);
        grid.Set(4, 0, TileCode.Floor);       // to

        Checks.True(WalkTour.FindPath(grid, (0, 0), (4, 0), allowLocked: false) is null,
            "the planted locked door blocks the route with allowLocked: false (null)");

        IReadOnlyList<Direction>? path = WalkTour.FindPath(grid, (0, 0), (4, 0), allowLocked: true);
        Checks.NotNull(path, "the planted locked door opens the route with allowLocked: true");
        if (path is null)
        {
            return;
        }

        Checks.True(
            path.SequenceEqual(new[] { Direction.East, Direction.East, Direction.East, Direction.East }),
            "the corridor path is four East steps (deterministic N/E/S/W BFS)");
        Checks.True(ApplyPath(grid, (0, 0), path) == (4, 0),
            "applying the sequence lands on the target cell");

        // The step cells include the locked door.
        bool crossesDoor = false;
        (int X, int Y) current = (0, 0);
        foreach (Direction dir in path)
        {
            (int dx, int dy) = DungeonRunner.Delta(dir);
            current = (current.X + dx, current.Y + dy);
            crossesDoor |= grid.Get(current.X, current.Y) == TileCode.LockedDoor;
        }

        Checks.True(crossesDoor, "the path crosses the planted LockedDoor cell");

        // Determinism: two identical calls → identical sequences.
        IReadOnlyList<Direction>? again = WalkTour.FindPath(grid, (0, 0), (4, 0), allowLocked: true);
        Checks.True(again is not null && path.SequenceEqual(again),
            "two FindPath calls return identical sequences");
    }

    // ---- Helpers ----

    /// <summary>
    /// The suite's shared 4-floor generation (seed 5157, "crypt" — in-memory
    /// and temp-free, the RunnerTests convention).
    /// </summary>
    private static DungeonFile GenerateDungeon() =>
        DungeonGenerator.Generate(new DungeonRequest("dg_walk_tour", "crypt", 4, 12, Seed));

    /// <summary>Parses one floor's tile rows into a grid.</summary>
    private static Grid ParseFloor(DungeonFile dungeon, int floor) =>
        Grid.FromRowStrings(dungeon.Floors[floor].Tiles.Split('\n'));

    /// <summary>
    /// The shared tour-shape assertions: completeness against an
    /// independently computed expected set (the card's rule from three
    /// sources — the tile scan, the U rule, and the flag placements), no
    /// duplicates (every expected cell appears exactly once), and the D3
    /// order (floors ascending, one contiguous run per floor; within a floor
    /// the non-'N' targets sorted by (X, Y), then the 'N' cells sorted by
    /// (X, Y)).
    /// </summary>
    private static void AssertTourShape(
        DungeonFile dungeon, IReadOnlyList<(int Floor, int X, int Y)> targets, string context)
    {
        // The expected set — the card's rule, assembled from three sources.
        var expected = new HashSet<(int Floor, int X, int Y)>();
        for (int floor = 0; floor < dungeon.Floors.Count; floor++)
        {
            Grid grid = ParseFloor(dungeon, floor);
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    TileCode tile = grid.Get(x, y);

                    // (1) The tile rule: C / D / T / M / Q / N / X (never E).
                    if (tile is TileCode.Chest or TileCode.LockedDoor or TileCode.Teleport
                            or TileCode.MonsterSpawn or TileCode.QuestTrigger
                            or TileCode.StairsDown or TileCode.Exit)
                    {
                        expected.Add((floor, x, y));
                        continue;
                    }

                    // (2) The U rule: an 'U' cell only when a flag placement
                    // or a feature entry sits on it.
                    if (tile == TileCode.StairsUp
                        && (HasFlagAt(dungeon, floor, x, y) || HasFeatureAt(dungeon, floor, x, y)))
                    {
                        expected.Add((floor, x, y));
                    }
                }
            }
        }

        // (3) Every flag-placement cell (any tile; in bounds only — the grid
        // scan defines the reachable cells).
        foreach (FlagPlacement placement in dungeon.Flags)
        {
            if (placement.Floor < 0 || placement.Floor >= dungeon.Floors.Count)
            {
                continue;
            }

            Grid grid = ParseFloor(dungeon, placement.Floor);
            if (grid.InBounds(placement.X, placement.Y))
            {
                expected.Add((placement.Floor, placement.X, placement.Y));
            }
        }

        // Completeness + structural dedup: every returned cell is expected,
        // and every expected cell appears exactly once.
        foreach ((int Floor, int X, int Y) target in targets)
        {
            Checks.True(expected.Contains(target),
                $"{context}: ({target.Floor},{target.X},{target.Y}) is an expected target cell");
        }

        foreach ((int Floor, int X, int Y) cell in expected)
        {
            Checks.Equal(1, targets.Count(t => t == cell),
                $"{context}: expected cell ({cell.Floor},{cell.X},{cell.Y}) appears exactly once (dedup)");
        }

        // The order: one contiguous run per floor, floors ascending.
        var runs = new List<(int Floor, int Start, int Count)>();
        int start = 0;
        for (int i = 1; i <= targets.Count; i++)
        {
            if (i == targets.Count || targets[i].Floor != targets[start].Floor)
            {
                runs.Add((targets[start].Floor, start, i - start));
                start = i;
            }
        }

        Checks.Equal(dungeon.Floors.Count, runs.Count,
            $"{context}: one contiguous run per floor");
        for (int i = 0; i < runs.Count; i++)
        {
            Checks.Equal(i, runs[i].Floor,
                $"{context}: run {i} is floor {i} (floors ascending)");
        }

        // Within each floor: the non-'N' bucket sorted by (X, Y), then the
        // 'N' bucket sorted by (X, Y) — the D3 tour policy.
        for (int i = 0; i < runs.Count; i++)
        {
            (int Floor, int Start, int Count) run = runs[i];
            Grid grid = ParseFloor(dungeon, run.Floor);

            // The split: the first 'N' cell of the run — everything before is
            // the normal bucket, everything from the split on the last.
            int split = run.Start + run.Count;
            for (int j = run.Start; j < run.Start + run.Count; j++)
            {
                if (grid.Get(targets[j].X, targets[j].Y) == TileCode.StairsDown)
                {
                    split = j;
                    break;
                }
            }

            for (int j = run.Start; j < split; j++)
            {
                Checks.True(grid.Get(targets[j].X, targets[j].Y) != TileCode.StairsDown,
                    $"{context}: floor {run.Floor} — the normal bucket holds no 'N' cell");
            }

            Checks.True(IsSortedByXY(targets, run.Start, split),
                $"{context}: floor {run.Floor} — the normal bucket is sorted by (X, Y)");

            for (int j = split; j < run.Start + run.Count; j++)
            {
                Checks.Equal(TileCode.StairsDown, grid.Get(targets[j].X, targets[j].Y),
                    $"{context}: floor {run.Floor} — the last bucket holds only 'N' cells");
            }

            Checks.True(IsSortedByXY(targets, split, run.Start + run.Count),
                $"{context}: floor {run.Floor} — the 'N' bucket is sorted by (X, Y)");
        }
    }

    /// <summary>True when a flag placement sits at (x, y) on the floor.</summary>
    private static bool HasFlagAt(DungeonFile dungeon, int floor, int x, int y) =>
        dungeon.Flags.Any(p => p.Floor == floor && p.X == x && p.Y == y);

    /// <summary>True when a feature entry sits at (x, y) on the floor.</summary>
    private static bool HasFeatureAt(DungeonFile dungeon, int floor, int x, int y) =>
        dungeon.Floors[floor].Features.Any(f => f.X == x && f.Y == y);

    /// <summary>
    /// True when <c>items[from..to)</c> is strictly ascending by (X, Y)
    /// (x ascending, then y ascending — the cells are unique, so equal
    /// (X, Y) pairs would be a duplicate).
    /// </summary>
    private static bool IsSortedByXY(IReadOnlyList<(int Floor, int X, int Y)> items, int from, int to)
    {
        for (int i = from + 1; i < to; i++)
        {
            (int Floor, int X, int Y) prev = items[i - 1];
            (int Floor, int X, int Y) current = items[i];
            if (current.X < prev.X || (current.X == prev.X && current.Y <= prev.Y))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The first cell carrying <paramref name="tile"/> (row-major scan), or
    /// null when the grid holds none.
    /// </summary>
    private static (int X, int Y)? TryFindCell(Grid grid, TileCode tile)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == tile)
                {
                    return (x, y);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Applies <paramref name="path"/> step by step from <paramref
    /// name="from"/> (the D2 deltas); returns the landing cell, or null when
    /// a step leaves the grid or hits a Wall — the callers fail the landing
    /// check on null / mismatch.
    /// </summary>
    private static (int X, int Y)? ApplyPath(Grid grid, (int X, int Y) from, IReadOnlyList<Direction> path)
    {
        (int X, int Y) current = from;
        foreach (Direction dir in path)
        {
            (int dx, int dy) = DungeonRunner.Delta(dir);
            int nx = current.X + dx;
            int ny = current.Y + dy;
            if (!grid.InBounds(nx, ny) || !grid.IsWalkable(nx, ny))
            {
                return null;
            }

            current = (nx, ny);
        }

        return current;
    }

    /// <summary>
    /// True when no step cell of <paramref name="path"/> (applied from
    /// <paramref name="from"/>) is a <see cref="TileCode.LockedDoor"/>.
    /// </summary>
    private static bool NoLockedDoorStep(Grid grid, (int X, int Y) from, IReadOnlyList<Direction> path)
    {
        (int X, int Y) current = from;
        foreach (Direction dir in path)
        {
            (int dx, int dy) = DungeonRunner.Delta(dir);
            current = (current.X + dx, current.Y + dy);
            if (grid.Get(current.X, current.Y) == TileCode.LockedDoor)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The synthetic quest for the bound scenario: one FlagDecl of EVERY
    /// purpose (chest / door / teleport / monster), so the tour's target
    /// rules see a placement cell per kind.
    /// </summary>
    private static Quest AllPurposeQuest() => new(
        Id: "q_walk_tour_all",
        Title: "The Tour Takes All Four",
        Description: "Pin one flag of every purpose so the tour's target rules see a placement cell per kind.",
        Kind: "side",
        Giver: "npc_ruler",
        Dungeon: "dg_walk_tour",
        Flags:
        [
            new FlagDecl("tour_chest", FlagPurpose.Chest, "the dead-end chest"),
            new FlagDecl("tour_door", FlagPurpose.Door, "the crypt door key"),
            new FlagDecl("tour_teleport", FlagPurpose.Teleport, "the warp pad"),
            new FlagDecl("tour_monster", FlagPurpose.Monster, "the patrolling party"),
        ],
        Reward: new QuestReward(50, []),
        BossId: null,
        Status: "active",
        Visible: true,
        Floors: 4);
}
