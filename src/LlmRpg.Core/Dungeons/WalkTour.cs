using LlmRpg.Core.Models;

namespace LlmRpg.Core.Dungeons;

/// <summary>
/// Pure tour planning: target collection and single-floor BFS pathfinding.
/// No state, no RNG, no mutation.
/// </summary>
public static class WalkTour
{
    /// <summary>
    /// Tour targets: Chest, LockedDoor, Teleport, MonsterSpawn, QuestTrigger,
    /// StairsDown and Exit tiles, every flag-placement cell, and StairsUp
    /// cells that carry a flag or feature. A bare 'U' is not a target.
    /// Floors ascend; within a floor non-'N' targets sort by (X, Y), then
    /// 'N' cells sort by (X, Y) — descending warps to the next floor, so it
    /// must be last. An 'N' cell is last even with a flag on it.
    /// </summary>
    public static IReadOnlyList<(int Floor, int X, int Y)> CollectTargets(DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(dungeon);

        var targets = new List<(int Floor, int X, int Y)>();
        for (int floorIndex = 0; floorIndex < dungeon.Floors.Count; floorIndex++)
        {
            FloorFile floor = dungeon.Floors[floorIndex];
            Grid grid = Grid.FromRowStrings(floor.Tiles.Split('\n'));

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
                        || hasFlag;

                    if (!isTarget)
                    {
                        continue;
                    }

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
    /// Deterministic BFS (N/E/S/W neighbor order) from <paramref name="from"/>
    /// to <paramref name="to"/>; returns null when unreachable. The start
    /// need not be walkable; only non-wall cells are enqueued, and locked
    /// doors only when <paramref name="allowLocked"/> is true.
    /// </summary>
    public static IReadOnlyList<Direction>? FindPath(
        Grid grid, (int X, int Y) from, (int X, int Y) to, bool allowLocked)
    {
        ArgumentNullException.ThrowIfNull(grid);

        if (from == to)
        {
            return [];
        }

        if (!grid.InBounds(to.X, to.Y) || !grid.InBounds(from.X, from.Y))
        {
            return null;
        }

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
                    continue;
                }

                if (grid.Get(nx, ny) == TileCode.LockedDoor && !allowLocked)
                {
                    continue;
                }

                if (!visited.Add((nx, ny)))
                {
                    continue;
                }

                parents[(nx, ny)] = current;
                if ((nx, ny) == to)
                {
                    return ReconstructPath(parents, from, to);
                }

                queue.Enqueue((nx, ny));
            }
        }

        return null;
    }

    /// <summary>
    /// Reconstructs the from→to direction sequence from BFS parents.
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

    private static int CompareCellsByXY((int X, int Y) a, (int X, int Y) b) =>
        a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y);
}
