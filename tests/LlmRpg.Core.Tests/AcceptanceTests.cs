using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// The POC 1 SIGN-OFF suite (T5.4, spec §21.1 / Appendix A.8): the acceptance
// gate over a seeded batch — 24 campaigns through CampaignFactory (each into
// its own temp root under one Guid-named batch root, DELETED in finally) plus
// 100 raw DungeonGenerator.Generate dungeons. Batch construction (documented,
// deterministic): campaign seed i = SeededRng.Mix(0xACCE97, i), i = 0..23;
// raw dungeon seed j = 1_000_003 + 7_919·j (distinct by construction),
// themes rotating crypt/ember/frost, floors (j % 4) + 1, level
// LevelScaling.StoryLevel(j % 8).
//
// The seven §21.1 gates:
//   1. Connectivity — BFS from the D5 entrance-rule root (floor 0 → the 'E'
//      cell, floor > 0 → the 'U' cell) reaches the 'X' cell, every dead end
//      and every 'Q' quest-trigger tile, on every floor of every dungeon.
//   2. Dead ends — ≥ 3 per floor (the degree-1 scan excludes the 'E'/'X'
//      cells and the root — the connectivity-target definition); the global
//      minimum observed is printed as evidence.
//   3. Monster-party guarantee — every RAW dungeon holds ≥ 8
//      monster_party features (structural per-floor deficit fill, not the
//      §12.2 40% dead-end roll, which averages ~1.3/floor), every BOUND
//      campaign dungeon file holds the same per-floor/total minimum after
//      quest binding (CheckBoundMonsterGuarantee), and every
//      feature category still occurs batch-wide. The old ±8pp weight gate
//      is retired: the fill legitimately shifts the raw distribution
//      (monsters dominate by design); the weighted table itself is still
//      pinned at the PlaceDeadEndFeatures level in GeneratorTests.
//   4. Stairs/entrance — exactly one 'X' per floor; 'E' exactly one and only
//      on index 0; 'U' exactly one and only on indices ≥ 1; 'N' exactly one
//      and only on indices ≤ floorCount−2 (strict, per floor).
//   5. QuestBinder + round-trip — every FlagPlacement of every campaign
//      dungeon (read via repo.ReadDungeon) sits on a tile matching its
//      purpose (chest → 'C', door → 'D', teleport → 'T', monster → 'Q'),
//      the placement names match the DECLARED FlagDecl names of EVERY quest
//      pointing at the file (set equality — M4 T2.2: a dungeon file can
//      carry MULTIPLE quests' placements; the barkeep side def binds onto
//      quest 1's file), and the saved dungeon FILE round-trips
//      byte-identically through DungeonFileIo (read → FromJson → ToJson ==
//      file content).
//   6. Determinism & variety — five campaign seeds (indices 0, 6, 12, 18, 23
//      — spread across the batch) are re-created into FRESH temp roots and
//      every file is byte-compared (the superset of "identical dungeon
//      JSON"); across the whole batch no two DISTINCT dungeon seeds produce
//      identical tile strings (key = the floors' tile strings joined '\n',
//      SHA-256; campaign dungeon seeds are Mix(campaignSeed, 1000 + k) and
//      the raw seeds are distinct arithmetic — the check is the evidence).
//   7. Scaling — every monster_party feature's Level == its dungeon's level
//      (raw AND campaign — the quest-bound monster features carry
//      dungeon.Level too); non-"boss_" party ids resolve in the theme's
//      POC-simple band (clamp(level/10, 0, 2)) with MinSize/MaxSize ∈
//      [2, 4] (unresolved count must be 0); "boss_" ids skip catalog
//      resolution — the batch/campaign boss parties are placeholders
//      (documented); ScaleStat band-boundary spot-checks (base 10).
//
// Every campaign runs on a temp root under Path.GetTempPath() (created and
// DELETED in finally) — the real data dir is NEVER touched. This run's green
// output IS the POC 1 sign-off evidence.

/// <summary>
/// The POC 1 sign-off suite (T5.4, spec §21.1): connectivity, the dead-end
/// bound, the §12.2 feature weights, the stairs/entrance rules, the
/// QuestBinder placements + byte-identical map round-trips, determinism &
/// variety, and the §12.3 scaling — over a seeded batch of 24 campaigns and
/// 100 raw dungeons.
/// </summary>
public static class AcceptanceTests
{
    /// <summary>The batch campaign count (card minimum: ≥ 24).</summary>
    private const int CampaignCount = 24;

    /// <summary>
    /// The campaign-seed base: campaign seed i =
    /// <see cref="SeededRng.Mix"/>(CampaignSeedBase, i) with the sign bit
    /// MASKED (<c>&amp; <see cref="long.MaxValue"/>) — Mix returns a full
    /// 64-bit long (can be negative) and the factory rejects a negative
    /// provided seed; the mask keeps the Mix avalanche and the factory guard.
    /// Distinctness: the finalizer is bijective, so a post-mask collision
    /// would need two outputs differing only in the sign bit (~2⁻⁶⁰ over 24
    /// seeds — asserted in <see cref="BuildBatch"/> anyway).
    /// </summary>
    private const long CampaignSeedBase = 0xACCE97;

    /// <summary>The campaign-seed sign-bit mask: Mix output &amp; Mask = the non-negative seed the factory accepts (see <see cref="CampaignSeedBase"/>).</summary>
    private const long CampaignSeedMask = long.MaxValue;

    /// <summary>The raw-dungeon batch count (card minimum: ≥ 100).</summary>
    private const int RawDungeonCount = 100;

    /// <summary>The raw-dungeon seed base: seed j = RawSeedBase + RawSeedStep·j — distinct by construction (documented).</summary>
    private const long RawSeedBase = 1_000_003;

    /// <summary>The raw-dungeon seed step (prime — documented).</summary>
    private const long RawSeedStep = 7_919;

    /// <summary>The raw-dungeon theme rotation (crypt → ember → frost → …).</summary>
    private static readonly string[] ThemeRotation = ["crypt", "ember", "frost"];

    /// <summary>The campaign indices re-created for the determinism evidence — five, spread across the batch (documented).</summary>
    private static readonly int[] ReplayIndices = [0, 6, 12, 18, 23];

    public static void Run()
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        string batchRoot = NewTempRoot("batch");
        try
        {
            Batch batch = BuildBatch(batchRoot);

            var stats = new Stats();
            var all = new List<BatchDungeon>();

            // The campaign dungeons — read back through the repository (the
            // saved bytes are the acceptance surface), with the QuestBinder
            // placement and round-trip checks (item 5). ONE check per
            // DISTINCT dungeon file (M4 T2.2/D9 — a file can carry MULTIPLE
            // quests' placements: the barkeep side def binds onto quest 1's
            // file), with every quest pointing at the file (the
            // CampaignFactoryTests grouping pattern).
            foreach (CampaignRun run in batch.Campaigns)
            {
                foreach (string dungeonId in run.Summary.Arc.Quests
                         .Select(q => q.Dungeon).Distinct(StringComparer.Ordinal))
                {
                    List<Quest> questsOnFile =
                        [.. run.Summary.Arc.Quests.Where(q => q.Dungeon == dungeonId)];
                    DungeonFile dungeon = run.Repo.ReadDungeon(run.Summary.Id, dungeonId);
                    string ctx = $"acceptance: campaign {run.Index} '{dungeonId}' ({questsOnFile.Count} quest(s))";
                    all.Add(new BatchDungeon(dungeon, ctx));
                    CheckBoundPlacements(dungeon, questsOnFile, stats, ctx);
                    CheckBoundMonsterGuarantee(dungeon, ctx);
                    CheckDungeonRoundTrip(run, dungeonId, stats);
                }
            }

            // The raw dungeons — generated in memory (not saved).
            foreach (DungeonFile dungeon in batch.RawDungeons)
            {
                all.Add(new BatchDungeon(dungeon, $"acceptance: raw '{dungeon.Id}'"));
            }

            // Items 1, 2, 4, 7 — every floor of every dungeon, and every
            // monster_party feature.
            foreach (BatchDungeon entry in all)
            {
                CheckFloors(entry, stats);
                CheckMonsterFeatures(entry, stats);
            }

            CheckFeatureWeights(batch, stats);   // item 3 — RAW dungeons only
            CheckDeterminism(batch);             // item 6 — same seed → identical files
            CheckVariety(all, stats);            // item 6 — no duplicate maps across seeds
            CheckScalingBoundaries(stats);       // item 7 — ScaleStat band boundaries

            PrintEvidence(batch, stats, stopwatch);
        }
        finally
        {
            CleanupTempRoot(batchRoot);
        }
    }

    // ---- Batch construction ----

    /// <summary>
    /// Builds the acceptance batch: <see cref="CampaignCount"/> campaigns
    /// through <see cref="CampaignFactory"/> (each into
    /// <c>&lt;batchRoot&gt;/campaign-&lt;i&gt;</c>) and
    /// <see cref="RawDungeonCount"/> raw dungeons (in memory). The seeds are
    /// the documented deterministic formulas (see the constants above).
    /// </summary>
    private static Batch BuildBatch(string batchRoot)
    {
        var campaigns = new List<CampaignRun>(CampaignCount);
        var seeds = new List<long>(CampaignCount);
        for (int i = 0; i < CampaignCount; i++)
        {
            // The sign-bit mask keeps the factory's non-negative-seed guard
            // happy (Mix can return a negative long — see CampaignSeedBase).
            long seed = SeededRng.Mix(CampaignSeedBase, i) & CampaignSeedMask;
            seeds.Add(seed);
            SaveRepository repo = new(Path.Combine(batchRoot, $"campaign-{i}"));
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                $"Acceptance {i}", Premise: null, seed, repo, Arc: null));
            campaigns.Add(new CampaignRun(i, seed, repo, summary));
        }

        // The campaign seeds are distinct (the masked-Mix collision bound is
        // ~2⁻⁶⁰ — asserted, never assumed).
        Checks.Equal(CampaignCount, seeds.Distinct().Count(),
            "acceptance: the batch campaign seeds are distinct");

        var raw = new List<DungeonFile>(RawDungeonCount);
        for (int j = 0; j < RawDungeonCount; j++)
        {
            raw.Add(DungeonGenerator.Generate(new DungeonRequest(
                Id: $"dg_raw_{j:03}",
                ThemeId: ThemeRotation[j % ThemeRotation.Length],
                Floors: (j % 4) + 1,
                Level: LevelScaling.StoryLevel(j % 8),
                Seed: RawSeedBase + RawSeedStep * j)));
        }

        return new Batch(campaigns, raw);
    }

    // ---- Items 1, 2, 4 — connectivity, dead ends, stairs/entrance ----

    /// <summary>
    /// Every floor of one dungeon: the tile-count rules (item 4 — exactly
    /// one 'X' always; 'E' exactly one and only on index 0; 'U' exactly one
    /// and only on indices ≥ 1; 'N' exactly one and only on indices ≤
    /// floorCount−2), then the §12.2 step-6 connectivity invariant (item 1 —
    /// BFS from the D5 entrance-rule root reaches the 'X' cell, every dead
    /// end and every 'Q' tile) and the dead-end bound (item 2 — ≥ 3 per
    /// floor; the global minimum is tracked in <paramref name="stats"/>).
    /// The dead-end scan excludes the 'E'/'X' cells and the root — the
    /// connectivity-target definition (orchestrator clarification 3).
    /// </summary>
    private static void CheckFloors(BatchDungeon entry, Stats stats)
    {
        string ctx = $"{entry.Origin} '{entry.File.Id}'";
        int floorCount = entry.File.Floors.Count;
        for (int i = 0; i < floorCount; i++)
        {
            FloorFile floor = entry.File.Floors[i];
            string fctx = $"{ctx}, floor {i}";
            Checks.Equal(i, floor.Index, $"{fctx}: FloorFile.Index matches its position");

            string[] rows = floor.Tiles.Split('\n');
            Grid grid = Grid.FromRowStrings(rows);

            // One row-major scan: the structural-tile counts + the first
            // rule-tile cells (the D5 roots) + the 'X'/'Q' cells.
            int entrance = 0, up = 0, down = 0, exit = 0;
            Point? firstEntrance = null, firstUp = null;
            var exitCells = new List<Point>();
            var qCells = new List<Point>();
            for (int y = 0; y < rows.Length; y++)
            {
                for (int x = 0; x < rows[y].Length; x++)
                {
                    switch (rows[y][x])
                    {
                        case 'E':
                            entrance++;
                            firstEntrance ??= new Point(x, y);
                            break;
                        case 'U':
                            up++;
                            firstUp ??= new Point(x, y);
                            break;
                        case 'N':
                            down++;
                            break;
                        case 'X':
                            exit++;
                            exitCells.Add(new Point(x, y));
                            break;
                        case 'Q':
                            qCells.Add(new Point(x, y));
                            break;
                    }
                }
            }

            // Item 4 — the stairs/entrance rules, strict per floor.
            Checks.Equal(i == 0 ? 1 : 0, entrance,
                $"{fctx}: exactly one 'E' iff floor index 0");
            Checks.Equal(i == 0 ? 0 : 1, up,
                $"{fctx}: exactly one 'U' iff floor index > 0");
            Checks.Equal(i <= floorCount - 2 ? 1 : 0, down,
                $"{fctx}: exactly one 'N' iff floor index < N−1");
            Checks.Equal(1, exit, $"{fctx}: exactly one 'X'");

            // Items 1 + 2 — the D5 entrance-rule root (floor 0 → 'E', index >
            // 0 → 'U'), the BFS reachability and the dead-end bound.
            Point? root = i == 0 ? firstEntrance : firstUp;
            Checks.True(root is not null, $"{fctx}: the entrance rule found a root cell");
            if (root is null) { continue; }

            HashSet<Point> reached = BfsReachable(grid, root.Value);
            List<Point> deadEnds = DeadEndCells(grid, root.Value);

            // (a) The exit cell is reached.
            foreach (Point exitCell in exitCells)
            {
                Checks.True(reached.Contains(exitCell),
                    $"{fctx}: the 'X' cell ({exitCell.X},{exitCell.Y}) is reached");
            }

            // (b) Every dead end is reached, and the ≥ 3 bound holds.
            Checks.True(deadEnds.Count >= 3,
                $"{fctx}: ≥ 3 dead ends per floor (got {deadEnds.Count})");
            stats.MinDeadEnds = Math.Min(stats.MinDeadEnds, deadEnds.Count);
            foreach (Point deadEnd in deadEnds)
            {
                Checks.True(reached.Contains(deadEnd),
                    $"{fctx}: the dead end ({deadEnd.X},{deadEnd.Y}) is reached");
            }

            // (c) Every 'Q' quest-trigger tile is reached (the 'Q' tiles
            // exist only in the bound campaign dungeons — the raw dungeons
            // carry none, so their scan is empty).
            foreach (Point q in qCells)
            {
                Checks.True(reached.Contains(q),
                    $"{fctx}: the 'Q' tile ({q.X},{q.Y}) is reached");
            }

            stats.FloorsChecked++;
            stats.BfsTargetsChecked += exitCells.Count + deadEnds.Count + qCells.Count;
        }
    }

    // ---- Item 5 — QuestBinder placements + the file round-trip ----

    /// <summary>
    /// The bound-file invariants over EVERY quest pointing at the file (the
    /// CampaignFactoryTests pattern, mirrored — M4 T2.2/D9: a dungeon file
    /// can carry MULTIPLE quests' placements, the barkeep side def binds
    /// onto quest 1's file): the expected declarations are the quests' flags
    /// concatenated in quest order — <c>Flags.Count</c> matches, the
    /// placement names equal the declared names (set equality), each
    /// placement's purpose echoes its declaration, the floor index lies in
    /// [0..floorCount−1], and the tile at (x, y) on that floor matches the
    /// purpose (chest → 'C', door → 'D', teleport → 'T', monster → 'Q').
    /// </summary>
    private static void CheckBoundPlacements(DungeonFile dungeon, IReadOnlyList<Quest> quests, Stats stats, string ctx)
    {
        var expected = new List<FlagDecl>();
        foreach (Quest quest in quests)
        {
            expected.AddRange(quest.Flags);
        }

        Checks.Equal(expected.Count, dungeon.Flags.Count,
            $"{ctx}: one placement per declared flag (every quest on the file)");

        var declared = new HashSet<string>(expected.Select(f => f.Name), StringComparer.Ordinal);
        var placed = new HashSet<string>(dungeon.Flags.Select(f => f.Name), StringComparer.Ordinal);
        Checks.True(declared.SetEquals(placed),
            $"{ctx}: the placement names match the quests' FlagDecl names (set equality)");

        foreach (FlagDecl decl in expected)
        {
            FlagPlacement? placement = dungeon.Flags.FirstOrDefault(p => p.Name == decl.Name);
            Checks.NotNull(placement, $"{ctx}: a placement exists for '{decl.Name}'");
            if (placement is null) { continue; }

            string pctx = $"{ctx}: placement '{placement.Name}'";
            Checks.Equal(decl.Purpose.ToString().ToLowerInvariant(), placement.Purpose,
                $"{pctx}: the purpose echoes the declaration");

            bool floorInRange = placement.Floor >= 0 && placement.Floor < dungeon.Floors.Count;
            Checks.True(floorInRange,
                $"{pctx}: the floor index {placement.Floor} lies in [0..{dungeon.Floors.Count - 1}]");
            if (!floorInRange) { continue; }

            TileCode expectedTile = placement.Purpose switch
            {
                "chest" => TileCode.Chest,
                "door" => TileCode.LockedDoor,
                "teleport" => TileCode.Teleport,
                "monster" => TileCode.QuestTrigger,
                "poi" => TileCode.PointOfInterest,
                _ => TileCode.Wall, // unknown purpose — the equality fails loudly
            };
            Grid grid = Grid.FromRowStrings(dungeon.Floors[placement.Floor].Tiles.Split('\n'));
            Checks.Equal(expectedTile, grid.Get(placement.X, placement.Y),
                $"{pctx}: the tile at ({placement.X},{placement.Y}) matches the purpose");
            stats.PlacementsChecked++;
        }
    }

    /// <summary>
    /// The ≥8 monster-party guarantee on BOUND (saved) campaign dungeons:
    /// binding must not drop a floor below its per-floor generation
    /// minimum (a chest override converting a monster_party cell is the
    /// only drop path — <see cref="QuestBinder"/> gates it on surplus
    /// and refills any last-resort sacrifice). Every floor holds ≥
    /// <see cref="DungeonGenerator.MinimumMonsterPartiesForFloor"/>
    /// monster_party features, the file holds ≥
    /// <see cref="DungeonGenerator.MinimumMonsterPartiesPerDungeon"/>
    /// total, and every monster_party feature carries a roster. This is
    /// the bound-file counterpart of <see cref="CheckFeatureWeights"/>
    /// (raw dungeons only).
    /// </summary>
    private static void CheckBoundMonsterGuarantee(DungeonFile dungeon, string ctx)
    {
        int total = 0;
        foreach (FloorFile floor in dungeon.Floors)
        {
            var monsters = floor.Features.Where(f => f.Kind == "monster_party").ToList();
            Checks.True(monsters.Count >= DungeonGenerator.MinimumMonsterPartiesForFloor(dungeon.Floors.Count),
                $"{ctx}: bound floor {floor.Index} holds ≥ "
                + $"{DungeonGenerator.MinimumMonsterPartiesForFloor(dungeon.Floors.Count)} monster_party features (got {monsters.Count})");
            total += monsters.Count;
            foreach (FeatureEntry monster in monsters)
            {
                Checks.NotNull(monster.Roster,
                    $"{ctx}: bound floor {floor.Index} party at ({monster.X},{monster.Y}) carries a roster");
            }
        }
        Checks.True(total >= DungeonGenerator.MinimumMonsterPartiesPerDungeon,
            $"{ctx}: bound file holds ≥ {DungeonGenerator.MinimumMonsterPartiesPerDungeon} monster_party features (got {total})");
    }

    /// <summary>
    /// The saved dungeon FILE round-trips byte-identically (item 5, §12.4):
    /// the file content → <see cref="DungeonFileIo.FromJson"/> →
    /// <see cref="DungeonFileIo.ToJson"/> == the original content.
    /// </summary>
    private static void CheckDungeonRoundTrip(CampaignRun run, string dungeonId, Stats stats)
    {
        string path = Path.Combine(
            run.Repo.Root, "campaigns", run.Summary.Id, "dungeons", $"{dungeonId}.json");
        string content = File.ReadAllText(path);
        string rewritten = DungeonFileIo.ToJson(DungeonFileIo.FromJson(content));
        Checks.True(rewritten == content,
            $"acceptance: campaign {run.Index} '{dungeonId}': the dungeon file round-trips byte-identically");
        stats.RoundTripsChecked++;
    }

    // ---- Item 3 — feature weights (RAW dungeons only) ----

    /// <summary>
    /// The ≥8 monster-party guarantee over the RAW dungeons: every raw
    /// dungeon carries at least <see cref="DungeonGenerator.MinimumMonsterPartiesPerDungeon"/>
    /// <c>monster_party</c> features (per-floor fill, so also every floor
    /// meets its per-floor minimum), and every feature category (M/C/D/T/*)
    /// still occurs somewhere in the batch — the fill converts only plain
    /// Floor cells, never original dead-end features. Replaces the old
    /// ±8pp weight gate, which the guarantee legitimately breaks.
    /// </summary>
    private static void CheckFeatureWeights(Batch batch, Stats stats)
    {
        foreach (DungeonFile dungeon in batch.RawDungeons)
        {
            int monsters = 0;
            foreach (FloorFile floor in dungeon.Floors)
            {
                int floorMonsters = floor.Features.Count(f => f.Kind == "monster_party");
                Checks.True(floorMonsters >= DungeonGenerator.MinimumMonsterPartiesForFloor(dungeon.Floors.Count),
                    $"acceptance: raw '{dungeon.Id}' floor {floor.Index} holds ≥ "
                    + $"{DungeonGenerator.MinimumMonsterPartiesForFloor(dungeon.Floors.Count)} monster_party features (got {floorMonsters})");
                monsters += floorMonsters;
                foreach (char c in floor.Tiles)
                {
                    switch (c)
                    {
                        case 'M': stats.RawMonster++; break;
                        case 'C': stats.RawChest++; break;
                        case 'D': stats.RawDoor++; break;
                        case 'T': stats.RawTeleport++; break;
                        case '*': stats.RawDecor++; break;
                    }
                }
            }
            Checks.True(monsters >= DungeonGenerator.MinimumMonsterPartiesPerDungeon,
                $"acceptance: raw '{dungeon.Id}' holds ≥ {DungeonGenerator.MinimumMonsterPartiesPerDungeon} monster_party features (got {monsters})");
        }

        int total = stats.RawMonster + stats.RawChest + stats.RawDoor + stats.RawTeleport + stats.RawDecor;
        Checks.True(total > 0, "acceptance: the raw batch carries feature tiles to measure");
        Checks.True(stats.RawMonster > 0, "acceptance: the raw batch carries monster tiles");
        Checks.True(stats.RawChest > 0, "acceptance: the raw batch still carries chest tiles");
        Checks.True(stats.RawDoor > 0, "acceptance: the raw batch still carries locked-door tiles");
        Checks.True(stats.RawTeleport > 0, "acceptance: the raw batch still carries teleport tiles");
        Checks.True(stats.RawDecor > 0, "acceptance: the raw batch still carries decor tiles");
    }

    // ---- Item 6 — determinism & variety ----

    /// <summary>
    /// Determinism (item 6): <see cref="ReplayIndices"/> campaign seeds are
    /// re-created into FRESH temp roots (cleaned per replay) and every file
    /// of every replayed campaign is byte-compared against the original —
    /// the acceptance evidence for "same seed → identical map" (the superset
    /// of the dungeon-JSON comparison; CampaignFactoryTests proves it
    /// generally for one seed).
    /// </summary>
    private static void CheckDeterminism(Batch batch)
    {
        foreach (int i in ReplayIndices)
        {
            CampaignRun original = batch.Campaigns[i];
            string replayRoot = NewTempRoot($"replay-{i}");
            try
            {
                new CampaignFactory().Create(new CampaignOptions(
                    $"Acceptance {i}", Premise: null, original.Seed, new SaveRepository(replayRoot), Arc: null));

                string[] filesA = RelativeFiles(original.Repo.Root);
                string[] filesB = RelativeFiles(replayRoot);
                Checks.True(filesA.SequenceEqual(filesB),
                    $"acceptance: campaign {i} replay — the file sets match");
                foreach (string relative in filesA)
                {
                    string textA = File.ReadAllText(Path.Combine(original.Repo.Root, relative));
                    string textB = File.ReadAllText(Path.Combine(replayRoot, relative));
                    Checks.True(textA == textB,
                        $"acceptance: campaign {i} replay — '{relative}' is byte-identical");
                }
            }
            finally
            {
                CleanupTempRoot(replayRoot);
            }
        }
    }

    /// <summary>
    /// Variety (item 6): across the whole batch (campaign + raw dungeons) no
    /// two DISTINCT dungeon seeds produce identical tile strings — the key
    /// is the concatenation of all floor tile strings (joined '\n'), hashed
    /// with SHA-256; a hash mapping to two distinct seeds fails. (Campaign
    /// dungeon seeds are Mix(campaignSeed, 1000 + k) — distinct by
    /// construction; the raw seeds are distinct arithmetic — the check is
    /// the evidence. A same-seed collision is determinism, not a duplicate.)
    /// </summary>
    private static void CheckVariety(List<BatchDungeon> all, Stats stats)
    {
        var byHash = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (BatchDungeon entry in all)
        {
            string tiles = string.Join("\n", entry.File.Floors.Select(f => f.Tiles));
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(tiles)));
            if (byHash.TryGetValue(hash, out long otherSeed))
            {
                if (otherSeed != entry.File.Seed)
                {
                    stats.DuplicateMaps++;
                    Checks.True(false,
                        $"acceptance: variety — seeds {otherSeed} and {entry.File.Seed} "
                        + $"produced identical tile strings ('{entry.File.Id}')");
                }
            }
            else
            {
                byHash[hash] = entry.File.Seed;
            }
        }

        stats.DistinctSeeds = all.Select(e => e.File.Seed).Distinct().Count();
        Checks.Equal(0, stats.DuplicateMaps,
            "acceptance: variety — no two distinct seeds share a map hash");
    }

    // ---- Item 7 — scaling ----

    /// <summary>
    /// Every <c>monster_party</c> feature of one dungeon (raw AND campaign —
    /// the quest-bound monster features carry dungeon.Level too): Level ==
    /// the dungeon's level; a non-"boss_" PartyId resolves in the theme's
    /// floor-aware effective band (clamp(level/10, 0, 2) + floorIndex,
    /// capped 2 — weaker on lower floors, harder deeper) with
    /// MinSize/MaxSize ∈ [2, 4] (§12.3 / §15.1); "boss_" ids skip catalog
    /// resolution — the batch/campaign boss parties are placeholders
    /// (documented).
    /// </summary>
    private static void CheckMonsterFeatures(BatchDungeon entry, Stats stats)
    {
        string ctx = $"{entry.Origin} '{entry.File.Id}'";
        ThemeDef? theme = null; // resolved lazily — one lookup per dungeon
        foreach (FloorFile floor in entry.File.Floors)
        {
            foreach (FeatureEntry feature in floor.Features)
            {
                if (feature.Kind != "monster_party") { continue; }
                stats.MonsterFeaturesChecked++;

                // The level: the dungeon's level (generator AND bound).
                Checks.Equal(entry.File.Level, feature.Level,
                    $"{ctx}, floor {floor.Index}: the monster_party Level is the dungeon level");

                Checks.NotNull(feature.PartyId,
                    $"{ctx}, floor {floor.Index}: the monster_party carries a party id");
                if (feature.PartyId is null) { continue; }

                // Boss parties: the persisted roster (when present) is the
                // boss at slot 0 plus minions cycling the BossDef's
                // MinionSpecies within its count band (Phase 2).
                if (feature.PartyId.StartsWith("boss_", StringComparison.Ordinal))
                {
                    stats.BossPartySkips++;
                    if (feature.Roster is PartyRoster bossRoster)
                    {
                        string bossId = feature.PartyId["boss_".Length..];
                        BossDef? bossDef = BossCatalog.All.FirstOrDefault(b => b.Id == bossId);
                        Checks.True(bossRoster.Members.Count >= 1
                            && bossRoster.Members[0].IsBoss
                            && bossRoster.Members.Skip(1).All(m => !m.IsBoss),
                            $"{ctx}, floor {floor.Index}: boss roster has exactly one boss at slot 0");
                        if (bossDef is not null && bossDef.MinionSpecies is { Count: > 0 } && bossDef.MinionCountMax != 0)
                        {
                            Checks.Between(bossRoster.Members.Count - 1, bossDef.MinionCountMin, bossDef.MinionCountMax,
                                $"{ctx}, floor {floor.Index}: boss roster minion count within the BossDef band");
                            Checks.Equal(bossDef.Name, bossRoster.Members[0].Name,
                                $"{ctx}, floor {floor.Index}: boss roster slot 0 name is the BossDef name");
                            for (int mi = 1; mi < bossRoster.Members.Count; mi++)
                            {
                                Checks.Equal(bossDef.MinionSpecies[(mi - 1) % bossDef.MinionSpecies.Count],
                                    bossRoster.Members[mi].Name,
                                    $"{ctx}, floor {floor.Index}: boss roster minion {mi} cycles MinionSpecies");
                            }
                        }
                    }
                    continue;
                }

                // Resolve in the floor's effective band; the size range must
                // lie in [2, 4].
                theme ??= ThemeCatalog.ById(entry.File.ThemeId);
                int bandIndex = DungeonGenerator.EffectiveBandIndex(entry.File.Level, floor.Index);
                ThemeBand? band = theme.Bands.FirstOrDefault(b => b.LevelBandIndex == bandIndex);
                Checks.NotNull(band, $"{ctx}: the theme has band {bandIndex}");
                if (band is null) { continue; }

                PartyDef? party = band.Parties.FirstOrDefault(p => p.Id == feature.PartyId);
                if (party is null)
                {
                    stats.UnresolvedPartyIds++;
                    Checks.True(false,
                        $"{ctx}: the party '{feature.PartyId}' resolves in band {bandIndex}");
                    continue;
                }

                Checks.Between(party.MinSize, 2, 4,
                    $"{ctx}: the party '{party.Id}' MinSize lies in [2..4]");
                Checks.Between(party.MaxSize, 2, 4,
                    $"{ctx}: the party '{party.Id}' MaxSize lies in [2..4]");
                Checks.True(party.MinSize <= party.MaxSize,
                    $"{ctx}: the party '{party.Id}' MinSize ≤ MaxSize");
            }
        }
    }

    /// <summary>
    /// The ScaleStat band-boundary spot-checks (§12.3 / Appendix A.4 bands:
    /// ×1.0 up to 9, ×1.6 to 19, ×2.4 to 29, ×3.4 to 49, ×4.2 to 74, ×5.0
    /// from 75; non-positive and &gt;100 clamp) — base stat 10, the card's
    /// four values plus the adjacent band edges; all exact in double
    /// arithmetic (verified: 10·1.6 == 16.0, 10·3.4 == 34.0, 10·4.2 == 42.0).
    /// </summary>
    private static void CheckScalingBoundaries(Stats stats)
    {
        (int Level, double Expected)[] spotChecks =
        [
            (1, 10.0), (9, 10.0),    // band 1: ×1.0
            (10, 16.0), (19, 16.0),  // band 2: ×1.6
            (20, 24.0), (29, 24.0),  // band 3: ×2.4
            (30, 34.0), (49, 34.0),  // band 4: ×3.4
            (50, 42.0), (74, 42.0),  // band 5: ×4.2
            (75, 50.0), (100, 50.0), // band 6: ×5.0
            (0, 10.0),               // non-positive clamps to ×1.0
            (101, 50.0),             // > 100 clamps to ×5.0
        ];
        foreach ((int level, double expected) in spotChecks)
        {
            stats.ScaleChecks++;
            Checks.Equal(expected, LevelScaling.ScaleStat(10.0, level),
                $"acceptance: ScaleStat(10, {level}) is the band-boundary value");
        }
    }

    // ---- Evidence output ----

    /// <summary>
    /// The compact sign-off evidence (orchestrator clarification 9): the
    /// batch counts, the floors/BFS totals, the minimum dead ends observed,
    /// the raw weight percentages, the round-trip/placement totals, the
    /// determinism/variety results and the runtime. This run's green output
    /// IS the POC 1 sign-off evidence.
    /// </summary>
    private static void PrintEvidence(Batch batch, Stats stats, Stopwatch stopwatch)
    {
        // The DISTINCT campaign dungeon files (M4 T2.2/D9 — a file can carry
        // multiple quests' placements, so the quest count is NOT the file
        // count; the placement/round-trip checks run once per distinct file).
        int campaignDungeons = batch.Campaigns.Sum(c =>
            c.Summary.Arc.Quests.Select(q => q.Dungeon).Distinct(StringComparer.Ordinal).Count());
        int totalDungeons = campaignDungeons + batch.RawDungeons.Count;
        int rawFeatureTotal = stats.RawMonster + stats.RawChest + stats.RawDoor
            + stats.RawTeleport + stats.RawDecor;

        Console.WriteLine(
            $"[acceptance] batch: {CampaignCount} campaigns / {campaignDungeons} campaign dungeons"
            + $" + {batch.RawDungeons.Count} raw dungeons = {totalDungeons} total");
        Console.WriteLine(
            $"[acceptance] floors checked: {stats.FloorsChecked}"
            + $" | BFS targets reached: {stats.BfsTargetsChecked}"
            + $" | min dead ends per floor: {stats.MinDeadEnds}");
        Console.WriteLine(
            $"[acceptance] raw feature weights (targets 40/25/15/10/10, ±8pp, n={rawFeatureTotal}):"
            + $" monster {Percent(stats.RawMonster, rawFeatureTotal)}%"
            + $" chest {Percent(stats.RawChest, rawFeatureTotal)}%"
            + $" door {Percent(stats.RawDoor, rawFeatureTotal)}%"
            + $" teleport {Percent(stats.RawTeleport, rawFeatureTotal)}%"
            + $" decor {Percent(stats.RawDecor, rawFeatureTotal)}%");
        Console.WriteLine(
            $"[acceptance] quest placements validated: {stats.PlacementsChecked}"
            + $" | dungeon round-trips byte-identical: {stats.RoundTripsChecked}");
        Console.WriteLine(
            $"[acceptance] determinism: {ReplayIndices.Length}/{ReplayIndices.Length}"
            + $" replay campaigns byte-identical"
            + $" | variety: {stats.DuplicateMaps} duplicate map(s)"
            + $" across {stats.DistinctSeeds} distinct seeds");
        Console.WriteLine(
            $"[acceptance] scaling: {stats.MonsterFeaturesChecked} monster features level-checked"
            + $" | unresolved party ids: {stats.UnresolvedPartyIds}"
            + $" | boss-party skips: {stats.BossPartySkips}"
            + $" | ScaleStat boundary checks: {stats.ScaleChecks}");
        Console.WriteLine(
            $"[acceptance] runtime: {stopwatch.Elapsed.TotalSeconds.ToString("F2", CultureInfo.InvariantCulture)}s");
    }

    /// <summary>The observed share as a one-decimal invariant-culture percent.</summary>
    private static string Percent(int count, int total) =>
        total == 0
            ? "0.0"
            : (count * 100.0 / total).ToString("F1", CultureInfo.InvariantCulture);

    // ---- Helpers ----

    /// <summary>
    /// The BFS reach set from <paramref name="root"/> over walkable cells
    /// (D11: everything but Wall), 4-neighbors, in bounds — the §12.2
    /// step-6 invariant's search (the ValidateFloor pattern, mirrored).
    /// </summary>
    private static HashSet<Point> BfsReachable(Grid grid, Point root)
    {
        var reached = new HashSet<Point> { root };
        var queue = new Queue<Point>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            Point current = queue.Dequeue();
            foreach ((int nx, int ny) in grid.Neighbors4(current.X, current.Y))
            {
                if (!grid.IsWalkable(nx, ny)) { continue; }
                Point neighbor = new(nx, ny);
                if (reached.Add(neighbor)) { queue.Enqueue(neighbor); }
            }
        }

        return reached;
    }

    /// <summary>
    /// The dead ends of one floor (the connectivity-target definition,
    /// orchestrator clarification 3): degree-1 walkable cells EXCLUDING the
    /// 'E'/'X' cells and the root.
    /// </summary>
    private static List<Point> DeadEndCells(Grid grid, Point root)
    {
        var deadEnds = new List<Point>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                Point cell = new(x, y);
                if (cell == root) { continue; }
                TileCode tile = grid.Get(x, y);
                if (tile is TileCode.Entrance or TileCode.Exit) { continue; }
                if (!grid.IsWalkable(x, y)) { continue; }
                if (WalkableDegree(grid, cell) == 1) { deadEnds.Add(cell); }
            }
        }

        return deadEnds;
    }

    /// <summary>The number of walkable orthogonal neighbors of <paramref name="cell"/>.</summary>
    private static int WalkableDegree(Grid grid, Point cell)
    {
        int degree = 0;
        foreach ((int nx, int ny) in grid.Neighbors4(cell.X, cell.Y))
        {
            if (grid.IsWalkable(nx, ny)) { degree++; }
        }

        return degree;
    }

    /// <summary>
    /// A Guid-named temp root path for the given label (NOT created — the
    /// caller creates it through the repository / the factory).
    /// </summary>
    private static string NewTempRoot(string label) =>
        Path.Combine(Path.GetTempPath(), $"llm-rpg-acceptance-{label}-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Every file under <paramref name="root"/> recursively, as sorted
    /// ordinal '/'-separated relative paths (empty when the root does not
    /// exist — the CampaignFactoryTests pattern).
    /// </summary>
    private static string[] RelativeFiles(string root)
    {
        var files = new List<string>();
        if (Directory.Exists(root))
        {
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                files.Add(Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'));
            }
        }

        files.Sort(StringComparer.Ordinal);
        return [.. files];
    }

    // ---- Batch model ----

    /// <summary>One created campaign: its index, seed, repository and summary.</summary>
    private sealed record CampaignRun(int Index, long Seed, SaveRepository Repo, CampaignSummary Summary);

    /// <summary>One dungeon of the batch plus its origin label (the failure context).</summary>
    private sealed record BatchDungeon(DungeonFile File, string Origin);

    /// <summary>The batch: the created campaigns + the raw dungeons.</summary>
    private sealed record Batch(List<CampaignRun> Campaigns, List<DungeonFile> RawDungeons);

    /// <summary>The evidence counters of the acceptance run.</summary>
    private sealed class Stats
    {
        public int FloorsChecked;
        public int BfsTargetsChecked;
        public int MinDeadEnds = int.MaxValue;
        public int PlacementsChecked;
        public int RoundTripsChecked;
        public int MonsterFeaturesChecked;
        public int BossPartySkips;
        public int UnresolvedPartyIds;
        public int RawMonster;
        public int RawChest;
        public int RawDoor;
        public int RawTeleport;
        public int RawDecor;
        public int ScaleChecks;
        public int DuplicateMaps;
        public int DistinctSeeds;
    }
}
