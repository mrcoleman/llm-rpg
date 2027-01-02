using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for the dungeon generator (spec Appendix A.1 / §12.2). T2.1 covers
// the main-path carve under the v2 carve semantics (orchestrator follow-up):
// entrance/exit placement rules, the beacon-guided no-revisit walk with the
// anti-trap filter and coverage retry, Floor painting, and per-seed
// determinism. T2.2 adds the branch + dead-end carve (cadence spawns,
// force-spawn top-up, degree-1 dead ends). T2.3 adds the dead-end feature
// placement (weighted category table within ±8pp, per-feature integrity,
// clamped band mapping, placement determinism). T2.4 adds the room carve
// (3×3 blocks at seeded 10–16 path-step cadence): Wall → Floor only,
// feature tiles preserved, cadence/determinism bounds, and the dead-end
// churn measurement (reported, not asserted). The orchestrator settled the
// churn question with data from that measurement: rooms stay pristine, and
// a post-room top-up (EnsureMinimumDeadEnds) repairs the §21.1 ≥ 3
// dead-end bound — covered by the top-up tests below. T2.5 adds the floor
// assembly (GenerateFloor): the E/X/U/N special-tile matrix over 50 seeds ×
// floorCount {1, 2, 4}, whole-floor determinism, and the cross-floor stair
// sanity. T2.6 adds the BFS validation + retry suite: the 100-floor
// retry-free validation matrix, the GenerateFloorWithRetry wrapper
// (validity + determinism + the attempt-0 retry oracle), hand-built
// negative/positive grids, and the MapGenerationException shape. T2.7 (the
// last Phase-2 task) adds the orchestrator suite: request echo + A.3
// assembly, whole-dungeon determinism, the seeded name default, 50-seed
// tile variety, the guard matrix, and the BFS validation invariant over
// generated dungeons. PHASE 2 COMPLETE.

/// <summary>
/// Suite for <see cref="DungeonGenerator"/> (T2.1 — main path carve, v2
/// semantics; T2.2 — branches + dead ends; T2.3 — dead-end features; T2.4 —
/// rooms + post-room dead-end top-up; T2.5 — floor assembly; T2.6 — BFS
/// validation + retry; T2.7 — orchestrator + determinism): 100
/// seeds (seed = 0..99) on a
/// 24×24 grid — the entrance on a border, the exit in the farthest quadrant
/// (or the farthest-walked-cell fallback when the path never entered it), a
/// strictly ≥ 60-cell corridor of distinct adjacent cells painted
/// <see cref="TileCode.Floor"/> and nothing else, ≥ 3 dead ends per floor
/// after the branch carve, and identical results for a repeated seed.
/// </summary>
public static class GeneratorTests
{
    public static void Run()
    {
        MainPathCarvesADeterministicNonRevisitingCorridor();
        BranchesCarveAtLeastThreeDeadEndsDeterministically(); // T2.2
        DeadEndFeaturesAreWeightedIntactAndDeterministic(); // T2.3
        RoomsCarveBlocksPreserveFeaturesAndCadenceDeterministically(); // T2.4
        PostRoomTopUpRepairsTheDeadEndBoundDeterministically(); // T2.4 follow-up
        GenerateFloorAssemblesSpecialTilesDeterministically(); // T2.5
        BfsValidationRejectsUnreachableTargetsAndRetryIsDeterministic(); // T2.6
        DungeonOrchestratorAssemblesFilesDeterministically(); // T2.7
        DeadEndMonsterFeaturesCarryDeterministicRosters(); // Phase 1
        EncounterPoolIsDeterministicAndBounded(); // Phase 3
    }

    /// <summary>Phase 1: every generated monster_party feature carries a
    /// roster with instance id f{floor}_{x}_{y}, TemplateId == PartyId,
    /// level == dungeon level, member count within the template bounds,
    /// members cycling the template species with no boss flag; non-monster
    /// features carry no roster. Generate is deterministic (rosters
    /// included).</summary>
    private static void DeadEndMonsterFeaturesCarryDeterministicRosters()
    {
        foreach ((string themeId, int level, long seed) in new[]
        {
            ("crypt", 12, 4242L), ("ember", 25, 77L), ("frost", 45, 1234567L),
        })
        {
            DungeonFile dungeon = DungeonGenerator.Generate(
                new DungeonRequest($"dg_roster_{themeId}", themeId, 2, level, seed));
            DungeonFile again = DungeonGenerator.Generate(
                new DungeonRequest($"dg_roster_{themeId}", themeId, 2, level, seed));
            Checks.True(DungeonFileIo.ToJson(dungeon) == DungeonFileIo.ToJson(again),
                $"{themeId}: Generate is byte-identical including rosters");

            ThemeDef theme = ThemeCatalog.ById(themeId);
            int monsters = 0;
            for (int f = 0; f < dungeon.Floors.Count; f++)
            {
                foreach (FeatureEntry feature in dungeon.Floors[f].Features)
                {
                    if (feature.Kind != "monster_party")
                    {
                        Checks.True(feature.Roster is null,
                            $"{themeId} f{f}: {feature.Kind} carries no roster");
                        continue;
                    }
                    monsters++;
                    Checks.NotNull(feature.Roster, $"{themeId} f{f}: monster_party carries a roster");
                    PartyRoster roster = feature.Roster!;
                    Checks.Equal($"f{f}_{feature.X}_{feature.Y}", roster.InstanceId,
                        $"{themeId}: roster instance id is f{{floor}}_{{x}}_{{y}}");
                    Checks.Equal(feature.PartyId, roster.TemplateId,
                        $"{themeId}: roster template equals the feature party id");
                    Checks.Equal(level, roster.Level, $"{themeId}: roster level is the dungeon level");
                    PartyDef template = theme.Bands
                        .SelectMany(b => b.Parties).Single(p => p.Id == feature.PartyId);
                    Checks.Between(roster.Members.Count, template.MinSize, template.MaxSize,
                        $"{themeId}: roster size within template bounds");
                    for (int i = 0; i < roster.Members.Count; i++)
                    {
                        Checks.Equal(template.Species[i % template.Species.Count], roster.Members[i].Name,
                            $"{themeId}: member {i} cycles the template species");
                        Checks.True(!roster.Members[i].IsBoss, $"{themeId}: member {i} is not a boss");
                        Checks.NotNull(roster.Members[i].AffixIds,
                            $"{themeId}: member {i} has pre-rolled AffixIds (Phase 4 — empty = unmodified, never null)");
                        foreach (string affixId in roster.Members[i].AffixIds!)
                        {
                            Checks.NotNull(Affixes.Find(affixId),
                                $"{themeId}: member {i} stored affix id '{affixId}' resolves");
                        }
                        Checks.True(roster.Members[i].AffixIds!.Count <= 1,
                            $"{themeId}: member {i} carries at most one affix (Normal class)");
                    }
                }
            }
            Checks.True(monsters > 0, $"{themeId}: generated dungeons carry monster features ({monsters})");
        }
    }

    /// <summary>Phase 3: generated dungeons carry FormatVersion 2 and an
    /// encounter pool of <c>12 + 4 * Floors</c> band rosters — instance
    /// ids <c>enc_{ordinal}</c> for ordinals 0..size-1 (pre-shuffle
    /// positions, so the shuffled pool still holds exactly that set),
    /// levels equal to the dungeon level, sizes within template bounds,
    /// members cycling the template species, no boss flags. The pool is
    /// deterministic per request and byte-identical across regenerations.</summary>
    private static void EncounterPoolIsDeterministicAndBounded()
    {
        foreach ((string themeId, int floors, int level, long seed) in new[]
        {
            ("crypt", 1, 3, 4242L), ("ember", 2, 15, 77L), ("frost", 4, 30, 1234567L),
        })
        {
            var req = new DungeonRequest($"dg_pool_{themeId}", themeId, floors, level, seed);
            DungeonFile dungeon = DungeonGenerator.Generate(req);
            DungeonFile again = DungeonGenerator.Generate(req);
            Checks.True(DungeonFileIo.ToJson(dungeon) == DungeonFileIo.ToJson(again),
                $"{themeId}: pool generation is byte-identical across regenerations");
            Checks.Equal(2, dungeon.FormatVersion, $"{themeId}: generated files are FormatVersion 2");
            Checks.NotNull(dungeon.EncounterPool, $"{themeId}: generated files carry an encounter pool");
            IReadOnlyList<PartyRoster> pool = dungeon.EncounterPool!;
            Checks.Equal(12 + 4 * floors, pool.Count, $"{themeId}: pool size is 12 + 4 * Floors");

            ThemeDef theme = ThemeCatalog.ById(themeId);
            int bandIndex = Math.Clamp(level / 10, 0, 2);
            ThemeBand band = theme.Bands.Single(b => b.LevelBandIndex == bandIndex);
            var expectedIds = new HashSet<string>(
                Enumerable.Range(0, pool.Count).Select(i => $"enc_{i}"));
            var seenIds = new HashSet<string>();
            foreach (PartyRoster roster in pool)
            {
                Checks.True(seenIds.Add(roster.InstanceId),
                    $"{themeId}: pool instance id {roster.InstanceId} is unique");
                Checks.Equal(level, roster.Level, $"{themeId}: pool roster level is the dungeon level");
                PartyDef template = band.Parties.SingleOrDefault(p => p.Id == roster.TemplateId)
                    ?? throw new InvalidOperationException(
                        $"pool roster {roster.InstanceId} template '{roster.TemplateId}' is not in band {bandIndex}");
                Checks.Between(roster.Members.Count, template.MinSize, template.MaxSize,
                    $"{themeId}: pool roster {roster.InstanceId} size within template bounds");
                for (int i = 0; i < roster.Members.Count; i++)
                {
                    Checks.Equal(template.Species[i % template.Species.Count], roster.Members[i].Name,
                        $"{themeId}: pool roster {roster.InstanceId} member {i} cycles the template species");
                    Checks.True(!roster.Members[i].IsBoss,
                        $"{themeId}: pool roster {roster.InstanceId} member {i} is not a boss");
                    // Phase 4: pool members are pre-rolled from req.Seed.
                    Checks.NotNull(roster.Members[i].AffixIds,
                        $"{themeId}: pool roster {roster.InstanceId} member {i} AffixIds is non-null (empty = unmodified)");
                    foreach (string affixId in roster.Members[i].AffixIds!)
                    {
                        Checks.NotNull(Affixes.Find(affixId),
                            $"{themeId}: pool roster {roster.InstanceId} member {i} stored affix id '{affixId}' resolves");
                    }
                    Checks.True(roster.Members[i].AffixIds!.Count <= 1,
                        $"{themeId}: pool roster {roster.InstanceId} member {i} carries at most one affix");
                }
            }
            Checks.True(expectedIds.SetEquals(seenIds),
                $"{themeId}: pool holds exactly enc_0..enc_{pool.Count - 1} (pre-shuffle ordinals)");
        }
    }

    private static void MainPathCarvesADeterministicNonRevisitingCorridor()
    {
        // 100 seeds (seed = 0..99) on the default 24×24 grid. The generator's
        // size constants are internal, so the dimensions are literals here.
        const int width = 24;
        const int height = 24;

        for (int seed = 0; seed < 100; seed++)
        {
            var grid = new Grid(width, height);
            var rng = new SeededRng(seed);
            var (entrance, exit, path) = DungeonGenerator.CarveMainPathWithOrder(grid, rng);
            string ctx = $"seed {seed}";

            // The entrance sits on one of the four borders.
            Checks.True(
                entrance.X == 0 || entrance.X == width - 1 || entrance.Y == 0 || entrance.Y == height - 1,
                $"{ctx}: entrance {entrance} lies on a grid border");

            // Entrance ≠ exit (structural: border entrance vs the far-quadrant
            // rules; the fallback case excludes the entrance too).
            Checks.True(entrance != exit, $"{ctx}: entrance ≠ exit (entrance {entrance}, exit {exit})");

            // The exit sits inside the quadrant farthest from the entrance —
            // recomputed here with the same fixed rules (max squared distance,
            // tie → top-left → top-right → bottom-left → bottom-right; halves
            // split at Width/2 and Height/2) — OR, when the path never
            // entered that quadrant, it is the farthest walked cell from the
            // entrance (the generator's fallback case).
            (int cx, int cy) = FarthestCorner(width, height, entrance);
            int xLo = cx < width / 2 ? 0 : width / 2;
            int xHi = cx < width / 2 ? width / 2 : width;
            int yLo = cy < height / 2 ? 0 : height / 2;
            int yHi = cy < height / 2 ? height / 2 : height;
            bool exitInQuadrant =
                exit.X >= xLo && exit.X < xHi && exit.Y >= yLo && exit.Y < yHi;
            Point farthestWalked = FarthestPathCell(entrance, path);
            Checks.True(
                exitInQuadrant || exit == farthestWalked,
                $"{ctx}: exit {exit} lies inside the far quadrant (corner ({cx},{cy}), "
                    + $"x ∈ [{xLo}..{xHi}), y ∈ [{yLo}..{yHi})) or is the farthest walked cell "
                    + $"(fallback {farthestWalked})");

            // The walk never revisits a cell.
            Checks.Equal(path.Count, new HashSet<Point>(path).Count, $"{ctx}: every path cell is visited at most once");

            // The walk starts at the entrance and every consecutive pair is adjacent.
            Checks.Equal(entrance, path[0], $"{ctx}: the path starts at the entrance");
            for (int i = 1; i < path.Count; i++)
            {
                int manhattan = Math.Abs(path[i].X - path[i - 1].X) + Math.Abs(path[i].Y - path[i - 1].Y);
                if (manhattan != 1)
                {
                    Checks.Equal(1, manhattan, $"{ctx}: consecutive cells {path[i - 1]} → {path[i]} are adjacent");
                    break;
                }
            }

            // Strict per-seed length bound (v2: the coverage retry guarantees
            // ≥ 60 cells — the first attempt reaching the bound wins, else the
            // longest of the 8 attempts). The upper bound is structural: a
            // self-avoiding walk visits at most Width*Height cells.
            Checks.Between(path.Count, 60, width * height,
                $"{ctx}: main-path length ≥ 60 cells (got {path.Count})");

            // Every visited cell is painted Floor, and nothing else is painted yet —
            // so the Floor count equals the path length and no Floor cell
            // lies outside the path.
            bool everyPathCellIsFloor = true;
            foreach (Point p in path)
            {
                if (grid.Get(p.X, p.Y) != TileCode.Floor)
                {
                    everyPathCellIsFloor = false;
                    break;
                }
            }
            Checks.True(everyPathCellIsFloor, $"{ctx}: every path cell is painted Floor");

            int floorCount = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (grid.Get(x, y) == TileCode.Floor)
                    {
                        floorCount++;
                    }
                }
            }
            Checks.Equal(path.Count, floorCount, $"{ctx}: no Floor cells outside the path (Floor count == path length)");

            // Determinism: the same seed twice yields the identical carve.
            var grid2 = new Grid(width, height);
            var (entrance2, exit2, path2) = DungeonGenerator.CarveMainPathWithOrder(grid2, new SeededRng(seed));
            Checks.Equal(entrance, entrance2, $"{ctx}: the entrance is deterministic for a repeated seed");
            Checks.Equal(exit, exit2, $"{ctx}: the exit is deterministic for a repeated seed");
            Checks.True(path.SequenceEqual(path2), $"{ctx}: the carved path is deterministic for a repeated seed");
            Checks.True(grid.ToRowStrings().SequenceEqual(grid2.ToRowStrings()),
                $"{ctx}: the carved grid is deterministic for a repeated seed");
        }
    }

    // T2.2 — branches + dead ends (spec §12.2 step 2).
    private static void BranchesCarveAtLeastThreeDeadEndsDeterministically()
    {
        // 100 seeds (seed = 0..99) on the default 24×24 grid: carve the main
        // path, then branches + dead ends. The dead-end list must hold ≥ 3
        // cells per seed (strict — the force-spawn top-up and the
        // pocket-stub pass already ran), match an independent degree-1 scan
        // of the final grid, keep branch cells disjoint from the main path,
        // and repeat identically for a repeated seed.
        const int width = 24;
        const int height = 24;

        for (int seed = 0; seed < 100; seed++)
        {
            var grid = new Grid(width, height);
            var rng = new SeededRng(seed);
            var (entrance, exit, pathOrder) = DungeonGenerator.CarveMainPathWithOrder(grid, rng);
            string ctx = $"seed {seed}";

            // The shared visited set starts as the main path; CarveBranches
            // mutates it (every branch / force-spawn cell is added).
            var pathSet = new HashSet<Point>(pathOrder);
            var visited = new HashSet<Point>(pathOrder);
            IReadOnlyList<Point> deadEnds =
                DungeonGenerator.CarveBranches(grid, rng, pathOrder, exit, visited);

            // Strict per-seed bound: ≥ 3 dead ends.
            Checks.True(deadEnds.Count >= 3,
                $"{ctx}: ≥ 3 dead ends after the branch carve (got {deadEnds.Count})");

            // Independent degree-1 scan of the final grid: walkable cells with
            // exactly one walkable orthogonal neighbor, entrance/exit
            // excluded — set equality with the returned list (no duplicates).
            var expected = new HashSet<Point>();
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var cell = new Point(x, y);
                    if (cell == entrance || cell == exit) { continue; }
                    if (!grid.IsWalkable(x, y)) { continue; }
                    int degree = 0;
                    foreach (var (nx, ny) in grid.Neighbors4(x, y))
                    {
                        if (grid.IsWalkable(nx, ny)) { degree++; }
                    }
                    if (degree == 1) { expected.Add(cell); }
                }
            }
            Checks.Equal(expected.Count, deadEnds.Count,
                $"{ctx}: dead-end count matches the independent scan (returned {deadEnds.Count}, scanned {expected.Count})");
            foreach (Point de in deadEnds)
            {
                Checks.True(expected.Contains(de), $"{ctx}: dead end {de} lies in the independent scan");
            }

            // Every dead end is a Floor cell (walkable) — T2.3 lands features here.
            foreach (Point de in deadEnds)
            {
                Checks.True(grid.Get(de.X, de.Y) == TileCode.Floor && grid.IsWalkable(de.X, de.Y),
                    $"{ctx}: dead end {de} is a Floor cell");
            }

            // Branch cells = visited after minus visited before: disjoint from
            // the main path, in bounds, and painted Floor.
            var branchCells = new HashSet<Point>();
            foreach (Point cell in visited)
            {
                if (!pathSet.Contains(cell)) { branchCells.Add(cell); }
            }
            Checks.Equal(pathOrder.Count + branchCells.Count, visited.Count,
                $"{ctx}: visited = main path + disjoint branch cells (no duplicates)");
            foreach (Point cell in branchCells)
            {
                Checks.True(!pathSet.Contains(cell), $"{ctx}: branch cell {cell} ∉ main path");
                Checks.True(grid.InBounds(cell.X, cell.Y), $"{ctx}: branch cell {cell} lies in bounds");
                Checks.True(grid.Get(cell.X, cell.Y) == TileCode.Floor,
                    $"{ctx}: branch cell {cell} is painted Floor");
            }

            // Determinism: the same seed twice → identical dead-end list and grid.
            var grid2 = new Grid(width, height);
            var rng2 = new SeededRng(seed);
            var (entrance2, exit2, pathOrder2) = DungeonGenerator.CarveMainPathWithOrder(grid2, rng2);
            var visited2 = new HashSet<Point>(pathOrder2);
            var deadEnds2 = DungeonGenerator.CarveBranches(grid2, rng2, pathOrder2, exit2, visited2);
            Checks.True(deadEnds.SequenceEqual(deadEnds2),
                $"{ctx}: the dead-end list is deterministic for a repeated seed");
            Checks.True(grid.ToRowStrings().SequenceEqual(grid2.ToRowStrings()),
                $"{ctx}: the carved grid is deterministic for a repeated seed");
        }
    }

    // T2.3 — dead-end features (spec Appendix A.1 step 3, weighted table).
    private static void DeadEndFeaturesAreWeightedIntactAndDeterministic()
    {
        WeightedTableAndIntegrityOverRealPipelines(); // card a + b
        BandMappingClampsTheDungeonLevelToBands();    // card c
        FeaturePlacementIsDeterministic();            // card d
    }

    /// <summary>
    /// Real-pipeline weight distribution + per-feature integrity (T2.3 card
    /// a + b): seeds 0.. (cap 150) on the 24×24 grid, carving the main path +
    /// branches to collect dead ends until ≥ 300 have accumulated; themes
    /// rotate deterministically (<c>ThemeCatalog.V1[seed % 3]</c>) and the
    /// dungeon level rotates through {3, 12, 25, 45, 75} (exercising the band
    /// clamping). Each category's observed share must sit within ±8
    /// percentage points of its table weight (40/25/15/10/10); every feature
    /// must carry its category's fields (monster level + a party id resolving
    /// in the clamped band, a chest item id from the theme's MERGED pool —
    /// ItemPool ++ the clamped band's gear ladder, M14 D14-5 — decor bare);
    /// every feature's tile must match its kind; door/teleport cells must
    /// carry their tile and produce no entry; and no cell outside the dead
    /// ends may change.
    /// </summary>
    private static void WeightedTableAndIntegrityOverRealPipelines()
    {
        const int width = 24;
        const int height = 24;
        int[] levels = [3, 12, 25, 45, 75];

        int monsters = 0, chests = 0, doors = 0, teleports = 0, decors = 0, gearChests = 0;
        int accumulated = 0;
        for (int seed = 0; accumulated < 300 && seed < 150; seed++)
        {
            var grid = new Grid(width, height);
            var rng = new SeededRng(seed);
            var (_, exit, pathOrder) = DungeonGenerator.CarveMainPathWithOrder(grid, rng);
            var visited = new HashSet<Point>(pathOrder);
            IReadOnlyList<Point> deadEnds =
                DungeonGenerator.CarveBranches(grid, rng, pathOrder, exit, visited);
            string ctx = $"seed {seed}";

            // Pre-placement snapshot: the "no other cell touched" check
            // compares the row strings cell by cell afterwards.
            string[] rowsBefore = grid.ToRowStrings();

            ThemeDef theme = ThemeCatalog.V1[seed % ThemeCatalog.V1.Count];
            int level = levels[seed % levels.Length];
            IReadOnlyList<FeatureEntry> features =
                DungeonGenerator.PlaceDeadEndFeatures(grid, deadEnds, rng, theme, level);

            // Band + pool expectations recomputed here (the clamp mirrored).
            int bandIndex = Math.Clamp(level / 10, 0, 2);
            var bandPartyIds = new HashSet<string>(
                theme.Bands.First(b => b.LevelBandIndex == bandIndex).Parties.Select(p => p.Id));
            // M14 D14-5: the chest pool widened to the merged set — the
            // theme ItemPool ++ the clamped band's gear ladder.
            var gearPool = new HashSet<string>(theme.GearPools[bandIndex]);
            var itemPool = new HashSet<string>(theme.ItemPool.Concat(gearPool));

            // Per-feature integrity, counted by kind (the entries cover the
            // monster/chest/decor categories; doors/teleports are tile-only
            // and counted in the tile scan below).
            foreach (FeatureEntry feature in features)
            {
                Checks.True(feature.Kind is "monster_party" or "chest" or "decor",
                    $"{ctx}: feature kind '{feature.Kind}' is one of monster_party/chest/decor");
                TileCode tile = grid.Get(feature.X, feature.Y);
                switch (feature.Kind)
                {
                    case "monster_party":
                        monsters++;
                        Checks.Equal((int?)level, feature.Level,
                            $"{ctx}: monster party carries the dungeon level {level}");
                        Checks.True(bandPartyIds.Contains(feature.PartyId ?? ""),
                            $"{ctx}: party id '{feature.PartyId}' resolves in band {bandIndex} of theme '{theme.Id}'");
                        Checks.True(feature.ItemId is null,
                            $"{ctx}: monster party carries no item id");
                        Checks.Equal(TileCode.MonsterSpawn, tile,
                            $"{ctx}: monster party at ({feature.X},{feature.Y}) sits on the MonsterSpawn tile");
                        break;
                    case "chest":
                        chests++;
                        if (gearPool.Contains(feature.ItemId ?? ""))
                        {
                            gearChests++; // M14 D14-5: the gear ladder is live
                        }

                        Checks.True(feature.Level is null && feature.PartyId is null,
                            $"{ctx}: chest carries no level/party");
                        Checks.True(itemPool.Contains(feature.ItemId ?? ""),
                            $"{ctx}: chest item '{feature.ItemId}' lies in theme '{theme.Id}' merged pool");
                        Checks.Equal(TileCode.Chest, tile,
                            $"{ctx}: chest at ({feature.X},{feature.Y}) sits on the Chest tile");
                        break;
                    case "decor":
                        decors++;
                        Checks.True(feature.Level is null && feature.PartyId is null && feature.ItemId is null,
                            $"{ctx}: decor carries no level/party/item");
                        Checks.Equal(TileCode.Decor, tile,
                            $"{ctx}: decor at ({feature.X},{feature.Y}) sits on the Decor tile");
                        break;
                }
            }

            // Tile scan over the dead ends: the door/teleport counts
            // (tile-only categories) — every dead-end cell must end on a
            // category tile.
            var deadEndSet = new HashSet<Point>(deadEnds);
            int doorTiles = 0, teleportTiles = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    var cell = new Point(x, y);
                    if (!deadEndSet.Contains(cell)) { continue; }
                    switch (grid.Get(x, y))
                    {
                        case TileCode.MonsterSpawn:
                        case TileCode.Chest:
                        case TileCode.Decor:
                            break; // counted via the feature entries above
                        case TileCode.LockedDoor:
                            doorTiles++;
                            break;
                        case TileCode.Teleport:
                            teleportTiles++;
                            break;
                        default:
                            Checks.True(false,
                                $"{ctx}: dead end {cell} ends on a feature tile (got {grid.Get(x, y)})");
                            break;
                    }
                }
            }
            doors += doorTiles;
            teleports += teleportTiles;

            // Total accounting: every dead end produced exactly one category
            // — an entry (monster/chest/decor) or a door/teleport tile.
            Checks.Equal(deadEnds.Count, features.Count + doorTiles + teleportTiles,
                $"{ctx}: entries + door/teleport tiles == dead-end count");

            // Nothing outside the dead-end cells changed.
            string[] rowsAfter = grid.ToRowStrings();
            int changedOutside = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (rowsBefore[y][x] != rowsAfter[y][x] && !deadEndSet.Contains(new Point(x, y)))
                    {
                        changedOutside++;
                    }
                }
            }
            Checks.Equal(0, changedOutside, $"{ctx}: no cell outside the dead ends changed");

            accumulated += deadEnds.Count;
        }

        // ≥ 300 dead ends accumulated within the seed cap…
        Checks.True(accumulated >= 300,
            $"T2.3 distribution: ≥ 300 dead ends accumulated (got {accumulated})");

        // …and at least one chest actually drew from the gear ladder
        // (M14 D14-5 — the merged pool is live, not dead weight).
        Checks.True(gearChests > 0,
            $"T2.3 distribution: ≥ 1 gear chest observed (got {gearChests})");

        // …and each category's share sits within ±8pp of its table weight.
        AssertWeightShare("monster spawn", monsters, accumulated, 40);
        AssertWeightShare("chest", chests, accumulated, 25);
        AssertWeightShare("locked door", doors, accumulated, 15);
        AssertWeightShare("teleport", teleports, accumulated, 10);
        AssertWeightShare("decor", decors, accumulated, 10);
    }

    /// <summary>
    /// Band-mapping unit checks (T2.3 card c): the POC band index
    /// <c>clamp(level / 10, 0, 2)</c> — 9→0, 10→1, 29→2, 30→2 (clamped),
    /// 75→2, 100→2 — verified through the public surface only: for each test
    /// level, seeds are carved and placed (50 seeds, every monster feature
    /// checked) and each party id must resolve within the band the clamp
    /// selects (the v1 bands' party-id sets are disjoint, so membership pins
    /// the mapping).
    /// </summary>
    private static void BandMappingClampsTheDungeonLevelToBands()
    {
        const int width = 24;
        const int height = 24;
        int[] testLevels = [9, 10, 29, 30, 75, 100];
        int[] expectedBands = [0, 1, 2, 2, 2, 2];

        ThemeDef theme = ThemeCatalog.V1[0]; // crypt — bands 0..2 all exist
        for (int i = 0; i < testLevels.Length; i++)
        {
            int level = testLevels[i];
            int expectedBand = expectedBands[i];
            string ctx = $"level {level} → band {expectedBand}";

            var bandPartyIds = new HashSet<string>(
                theme.Bands.First(b => b.LevelBandIndex == expectedBand).Parties.Select(p => p.Id));

            int monstersFound = 0;
            for (int seed = 0; seed < 50; seed++)
            {
                var grid = new Grid(width, height);
                var rng = new SeededRng(seed);
                var (_, exit, pathOrder) = DungeonGenerator.CarveMainPathWithOrder(grid, rng);
                var visited = new HashSet<Point>(pathOrder);
                IReadOnlyList<Point> deadEnds =
                    DungeonGenerator.CarveBranches(grid, rng, pathOrder, exit, visited);
                IReadOnlyList<FeatureEntry> features =
                    DungeonGenerator.PlaceDeadEndFeatures(grid, deadEnds, rng, theme, level);

                foreach (FeatureEntry feature in features)
                {
                    if (feature.Kind != "monster_party") { continue; }
                    monstersFound++;
                    Checks.True(bandPartyIds.Contains(feature.PartyId ?? ""),
                        $"{ctx}: party id '{feature.PartyId}' (seed {seed}) resolves in band {expectedBand}");
                }
            }

            Checks.True(monstersFound > 0,
                $"{ctx}: found monster features to verify within 50 seeds (got {monstersFound})");
        }
    }

    /// <summary>
    /// Placement determinism (T2.3 card d): the same grid state (re-built
    /// from a row-string snapshot of the carved floor) + the same rng seed +
    /// the same theme/level produce identical feature entries AND identical
    /// grid rows (<see cref="Grid.ToRowStrings"/>).
    /// </summary>
    private static void FeaturePlacementIsDeterministic()
    {
        const int width = 24;
        const int height = 24;
        int[] levels = [3, 12, 25, 45, 75];

        for (int seed = 0; seed < 10; seed++)
        {
            var grid = new Grid(width, height);
            var rng = new SeededRng(seed);
            var (_, exit, pathOrder) = DungeonGenerator.CarveMainPathWithOrder(grid, rng);
            var visited = new HashSet<Point>(pathOrder);
            IReadOnlyList<Point> deadEnds =
                DungeonGenerator.CarveBranches(grid, rng, pathOrder, exit, visited);
            string ctx = $"seed {seed}";

            ThemeDef theme = ThemeCatalog.V1[seed % ThemeCatalog.V1.Count];
            int level = levels[seed % levels.Length];

            // The carved state (pre-placement) — the shared starting state.
            string[] carvedRows = grid.ToRowStrings();

            // Run A: place onto the carved grid with a fresh rng.
            var rngA = new SeededRng(seed);
            IReadOnlyList<FeatureEntry> featuresA =
                DungeonGenerator.PlaceDeadEndFeatures(grid, deadEnds, rngA, theme, level);
            string[] rowsA = grid.ToRowStrings();

            // Run B: rebuild the SAME grid state from the snapshot, place
            // again with the same seed / theme / level.
            var gridB = Grid.FromRowStrings(carvedRows);
            var rngB = new SeededRng(seed);
            IReadOnlyList<FeatureEntry> featuresB =
                DungeonGenerator.PlaceDeadEndFeatures(gridB, deadEnds, rngB, theme, level);
            string[] rowsB = gridB.ToRowStrings();

            Checks.True(featuresA.SequenceEqual(featuresB),
                $"{ctx}: identical feature entries for a repeated placement");
            Checks.True(rowsA.SequenceEqual(rowsB),
                $"{ctx}: identical grid rows for a repeated placement");
        }
    }

    // T2.4 — rooms (spec Appendix A.1 step 4: "at intervals the walk clears
    // a 3×3 room (set-piece battles, boss arenas)").
    private static void RoomsCarveBlocksPreserveFeaturesAndCadenceDeterministically()
    {
        RoomsOverRealPipelinesPreserveFeaturesAndMeasureChurn(); // card a (+ churn measurement)
        PlantedFeaturesSurviveRoomCarve();                        // card b
        RoomCarvesAreCadenceBoundAndDeterministic();              // card c
    }

    /// <summary>
    /// Real-pipeline room carve (T2.4 card a): seeds 0..99 on the 24×24
    /// grid, running the full pipeline (path → branches → features → rooms)
    /// with the theme/level rotation of the T2.3 distribution test. Per
    /// seed: ≥ 1 room carved; distinct centers; every center's clipped 3×3
    /// block holds no Wall post-carve; the row-string snapshot diff shows
    /// every changed cell went Wall → Floor and nothing else changed; every
    /// T2.3 feature tile is intact (entries keep their kind's tile, every
    /// dead-end cell keeps one of the five category tiles); the visited set
    /// is untouched.
    /// </summary>
    /// <remarks>
    /// Churn measurement (orchestrator clarification #5 — REPORTED, never
    /// asserted): rooms carry no dead-end-adjacency protection, so a room
    /// can raise an adjacent degree-1 cell's degree and destroy a dead end.
    /// The pre-/post-room degree-1 counts over the 100 seeds feed the T5.4
    /// acceptance decision (≥ 3 dead ends) — printed as a summary plus the
    /// rooms-per-floor distribution.
    /// </remarks>
    private static void RoomsOverRealPipelinesPreserveFeaturesAndMeasureChurn()
    {
        const int width = 24;
        const int height = 24;
        int[] levels = [3, 12, 25, 45, 75];

        // Churn measurement accumulators (reported only — see remarks).
        int seedsLostDeadEnds = 0;
        int maxLoss = 0;
        int minFinalDeadEnds = int.MaxValue;
        var roomsCounts = new List<int>();
        var lostDetails = new List<string>();

        for (int seed = 0; seed < 100; seed++)
        {
            var grid = new Grid(width, height);
            var rng = new SeededRng(seed);
            var (entrance, exit, pathOrder) = DungeonGenerator.CarveMainPathWithOrder(grid, rng);
            var visited = new HashSet<Point>(pathOrder);
            IReadOnlyList<Point> deadEnds =
                DungeonGenerator.CarveBranches(grid, rng, pathOrder, exit, visited);

            ThemeDef theme = ThemeCatalog.V1[seed % ThemeCatalog.V1.Count];
            int level = levels[seed % levels.Length];
            IReadOnlyList<FeatureEntry> features =
                DungeonGenerator.PlaceDeadEndFeatures(grid, deadEnds, rng, theme, level);
            string ctx = $"seed {seed}";

            // Pre-room state: dead-end count, row snapshot for the diff,
            // visited-set size (rooms must not mutate it).
            int deadEndsBefore = CountDegreeOnes(grid, entrance, exit);
            string[] rowsBefore = grid.ToRowStrings();
            int visitedCountBefore = visited.Count;

            IReadOnlyList<Point> rooms = DungeonGenerator.CarveRooms(grid, rng, pathOrder);

            // ≥ 1 room per seed: paths run ≥ 60 cells and the cadence
            // threshold is ≤ 16, so the first hit always lands inside the path.
            Checks.True(rooms.Count >= 1, $"{ctx}: ≥ 1 room carved (got {rooms.Count})");

            // Room centers are distinct (the walk never revisits a cell).
            Checks.Equal(rooms.Count, new HashSet<Point>(rooms).Count,
                $"{ctx}: room centers are distinct");

            // Every room center's clipped 3×3 block contains no Wall
            // post-carve (the card's strict verify — no churn protection).
            foreach (Point center in rooms)
            {
                for (int y = center.Y - 1; y <= center.Y + 1; y++)
                {
                    for (int x = center.X - 1; x <= center.X + 1; x++)
                    {
                        if (grid.InBounds(x, y))
                        {
                            Checks.True(grid.IsWalkable(x, y),
                                $"{ctx}: room center {center}'s block cell ({x},{y}) is not Wall post-carve");
                        }
                    }
                }
            }

            // Snapshot diff: every cell CarveRooms changed went Wall →
            // Floor, and nothing else changed (cell-by-cell row compare).
            string[] rowsAfter = grid.ToRowStrings();
            int badChanges = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    char before = rowsBefore[y][x];
                    char after = rowsAfter[y][x];
                    if (before != after && (before != '#' || after != '.'))
                    {
                        badChanges++;
                    }
                }
            }
            Checks.Equal(0, badChanges,
                $"{ctx}: every changed cell went Wall → Floor and nothing else changed ({badChanges} violation(s))");

            // Feature tiles intact post-rooms: every entry keeps its
            // kind's tile, and every dead-end cell still carries one of the
            // five category tiles (doors/teleports are tile-only).
            foreach (FeatureEntry feature in features)
            {
                TileCode tile = grid.Get(feature.X, feature.Y);
                bool matches = feature.Kind switch
                {
                    "monster_party" => tile == TileCode.MonsterSpawn,
                    "chest" => tile == TileCode.Chest,
                    "decor" => tile == TileCode.Decor,
                    _ => false,
                };
                Checks.True(matches,
                    $"{ctx}: feature '{feature.Kind}' at ({feature.X},{feature.Y}) keeps its kind's tile (got {tile})");
            }
            foreach (Point deadEnd in deadEnds)
            {
                TileCode tile = grid.Get(deadEnd.X, deadEnd.Y);
                Checks.True(tile is TileCode.MonsterSpawn or TileCode.Chest or TileCode.LockedDoor
                        or TileCode.Teleport or TileCode.Decor,
                    $"{ctx}: dead end {deadEnd} keeps its feature tile post-rooms (got {tile})");
            }

            // CarveRooms never reads or mutates the visited set.
            Checks.Equal(visitedCountBefore, visited.Count,
                $"{ctx}: CarveRooms leaves the visited set untouched");

            // Churn measurement (reported, not asserted): the degree-1 scan
            // before vs after rooms.
            int deadEndsAfter = CountDegreeOnes(grid, entrance, exit);
            roomsCounts.Add(rooms.Count);
            if (deadEndsAfter < deadEndsBefore)
            {
                seedsLostDeadEnds++;
                maxLoss = Math.Max(maxLoss, deadEndsBefore - deadEndsAfter);
                lostDetails.Add($"seed {seed}: {deadEndsBefore} → {deadEndsAfter}");
            }
            minFinalDeadEnds = Math.Min(minFinalDeadEnds, deadEndsAfter);
        }

        // Churn + rooms-per-floor report (orchestrator clarification #5 —
        // data for the T5.4 acceptance decision, not an assertion).
        foreach (string detail in lostDetails)
        {
            Console.WriteLine($"[T2.4 churn] {detail}");
        }
        Console.WriteLine($"[T2.4 churn] seeds losing ≥ 1 dead end to rooms: {seedsLostDeadEnds}/100 · "
            + $"max loss {maxLoss} · min final dead-end count {minFinalDeadEnds}");
        int totalRooms = roomsCounts.Sum();
        string histogram = string.Join(" · ", roomsCounts
            .GroupBy(n => n)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}:{g.Count()}"));
        Console.WriteLine($"[T2.4 rooms] rooms per floor over 100 seeds: total {totalRooms}, "
            + $"min {roomsCounts.Min()}, max {roomsCounts.Max()}, avg {totalRooms / 100.0:F2} · histogram {histogram}");
    }

    /// <summary>
    /// Planted-feature hand-built grid (T2.4 card b): a 17×7 grid, all Wall
    /// except one carved horizontal corridor (row y=3, x=0..16 — 17 cells,
    /// so the cadence threshold ≤ 16 always hits: the first center index is
    /// threshold−1 ∈ [9..15], and a second room would need ≥ 9+10 = 19 > 16,
    /// i.e. exactly one room per any seed). Feature tiles are planted within
    /// 1 cell of the corridor ('C' above, 'M' below, x = 8..16 — covering
    /// every possible first-center block): the room must preserve them and
    /// clear its block's walls to Floor.
    /// </summary>
    private static void PlantedFeaturesSurviveRoomCarve()
    {
        const int width = 17;
        const int height = 7;
        const int corridorY = 3;

        var grid = new Grid(width, height);
        var corridor = new List<Point>();
        for (int x = 0; x < width; x++)
        {
            grid.Set(x, corridorY, TileCode.Floor);
            corridor.Add(new Point(x, corridorY));
        }

        // Plant the features within 1 cell of the corridor, at every x in
        // [8..16] so any possible room-center block (center x ∈ [9..15],
        // block x ∈ [center−1..center+1] ⊆ [8..16]) contains planted tiles.
        var planted = new List<(Point Cell, TileCode Tile)>();
        for (int x = 8; x < width; x++)
        {
            grid.Set(x, corridorY - 1, TileCode.Chest);
            grid.Set(x, corridorY + 1, TileCode.MonsterSpawn);
            planted.Add((new Point(x, corridorY - 1), TileCode.Chest));
            planted.Add((new Point(x, corridorY + 1), TileCode.MonsterSpawn));
        }

        string ctx = "planted-feature grid";
        IReadOnlyList<Point> rooms = DungeonGenerator.CarveRooms(grid, new SeededRng(42), corridor);

        // The corridor is 17 cells → the cadence guarantees exactly one room.
        Checks.Equal(1, rooms.Count, $"{ctx}: exactly one room carved on the 17-cell corridor (got {rooms.Count})");
        foreach (Point center in rooms)
        {
            bool onCorridor = corridor.Any(c => c == center);
            Checks.True(onCorridor, $"{ctx}: room center {center} lies on the corridor");
            int centerIndex = corridor.FindIndex(c => c == center);
            Checks.Between(centerIndex, 9, 15,
                $"{ctx}: room center index {centerIndex} lies in the cadence window [9..15]");
        }

        // Planted tiles survive the carve.
        foreach ((Point cell, TileCode tile) in planted)
        {
            Checks.Equal(tile, grid.Get(cell.X, cell.Y),
                $"{ctx}: planted {tile} at ({cell.X},{cell.Y}) survives the room carve");
        }

        // The room block: no Wall remains; every previously-Wall block cell
        // became Floor; the block still contains planted tiles (the test's
        // own premise — the plantings sit inside the room candidate).
        foreach (Point center in rooms)
        {
            int plantedInBlock = 0;
            for (int y = center.Y - 1; y <= center.Y + 1; y++)
            {
                for (int x = center.X - 1; x <= center.X + 1; x++)
                {
                    if (!grid.InBounds(x, y)) { continue; }
                    TileCode tile = grid.Get(x, y);
                    Checks.True(tile != TileCode.Wall,
                        $"{ctx}: room center {center}'s block cell ({x},{y}) is not Wall post-carve");
                    Checks.True(tile is TileCode.Floor or TileCode.Chest or TileCode.MonsterSpawn,
                        $"{ctx}: room center {center}'s block cell ({x},{y}) is Floor or a planted feature (got {tile})");
                    if (planted.Any(p => p.Cell == new Point(x, y)))
                    {
                        plantedInBlock++;
                    }
                }
            }
            Checks.True(plantedInBlock > 0,
                $"{ctx}: room center {center}'s block contains planted feature tiles (premise check)");
        }
    }

    /// <summary>
    /// Cadence + determinism (T2.4 card c): seeds 0..19 on the 24×24 grid,
    /// running the full pipeline (path → branches → features → rooms) twice
    /// per seed — identical room centers AND identical grid rows for a
    /// repeated seed. The room centers are path cells (∈ pathOrder) and
    /// consecutive centers sit ≥ 10 path indices apart (the cadence's
    /// threshold is ≥ 10; the first center lands at index threshold−1,
    /// subsequent ones at +threshold each).
    /// </summary>
    private static void RoomCarvesAreCadenceBoundAndDeterministic()
    {
        const int width = 24;
        const int height = 24;

        for (int seed = 0; seed < 20; seed++)
        {
            string ctx = $"seed {seed}";

            // Run A: the full pipeline once.
            var gridA = new Grid(width, height);
            var rngA = new SeededRng(seed);
            var (_, exitA, pathOrderA) = DungeonGenerator.CarveMainPathWithOrder(gridA, rngA);
            var visitedA = new HashSet<Point>(pathOrderA);
            IReadOnlyList<Point> deadEndsA =
                DungeonGenerator.CarveBranches(gridA, rngA, pathOrderA, exitA, visitedA);
            ThemeDef themeA = ThemeCatalog.V1[seed % ThemeCatalog.V1.Count];
            DungeonGenerator.PlaceDeadEndFeatures(gridA, deadEndsA, rngA, themeA, 12);
            IReadOnlyList<Point> roomsA = DungeonGenerator.CarveRooms(gridA, rngA, pathOrderA);
            string[] rowsA = gridA.ToRowStrings();

            // Run B: the SAME pipeline again with a fresh rng of the same seed.
            var gridB = new Grid(width, height);
            var rngB = new SeededRng(seed);
            var (_, exitB, pathOrderB) = DungeonGenerator.CarveMainPathWithOrder(gridB, rngB);
            var visitedB = new HashSet<Point>(pathOrderB);
            IReadOnlyList<Point> deadEndsB =
                DungeonGenerator.CarveBranches(gridB, rngB, pathOrderB, exitB, visitedB);
            ThemeDef themeB = ThemeCatalog.V1[seed % ThemeCatalog.V1.Count];
            DungeonGenerator.PlaceDeadEndFeatures(gridB, deadEndsB, rngB, themeB, 12);
            IReadOnlyList<Point> roomsB = DungeonGenerator.CarveRooms(gridB, rngB, pathOrderB);
            string[] rowsB = gridB.ToRowStrings();

            Checks.True(roomsA.SequenceEqual(roomsB),
                $"{ctx}: identical room centers for a repeated seed");
            Checks.True(rowsA.SequenceEqual(rowsB),
                $"{ctx}: identical grid rows for a repeated seed");

            // Centers are path cells; consecutive centers are spaced ≥ 10
            // path indices apart (the cadence bound — documented: the
            // threshold draw is ≥ 10 and the counter resets per room).
            var indexByCell = new Dictionary<Point, int>();
            for (int i = 0; i < pathOrderA.Count; i++)
            {
                indexByCell[pathOrderA[i]] = i;
            }
            foreach (Point center in roomsA)
            {
                Checks.True(indexByCell.ContainsKey(center),
                    $"{ctx}: room center {center} is a path cell");
            }
            for (int i = 1; i < roomsA.Count; i++)
            {
                int gap = indexByCell[roomsA[i]] - indexByCell[roomsA[i - 1]];
                Checks.True(gap >= 10,
                    $"{ctx}: consecutive room centers are ≥ 10 path steps apart (gap {gap})");
            }
        }
    }

    // Post-room dead-end top-up (orchestrator follow-up to T2.4): the churn
    // measurement above settled it — rooms destroy dead ends on ~24% of
    // seeds, so rooms stay pristine and EnsureMinimumDeadEnds repairs the
    // §21.1 ≥ 3 bound after the room phase.
    private static void PostRoomTopUpRepairsTheDeadEndBoundDeterministically()
    {
        TopUpOverRealPipelinesRepairsTheBound();   // card a (+ b folded in)
        TopUpIsDeterministic();                    // card c
        TopUpGuardAcceptsSufficientAndEmptyGrids(); // card d
    }

    /// <summary>
    /// Real-pipeline top-up (top-up card a + b — one shared 100-seed run,
    /// mirroring the T2.3 a+b pattern): seeds 0..99 on the 24×24 grid run
    /// the full pipeline (path → branches → features → rooms →
    /// EnsureMinimumDeadEnds), with the theme/level rotation of the T2.3
    /// distribution test. Per-seed STRICT assertions: the dead-end count is
    /// ≥ 3 after top-up (the §21.1 bound — a failing seed fails the suite;
    /// never weakened); the returned list matches an independent post-scan;
    /// every cell the top-up changed went Wall → Floor and nothing else
    /// changed (card b — rooms stay pristine: room cells and feature tiles
    /// are non-Wall and untouched); and every pre-existing dead end
    /// (pre-top-up degree-1 scan excluding entrance/exit) is still degree-1
    /// walkable after top-up (card b — churn protection verified
    /// empirically).
    /// </summary>
    /// <remarks>
    /// Measurements (Console.WriteLine, compact): seeds needing top-up
    /// (pre-count &lt; 3), the counted-attempt distribution (via the
    /// faithful replay oracle <see cref="ReplayTopUpPhase"/>, cross-checked
    /// against the real call per seed), final min/median/max, cap-exit /
    /// no-roots / streak-cap / pocket-stub counts, churn events, and total
    /// cells painted.
    /// </remarks>
    private static void TopUpOverRealPipelinesRepairsTheBound()
    {
        const int width = 24;
        const int height = 24;
        const int minDeadEnds = 3; // MinDeadEnds is internal — literal, as everywhere in this suite
        int[] levels = [3, 12, 25, 45, 75];

        // Measurement accumulators.
        int seedsNeedingTopUp = 0;
        int churnEvents = 0;
        int totalPainted = 0;
        var attempts = new List<int>(); // counted attempts per seed (0 = no top-up needed)
        var finalCounts = new List<int>();
        int capExits = 0;  // replay ran the full 20-attempt cap (MaxForceSpawns is internal — literal)
        int noRoots = 0;   // replay found no qualifying roots
        int streakExits = 0; // replay hit the consecutive-free-retry streak cap
        int stubsPainted = 0; // pocket stubs painted by the replay's stub pass

        for (int seed = 0; seed < 100; seed++)
        {
            var grid = new Grid(width, height);
            var rng = new SeededRng(seed);
            var (entrance, exit, pathOrder) = DungeonGenerator.CarveMainPathWithOrder(grid, rng);
            var visited = new HashSet<Point>(pathOrder);
            IReadOnlyList<Point> deadEnds =
                DungeonGenerator.CarveBranches(grid, rng, pathOrder, exit, visited);

            ThemeDef theme = ThemeCatalog.V1[seed % ThemeCatalog.V1.Count];
            int level = levels[seed % levels.Length];
            DungeonGenerator.PlaceDeadEndFeatures(grid, deadEnds, rng, theme, level);
            DungeonGenerator.CarveRooms(grid, rng, pathOrder);
            string ctx = $"seed {seed}";

            // Pre-top-up state: rows snapshot + the degree-1 list.
            string[] rowsBefore = grid.ToRowStrings();
            List<Point> preDeadEnds = ScanDegreeOneCells(grid, entrance, exit);

            // The real call — the rng continues its pipeline stream.
            IReadOnlyList<Point> finalDeadEnds =
                DungeonGenerator.EnsureMinimumDeadEnds(grid, rng, entrance, exit, minDeadEnds);

            // Card a (strict): ≥ 3 dead ends after top-up.
            Checks.True(finalDeadEnds.Count >= minDeadEnds,
                $"{ctx}: ≥ {minDeadEnds} dead ends after top-up (got {finalDeadEnds.Count})");

            // The returned list matches an independent post-scan (row-major).
            Checks.True(ScanDegreeOneCells(grid, entrance, exit).SequenceEqual(finalDeadEnds),
                $"{ctx}: returned dead-end list matches the independent post-scan");

            // Card b: pristine diff — every changed cell went Wall → Floor
            // (rooms already ran; their changes are in rowsBefore).
            string[] rowsAfter = grid.ToRowStrings();
            int badChanges = 0;
            int painted = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    char before = rowsBefore[y][x];
                    char after = rowsAfter[y][x];
                    if (before == after) { continue; }
                    painted++;
                    if (before != '#' || after != '.') { badChanges++; }
                }
            }
            Checks.Equal(0, badChanges,
                $"{ctx}: every top-up-changed cell went Wall → Floor ({badChanges} violation(s))");
            totalPainted += painted;

            // Card b: churn protection — every pre-existing dead end
            // survives as degree-1 walkable.
            foreach (Point de in preDeadEnds)
            {
                bool survived = grid.IsWalkable(de.X, de.Y) && WalkableDegree(grid, de) == 1;
                Checks.True(survived,
                    $"{ctx}: pre-existing dead end {de} survives top-up as degree-1 walkable");
                if (!survived) { churnEvents++; }
            }

            // Measurements.
            finalCounts.Add(finalDeadEnds.Count);
            if (preDeadEnds.Count < minDeadEnds)
            {
                seedsNeedingTopUp++;

                // Counted-attempt measurement: the replay oracle mirrors the
                // documented loop exactly; rebuilt pipeline state (same seed
                // → identical rng stream) + cross-check against the real call.
                var gridB = new Grid(width, height);
                var rngB = new SeededRng(seed);
                var (entranceB, exitB, pathOrderB) = DungeonGenerator.CarveMainPathWithOrder(gridB, rngB);
                var visitedB = new HashSet<Point>(pathOrderB);
                var deadEndsB = DungeonGenerator.CarveBranches(gridB, rngB, pathOrderB, exitB, visitedB);
                DungeonGenerator.PlaceDeadEndFeatures(gridB, deadEndsB, rngB, theme, level);
                DungeonGenerator.CarveRooms(gridB, rngB, pathOrderB);
                var replay = ReplayTopUpPhase(gridB, rngB, entranceB, exitB, minDeadEnds);

                Checks.True(replay.Rows.SequenceEqual(rowsAfter),
                    $"{ctx}: replay grid matches the real top-up grid");
                Checks.True(replay.DeadEnds.SequenceEqual(finalDeadEnds),
                    $"{ctx}: replay dead-end list matches the real top-up list");
                attempts.Add(replay.Counted);
                if (replay.CapExit) { capExits++; }
                if (replay.NoRoots) { noRoots++; }
                if (replay.StreakExit) { streakExits++; }
                stubsPainted += replay.Stubs;
            }
            else
            {
                attempts.Add(0); // already ≥ minimum — the loop never runs (zero draws)
            }
        }

        // Measurement report (compact — the orchestrator's follow-up card).
        string attemptHistogram = string.Join(" · ", attempts
            .GroupBy(n => n)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key}:{g.Count()}"));
        var sortedCounts = finalCounts.OrderBy(n => n).ToList();
        int count = sortedCounts.Count;
        double median = count % 2 == 1
            ? sortedCounts[count / 2]
            : (sortedCounts[count / 2 - 1] + sortedCounts[count / 2]) / 2.0;
        Console.WriteLine($"[T2.4 top-up] seeds needing top-up: {seedsNeedingTopUp}/100 · "
            + $"churn events (expected 0): {churnEvents} · cells painted by top-up: {totalPainted}");
        Console.WriteLine($"[T2.4 top-up] counted attempts/seed: {attemptHistogram} · "
            + $"cap exits (20 counted attempts): {capExits} · no-roots breaks: {noRoots} · "
            + $"streak-cap breaks (50 free retries): {streakExits} · "
            + $"pocket stubs painted: {stubsPainted}");
        Console.WriteLine($"[T2.4 top-up] final dead-end count: min {sortedCounts[0]}, "
            + $"median {median:F1}, max {sortedCounts[count - 1]}");
    }

    /// <summary>
    /// Replay oracle for the top-up loop (measurement only — the public
    /// surface exposes no attempt counters): mirrors the documented rules
    /// and draw order of EnsureMinimumDeadEnds exactly — row-major root
    /// enumeration with the same filters (Floor, ≥ 1 Wall neighbor, degree
    /// ≥ 2, entrance/exit excluded), one root pick, one length draw
    /// (NextInt(3, 11) — the branch-step consts are internal), per-step
    /// candidate picks in Neighbors4 order, the walk-start degree-1
    /// snapshot, full rescans after counted attempts, free retries
    /// (0-painted walks) not counted but bounded by the consecutive-
    /// free-retry streak cap (MaxConsecutiveFreeRetries is internal —
    /// literal), and the deterministic pocket-stub pass (zero draws —
    /// mirrored scan for scan). Run on rebuilt pipeline state (same seed →
    /// identical rng stream); callers cross-check the replay's grid and
    /// dead-end list against the real call's results per seed, so the
    /// reported attempt distribution is trustworthy.
    /// </summary>
    /// <returns>(counted attempts, hit the 20-attempt cap, no qualifying
    /// roots, hit the free-retry streak cap, pocket stubs painted, final
    /// rows, final dead-end list).</returns>
    private static (int Counted, bool CapExit, bool NoRoots, bool StreakExit, int Stubs, string[] Rows, List<Point> DeadEnds) ReplayTopUpPhase(
        Grid grid, SeededRng rng, Point entrance, Point exit, int minimum)
    {
        const int maxForceSpawns = 20; // MaxForceSpawns is internal — literal
        const int maxFreeRetryStreak = 50; // MaxConsecutiveFreeRetries is internal — literal
        List<Point> deadEnds = ScanDegreeOneCells(grid, entrance, exit);
        int counted = 0;
        int freeStreak = 0; // consecutive 0-painted attempts — reset by every counted attempt
        bool noRoots = false;
        bool streakExit = false;

        while (deadEnds.Count < minimum && counted < maxForceSpawns)
        {
            var roots = new List<Point>();
            for (int y = 0; y < grid.Height; y++)
            {
                for (int x = 0; x < grid.Width; x++)
                {
                    var cell = new Point(x, y);
                    if (cell == entrance || cell == exit) { continue; }
                    if (grid.Get(x, y) != TileCode.Floor) { continue; }
                    int wallNeighbors = 0;
                    int degree = 0;
                    foreach (var (nx, ny) in grid.Neighbors4(x, y))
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
                noRoots = true;
                break;
            }

            Point root = rng.Pick(roots);
            int length = rng.NextInt(3, 11); // MinBranchSteps..MaxBranchSteps inclusive
            var protectedSet = new HashSet<Point>(deadEnds);
            int painted = 0;
            Point current = root;
            for (int step = 0; step < length; step++)
            {
                var candidates = new List<Point>();
                foreach (var (nx, ny) in grid.Neighbors4(current.X, current.Y))
                {
                    var candidate = new Point(nx, ny);
                    if (grid.Get(nx, ny) != TileCode.Wall) { continue; }
                    bool adjacentToDeadEnd = false;
                    foreach (Point de in protectedSet)
                    {
                        if (Math.Abs(de.X - candidate.X) + Math.Abs(de.Y - candidate.Y) == 1)
                        {
                            adjacentToDeadEnd = true;
                            break;
                        }
                    }
                    if (adjacentToDeadEnd) { continue; }
                    candidates.Add(candidate);
                }
                if (candidates.Count == 0) { break; }
                Point next = rng.Pick(candidates);
                grid.Set(next.X, next.Y, TileCode.Floor);
                painted++;
                current = next;
            }
            if (painted == 0)
            {
                freeStreak++;
                if (freeStreak >= maxFreeRetryStreak)
                {
                    streakExit = true;
                    break; // streak cap — churn protection swallows every root's steps
                }

                continue; // free retry — no cap cost
            }

            freeStreak = 0;
            counted++;
            deadEnds = ScanDegreeOneCells(grid, entrance, exit);
        }

        // Pocket-stub pass mirror (zero draws — scan-for-scan identical to
        // FindPocketStub in the implementation).
        int stubs = 0;
        while (deadEnds.Count < minimum)
        {
            Point? stub = ScanPocketStub(grid, deadEnds);
            if (stub is null) { break; }

            grid.Set(stub.Value.X, stub.Value.Y, TileCode.Floor);
            stubs++;
            deadEnds = ScanDegreeOneCells(grid, entrance, exit);
        }

        return (counted, counted == maxForceSpawns, noRoots, streakExit, stubs, grid.ToRowStrings(), deadEnds);
    }

    /// <summary>
    /// Mirror of FindPocketStub (private in the implementation — no
    /// InternalsVisibleTo): the first row-major Wall cell whose only
    /// walkable orthogonal neighbor is not an existing dead end, or null
    /// when no candidate remains.
    /// </summary>
    private static Point? ScanPocketStub(Grid grid, List<Point> deadEnds)
    {
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) != TileCode.Wall) { continue; }

                Point? soleNeighbor = null;
                int walkableNeighbors = 0;
                foreach (var (nx, ny) in grid.Neighbors4(x, y))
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
    /// Determinism (top-up card c): seeds 0..19 on the 24×24 grid — the
    /// full pipeline + top-up run twice per seed with fresh rngs: identical
    /// final grid rows AND identical dead-end list for a repeated seed.
    /// </summary>
    private static void TopUpIsDeterministic()
    {
        const int width = 24;
        const int height = 24;
        const int minDeadEnds = 3;

        for (int seed = 0; seed < 20; seed++)
        {
            string ctx = $"seed {seed}";

            // Run A: the full pipeline + top-up.
            var gridA = new Grid(width, height);
            var rngA = new SeededRng(seed);
            var (entranceA, exitA, pathOrderA) = DungeonGenerator.CarveMainPathWithOrder(gridA, rngA);
            var visitedA = new HashSet<Point>(pathOrderA);
            var deadEndsA = DungeonGenerator.CarveBranches(gridA, rngA, pathOrderA, exitA, visitedA);
            DungeonGenerator.PlaceDeadEndFeatures(gridA, deadEndsA, rngA,
                ThemeCatalog.V1[seed % ThemeCatalog.V1.Count], 12);
            DungeonGenerator.CarveRooms(gridA, rngA, pathOrderA);
            IReadOnlyList<Point> toppedA =
                DungeonGenerator.EnsureMinimumDeadEnds(gridA, rngA, entranceA, exitA, minDeadEnds);
            string[] rowsA = gridA.ToRowStrings();

            // Run B: the SAME pipeline + top-up again with a fresh rng.
            var gridB = new Grid(width, height);
            var rngB = new SeededRng(seed);
            var (entranceB, exitB, pathOrderB) = DungeonGenerator.CarveMainPathWithOrder(gridB, rngB);
            var visitedB = new HashSet<Point>(pathOrderB);
            var deadEndsB = DungeonGenerator.CarveBranches(gridB, rngB, pathOrderB, exitB, visitedB);
            DungeonGenerator.PlaceDeadEndFeatures(gridB, deadEndsB, rngB,
                ThemeCatalog.V1[seed % ThemeCatalog.V1.Count], 12);
            DungeonGenerator.CarveRooms(gridB, rngB, pathOrderB);
            IReadOnlyList<Point> toppedB =
                DungeonGenerator.EnsureMinimumDeadEnds(gridB, rngB, entranceB, exitB, minDeadEnds);
            string[] rowsB = gridB.ToRowStrings();

            Checks.True(rowsA.SequenceEqual(rowsB),
                $"{ctx}: identical final grid for a repeated seed");
            Checks.True(toppedA.SequenceEqual(toppedB),
                $"{ctx}: identical dead-end list for a repeated seed");
        }
    }

    /// <summary>
    /// Guard / no-throw (top-up card d): (1) a hand-built 7×7 grid already
    /// at the bound — a corridor (row y=3) plus three stubs, giving exactly
    /// 3 dead ends with entrance (0,3) / exit (6,3): the call returns the
    /// list unchanged, touches no cell, and consumes ZERO rng draws (proved
    /// via identical subsequent draws on two equal-seed rngs — one ran the
    /// call, one did not); (2) the worst case — an all-Wall grid has no
    /// Floor cells → no qualifying roots: the call returns empty-handed
    /// without throwing, touching nothing.
    /// </summary>
    private static void TopUpGuardAcceptsSufficientAndEmptyGrids()
    {
        // (1) Already ≥ 3 dead ends: unchanged list, unchanged grid, zero draws.
        var grid = new Grid(7, 7);
        for (int x = 0; x < 7; x++) { grid.Set(x, 3, TileCode.Floor); } // corridor
        grid.Set(2, 2, TileCode.Floor);
        grid.Set(2, 1, TileCode.Floor);                                  // stub up — tip (2,1)
        grid.Set(1, 4, TileCode.Floor);
        grid.Set(1, 5, TileCode.Floor);                                  // stub down — tip (1,5)
        grid.Set(4, 4, TileCode.Floor);
        grid.Set(4, 5, TileCode.Floor);
        grid.Set(4, 6, TileCode.Floor);                                  // stub down — tip (4,6)

        var entrance = new Point(0, 3);
        var exit = new Point(6, 3);
        List<Point> expected = [new Point(2, 1), new Point(1, 5), new Point(4, 6)]; // row-major
        Checks.True(ScanDegreeOneCells(grid, entrance, exit).SequenceEqual(expected),
            "hand-built grid has exactly the 3 expected dead ends");

        string[] rowsBefore = grid.ToRowStrings();
        IReadOnlyList<Point> result =
            DungeonGenerator.EnsureMinimumDeadEnds(grid, new SeededRng(123), entrance, exit, 3);
        string[] rowsAfter = grid.ToRowStrings();

        Checks.True(result.SequenceEqual(expected),
            "sufficient grid: the dead-end list is returned unchanged");
        Checks.True(rowsBefore.SequenceEqual(rowsAfter),
            "sufficient grid: no cell touched");

        // Zero rng consumption: same-seed rngs — one ran the (still
        // sufficient, untouched) grid's call, one did not; the next draw
        // must be identical.
        var rngWithCall = new SeededRng(123);
        DungeonGenerator.EnsureMinimumDeadEnds(grid, rngWithCall, entrance, exit, 3);
        int drawWithCall = rngWithCall.NextInt(0, 1_000_000);
        var rngWithoutCall = new SeededRng(123);
        int drawWithoutCall = rngWithoutCall.NextInt(0, 1_000_000);
        Checks.Equal(drawWithoutCall, drawWithCall,
            "sufficient grid: zero rng draws consumed by the call");

        // (2) Worst case: an all-Wall grid — no Floor cells → no qualifying
        // roots; the call returns empty-handed without throwing.
        var empty = new Grid(5, 5);
        IReadOnlyList<Point> emptyResult =
            DungeonGenerator.EnsureMinimumDeadEnds(empty, new SeededRng(9), new Point(0, 0), new Point(4, 4), 3);
        Checks.Equal(0, emptyResult.Count,
            "all-Wall grid: no qualifying roots — returns empty-handed without throwing");
        bool allWall = true;
        for (int y = 0; y < empty.Height && allWall; y++)
        {
            for (int x = 0; x < empty.Width; x++)
            {
                if (empty.Get(x, y) != TileCode.Wall) { allWall = false; break; }
            }
        }
        Checks.True(allWall, "all-Wall grid: untouched");
    }

    // T2.5 — stairs, entrance/exit painting, multi-floor assembly (spec
    // Appendix A.1 step 5 + design decision D5). Indexing is 0-based (matches
    // FloorFile.Index and A.3's "index": 0): the card's "floor 1" is index 0,
    // "floor N" is index floorCount-1. Per index: 0 → E (+ N iff floorCount >
    // 1, never U); middle → U + N; last → U (never N); every floor → X.
    private static void GenerateFloorAssemblesSpecialTilesDeterministically()
    {
        FloorMatrixOverFiftySeeds();      // card a
        GenerateFloorIsDeterministic();   // card b
        CrossFloorStairSanity();          // card c
    }

    /// <summary>
    /// Card matrix (T2.5 card a): 50 seeds (0..49) × floorCount ∈ {1, 2, 4},
    /// per floor floorSeed = SeededRng.Mix(seed, index + 1) and featureRng =
    /// new SeededRng(Mix(floorSeed, 7777)) — exactly T2.7's planned stream
    /// derivation — with the theme rotating over ThemeCatalog.V1 and the
    /// level over {3, 12, 25, 45, 75} (both indexed by seed + index). Per
    /// floor: exactly one 'E' iff index == 0; exactly one 'X' always; 'U'
    /// count == (index &gt; 0 ? 1 : 0); 'N' count == (index &lt; floorCount−1
    /// ? 1 : 0); the E/X/U/N cells pairwise distinct and walkable; the Tiles
    /// row count == height and every row length == width; every feature entry
    /// sits on its kind's tile (monster → M, chest → C, decor → *).
    /// </summary>
    private static void FloorMatrixOverFiftySeeds()
    {
        const int width = 24;
        const int height = 24;
        int[] floorCounts = [1, 2, 4];
        int[] levels = [3, 12, 25, 45, 75];
        int floorsAssembled = 0;
        int featureEntries = 0;

        foreach (int floorCount in floorCounts)
        {
            for (int seed = 0; seed < 50; seed++)
            {
                for (int index = 0; index < floorCount; index++)
                {
                    long floorSeed = SeededRng.Mix(seed, index + 1);
                    ThemeDef theme = ThemeCatalog.V1[(seed + index) % ThemeCatalog.V1.Count];
                    int level = levels[(seed + index) % levels.Length];
                    string ctx = $"seed {seed}, floorCount {floorCount}, index {index}";

                    FloorFile floor = DungeonGenerator.GenerateFloor(
                        index, floorCount, width, height, floorSeed, theme, level,
                        new SeededRng(SeededRng.Mix(floorSeed, 7777)));
                    floorsAssembled++;
                    featureEntries += floor.Features.Count;

                    // Metadata + Tiles shape (A.3: ONE newline-joined string).
                    Checks.Equal(index, floor.Index, $"{ctx}: FloorFile.Index == {index}");
                    Checks.Equal(width, floor.Width, $"{ctx}: FloorFile.Width == {width}");
                    Checks.Equal(height, floor.Height, $"{ctx}: FloorFile.Height == {height}");
                    string[] rows = floor.Tiles.Split('\n');
                    Checks.Equal(height, rows.Length,
                        $"{ctx}: Tiles holds {height} rows (got {rows.Length})");
                    foreach (string row in rows)
                    {
                        Checks.Equal(width, row.Length,
                            $"{ctx}: every row holds {width} chars (got {row.Length})");
                    }

                    // Special-tile inventory: per-char counts + cell coords.
                    var special = new List<(char Ch, Point Cell)>();
                    for (int y = 0; y < rows.Length; y++)
                    {
                        for (int x = 0; x < rows[y].Length; x++)
                        {
                            char ch = rows[y][x];
                            if (ch is 'E' or 'X' or 'U' or 'N')
                            {
                                special.Add((ch, new Point(x, y)));
                            }
                        }
                    }
                    int expectedE = index == 0 ? 1 : 0;
                    int expectedU = index > 0 ? 1 : 0;
                    int expectedN = index < floorCount - 1 ? 1 : 0;
                    Checks.Equal(expectedE, special.Count(s => s.Ch == 'E'),
                        $"{ctx}: exactly one 'E' iff index == 0 (expected {expectedE})");
                    Checks.Equal(1, special.Count(s => s.Ch == 'X'),
                        $"{ctx}: exactly one 'X' on every floor");
                    Checks.Equal(expectedU, special.Count(s => s.Ch == 'U'),
                        $"{ctx}: 'U' count == (index > 0 ? 1 : 0)");
                    Checks.Equal(expectedN, special.Count(s => s.Ch == 'N'),
                        $"{ctx}: 'N' count == (index < floorCount - 1 ? 1 : 0)");

                    // The special cells are pairwise distinct and walkable.
                    var parsed = Grid.FromRowStrings(rows);
                    var distinct = new HashSet<Point>(special.Select(s => s.Cell));
                    Checks.Equal(special.Count, distinct.Count,
                        $"{ctx}: the E/X/U/N cells are pairwise distinct");
                    foreach ((char ch, Point cell) in special)
                    {
                        Checks.True(parsed.IsWalkable(cell.X, cell.Y),
                            $"{ctx}: special tile '{ch}' at ({cell.X},{cell.Y}) is walkable");
                    }

                    // Feature spot integrity: every entry sits on its kind's
                    // tile (monster → M, chest → C, decor → *).
                    foreach (FeatureEntry feature in floor.Features)
                    {
                        bool inBounds = parsed.InBounds(feature.X, feature.Y);
                        Checks.True(inBounds,
                            $"{ctx}: feature ({feature.X},{feature.Y}) lies in bounds");
                        if (!inBounds) { continue; }
                        TileCode expectedTile = feature.Kind switch
                        {
                            "monster_party" => TileCode.MonsterSpawn,
                            "chest" => TileCode.Chest,
                            "decor" => TileCode.Decor,
                            _ => TileCode.Wall, // unknown kind — the equality check fails loudly
                        };
                        Checks.Equal(expectedTile, parsed.Get(feature.X, feature.Y),
                            $"{ctx}: feature '{feature.Kind}' at ({feature.X},{feature.Y}) sits on its kind's tile");
                    }
                }
            }
        }

        Console.WriteLine($"[T2.5] floors assembled: {floorsAssembled} (50 seeds × floorCount 1/2/4) · "
            + $"feature entries placed: {featureEntries}");
    }

    /// <summary>
    /// Determinism (T2.5 card b): the same arguments twice — GenerateFloor
    /// builds its own grid, and each run gets a fresh featureRng from the
    /// same seed — produce an identical Tiles string AND an identical feature
    /// list (element-wise record equality). Seeds 0..9 × the two floors of
    /// floorCount 2 keep the run compact.
    /// </summary>
    private static void GenerateFloorIsDeterministic()
    {
        const int width = 24;
        const int height = 24;
        int[] levels = [3, 12, 25, 45, 75];

        for (int seed = 0; seed < 10; seed++)
        {
            for (int index = 0; index < 2; index++)
            {
                long floorSeed = SeededRng.Mix(seed, index + 1);
                ThemeDef theme = ThemeCatalog.V1[(seed + index) % ThemeCatalog.V1.Count];
                int level = levels[(seed + index) % levels.Length];
                string ctx = $"seed {seed}, floorCount 2, index {index}";

                // Run A: fresh featureRng derived from the same seed.
                FloorFile floorA = DungeonGenerator.GenerateFloor(
                    index, 2, width, height, floorSeed, theme, level,
                    new SeededRng(SeededRng.Mix(floorSeed, 7777)));

                // Run B: the SAME arguments again — fresh rngs throughout.
                FloorFile floorB = DungeonGenerator.GenerateFloor(
                    index, 2, width, height, floorSeed, theme, level,
                    new SeededRng(SeededRng.Mix(floorSeed, 7777)));

                Checks.Equal(floorA.Tiles, floorB.Tiles,
                    $"{ctx}: identical Tiles string for identical arguments");
                Checks.True(floorA.Features.SequenceEqual(floorB.Features),
                    $"{ctx}: identical feature list (record equality) for identical arguments");
            }
        }
    }

    /// <summary>
    /// Cross-floor sanity (T2.5 card c): floorCount = 4 over seeds 0..4 —
    /// the card matrix generalized: floor 0 carries E and no U (plus N, since
    /// 0 &lt; floorCount−1); the middle floors carry U + N (no E); the last
    /// floor carries U and no N (never E) — i.e. no floor carries both E and
    /// U (covered by the per-role counts). Every floor carries exactly one X.
    /// </summary>
    private static void CrossFloorStairSanity()
    {
        const int width = 24;
        const int height = 24;
        const int floorCount = 4;
        int[] levels = [3, 12, 25, 45, 75];

        for (int seed = 0; seed < 5; seed++)
        {
            for (int index = 0; index < floorCount; index++)
            {
                long floorSeed = SeededRng.Mix(seed, index + 1);
                ThemeDef theme = ThemeCatalog.V1[(seed + index) % ThemeCatalog.V1.Count];
                int level = levels[(seed + index) % levels.Length];
                string ctx = $"seed {seed}, floorCount {floorCount}, index {index}";

                FloorFile floor = DungeonGenerator.GenerateFloor(
                    index, floorCount, width, height, floorSeed, theme, level,
                    new SeededRng(SeededRng.Mix(floorSeed, 7777)));
                string[] rows = floor.Tiles.Split('\n');

                int expectedE = index == 0 ? 1 : 0;
                int expectedU = index > 0 ? 1 : 0;
                int expectedN = index < floorCount - 1 ? 1 : 0;
                Checks.Equal(expectedE, CountChar(rows, 'E'),
                    $"{ctx}: 'E' presence follows the floor role (first floor only)");
                Checks.Equal(expectedU, CountChar(rows, 'U'),
                    $"{ctx}: 'U' presence follows the floor role (never the first floor)");
                Checks.Equal(expectedN, CountChar(rows, 'N'),
                    $"{ctx}: 'N' presence follows the floor role (never the last floor)");
                Checks.Equal(1, CountChar(rows, 'X'),
                    $"{ctx}: every floor carries exactly one 'X'");
            }
        }
    }

    // T2.6 — BFS validation + retry (spec Appendix A.1 step 6: "BFS from
    // entrance must reach exit + every dead end; retry (≤3) on failure";
    // design decisions D5 (root rule) + D11 (walkability)).
    private static void BfsValidationRejectsUnreachableTargetsAndRetryIsDeterministic()
    {
        GeneratedFloorsPassBfsValidationFromTheirOwnRoot(); // card a
        RetryWrapperReturnsValidDeterministicFloors();      // card b
        HandBuiltGridsExerciseTheValidationTargets();       // card c
        MapGenerationExceptionHasTheDocumentedShape();      // card d
    }

    /// <summary>
    /// Card a — retry-free validation over the 100-floor matrix: seeds
    /// 0..99, floorCount = [1, 2, 4][seed % 3], index = seed % floorCount
    /// (the rotation within floorCount), 24×24, theme/level rotation per the
    /// existing conventions; floorSeed = Mix(seed, index + 1) and
    /// featureRng = new SeededRng(Mix(floorSeed, 7777)) — exactly T2.5's
    /// derivation. GenerateFloor is called DIRECTLY (no wrapper); the root
    /// follows the floor's own entrance rule (index 0 → the 'E' cell,
    /// index &gt; 0 → the 'U' cell) and ValidateFloor must return true
    /// STRICTLY per floor. Reports the success rate (expected 100% — the
    /// carve guarantees a connected network).
    /// </summary>
    private static void GeneratedFloorsPassBfsValidationFromTheirOwnRoot()
    {
        const int width = 24;
        const int height = 24;
        int[] floorCounts = [1, 2, 4];
        int[] levels = [3, 12, 25, 45, 75];

        int passed = 0;
        for (int seed = 0; seed < 100; seed++)
        {
            int floorCount = floorCounts[seed % floorCounts.Length];
            int index = seed % floorCount;
            long floorSeed = SeededRng.Mix(seed, index + 1);
            ThemeDef theme = ThemeCatalog.V1[(seed + index) % ThemeCatalog.V1.Count];
            int level = levels[(seed + index) % levels.Length];
            string ctx = $"seed {seed}, floorCount {floorCount}, index {index}";

            FloorFile floor = DungeonGenerator.GenerateFloor(
                index, floorCount, width, height, floorSeed, theme, level,
                new SeededRng(SeededRng.Mix(floorSeed, 7777)));

            Point? root = FindEntranceRuleRoot(floor);
            Checks.True(root is not null, $"{ctx}: the entrance rule found a root cell");
            if (root is null) { continue; }

            bool valid = DungeonGenerator.ValidateFloor(floor, root.Value);
            if (valid) { passed++; }
            else
            {
                Checks.True(false, $"{ctx}: ValidateFloor passes with the entrance-rule root");
            }
        }

        Checks.Equal(100, passed,
            $"retry-free BFS validation success rate: 100/100 (got {passed})");
        Console.WriteLine($"[T2.6] retry-free BFS validation success rate: {passed}/100");
    }

    /// <summary>
    /// Card b — the retry wrapper over the SAME 100-floor matrix:
    /// GenerateFloorWithRetry (no featureRng parameter — it derives every
    /// attempt's stream itself) returns a floor that passes ValidateFloor
    /// with its own entrance-rule root, and is deterministic (same arguments
    /// twice → identical Tiles + element-wise identical features). The
    /// floorCount = 1 and 4 cases are covered by the matrix rotation. Retry
    /// oracle: attempt 0's derivation (floorSeed as-is + featureRng =
    /// Mix(floorSeed, 7777)) matches a direct GenerateFloor call exactly, so
    /// an identical wrapper result proves attempt 0 passed (no retry); a
    /// differing result would mean the seed needed a retry. v3: the coverage
    /// floor (MeetsCoverageFloor) rejects sparse corridor floors by design —
    /// retries are the documented mechanism (§12.2 step 6: "retry ≤3 on
    /// failure"), so the count is a tuning measurement with a smoke bound,
    /// not a zero expectation; the strict gates are the per-floor validity
    /// + determinism checks above (a mis-tuned coverage floor exhausts the
    /// attempts and throws instead — failing this suite loudly).
    /// </summary>
    private static void RetryWrapperReturnsValidDeterministicFloors()
    {
        const int width = 24;
        const int height = 24;
        int[] floorCounts = [1, 2, 4];
        int[] levels = [3, 12, 25, 45, 75];

        int valid = 0;
        int retried = 0; // seeds whose wrapper result differed from attempt 0's floor
        var seenFloorCounts = new HashSet<int>();

        for (int seed = 0; seed < 100; seed++)
        {
            int floorCount = floorCounts[seed % floorCounts.Length];
            int index = seed % floorCount;
            long floorSeed = SeededRng.Mix(seed, index + 1);
            ThemeDef theme = ThemeCatalog.V1[(seed + index) % ThemeCatalog.V1.Count];
            int level = levels[(seed + index) % levels.Length];
            string ctx = $"seed {seed}, floorCount {floorCount}, index {index}";
            seenFloorCounts.Add(floorCount);

            // The wrapper: derives every attempt stream internally.
            FloorFile wrapped = DungeonGenerator.GenerateFloorWithRetry(
                index, floorCount, width, height, floorSeed, theme, level);

            // Validity: the returned floor passes validation with its own root.
            Point? root = FindEntranceRuleRoot(wrapped);
            Checks.True(root is not null, $"{ctx}: the wrapper's floor has an entrance-rule root");
            if (root is null) { continue; }
            if (DungeonGenerator.ValidateFloor(wrapped, root.Value)) { valid++; }
            else
            {
                Checks.True(false, $"{ctx}: the wrapper's floor passes ValidateFloor");
            }

            // Determinism: the same arguments twice → identical Tiles + features.
            FloorFile again = DungeonGenerator.GenerateFloorWithRetry(
                index, floorCount, width, height, floorSeed, theme, level);
            Checks.Equal(wrapped.Tiles, again.Tiles,
                $"{ctx}: GenerateFloorWithRetry is deterministic (Tiles)");
            Checks.True(wrapped.Features.SequenceEqual(again.Features),
                $"{ctx}: GenerateFloorWithRetry is deterministic (features, element-wise)");

            // Retry oracle: attempt 0's parameters match a direct
            // GenerateFloor call exactly — an identical result proves attempt
            // 0 passed (no retry needed).
            FloorFile direct = DungeonGenerator.GenerateFloor(
                index, floorCount, width, height, floorSeed, theme, level,
                new SeededRng(SeededRng.Mix(floorSeed, 7777)));
            if (direct.Tiles != wrapped.Tiles || !direct.Features.SequenceEqual(wrapped.Features))
            {
                retried++;
                Console.WriteLine($"[T2.6] seed {seed} (floorCount {floorCount}, index {index}): "
                    + "the wrapper result differs from attempt 0 — a retry was needed");
            }
        }

        Checks.True(seenFloorCounts.SetEquals([1, 2, 4]),
            $"the matrix covers floorCount 1, 2 and 4 (seen: {string.Join(",", seenFloorCounts.OrderBy(n => n))})");
        Checks.Equal(100, valid, $"wrapper validity: 100/100 floors pass (got {valid})");
        Checks.True(retried <= 20,
            $"retry-rate sanity: ≤ 20/100 seeds needed a retry (got {retried}) — "
            + "the coverage floor's rejection rate is a tuning signal, not a "
            + "zero-expectation gate (v3: sparse corridor floors are rejected "
            + "by design)");
        Console.WriteLine($"[T2.6] GenerateFloorWithRetry: {valid}/100 valid · seeds needing a retry: {retried}/100");
    }

    /// <summary>
    /// Card c — hand-built grids (Tiles strings) exercising the validation
    /// targets: (i) walled-off exit → false; (ii) sealed branch (unreachable
    /// degree-1 stub) → false; (iii) positive control (connected grid with
    /// E + X + a reachable stub) → true; (iv) missing root ('U' absent on a
    /// floor-2-style file) → false; (v) D/T/M/C tiles reachable → true, and
    /// a walled-off feature tile → false.
    /// </summary>
    private static void HandBuiltGridsExerciseTheValidationTargets()
    {
        WalledOffExitFails();           // (i)
        SealedBranchFails();            // (ii)
        ConnectedControlPasses();       // (iii)
        MissingRootFails();             // (iv)
        FeatureTilesMustBeReachable();  // (v)
    }

    /// <summary>
    /// (i) Walled-off exit: the entrance region (the column-1 cells of rows
    /// 1–3) is connected, but 'X' at (3,3) is fully enclosed by '#' — the
    /// BFS never reaches it → false. (The region's degree-1 cells ARE
    /// reached, so the miss is the exit target specifically.)
    /// </summary>
    private static void WalledOffExitFails()
    {
        string[] rows =
        [
            "#####",
            "#E..#",
            "#.###",
            "#.#X#",
            "#####",
        ];
        FloorFile floor = new FloorFile(0, 5, 5, string.Join("\n", rows), []);
        Point root = new Point(1, 1); // the 'E' cell (floor-1 rule)

        Checks.Equal('E', rows[1][1], "walled-off exit: the root cell carries the 'E' tile");
        Checks.True(!DungeonGenerator.ValidateFloor(floor, root),
            "walled-off exit: ValidateFloor rejects an unreachable 'X'");
    }

    /// <summary>
    /// (ii) Sealed branch: a degree-1 stub pocket at (2,3)/(2,4) — walled
    /// off from the main corridor (row 1): both pocket cells are degree-1
    /// dead ends the BFS never reaches → false.
    /// </summary>
    private static void SealedBranchFails()
    {
        string[] rows =
        [
            "#######",
            "#E...X#",
            "#######",
            "##.####",
            "##.####",
            "#######",
        ];
        FloorFile floor = new FloorFile(0, 7, 6, string.Join("\n", rows), []);
        Point root = new Point(1, 1); // the 'E' cell

        Checks.True(!DungeonGenerator.ValidateFloor(floor, root),
            "sealed branch: ValidateFloor rejects unreachable degree-1 stubs");
    }

    /// <summary>
    /// (iii) Positive control: a tiny connected grid — the corridor
    /// E(1,1) → (2,1) → X(3,1) plus a reachable degree-1 stub at (2,2) —
    /// every target is reached → true.
    /// </summary>
    private static void ConnectedControlPasses()
    {
        string[] rows =
        [
            "#####",
            "#E.X#",
            "##.##",
            "#####",
        ];
        FloorFile floor = new FloorFile(0, 5, 4, string.Join("\n", rows), []);
        Point root = new Point(1, 1); // the 'E' cell

        Checks.True(DungeonGenerator.ValidateFloor(floor, root),
            "positive control: ValidateFloor accepts a connected grid (E + X + reachable stub)");
    }

    /// <summary>
    /// (iv) Missing root: a floor-2-style file (index 1) with no 'U' tile —
    /// the entrance rule (index &gt; 0 → the 'U' cell) finds no root cell
    /// (the test-side mirror returns null), so the caller has no valid root
    /// to pass: ValidateFloor rejects the file (the D5 rule tile is absent —
    /// no cell can be the root) → false for any root.
    /// </summary>
    private static void MissingRootFails()
    {
        string[] rows =
        [
            "#####",
            "#...#",
            "#.X.#",
            "#####",
        ];
        FloorFile floor = new FloorFile(1, 5, 4, string.Join("\n", rows), []); // index 1 — no 'U'

        Checks.Equal(0, CountChar(rows, 'U'), "missing root: the floor-2-style file carries no 'U'");
        Checks.Equal(0, CountChar(rows, 'E'), "missing root: the floor-2-style file carries no 'E'");
        Checks.True(FindEntranceRuleRoot(floor) is null,
            "missing root: the entrance-rule mirror finds no root cell");

        // Any root: the missing rule tile fails validation (D5 contract).
        Checks.True(!DungeonGenerator.ValidateFloor(floor, new Point(1, 1)),
            "missing root: ValidateFloor rejects a file whose rule tile is absent");
    }

    /// <summary>
    /// (v) Feature tiles: a corridor grid whose dead-end stubs carry D/T/M/C
    /// tiles (all reachable from the E root, with monster/chest feature
    /// entries) → true; the same corridor with the M stub sealed off (plus
    /// its feature entry) → false (the feature-tile targets miss).
    /// </summary>
    private static void FeatureTilesMustBeReachable()
    {
        // Reachable variant: the stubs at (2,1)='D', (5,1)='T', (8,1)='M',
        // (3,3)='C' hang off the row-2 corridor; (6,3)/(9,3) are plain
        // reachable stubs.
        string[] reachable =
        [
            "#############",
            "##D##T##M####",
            "#E.........X#",
            "###C##.##.###",
            "#############",
        ];
        FloorFile floorA = new FloorFile(0, 13, 5, string.Join("\n", reachable),
            [
                new FeatureEntry("monster_party", 8, 1, 12, "crypt_band0_vermin", null),
                new FeatureEntry("chest", 3, 3, null, null, "tomb_relic"),
            ]);
        Point rootA = new Point(1, 2); // the 'E' cell

        Checks.True(DungeonGenerator.ValidateFloor(floorA, rootA),
            "feature tiles: reachable D/T/M/C tiles (and their entries) pass");

        // Sealed variant: the M stub at (2,3) is fully enclosed — the tile
        // scan AND its feature entry both miss → false.
        string[] sealedRows =
        [
            "#######",
            "#E...X#",
            "#######",
            "##M####",
            "#######",
        ];
        FloorFile floorB = new FloorFile(0, 7, 5, string.Join("\n", sealedRows),
            [
                new FeatureEntry("monster_party", 2, 3, 12, "crypt_band0_vermin", null),
            ]);
        Point rootB = new Point(1, 1); // the 'E' cell

        Checks.True(!DungeonGenerator.ValidateFloor(floorB, rootB),
            "feature tiles: a walled-off feature tile (and entry) fails");
    }

    /// <summary>
    /// (d) MapGenerationException shape: public, sealed, derives from
    /// Exception (reflection; namespace LlmRpg.Core.Dungeons — the generator
    /// file), and the message constructor works (the Message is preserved).
    /// The throw path itself is unreachable through the public API given the
    /// structural guarantees (the carved network is connected by
    /// construction — see the retry wrapper's docs), so this asserts the
    /// type's shape, not the throw.
    /// </summary>
    private static void MapGenerationExceptionHasTheDocumentedShape()
    {
        Type type = typeof(MapGenerationException);
        Checks.Equal("LlmRpg.Core.Dungeons", type.Namespace,
            "MapGenerationException lives in LlmRpg.Core.Dungeons (same file as the generator)");
        Checks.True(type.IsPublic, "MapGenerationException is public");
        Checks.True(type.IsSealed, "MapGenerationException is sealed");
        Checks.True(typeof(Exception).IsAssignableFrom(type),
            "MapGenerationException derives from Exception");

        const string sample = "sample: floor 0 of 3 failed on all 4 attempts";
        MapGenerationException ex = new MapGenerationException(sample);
        Checks.Equal(sample, ex.Message, "the message constructor preserves the message");
        Checks.True(ex is Exception, "the instance is an Exception");
    }

    // T2.7 — orchestrator + determinism (spec Appendix A.3 file fields +
    // §12.1: floors 1–4, encounter rate default 12 engine-side — never
    // LLM-chosen). The last Phase-2 task: DungeonRequest + Generate.
    private static void DungeonOrchestratorAssemblesFilesDeterministically()
    {
        GenerateEchoesTheRequestAndAssemblesFloors();  // card a
        GenerateIsDeterministic();                     // card b
        NameDefaultIsSeededAndExplicitIsPreserved();   // card c
        DistinctSeedsProduceDistinctFloorZeroMaps();   // card d
        GuardsRejectInvalidRequests();                 // card e
        GeneratedDungeonsPassBfsValidation();          // card f
    }

    /// <summary>
    /// Echo + assembly (T2.7 card a): the card's explicit request
    /// (Id "dg_test_01", Name given, ThemeId "crypt", Floors 3, Level 12,
    /// Seed 918273, Width/Height 24, EncounterRate 12, CreatedDay 1) —
    /// every scalar echoed into the DungeonFile (id, name, theme, level,
    /// seed, encounter_rate, created_day, status "accessible"); 3 floors
    /// with Index 0/1/2, per-floor Width/Height echoed, Tiles row count ==
    /// height and row length == width, flags empty. Plus a non-default
    /// echo variant (EncounterRate 7 / CreatedDay 5 — proves the echo
    /// reflects the request, not a default coincidence) and the Floors = 4
    /// case (indices 0..3).
    /// </summary>
    private static void GenerateEchoesTheRequestAndAssemblesFloors()
    {
        const int width = 24;
        const int height = 24;

        var req = new DungeonRequest("dg_test_01", "crypt", 3, 12, 918273,
            Name: "The Testing Hall", Width: width, Height: height,
            EncounterRate: 12, CreatedDay: 1);
        DungeonFile file = DungeonGenerator.Generate(req);
        string ctx = "dg_test_01";

        Checks.Equal("dg_test_01", file.Id, $"{ctx}: id echoed");
        Checks.Equal("The Testing Hall", file.Name, $"{ctx}: the given name is preserved verbatim");
        Checks.Equal(req.Name, file.Name, $"{ctx}: file.Name == req.Name");
        Checks.Equal("crypt", file.ThemeId, $"{ctx}: theme echoed");
        Checks.Equal(12, file.Level, $"{ctx}: level echoed");
        Checks.Equal(918273L, file.Seed, $"{ctx}: seed echoed");
        Checks.Equal(12, file.EncounterRate, $"{ctx}: encounter rate echoed");
        Checks.Equal(1, file.CreatedDay, $"{ctx}: created day echoed");
        Checks.Equal("accessible", file.Status, $"{ctx}: status is \"accessible\"");
        Checks.Equal(3, file.Floors.Count, $"{ctx}: 3 floors assembled");
        Checks.Equal(0, file.Flags.Count,
            $"{ctx}: flags empty (the QuestBinder — T3.3 — appends them later)");

        for (int i = 0; i < file.Floors.Count; i++)
        {
            FloorFile floor = file.Floors[i];
            string fctx = $"{ctx}, floor {i}";
            Checks.Equal(i, floor.Index, $"{fctx}: Index == {i}");
            Checks.Equal(width, floor.Width, $"{fctx}: Width echoed");
            Checks.Equal(height, floor.Height, $"{fctx}: Height echoed");
            string[] rows = floor.Tiles.Split('\n');
            Checks.Equal(height, rows.Length,
                $"{fctx}: Tiles holds {height} rows (got {rows.Length})");
            foreach (string row in rows)
            {
                Checks.Equal(width, row.Length,
                    $"{fctx}: every row holds {width} chars (got {row.Length})");
            }
        }

        // Non-default echo variant: EncounterRate 7 / CreatedDay 5 differ
        // from the defaults — the echo must reflect the request.
        var echoReq = new DungeonRequest("dg_echo_02", "ember", 2, 7, 555,
            EncounterRate: 7, CreatedDay: 5);
        DungeonFile echo = DungeonGenerator.Generate(echoReq);
        string ectx = "dg_echo_02";
        Checks.Equal("dg_echo_02", echo.Id, $"{ectx}: id echoed");
        Checks.Equal("ember", echo.ThemeId, $"{ectx}: theme echoed");
        Checks.Equal(7, echo.Level, $"{ectx}: level echoed");
        Checks.Equal(555L, echo.Seed, $"{ectx}: seed echoed");
        Checks.Equal(7, echo.EncounterRate, $"{ectx}: encounter rate echoed (non-default)");
        Checks.Equal(5, echo.CreatedDay, $"{ectx}: created day echoed (non-default)");
        Checks.Equal(2, echo.Floors.Count, $"{ectx}: 2 floors assembled");

        // Floors = 4 case: indices 0..3.
        var four = new DungeonRequest("dg_test_04", "frost", 4, 25, 4242);
        DungeonFile fourFloors = DungeonGenerator.Generate(four);
        string nctx = "dg_test_04";
        Checks.Equal(4, fourFloors.Floors.Count, $"{nctx}: 4 floors assembled");
        for (int i = 0; i < fourFloors.Floors.Count; i++)
        {
            Checks.Equal(i, fourFloors.Floors[i].Index, $"{nctx}: floor {i} carries Index {i}");
        }
    }

    /// <summary>
    /// Determinism (T2.7 card b): the same request object twice AND an equal
    /// reconstructed request (record value equality) produce an identical
    /// DungeonFile — every scalar, every floor's Index/Width/Height/Tiles,
    /// and element-wise feature equality. Seeds 0..4 (Floors 2) keep the run
    /// compact. (DungeonFileIo serialization arrives in T3.1 — until then
    /// the comparison is the Tiles strings + feature lists, per the card.)
    /// </summary>
    private static void GenerateIsDeterministic()
    {
        for (int seed = 0; seed < 5; seed++)
        {
            long seedValue = seed * 31 + 7;
            var req = new DungeonRequest($"dg_det_{seed}", "crypt", 2, 12, seedValue,
                Name: "Determinism");
            string ctx = $"seed {seedValue}";

            DungeonFile a = DungeonGenerator.Generate(req); // the same request object…
            DungeonFile b = DungeonGenerator.Generate(req); // …twice

            var reconstructed = new DungeonRequest(req.Id, req.ThemeId, req.Floors, req.Level,
                req.Seed, req.Name, req.Width, req.Height, req.EncounterRate, req.CreatedDay);
            Checks.True(reconstructed.Equals(req),
                $"{ctx}: the reconstructed request equals the original (record value equality)");
            DungeonFile c = DungeonGenerator.Generate(reconstructed);

            AssertSameDungeon(a, b, $"{ctx}: run A vs run B (same request object)");
            AssertSameDungeon(a, c, $"{ctx}: run A vs run C (equal reconstructed request)");
        }
    }

    /// <summary>
    /// Name default (T2.7 card c): Name = null → the name is one of the
    /// theme's NameFragments AND matches the documented derivation exactly
    /// (<c>new SeededRng(SeededRng.Mix(seed, 0)).Pick(theme.NameFragments)</c>
    /// — Mix index 0, free since the floors consume i + 1); the same seed
    /// twice → the same name. An explicit Name is preserved verbatim.
    /// </summary>
    private static void NameDefaultIsSeededAndExplicitIsPreserved()
    {
        ThemeDef theme = ThemeCatalog.ById("crypt");

        for (int seed = 0; seed < 10; seed++)
        {
            long seedValue = seed * 101 + 3;
            var req = new DungeonRequest($"dg_name_{seed}", "crypt", 1, 12, seedValue);
            string ctx = $"seed {seedValue}";

            DungeonFile file = DungeonGenerator.Generate(req);
            Checks.True(theme.NameFragments.Contains(file.Name),
                $"{ctx}: the default name '{file.Name}' is one of the theme's fragments");

            string expected = new SeededRng(SeededRng.Mix(seedValue, 0)).Pick(theme.NameFragments);
            Checks.Equal(expected, file.Name,
                $"{ctx}: the name matches the documented derivation (Mix(seed, 0) → Pick(NameFragments))");

            DungeonFile again = DungeonGenerator.Generate(req);
            Checks.Equal(file.Name, again.Name,
                $"{ctx}: the default name is deterministic per seed");
        }

        // An explicit Name is preserved verbatim (also covered by card a).
        var named = new DungeonRequest("dg_named", "frost", 1, 12, 9, Name: "The Explicit Name");
        Checks.Equal("The Explicit Name", DungeonGenerator.Generate(named).Name,
            "dg_named: an explicit name is preserved verbatim");
    }

    /// <summary>
    /// Variety (T2.7 card d): 50 distinct seeds (seed = i * 7919 + 13 — the
    /// card's example stride: 7919 is prime, the spread keeps the seeds far
    /// apart) with fixed theme/level and Floors = 1: the floor-0 Tiles
    /// strings are pairwise distinct (collected into a HashSet — count must
    /// equal 50).
    /// </summary>
    private static void DistinctSeedsProduceDistinctFloorZeroMaps()
    {
        const int count = 50;
        var tiles = new HashSet<string>(count);

        for (int i = 0; i < count; i++)
        {
            long seed = (long)i * 7919 + 13;
            var req = new DungeonRequest($"dg_variety_{i}", "crypt", 1, 12, seed);
            DungeonFile file = DungeonGenerator.Generate(req);
            tiles.Add(file.Floors[0].Tiles);
        }

        Checks.Equal(count, tiles.Count,
            $"50 distinct seeds → 50 pairwise-different floor-0 tile strings (got {tiles.Count})");
    }

    /// <summary>
    /// Guards (T2.7 card e — each expected exception type documented
    /// in-test): Floors = 0 → ArgumentException (§12.1: floors 1–4);
    /// Floors = 5 → ArgumentException; unknown ThemeId "gloomwood" →
    /// KeyNotFoundException (ThemeCatalog.ById's documented throw — let it
    /// propagate); Width = 0 → ArgumentException; Height = 0 →
    /// ArgumentException; empty Id → ArgumentException.
    /// </summary>
    private static void GuardsRejectInvalidRequests()
    {
        AssertThrows<ArgumentException>(
            () => DungeonGenerator.Generate(new DungeonRequest("dg_guard", "crypt", 0, 12, 1)),
            "Floors = 0 throws ArgumentException (§12.1: floors 1–4)");
        AssertThrows<ArgumentException>(
            () => DungeonGenerator.Generate(new DungeonRequest("dg_guard", "crypt", 5, 12, 1)),
            "Floors = 5 throws ArgumentException (§12.1: floors 1–4)");
        AssertThrows<KeyNotFoundException>(
            () => DungeonGenerator.Generate(new DungeonRequest("dg_guard", "gloomwood", 1, 12, 1)),
            "unknown theme 'gloomwood' throws KeyNotFoundException (ThemeCatalog.ById propagates)");
        AssertThrows<ArgumentException>(
            () => DungeonGenerator.Generate(new DungeonRequest("dg_guard", "crypt", 1, 12, 1, Width: 0)),
            "Width = 0 throws ArgumentException");
        AssertThrows<ArgumentException>(
            () => DungeonGenerator.Generate(new DungeonRequest("dg_guard", "crypt", 1, 12, 1, Height: 0)),
            "Height = 0 throws ArgumentException");
        AssertThrows<ArgumentException>(
            () => DungeonGenerator.Generate(new DungeonRequest("", "crypt", 1, 12, 1)),
            "empty Id throws ArgumentException");
    }

    /// <summary>
    /// Validation invariant (T2.7 card f): 20 seeds × Floors 1..4 rotation
    /// (seed = i * 104729 + 7 — a distinct spread; theme/level rotate per
    /// the existing conventions) — every floor of every generated dungeon
    /// passes <see cref="DungeonGenerator.ValidateFloor"/> with the
    /// entrance-rule root (D5 — the T2.6 root-helper usage, mirrored by
    /// <see cref="FindEntranceRuleRoot"/>). The total validated floor count
    /// must equal the rotation's sum.
    /// </summary>
    private static void GeneratedDungeonsPassBfsValidation()
    {
        const int width = 24;
        const int height = 24;
        int[] levels = [3, 12, 25, 45, 75];

        int floorsValidated = 0;
        int expectedFloors = 0;
        for (int i = 0; i < 20; i++)
        {
            int floors = 1 + (i % 4); // the 1..4 rotation
            long seed = (long)i * 104729 + 7;
            ThemeDef theme = ThemeCatalog.V1[i % ThemeCatalog.V1.Count];
            int level = levels[i % levels.Length];
            var req = new DungeonRequest($"dg_val_{i}", theme.Id, floors, level, seed,
                Width: width, Height: height);
            string ctx = $"seed {seed}, floors {floors}";

            DungeonFile file = DungeonGenerator.Generate(req);
            Checks.Equal(floors, file.Floors.Count, $"{ctx}: {floors} floors assembled");
            expectedFloors += floors;

            foreach (FloorFile floor in file.Floors)
            {
                Point? root = FindEntranceRuleRoot(floor);
                Checks.True(root is not null,
                    $"{ctx}, floor {floor.Index}: the entrance rule found a root cell");
                if (root is null) { continue; }

                if (!DungeonGenerator.ValidateFloor(floor, root.Value))
                {
                    Checks.True(false,
                        $"{ctx}, floor {floor.Index}: ValidateFloor passes with the entrance-rule root");
                }
                floorsValidated++;
            }
        }

        Checks.Equal(expectedFloors, floorsValidated,
            $"every generated floor passes BFS validation (expected {expectedFloors}, got {floorsValidated})");
        Console.WriteLine($"[T2.7] generated-dungeon BFS validation: {floorsValidated}/{expectedFloors} floors pass");
    }

    /// <summary>
    /// Asserts two <see cref="DungeonFile"/>s are identical: every scalar,
    /// the floor/flag counts, and per floor the Index/Width/Height/Tiles
    /// string + the element-wise feature list (record equality) — the
    /// T2.7 determinism comparison until DungeonFileIo (T3.1) lands.
    /// </summary>
    private static void AssertSameDungeon(DungeonFile expected, DungeonFile actual, string ctx)
    {
        Checks.Equal(expected.Id, actual.Id, $"{ctx}: id");
        Checks.Equal(expected.Name, actual.Name, $"{ctx}: name");
        Checks.Equal(expected.ThemeId, actual.ThemeId, $"{ctx}: theme");
        Checks.Equal(expected.Level, actual.Level, $"{ctx}: level");
        Checks.Equal(expected.Seed, actual.Seed, $"{ctx}: seed");
        Checks.Equal(expected.EncounterRate, actual.EncounterRate, $"{ctx}: encounter rate");
        Checks.Equal(expected.CreatedDay, actual.CreatedDay, $"{ctx}: created day");
        Checks.Equal(expected.Status, actual.Status, $"{ctx}: status");
        Checks.Equal(expected.Floors.Count, actual.Floors.Count, $"{ctx}: floor count");
        Checks.Equal(expected.Flags.Count, actual.Flags.Count, $"{ctx}: flags count");
        Checks.Equal(expected.FormatVersion, actual.FormatVersion, $"{ctx}: format version");
        Checks.Equal(expected.EncounterPool?.Count, actual.EncounterPool?.Count, $"{ctx}: encounter pool count");
        if (expected.EncounterPool is not null && actual.EncounterPool is not null)
        {
            Checks.True(expected.EncounterPool.SequenceEqual(actual.EncounterPool),
                $"{ctx}: encounter pool (element-wise record equality)");
        }
        for (int i = 0; i < expected.Floors.Count && i < actual.Floors.Count; i++)
        {
            FloorFile e = expected.Floors[i];
            FloorFile g = actual.Floors[i];
            Checks.Equal(e.Index, g.Index, $"{ctx}: floor {i} index");
            Checks.Equal(e.Width, g.Width, $"{ctx}: floor {i} width");
            Checks.Equal(e.Height, g.Height, $"{ctx}: floor {i} height");
            Checks.Equal(e.Tiles, g.Tiles, $"{ctx}: floor {i} Tiles string");
            Checks.True(e.Features.SequenceEqual(g.Features),
                $"{ctx}: floor {i} feature list (element-wise record equality)");
        }
    }

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// (the T2.7 guard matrix — the codebase's throw-assertion convention,
    /// try/catch + Checks, wrapped once for the six cases). Any other
    /// exception fails the check loudly (it never propagates silently).
    /// </summary>
    private static void AssertThrows<TException>(Action action, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, but nothing was thrown");
        }
        catch (TException)
        {
            // expected — the guard fired
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Counts occurrences of <paramref name="ch"/> across the rows (the
    /// Tiles string split on '\n').
    /// </summary>
    private static int CountChar(string[] rows, char ch)
    {
        int count = 0;
        foreach (string row in rows)
        {
            foreach (char c in row)
            {
                if (c == ch) { count++; }
            }
        }
        return count;
    }

    /// <summary>
    /// Counts the walkable cells with exactly one walkable orthogonal
    /// neighbor, excluding entrance and exit — the dead-end definition as
    /// an independent scan (mirrors the generator's rule; the tests have no
    /// access to the generator's internals).
    /// </summary>
    private static int CountDegreeOnes(Grid grid, Point entrance, Point exit)
    {
        int count = 0;
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                var cell = new Point(x, y);
                if (cell == entrance || cell == exit) { continue; }
                if (!grid.IsWalkable(x, y)) { continue; }
                int degree = 0;
                foreach (var (nx, ny) in grid.Neighbors4(x, y))
                {
                    if (grid.IsWalkable(nx, ny)) { degree++; }
                }
                if (degree == 1) { count++; }
            }
        }
        return count;
    }

    /// <summary>
    /// The degree-1 walkable cells (excluding entrance/exit) in row-major
    /// order — the dead-end definition as an independent list scan (mirrors
    /// the generator's CollectDeadEnds rule; the tests have no access to
    /// the generator's internals).
    /// </summary>
    private static List<Point> ScanDegreeOneCells(Grid grid, Point entrance, Point exit)
    {
        var deadEnds = new List<Point>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                var cell = new Point(x, y);
                if (cell == entrance || cell == exit) { continue; }
                if (!grid.IsWalkable(x, y)) { continue; }
                if (WalkableDegree(grid, cell) == 1) { deadEnds.Add(cell); }
            }
        }
        return deadEnds;
    }

    /// <summary>
    /// The number of walkable orthogonal neighbors of <paramref name="cell"/>.
    /// </summary>
    private static int WalkableDegree(Grid grid, Point cell)
    {
        int degree = 0;
        foreach (var (nx, ny) in grid.Neighbors4(cell.X, cell.Y))
        {
            if (grid.IsWalkable(nx, ny)) { degree++; }
        }
        return degree;
    }

    /// <summary>
    /// The test-side mirror of the generator's entrance rule (D5): floor
    /// index 0 → the first 'E' cell (row-major); index &gt; 0 → the first
    /// 'U' cell. Null when the rule tile is missing.
    /// </summary>
    private static Point? FindEntranceRuleRoot(FloorFile floor)
    {
        char rootChar = floor.Index == 0 ? 'E' : 'U';
        string[] rows = floor.Tiles.Split('\n');
        for (int y = 0; y < rows.Length; y++)
        {
            for (int x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] == rootChar) { return new Point(x, y); }
            }
        }
        return null;
    }

    /// <summary>
    /// Asserts one category's observed share sits within ±8 percentage
    /// points of its table weight (T2.3's distribution bound).
    /// </summary>
    private static void AssertWeightShare(string category, int count, int total, double targetPercent)
    {
        double percent = total == 0 ? 0 : 100.0 * count / total;
        Checks.Between(percent, targetPercent - 8, targetPercent + 8,
            $"{category} share within ±8pp of {targetPercent}% (got {count}/{total} = {percent:F1}%)");
    }

    /// <summary>
    /// The corner farthest from <paramref name="entrance"/> under the
    /// generator's fixed rule: maximum squared Euclidean distance, ties broken
    /// by the fixed order top-left → top-right → bottom-left → bottom-right.
    /// </summary>
    private static (int X, int Y) FarthestCorner(int width, int height, Point entrance)
    {
        (int X, int Y)[] corners = [(0, 0), (width - 1, 0), (0, height - 1), (width - 1, height - 1)];
        (int X, int Y) farthest = corners[0];
        int best = -1;
        foreach ((int cx, int cy) in corners)
        {
            int dx = cx - entrance.X;
            int dy = cy - entrance.Y;
            int distanceSquared = dx * dx + dy * dy;
            if (distanceSquared > best)
            {
                best = distanceSquared;
                farthest = (cx, cy);
            }
        }
        return farthest;
    }

    /// <summary>
    /// The walked cell farthest from <paramref name="entrance"/> (maximum
    /// squared Euclidean distance, entrance excluded, earliest walk order on
    /// ties) — the generator's exit fallback when the path never entered the
    /// far quadrant.
    /// </summary>
    private static Point FarthestPathCell(Point entrance, IReadOnlyList<Point> path)
    {
        Point farthest = entrance;
        int best = -1;
        foreach (Point p in path)
        {
            if (p == entrance) { continue; }
            int dx = p.X - entrance.X;
            int dy = p.Y - entrance.Y;
            int distanceSquared = dx * dx + dy * dy;
            if (distanceSquared > best)
            {
                best = distanceSquared;
                farthest = p;
            }
        }
        return farthest;
    }
}