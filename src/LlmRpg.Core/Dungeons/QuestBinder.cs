using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Dungeons;

/// <summary>
/// Places quest flag placements onto a generated <see cref="DungeonFile"/>:
/// paints each flag's event tile on a seeded candidate cell and records a
/// <see cref="FlagPlacement"/>. Pure and deterministic — all randomness comes
/// from the caller's <see cref="SeededRng"/>, and the input file is never
/// mutated (untouched floors keep their original instance).
/// </summary>
/// <remarks>
/// Draw order per flag, in declaration order: floor pick (up to
/// <see cref="MaxFloorAttempts"/> attempts), cell pick over row-major
/// candidates excluding cells already used by this call, then the category
/// draw (chest: theme item pick; monster: boss party when <c>BossId</c> is
/// set — no draw — otherwise a clamped-band party pick; door/teleport: none).
/// Chest candidates are degree-1 cells; the override pool excludes structural
/// tiles (<c>E</c>/<c>X</c>/<c>U</c>/<c>N</c>) and removes any stale feature
/// entry. Tile swaps are between walkable codes, so connectivity is preserved.
/// </remarks>
/// <exception cref="ArgumentNullException">Thrown when <paramref name="dungeon"/>, <paramref name="quest"/>, <paramref name="rng"/> or <c>quest.Flags</c> is null.</exception>
/// <exception cref="InvalidOperationException">Thrown when the dungeon has no floors, or a flag exhausts <see cref="MaxFloorAttempts"/> without a candidate cell.</exception>
/// <exception cref="KeyNotFoundException">Propagated from <see cref="ThemeCatalog.ById"/> on an unknown theme id.</exception>
/// <exception cref="ArgumentException">Propagated from <see cref="Grid.FromRowStrings(string[])"/> when a floor's Tiles string is malformed.</exception>
public static class QuestBinder
{
    /// <summary>
    /// <summary>Maximum floor-pick attempts per flag before throwing.</summary>
    internal const int MaxFloorAttempts = 8;

    /// <summary>
    /// Binds every flag of <paramref name="quest"/> onto
    /// <paramref name="dungeon"/> and returns a NEW <see cref="DungeonFile"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="Quest.Dungeon"/> is NOT matched against the dungeon id —
    /// the caller resolves the target first; the binder operates on whatever
    /// file it is handed.
    /// </remarks>
    public static DungeonFile BindQuest(DungeonFile dungeon, Quest quest, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        ArgumentNullException.ThrowIfNull(quest);
        ArgumentNullException.ThrowIfNull(rng);
        ArgumentNullException.ThrowIfNull(quest.Flags);
        if (dungeon.Floors.Count == 0)
        {
            throw new InvalidOperationException(
                "The dungeon has no floors — there is nothing to bind flag placements onto.");
        }

        ThemeDef theme = ThemeCatalog.ById(dungeon.ThemeId);
        int bandIndex = Math.Clamp(dungeon.Level / 10, 0, 2);

        var grids = new List<Grid>(dungeon.Floors.Count);
        var features = new List<List<FeatureEntry>>(dungeon.Floors.Count);
        var used = new List<HashSet<Point>>(dungeon.Floors.Count);
        foreach (FloorFile floor in dungeon.Floors)
        {
            grids.Add(Grid.FromRowStrings(floor.Tiles.Split('\n')));
            features.Add(new List<FeatureEntry>(floor.Features));
            used.Add(new HashSet<Point>());
        }

        var placements = new List<FlagPlacement>();
        var touched = new HashSet<int>(); // floor indices modified during this call

        foreach (FlagDecl decl in quest.Flags)
        {
            int floorIndex = -1;
            List<Point> candidates = [];
            for (int attempt = 0; attempt < MaxFloorAttempts; attempt++)
            {
                int draw = rng.NextInt(0, dungeon.Floors.Count);
                candidates = ScanCandidates(grids[draw], used[draw], features[draw], decl.Purpose);
                if (candidates.Count > 0)
                {
                    floorIndex = draw;
                    break;
                }
            }
            if (floorIndex < 0)
            {
                throw new InvalidOperationException(
                    $"Flag '{decl.Name}' ({decl.Purpose}): no candidate cell on any floor after "
                    + $"{MaxFloorAttempts} floor picks (degenerate dungeon — every generated floor "
                    + "holds dead ends and corridor cells for every purpose).");
            }

            Point cell = rng.Pick(candidates);

            string? partyId = null;
            TileCode tile;
            switch (decl.Purpose)
            {
                case FlagPurpose.Chest:
                {
                    string item = rng.Pick(theme.ItemPool);
                    tile = TileCode.Chest;

                    // Override path may land on a feature cell — remove its entry first.
                    features[floorIndex].RemoveAll(f => f.X == cell.X && f.Y == cell.Y);
                    features[floorIndex].Add(new FeatureEntry(
                        "chest", cell.X, cell.Y, Level: null, PartyId: null, ItemId: item));
                    break;
                }
                case FlagPurpose.Door:
                    tile = TileCode.LockedDoor;
                    break;
                case FlagPurpose.Teleport:
                    tile = TileCode.Teleport;
                    break;
                case FlagPurpose.Monster:
                {
                    // Boss party when named (no draw); otherwise a band party pick.
                    partyId = quest.BossId is not null
                        ? "boss_" + quest.BossId
                        : rng.Pick(DungeonGenerator.ResolveBand(theme, bandIndex).Parties).Id;
                    tile = TileCode.QuestTrigger;
                    features[floorIndex].Add(new FeatureEntry(
                        "monster_party", cell.X, cell.Y, Level: dungeon.Level, PartyId: partyId, ItemId: null));
                    break;
                }
                case FlagPurpose.Poi:
                {
                    partyId = decl.Encounter;
                    tile = TileCode.PointOfInterest;
                    break;
                }
                default:
                    throw new InvalidOperationException(
                        $"Flag '{decl.Name}' carries an out-of-range FlagPurpose value.");
            }

            grids[floorIndex].Set(cell.X, cell.Y, tile);
            used[floorIndex].Add(cell);
            touched.Add(floorIndex);
            placements.Add(new FlagPlacement(
                decl.Name, decl.Purpose.ToString().ToLowerInvariant(),
                floorIndex, cell.X, cell.Y, partyId));
        }

        // Untouched floors keep their original FloorFile instance.
        var newFloors = new List<FloorFile>(dungeon.Floors.Count);
        for (int i = 0; i < dungeon.Floors.Count; i++)
        {
            if (!touched.Contains(i))
            {
                newFloors.Add(dungeon.Floors[i]);
                continue;
            }
            FloorFile original = dungeon.Floors[i];
            string tiles = string.Join("\n", grids[i].ToRowStrings());
            newFloors.Add(new FloorFile(original.Index, original.Width, original.Height, tiles, features[i], original.TilesetCells));
        }

        var newFlags = new List<FlagPlacement>(dungeon.Flags.Count + placements.Count);
        newFlags.AddRange(dungeon.Flags);
        newFlags.AddRange(placements);

        return dungeon with { Floors = newFloors, Flags = newFlags };
    }

    /// <summary>
    /// Candidate cells for one purpose on one floor, row-major, excluding
    /// <paramref name="used"/> cells. For chests, the override pool (degree-1
    /// cells except structural <c>E</c>/<c>X</c>/<c>U</c>/<c>N</c>) is
    /// returned only when the preferred list is empty.
    /// </summary>
    private static List<Point> ScanCandidates(
        Grid grid, IReadOnlySet<Point> used, IReadOnlyList<FeatureEntry> features, FlagPurpose purpose)
    {
        var candidates = new List<Point>();
        var overridePool = new List<Point>(); // chest only — see above

        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                Point cell = new Point(x, y);
                if (used.Contains(cell)) { continue; }      // no reuse across placements
                if (!grid.IsWalkable(x, y)) { continue; }

                int degree = 0;
                foreach ((int nx, int ny) in grid.Neighbors4(x, y))
                {
                    if (grid.IsWalkable(nx, ny)) { degree++; }
                }

                switch (purpose)
                {
                    case FlagPurpose.Chest:
                        // Dead ends only; override pool excludes structural E/X/U/N.
                        if (degree != 1) { continue; }
                        if (grid.Get(x, y) is not (TileCode.Entrance or TileCode.Exit
                                or TileCode.StairsUp or TileCode.StairsDown))
                        {
                            overridePool.Add(cell);
                        }
                        if (grid.Get(x, y) == TileCode.Floor && !HasFeatureAt(features, cell))
                        {
                            candidates.Add(cell);
                        }
                        break;

                    case FlagPurpose.Door:
                    case FlagPurpose.Monster:
                        if (grid.Get(x, y) != TileCode.Floor) { continue; }
                        if (degree < 2) { continue; }
                        if (HasFeatureAt(features, cell)) { continue; }
                        candidates.Add(cell);
                        break;

                    case FlagPurpose.Teleport:
                    case FlagPurpose.Poi:
                        if (grid.Get(x, y) != TileCode.Floor) { continue; }
                        if (HasFeatureAt(features, cell)) { continue; }
                        candidates.Add(cell);
                        break;
                }
            }
        }

        return purpose == FlagPurpose.Chest && candidates.Count == 0 ? overridePool : candidates;
    }

    /// <summary>True when any feature entry sits at <paramref name="cell"/>.</summary>
    private static bool HasFeatureAt(IReadOnlyList<FeatureEntry> features, Point cell)
    {
        foreach (FeatureEntry feature in features)
        {
            if (feature.X == cell.X && feature.Y == cell.Y) { return true; }
        }
        return false;
    }
}
