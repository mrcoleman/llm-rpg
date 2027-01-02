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
/// set — the boss is a catalog lookup, then one minion-count roll when the
/// resolved <see cref="BossDef"/> declares minions — otherwise a floor-aware
/// effective-band party pick (<see cref="DungeonGenerator.EffectiveBandIndex"/>)
/// then a size roll; POI: a boss_<c>id</c> encounter resolves the
/// same way, a normal-party encounter takes a size roll; door/teleport: none).
/// If the random floor picks all miss, an exhaustive scan of every floor in
/// index order (no rng draws) replaces the random picks; for a chest flag
/// only, a last-resort scan in index order may then use a monster_party
/// degree-1 cell (see below). After all flags, a post-bind refill runs
/// (floor index ascending, no flag draws): see
/// <see cref="RefillMonsterPartiesAfterBind"/>.
/// Chest candidates are degree-1 cells; the override pool excludes structural
/// tiles (<c>E</c>/<c>X</c>/<c>U</c>/<c>N</c>) and prefers non-monster cells.
/// A monster_party cell is only a candidate while its floor still holds
/// more than <see cref="DungeonGenerator.MinimumMonsterPartiesForFloor"/>
/// parties, so converting one never drops the floor below its per-floor
/// generation minimum (which sums to ≥
/// <see cref="DungeonGenerator.MinimumMonsterPartiesPerDungeon"/>). The
/// last-resort chest scan is the sole exception: it may sacrifice a party
/// on a floor at its minimum when no safe degree-1 cell exists on any
/// floor, and the post-bind refill then restores that floor's minimum from
/// safe plain-Floor / wall-pocket cells (using the bind rng) before the
/// bound file is returned. The override removes any stale feature entry.
/// Tile swaps are between walkable codes, so connectivity is preserved.
/// </remarks>
/// <exception cref="ArgumentNullException">Thrown when <paramref name="dungeon"/>, <paramref name="quest"/>, <paramref name="rng"/> or <c>quest.Flags</c> is null.</exception>
/// <exception cref="InvalidOperationException">Thrown when the dungeon has no floors, a flag has no candidate cell on any floor (random picks, exhaustive scan, and — for chests — the last-resort scan all miss), or a post-bind refill cannot restore a floor's per-floor minimum because the floor has no safe plain-Floor / wall-pocket cell left (degenerate input).</exception>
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
        // No global band: the Monster case below picks by the floor-aware
        // EffectiveBandIndex(dungeon.Level, floorIndex), so Q-tile rosters
        // harden with depth exactly like generated tile parties.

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
        // Per-floor monster_party counts before this call — the post-bind
        // refill only restores floors this bind pushed below their minimum
        // (a floor already below it on entry is left alone, not "fixed"
        // into a shape the caller never generated).
        int[] preBindMonsterCounts = dungeon.Floors
            .Select(f => f.Features.Count(entry => entry.Kind == "monster_party")).ToArray();

        foreach (FlagDecl decl in quest.Flags)
        {
            int floorIndex = -1;
            List<Point> candidates = [];
            for (int attempt = 0; attempt < MaxFloorAttempts; attempt++)
            {
                int draw = rng.NextInt(0, dungeon.Floors.Count);
                candidates = ScanCandidates(grids[draw], used[draw], features[draw], decl.Purpose,
                    dungeon.Floors.Count, allowMonsterAtMinimum: false);
                if (candidates.Count > 0)
                {
                    floorIndex = draw;
                    break;
                }
            }
            if (floorIndex < 0)
            {
                // Exhaustive safe scan in floor-index order — consumes no
                // rng draws, so a seed that already found a cell in the
                // random pass binds byte-identically to before; this only
                // rescues seeds whose random picks all landed on floors
                // with no safe candidate (e.g. a floor at its monster
                // minimum whose degree-1 cells are all monsters).
                for (int fi = 0; fi < grids.Count; fi++)
                {
                    candidates = ScanCandidates(grids[fi], used[fi], features[fi], decl.Purpose,
                        dungeon.Floors.Count, allowMonsterAtMinimum: false);
                    if (candidates.Count > 0)
                    {
                        floorIndex = fi;
                        break;
                    }
                }
            }
            if (floorIndex < 0 && decl.Purpose == FlagPurpose.Chest)
            {
                // Last resort (chest only): no safe degree-1 cell exists
                // on any floor, so sacrificing a monster_party cell is
                // allowed — the post-bind refill below restores the
                // floor's per-floor minimum before returning.
                for (int fi = 0; fi < grids.Count; fi++)
                {
                    candidates = ScanCandidates(grids[fi], used[fi], features[fi], decl.Purpose,
                        dungeon.Floors.Count, allowMonsterAtMinimum: true);
                    if (candidates.Count > 0)
                    {
                        floorIndex = fi;
                        break;
                    }
                }
            }
            if (floorIndex < 0)
            {
                throw new InvalidOperationException(
                    $"Flag '{decl.Name}' ({decl.Purpose}): no candidate cell on any floor after "
                    + $"{MaxFloorAttempts} floor picks and an exhaustive scan of every floor "
                    + "(degenerate dungeon — every generated floor "
                    + "holds dead ends and corridor cells for every purpose).");
            }

            Point cell = rng.Pick(candidates);

            string? partyId = null;
            PartyRoster? placementRoster = null; // POI-only (see invariant below)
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
                    // Boss party when named: the boss is a catalog lookup
                    // (no draw), then BuildBossRoster rolls the minion count
                    // on this rng when the BossDef declares minions.
                    // Otherwise a band party pick then a size roll. The
                    // roster goes on the FeatureEntry only — the placement's
                    // Roster stays null (quest Monster flags: roster on
                    // feature, POI-only on placement).
                    string instanceId = $"f{floorIndex}_{cell.X}_{cell.Y}";
                    PartyRoster featureRoster;
                    if (quest.BossId is not null)
                    {
                        partyId = "boss_" + quest.BossId;
                        BossDef? boss = BossCatalog.All.FirstOrDefault(b => b.Id == quest.BossId);
                        // Affix seed base: dungeon.Seed only (the campaign
                        // seed is unavailable at bind time).
                        featureRoster = DungeonGenerator.PreRollAffixes(
                            DungeonGenerator.BuildBossRoster(
                                rng, boss, quest.BossId, dungeon.Level, instanceId),
                            theme.Id, dungeon.Seed);
                    }
                    else
                    {
                        PartyDef party = rng.Pick(DungeonGenerator.ResolveBand(
                            theme, DungeonGenerator.EffectiveBandIndex(dungeon.Level, floorIndex)).Parties);
                        partyId = party.Id;
                        featureRoster = DungeonGenerator.PreRollAffixes(
                            DungeonGenerator.BuildNormalRoster(rng, party, dungeon.Level, instanceId),
                            theme.Id, dungeon.Seed);
                    }
                    tile = TileCode.QuestTrigger;
                    features[floorIndex].Add(new FeatureEntry(
                        "monster_party", cell.X, cell.Y, Level: dungeon.Level, PartyId: partyId, ItemId: null,
                        Roster: featureRoster));
                    break;
                }
                case FlagPurpose.Poi:
                {
                    partyId = decl.Encounter;
                    placementRoster = BuildPoiRoster(rng, theme, decl, dungeon.Level, dungeon.Seed);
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
                floorIndex, cell.X, cell.Y, partyId, Roster: placementRoster));
        }

        // Post-bind refill: restore any floor this bind pushed below its
        // per-floor minimum (only a last-resort chest sacrifice can do
        // this — every other candidate path preserves the minimum), so
        // the bound file holds the same ≥8 guarantee as the raw dungeon.
        // Draws happen after all flag draws, floors ascending; see
        // RefillMonsterPartiesAfterBind for the tier/draw order. Floors
        // already below their minimum on entry are not refilled (their
        // deficit predates this bind).
        int perFloorMinimum = DungeonGenerator.MinimumMonsterPartiesForFloor(dungeon.Floors.Count);
        for (int i = 0; i < grids.Count; i++)
        {
            int current = features[i].Count(entry => entry.Kind == "monster_party");
            if (preBindMonsterCounts[i] >= perFloorMinimum && current < perFloorMinimum)
            {
                features[i] = RefillMonsterPartiesAfterBind(
                    grids[i], features[i], used[i], i, dungeon.Floors.Count,
                    theme, dungeon.Level, dungeon.Seed, rng);
                touched.Add(i);
            }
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
    /// Post-bind monster-party refill: tops a floor that a last-resort
    /// chest sacrifice pushed below its per-floor minimum back up to
    /// <see cref="DungeonGenerator.MinimumMonsterPartiesForFloor"/>,
    /// mirroring the generation fill's safe-cell tiers and floor-aware
    /// band, but drawing from the bind <paramref name="rng"/> (after all
    /// flag draws; the caller runs floors in ascending index order).
    /// Draw order: tier lists are collected row-major, then each tier is
    /// shuffled on the bind rng in tier order — (1) plain-Floor degree-1
    /// cells, (2) other plain-Floor cells, (3) Wall cells with exactly one
    /// walkable neighbor — then conversions proceed tier by tier, each
    /// taking one party pick over the <see cref="DungeonGenerator.EffectiveBandIndex"/>
    /// band followed by a roster size roll (affixes pre-rolled from
    /// <paramref name="dungeonSeed"/> only). Cells already used by a flag
    /// placement in this bind and cells carrying any feature entry are
    /// never candidates; feature tiles, stairs, entrance/exit and
    /// hazards are excluded by the Floor/Wall tile match. Every
    /// conversion paints <see cref="TileCode.MonsterSpawn"/> (walkable),
    /// preserving connectivity. When the floor already meets its minimum,
    /// returns <paramref name="features"/> untouched and consumes no
    /// draws.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the deficit
    /// cannot be filled — the floor has no safe plain-Floor / wall-pocket
    /// cell left. This is a degenerate input (standard generated floors
    /// always have ample candidates, as the generation fill relies on
    /// the same tiers); the bind fails loudly rather than returning a
    /// file below its generation minimum.</exception>
    private static List<FeatureEntry> RefillMonsterPartiesAfterBind(
        Grid grid, List<FeatureEntry> features, IReadOnlySet<Point> used,
        int floorIndex, int floorCount, ThemeDef theme, int dungeonLevel,
        long dungeonSeed, SeededRng rng)
    {
        int target = DungeonGenerator.MinimumMonsterPartiesForFloor(floorCount);
        int existing = features.Count(f => f.Kind == "monster_party");
        if (existing >= target)
        {
            return features;
        }

        int bandIndex = DungeonGenerator.EffectiveBandIndex(dungeonLevel, floorIndex);

        var floorDeadEnds = new List<Point>();
        var floorCells = new List<Point>();
        var pocketStubs = new List<Point>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                Point cell = new Point(x, y);
                if (used.Contains(cell)) { continue; }
                switch (grid.Get(x, y))
                {
                    case TileCode.Floor when !HasFeatureAt(features, cell):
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
            rng.Shuffle(tier);
        }

        var result = new List<FeatureEntry>(features);
        int deficit = target - existing;
        foreach (List<Point> tier in tiers)
        {
            foreach (Point cell in tier)
            {
                if (deficit == 0) { break; }
                if (grid.Get(cell.X, cell.Y) == TileCode.MonsterSpawn) { continue; }
                PartyDef party = rng.Pick(DungeonGenerator.ResolveBand(theme, bandIndex).Parties);
                PartyRoster roster = DungeonGenerator.PreRollAffixes(
                    DungeonGenerator.BuildNormalRoster(rng, party, dungeonLevel,
                        $"f{floorIndex}_{cell.X}_{cell.Y}"), theme.Id, dungeonSeed);
                result.RemoveAll(f => f.X == cell.X && f.Y == cell.Y);
                grid.Set(cell.X, cell.Y, TileCode.MonsterSpawn);
                result.Add(new FeatureEntry(
                    "monster_party", cell.X, cell.Y,
                    Level: dungeonLevel, PartyId: party.Id, ItemId: null, Roster: roster));
                deficit--;
            }
            if (deficit == 0) { break; }
        }

        if (deficit > 0)
        {
            throw new InvalidOperationException(
                $"Post-bind refill on floor {floorIndex}: {deficit} monster_party "
                + $"placement(s) still needed to reach the per-floor minimum of {target} "
                + "and no safe plain-Floor / wall-pocket cell remains (degenerate "
                + "dungeon — the bind would otherwise return a file below its "
                + "generation minimum).");
        }
        return result;
    }

    /// <summary>
    /// Builds the POI placement roster from <see cref="FlagDecl.Encounter"/>:
    /// a <c>boss_</c> id → a boss + minions roster (unknown boss → null);
    /// a normal-party template id found in any band of the theme → a roster
    /// with one size roll. Null/empty or unknown encounters get no roster
    /// (the legacy PartyId string path still applies downstream).
    /// Instance id is <c>flag:{decl.Name}</c>.
    /// </summary>
    private static PartyRoster? BuildPoiRoster(
        SeededRng rng, ThemeDef theme, FlagDecl decl, int dungeonLevel, long dungeonSeed)
    {
        if (string.IsNullOrWhiteSpace(decl.Encounter))
        {
            return null;
        }

        string instanceId = $"flag:{decl.Name}";
        if (decl.Encounter.StartsWith("boss_", StringComparison.Ordinal))
        {
            string bossId = decl.Encounter["boss_".Length..];
            BossDef? boss = BossCatalog.All.FirstOrDefault(b => b.Id == bossId);
            // Affix seed base: dungeon.Seed only (see BindQuest).
            return boss is null
                ? null
                : DungeonGenerator.PreRollAffixes(
                    DungeonGenerator.BuildBossRoster(rng, boss, bossId, dungeonLevel, instanceId),
                    theme.Id, dungeonSeed);
        }

        foreach (ThemeBand band in theme.Bands)
        {
            PartyDef? party = band.Parties.FirstOrDefault(p => p.Id == decl.Encounter);
            if (party is not null)
            {
                return DungeonGenerator.PreRollAffixes(
                    DungeonGenerator.BuildNormalRoster(rng, party, dungeonLevel, instanceId),
                    theme.Id, dungeonSeed);
            }
        }

        return null;
    }

    /// <summary>
    /// Candidate cells for one purpose on one floor, row-major, excluding
    /// <paramref name="used"/> cells. For chests, the override pool (degree-1
    /// cells except structural <c>E</c>/<c>X</c>/<c>U</c>/<c>N</c>) is
    /// returned only when the preferred list is empty. Monster_party cells
    /// enter the last-resort pool only when converting one cannot drop the
    /// floor below <see cref="DungeonGenerator.MinimumMonsterPartiesForFloor"/>
    /// (<paramref name="floorCount"/> floors) — i.e. the floor currently
    /// holds more than that minimum — or when the caller explicitly allows
    /// a sacrifice at the minimum (<paramref name="allowMonsterAtMinimum"/>,
    /// the chest last-resort scan only, whose drop the post-bind refill
    /// restores).
    /// </summary>
    private static List<Point> ScanCandidates(
        Grid grid, IReadOnlySet<Point> used, IReadOnlyList<FeatureEntry> features, FlagPurpose purpose,
        int floorCount, bool allowMonsterAtMinimum)
    {
        var candidates = new List<Point>();
        var overridePool = new List<Point>(); // chest only — non-monster degree-1 cells
        var monsterOverridePool = new List<Point>(); // chest only — last resort (see below)
        bool monsterSacrificeSafe = allowMonsterAtMinimum
            || features.Count(f => f.Kind == "monster_party")
                > DungeonGenerator.MinimumMonsterPartiesForFloor(floorCount);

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
                        // Monster_party cells go to a last-resort pool only
                        // when sacrificing one keeps the floor at or above
                        // its per-floor minimum (monsterSacrificeSafe — see
                        // the method summary); at the minimum they are not
                        // candidates at all unless the caller is running
                        // the chest last-resort scan, whose drop the
                        // post-bind refill restores. A chest override
                        // therefore never silently drops a floor below
                        // its generation minimum.
                        if (degree != 1) { continue; }
                        if (grid.Get(x, y) is not (TileCode.Entrance or TileCode.Exit
                                or TileCode.StairsUp or TileCode.StairsDown))
                        {
                            bool isMonster = grid.Get(x, y) == TileCode.MonsterSpawn
                                || features.Any(f => f.Kind == "monster_party" && f.X == x && f.Y == y);
                            if (isMonster && !monsterSacrificeSafe) { continue; }
                            (isMonster ? monsterOverridePool : overridePool).Add(cell);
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

        if (purpose != FlagPurpose.Chest || candidates.Count > 0)
        {
            return candidates;
        }
        return overridePool.Count > 0 ? overridePool : monsterOverridePool;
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
