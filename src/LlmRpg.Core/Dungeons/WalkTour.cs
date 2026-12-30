using LlmRpg.Core.Models;

namespace LlmRpg.Core.Dungeons;

// WalkTour (T2.1, POC 2 phase 2): the pure planning half of the headless
// walk driver (T2.2's walk command). CollectTargets plans the visit order
// over a whole DungeonFile — every 'C'/'D'/'T'/'M'/'Q'/'N'/'X' cell (never
// 'E'), every FlagPlacement cell (any tile), and every 'U' cell that is a
// flag or feature cell — ordered by (Floor, X, Y) under the D3 tour policy:
// 'N' cells sort LAST within their floor (stepping onto 'N' warps the party
// to floor + 1, so descending must be the FINAL action on a floor — all
// other floor-k targets are visited before the warp down). FindPath plans
// one floor's movement — a deterministic BFS over walkable cells (D11:
// everything but Wall) with the D2 absolute direction convention
// (N = y−1, E = x+1, S = y+1, W = x−1), locked doors passable only when the
// caller allows them. Both members are pure: no state, no RNG, no mutation
// — T2.2 pairs them with the DungeonRunner move surface.

/// <summary>
/// The pure planning half of the headless walk driver (T2.1): target
/// collection (<see cref="CollectTargets"/>) and single-floor BFS
/// pathfinding (<see cref="FindPath"/>). Pure functions of their inputs —
/// no state, no RNG, no mutation — so the T2.2 walk command can pair them
/// with the <see cref="DungeonRunner"/> move surface: collect the tour's
/// targets in D3 order, walk each floor's path step by step, and let the
/// runner resolve the tile events.
/// </summary>
public static class WalkTour
{
    /// <summary>
    /// Collects the dungeon's tour targets (T2.1): every cell whose tile is
    /// one of <see cref="TileCode.Chest"/>, <see cref="TileCode.LockedDoor"/>,
    /// <see cref="TileCode.Teleport"/>, <see cref="TileCode.MonsterSpawn"/>,
    /// <see cref="TileCode.QuestTrigger"/>, <see cref="TileCode.StairsDown"/>
    /// or <see cref="TileCode.Exit"/> — never <see cref="TileCode.Entrance"/>
    /// — plus every <see cref="FlagPlacement"/> cell (any tile), plus every
    /// <see cref="TileCode.StairsUp"/> cell that is a flag or feature cell.
    /// A bare 'U' tile is NOT a target: arrival on 'U' after a descent does
    /// not count as visiting it (T2.2 drives the visit bookkeeping), so the
    /// 'U' cell only joins the tour when a flag placement or feature entry
    /// sits on it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Order (the D3 tour policy): floors ascending (0..N−1); within a floor
    /// the non-'N' targets sorted by (X, Y), then the 'N' cells sorted by (X,
    /// Y) — stepping onto 'N' warps the party to floor + 1 (D3), so
    /// descending must be the final action on a floor and all other floor-k
    /// targets are visited before the warp down. Bucketing follows the TILE
    /// rule: an 'N' cell lands in the last bucket even when a flag placement
    /// sits on it (the tile rule wins).
    /// </para>
    /// <para>
    /// Deduplication is structural: the per-floor row-major scan (y outer, x
    /// inner — the <see cref="Grid.FromRowStrings"/> convention) visits every
    /// cell exactly once, so a cell that is both a tile target and a
    /// flag-placement cell appears exactly once in the result.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="dungeon"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Propagated from <see cref="Grid.FromRowStrings(string[])"/> when a
    /// floor's Tiles string is malformed (ragged rows, unknown chars).
    /// </exception>
    public static IReadOnlyList<(int Floor, int X, int Y)> CollectTargets(DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(dungeon);

        var targets = new List<(int Floor, int X, int Y)>();
        for (int floorIndex = 0; floorIndex < dungeon.Floors.Count; floorIndex++)
        {
            FloorFile floor = dungeon.Floors[floorIndex];
            Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));

            // This floor's flag / feature cells (O(1) scan lookups).
            var flagCells = new HashSet<(int X, int Y)>();
            foreach (FlagPlacement placement in dungeon.Flags)
            {
                if (placement.Floor == floorIndex)
                {
                    flagCells.Add((placement.X, placement.Y));
                }
            }

            var featureCells = new HashSet<(int X, int Y)>();
            foreach (FeatureEntry feature in floor.Features)
            {
                featureCells.Add((feature.X, feature.Y));
            }

            // Two buckets per floor: the normal targets and the D3 last
            // bucket ('N' cells — descending is the final action on a floor).
            var normal = new List<(int X, int Y)>();
            var last = new List<(int X, int Y)>();
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    TileCode tile = grid.Get(x, y);
                    bool hasFlag = flagCells.Contains((x, y));

                    bool isTarget = tile is TileCode.Chest or TileCode.LockedDoor or TileCode.Teleport
                            or TileCode.MonsterSpawn or TileCode.QuestTrigger or TileCode.StairsDown
                            or TileCode.Exit
                        || (tile == TileCode.StairsUp && (hasFlag || featureCells.Contains((x, y))))
                        || hasFlag; // every FlagPlacement cell is a target (any tile)

                    if (!isTarget)
                    {
                        continue;
                    }

                    // The tile rule wins for the bucket: 'N' cells land in the
                    // last bucket even when a flag placement sits on them.
                    if (tile == TileCode.StairsDown)
                    {
                        last.Add((x, y));
                    }
                    else
                    {
                        normal.Add((x, y));
                    }
                }
            }

            // Sort each bucket by (X, Y), then concatenate: the floor's
            // normal targets first, its 'N' cells last. Floors follow in
            // ascending order.
            normal.Sort(CompareCellsByXY);
            last.Sort(CompareCellsByXY);
            foreach ((int x, int y) in normal)
            {
                targets.Add((floorIndex, x, y));
            }

            foreach ((int x, int y) in last)
            {
                targets.Add((floorIndex, x, y));
            }
        }

        return targets;
    }

    /// <summary>
    /// BFS pathfinding over one floor's grid (T2.1): the absolute-direction
    /// sequence (D2: North = y−1, East = x+1, South = y+1, West = x−1) that
    /// walks <paramref name="from"/> to <paramref name="to"/>, or null when
    /// the target is unreachable.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Check order: (a) <c>from == to</c> → the empty list (the card's first
    /// check — it short-circuits before the bounds checks); (b) an
    /// out-of-bounds target → null; the start is guarded too (defensive: the
    /// runner always stands on an in-bounds cell — an out-of-bounds start can
    /// never reach a cell by 4-neighbor steps).
    /// </para>
    /// <para>
    /// The BFS expands <see cref="Grid.Neighbors4"/>'s yield order (N/E/S/W —
    /// deterministic) over a FIFO queue; a neighbor is enqueued when it is
    /// walkable (D11: everything but <see cref="TileCode.Wall"/>) AND (not a
    /// <see cref="TileCode.LockedDoor"/> OR <paramref name="allowLocked"/> is
    /// true) AND not yet visited. The start cell itself need not be walkable
    /// (the runner stands there) — only enqueued cells follow the
    /// passability rule, so a Wall target (or a locked door with
    /// <paramref name="allowLocked"/> false) yields null naturally. Fixed
    /// neighbor order + FIFO queue + first-enqueue parents make the result
    /// deterministic: identical inputs always produce the identical shortest
    /// sequence.
    /// </para>
    /// </remarks>
    /// <param name="grid">The floor's grid.</param>
    /// <param name="from">The start cell (need not be walkable).</param>
    /// <param name="to">The target cell.</param>
    /// <param name="allowLocked">
    /// When true, <see cref="TileCode.LockedDoor"/> cells are passable; when
    /// false they block like walls.
    /// </param>
    /// <returns>
    /// The direction sequence from <paramref name="from"/> to
    /// <paramref name="to"/> (empty when <c>from == to</c>), or null when the
    /// target is unreachable.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="grid"/> is null.</exception>
    public static IReadOnlyList<Direction>? FindPath(
        Grid grid, (int X, int Y) from, (int X, int Y) to, bool allowLocked)
    {
        ArgumentNullException.ThrowIfNull(grid);

        // (a) Same cell — nothing to walk (the card's first check; it
        // short-circuits before the bounds checks).
        if (from == to)
        {
            return [];
        }

        // (b) Out-of-bounds target → unreachable; the start is guarded too
        // (defensive — see the remarks).
        if (!grid.InBounds(to.X, to.Y) || !grid.InBounds(from.X, from.Y))
        {
            return null;
        }

        // BFS: fixed N/E/S/W neighbor order + FIFO queue + first-enqueue
        // parents — deterministic.
        var visited = new HashSet<(int X, int Y)> { from };
        var parents = new Dictionary<(int X, int Y), (int X, int Y)>();
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue(from);

        while (queue.Count > 0)
        {
            (int X, int Y) current = queue.Dequeue();
            foreach ((int nx, int ny) in grid.Neighbors4(current.X, current.Y))
            {
                if (!grid.IsWalkable(nx, ny))
                {
                    continue; // Wall blocks (D11 walkability).
                }

                if (grid.Get(nx, ny) == TileCode.LockedDoor && !allowLocked)
                {
                    continue; // locked doors need the caller's permission.
                }

                if (!visited.Add((nx, ny)))
                {
                    continue; // already enqueued.
                }

                parents[(nx, ny)] = current;
                if ((nx, ny) == to)
                {
                    return ReconstructPath(parents, from, to); // reached — done.
                }

                queue.Enqueue((nx, ny));
            }
        }

        return null; // unreachable.
    }

    /// <summary>
    /// Walks the parent chain from <paramref name="to"/> back to
    /// <paramref name="from"/>, mapping each parent→cell delta onto its
    /// <see cref="Direction"/> (D2: N = (0,−1), E = (1,0), S = (0,1), W =
    /// (−1,0)), and reverses the result into the from→to order.
    /// </summary>
    private static IReadOnlyList<Direction> ReconstructPath(
        Dictionary<(int X, int Y), (int X, int Y)> parents, (int X, int Y) from, (int X, int Y) to)
    {
        var steps = new List<Direction>();
        (int X, int Y) cell = to;
        while (cell != from)
        {
            (int X, int Y) parent = parents[cell];
            int dx = cell.X - parent.X;
            int dy = cell.Y - parent.Y;
            steps.Add((dx, dy) switch
            {
                (0, -1) => Direction.North,
                (1, 0) => Direction.East,
                (0, 1) => Direction.South,
                (-1, 0) => Direction.West,
                _ => throw new InvalidOperationException(
                    $"({dx}, {dy}) is not an orthogonal delta — the BFS only steps between 4-neighbors."),
            });
            cell = parent;
        }

        steps.Reverse();
        return steps;
    }

    /// <summary>
    /// The (X, Y) ordering of the tour buckets: x ascending, then y
    /// ascending (the card's per-floor tour order).
    /// </summary>
    private static int CompareCellsByXY((int X, int Y) a, (int X, int Y) b) =>
        a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y);
}
