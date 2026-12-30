using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite for the quest binder (T3.3, spec §12.6 / §11.2 / Appendix A.6): one
// flag of each purpose on a generated 2-floor crypt dungeon (tile + feature +
// degree invariants per purpose, the boss-party variant, the input file's
// immutability), the post-binding BFS validation invariant (tile swaps among
// walkable codes keep the network connected), per-seed determinism (ToJson
// byte identity via the T3.1 serializer), the 8-flag no-reuse stress, and the
// chest override path (a hand-built floor where every dead end carries a
// feature tile, plus sequential chest binds on the same bound result with the
// override-vs-preferred split measured and reported).

/// <summary>
/// Suite for <see cref="QuestBinder"/> (T3.3): flag placements on generated
/// dungeons — the A.6 purpose table's tiles and features, determinism,
/// no-reuse uniqueness, immutability of the input file, and the §12.2 step 3
/// override path with its stale-entry cleanup.
/// </summary>
public static class QuestBinderTests
{
    /// <summary>The synthetic dungeons' id (also the quests' Dungeon field).</summary>
    private const string DungeonId = "dg_quest_bind";

    public static void Run()
    {
        OneFlagOfEachPurposeLandsOnItsTileAndFeature(); // card a
        BoundFloorsStillPassBfsValidation();             // card b
        BindingIsDeterministicPerSeed();                 // card c
        EightFlagsKeepPlacementsUniqueAndCorrect();      // card d
        OverridePathCleansStaleEntries();                // card e
    }

    /// <summary>
    /// Card a — a generated 2-floor crypt dungeon (level 12, fixed seed) + a
    /// synthetic quest with exactly one flag of EACH purpose: the bound file
    /// holds 4 FlagPlacements (names/purposes in declaration order, floor
    /// indices in range, distinct (floor,x,y) triples, PartyId non-null ONLY
    /// for monster); per purpose the cell carries its tile and invariants —
    /// chest: 'C' on a degree-1 dead end with a theme-pool chest entry; door:
    /// 'D' on a corridor cell (degree ≥ 2 — tile swaps never change degrees);
    /// teleport: 'T'; monster: 'Q' with a monster_party feature at the
    /// dungeon level whose party id lies in the clamped band's parties
    /// (clamp(12/10) = 1). Run TWICE for the monster party: BossId null → a
    /// crypt band-1 party; BossId "skeleton_warlord" → "boss_skeleton_warlord"
    /// on both the placement and the feature. The input file stays UNTOUCHED
    /// (flags empty, tiles and features unchanged).
    /// </summary>
    private static void OneFlagOfEachPurposeLandsOnItsTileAndFeature()
    {
        DungeonFile dungeon = GenerateDungeon(4242);
        ThemeDef crypt = ThemeCatalog.ById("crypt");
        string ctx = "one-flag-of-each-purpose";

        // Pre-bind snapshot (the immutability check below).
        string[] tilesBefore = dungeon.Floors.Select(f => f.Tiles).ToArray();
        List<FeatureEntry>[] featuresBefore = dungeon.Floors.Select(f => f.Features.ToList()).ToArray();

        Quest quest = MakeQuest("q_binder_all_purposes", AllPurposeDecls(), bossId: null);
        DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(777));

        // 4 placements: names/purposes in declaration order, floor indices in
        // range, PartyId null except for monster, distinct (floor,x,y).
        Checks.Equal(4, bound.Flags.Count, $"{ctx}: 4 FlagPlacements appended");
        var triples = new HashSet<(int Floor, int X, int Y)>();
        for (int i = 0; i < 4; i++)
        {
            FlagPlacement p = bound.Flags[i];
            FlagDecl decl = quest.Flags[i];
            string pctx = $"{ctx}: placement {i} ('{p.Name}')";
            Checks.Equal(decl.Name, p.Name, $"{pctx}: the name matches the declaration");
            Checks.Equal(decl.Purpose.ToString().ToLowerInvariant(), p.Purpose,
                $"{pctx}: the purpose serializes snake_case");
            Checks.True(p.Floor >= 0 && p.Floor < bound.Floors.Count,
                $"{pctx}: the floor index {p.Floor} lies in [0..{bound.Floors.Count - 1}]");
            if (p.Purpose != "monster")
            {
                Checks.True(p.PartyId is null, $"{pctx}: PartyId is null for a non-monster purpose");
            }
            triples.Add((p.Floor, p.X, p.Y));
        }
        Checks.Equal(4, triples.Count, $"{ctx}: all 4 (floor,x,y) triples are distinct");

        // Per-purpose tile/feature/degree invariants (shared helper).
        foreach (FlagPlacement p in bound.Flags)
        {
            AssertPlacementInvariants(bound, quest, p, ctx);
        }

        // The band clamp for level 12 is band 1 (documented convention).
        int bandIndex = Math.Clamp(dungeon.Level / 10, 0, 2);
        Checks.Equal(1, bandIndex, $"{ctx}: the band clamp picks band 1 for level 12");
        var bandPartyIds = new HashSet<string>(
            crypt.Bands.First(b => b.LevelBandIndex == bandIndex).Parties.Select(party => party.Id));
        FlagPlacement monster = bound.Flags.First(f => f.Purpose == "monster");
        Checks.True(bandPartyIds.Contains(monster.PartyId ?? ""),
            $"{ctx}: the monster party '{monster.PartyId}' lies in the crypt band-1 parties");

        // The BossId variant (run TWICE per the card): the monster placement
        // AND its feature carry "boss_" + BossId.
        Quest bossQuest = MakeQuest("q_binder_boss", AllPurposeDecls(), bossId: "skeleton_warlord");
        DungeonFile bossBound = QuestBinder.BindQuest(dungeon, bossQuest, new SeededRng(778));
        FlagPlacement bossMonster = bossBound.Flags.First(f => f.Purpose == "monster");
        Checks.Equal("boss_skeleton_warlord", bossMonster.PartyId,
            $"{ctx}: the BossId variant — the monster placement carries the boss party id");
        FeatureEntry? bossEntry = FindFeatureAt(bossBound.Floors[bossMonster.Floor],
            new Point(bossMonster.X, bossMonster.Y));
        Checks.NotNull(bossEntry, $"{ctx}: the BossId variant — a monster_party feature sits at the trigger cell");
        if (bossEntry is not null)
        {
            Checks.Equal("boss_skeleton_warlord", bossEntry.PartyId,
                $"{ctx}: the BossId variant — the feature carries the boss party id");
            Checks.Equal(dungeon.Level, bossEntry.Level,
                $"{ctx}: the BossId variant — the feature carries the dungeon level");
        }

        // Immutability: the input file is untouched (flags empty, tiles and
        // features unchanged) and the scalars echo into the bound file.
        Checks.Equal(0, dungeon.Flags.Count, $"{ctx}: the input file's flags stay empty");
        for (int i = 0; i < dungeon.Floors.Count; i++)
        {
            Checks.Equal(tilesBefore[i], dungeon.Floors[i].Tiles,
                $"{ctx}: floor {i}'s Tiles string is unchanged");
            Checks.True(dungeon.Floors[i].Features.SequenceEqual(featuresBefore[i]),
                $"{ctx}: floor {i}'s feature list is unchanged");
        }
        Checks.Equal(dungeon.Id, bound.Id, $"{ctx}: the id echoes");
        Checks.Equal(dungeon.Level, bound.Level, $"{ctx}: the level echoes");
        Checks.Equal(dungeon.ThemeId, bound.ThemeId, $"{ctx}: the theme echoes");
        Checks.Equal(dungeon.Status, bound.Status, $"{ctx}: the status echoes");
        Checks.Equal(dungeon.Floors.Count, bound.Floors.Count, $"{ctx}: the floor count echoes");
    }

    /// <summary>
    /// Card b — the BFS validation invariant post-binding: 10 seeds × the
    /// 4-purpose quest; EVERY floor of every bound dungeon passes
    /// <see cref="DungeonGenerator.ValidateFloor"/> with the entrance-rule
    /// root (D5 — index 0 → the 'E' cell, index &gt; 0 → the 'U' cell; the
    /// small root scan is mirrored in-test). Tile swaps among walkable codes
    /// (Floor ↔ C/D/T/Q) never change degrees or connectivity (D11), so the
    /// generator's guarantee survives the binding.
    /// </summary>
    private static void BoundFloorsStillPassBfsValidation()
    {
        for (int seed = 0; seed < 10; seed++)
        {
            long seedValue = seed * 977 + 13;
            DungeonFile dungeon = GenerateDungeon(seedValue);
            Quest quest = MakeQuest($"q_val_{seed}", AllPurposeDecls());
            DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(seed + 1));
            string ctx = $"seed {seedValue}";

            foreach (FloorFile floor in bound.Floors)
            {
                Point? root = FindEntranceRuleRoot(floor);
                Checks.True(root is not null,
                    $"{ctx}, floor {floor.Index}: the entrance rule found a root cell");
                if (root is null) { continue; }
                Checks.True(DungeonGenerator.ValidateFloor(floor, root.Value),
                    $"{ctx}, floor {floor.Index}: ValidateFloor passes post-binding");
            }
        }
    }

    /// <summary>
    /// Card c — determinism: the same dungeon + the same quest + the same rng
    /// seed produce BYTE-IDENTICAL bound files (ToJson via the T3.1
    /// serializer; compared with True — the JSON strings are kilobytes each)
    /// across 5 seeds. A different seed: no assertion (the card) — run to
    /// prove the other draw stream never throws.
    /// </summary>
    private static void BindingIsDeterministicPerSeed()
    {
        DungeonFile dungeon = GenerateDungeon(31337);
        Quest quest = MakeQuest("q_det", AllPurposeDecls());

        for (int seed = 0; seed < 5; seed++)
        {
            long rngSeed = seed * 101 + 7;
            string ctx = $"rng seed {rngSeed}";

            DungeonFile a = QuestBinder.BindQuest(dungeon, quest, new SeededRng(rngSeed));
            DungeonFile b = QuestBinder.BindQuest(dungeon, quest, new SeededRng(rngSeed));

            Checks.True(DungeonFileIo.ToJson(a) == DungeonFileIo.ToJson(b),
                $"{ctx}: identical (dungeon, quest, seed) → byte-identical bound file");

            // A different seed: placements may differ (no assertion) — the
            // run itself must not throw.
            QuestBinder.BindQuest(dungeon, quest, new SeededRng(rngSeed + 1));
        }
    }

    /// <summary>
    /// Card d — the no-reuse stress: a quest with 8 flags (2 per purpose) on
    /// the 2-floor dungeon → 8 unique placements (distinct (floor,x,y)
    /// triples), declaration order preserved, and every placement's tiles /
    /// features / degrees correct per purpose (the shared invariant helper).
    /// </summary>
    private static void EightFlagsKeepPlacementsUniqueAndCorrect()
    {
        DungeonFile dungeon = GenerateDungeon(8080);
        Quest quest = MakeQuest("q_stress_8",
        [
            new FlagDecl("stress_chest_1", FlagPurpose.Chest, "the first chest"),
            new FlagDecl("stress_chest_2", FlagPurpose.Chest, "the second chest"),
            new FlagDecl("stress_door_1", FlagPurpose.Door, "the first door"),
            new FlagDecl("stress_door_2", FlagPurpose.Door, "the second door"),
            new FlagDecl("stress_teleport_1", FlagPurpose.Teleport, "the first teleport"),
            new FlagDecl("stress_teleport_2", FlagPurpose.Teleport, "the second teleport"),
            new FlagDecl("stress_monster_1", FlagPurpose.Monster, "the first trigger"),
            new FlagDecl("stress_monster_2", FlagPurpose.Monster, "the second trigger"),
        ]);
        string ctx = "8-flag stress";

        DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(99));

        Checks.Equal(8, bound.Flags.Count, $"{ctx}: 8 FlagPlacements appended");
        var triples = new HashSet<(int Floor, int X, int Y)>();
        for (int i = 0; i < 8; i++)
        {
            FlagPlacement p = bound.Flags[i];
            Checks.Equal(quest.Flags[i].Name, p.Name,
                $"{ctx}: placement {i} keeps the declaration order");
            Checks.True(p.Floor >= 0 && p.Floor < bound.Floors.Count,
                $"{ctx}: placement '{p.Name}' floor index lies in range");
            triples.Add((p.Floor, p.X, p.Y));
        }
        Checks.Equal(8, triples.Count, $"{ctx}: all 8 (floor,x,y) triples are distinct (no cell reuse)");

        foreach (FlagPlacement p in bound.Flags)
        {
            AssertPlacementInvariants(bound, quest, p, ctx);
        }
    }

    /// <summary>
    /// Card e — the chest override path (§12.2 step 3 "overriding"): e1
    /// hand-builds a floor where EVERY dead end carries a feature tile (the
    /// only degree-1 cell is a decor stub with a decor entry), so the
    /// preferred list is empty and the override fires deterministically;
    /// e2 runs sequential chest binds on the SAME bound result (fresh
    /// BindQuest calls, two chest flags each, fresh rng per call) and checks
    /// the file-wide entry↔tile consistency after every bind.
    /// </summary>
    private static void OverridePathCleansStaleEntries()
    {
        OverrideFiresWhenEveryDeadEndCarriesAFeature();      // e1
        SequentialChestBindsKeepEntriesAndTilesConsistent(); // e2
    }

    /// <summary>
    /// e1 — the override on a hand-built 7×5 floor: the corridor
    /// #E...X# with a one-cell stub down to a decor cell ('*' + a decor
    /// FeatureEntry at (2,3)) — the stub tip is the ONLY degree-1 cell, so no
    /// plain-Floor dead end exists and the chest's preferred list is empty.
    /// The bind must pick the decor cell (the only override candidate), paint
    /// 'C' there, REMOVE the stale decor entry, append the chest entry with a
    /// theme-pool item, keep the cell degree-1, keep ValidateFloor passing,
    /// and leave the input file untouched.
    /// </summary>
    private static void OverrideFiresWhenEveryDeadEndCarriesAFeature()
    {
        string[] rows =
        [
            "#######",
            "#E...X#",
            "##.####",
            "##*####",
            "#######",
        ];
        FloorFile floor = new FloorFile(0, 7, 5, string.Join("\n", rows),
            [new FeatureEntry("decor", 2, 3, Level: null, PartyId: null, ItemId: null)]);
        DungeonFile dungeon = new DungeonFile(
            "dg_override", "The Override Test", "crypt", 12, 99, 12, 1, "accessible", [floor], []);
        Quest quest = MakeQuest("q_override",
            [new FlagDecl("override_the_decor", FlagPurpose.Chest, "the decor stub becomes the chest")]);
        string ctx = "override hand-built";

        // Premise: no plain-Floor dead end exists — the preferred list is
        // empty, so the override path MUST fire.
        Grid grid = Parse(floor);
        Checks.Equal(0, CountPlainFloorDeadEnds(grid, floor.Features),
            $"{ctx}: premise — the floor holds no plain-Floor dead end");

        DungeonFile bound = QuestBinder.BindQuest(dungeon, quest, new SeededRng(5));

        Checks.Equal(1, bound.Flags.Count, $"{ctx}: one placement appended");
        FlagPlacement p = bound.Flags[0];
        Checks.Equal("override_the_decor", p.Name, $"{ctx}: the placement keeps the flag name");
        Checks.Equal("chest", p.Purpose, $"{ctx}: the purpose serializes snake_case");
        Checks.Equal(0, p.Floor, $"{ctx}: the placement sits on floor 0");
        Checks.Equal(2, p.X, $"{ctx}: the override landed on the decor cell (x)");
        Checks.Equal(3, p.Y, $"{ctx}: the override landed on the decor cell (y)");
        Checks.True(p.PartyId is null, $"{ctx}: PartyId is null for a chest flag");

        FloorFile boundFloor = bound.Floors[0];
        Grid boundGrid = Parse(boundFloor);
        Checks.Equal(TileCode.Chest, boundGrid.Get(2, 3), $"{ctx}: the decor cell is now 'C'");
        Checks.Equal(1, WalkableDegree(boundGrid, new Point(2, 3)),
            $"{ctx}: the cell stays a degree-1 dead end");

        // Stale cleanup: the decor entry is gone; exactly one entry remains —
        // the chest's, holding a theme-pool item.
        Checks.Equal(1, boundFloor.Features.Count, $"{ctx}: the stale decor entry was removed");
        FeatureEntry entry = boundFloor.Features[0];
        Checks.Equal("chest", entry.Kind, $"{ctx}: the remaining entry is the chest's");
        Checks.Equal(2, entry.X, $"{ctx}: the chest entry sits at (2,3) x");
        Checks.Equal(3, entry.Y, $"{ctx}: the chest entry sits at (2,3) y");
        Checks.True(ThemeCatalog.ById("crypt").ItemPool.Contains(entry.ItemId ?? ""),
            $"{ctx}: the chest item '{entry.ItemId}' lies in the crypt pool");
        Checks.True(entry.Level is null && entry.PartyId is null,
            $"{ctx}: the chest entry carries no level/party");

        // Connectivity survives the override (D11 walkability).
        Point? root = FindEntranceRuleRoot(boundFloor);
        Checks.True(root is not null, $"{ctx}: the entrance rule found a root cell");
        if (root is not null)
        {
            Checks.True(DungeonGenerator.ValidateFloor(boundFloor, root.Value),
                $"{ctx}: ValidateFloor passes after the override");
        }

        // Immutability: the input file is untouched.
        Checks.Equal(string.Join("\n", rows), dungeon.Floors[0].Tiles,
            $"{ctx}: the input floor's Tiles string is unchanged");
        Checks.Equal(1, dungeon.Floors[0].Features.Count,
            $"{ctx}: the input floor's feature list is unchanged");
        Checks.Equal("decor", dungeon.Floors[0].Features[0].Kind,
            $"{ctx}: the input decor entry survives");
    }

    /// <summary>
    /// e2 — sequential chest binds on the SAME bound result: three fresh
    /// BindQuest calls (two chest flags each, fresh rng per call —
    /// simulating sequential quests). Per bind: the flags array accumulates
    /// (2 per bind), the placements stay unique within the call, every chest
    /// cell is a degree-1 'C' cell with a theme-pool chest entry, and
    /// ValidateFloor keeps passing on every floor. File-wide entry↔tile
    /// consistency after every bind: every feature entry sits on its kind's
    /// tile (chest → 'C', decor → '*', monster_party → 'M' — NO 'Q' cells
    /// exist in this chest-only scenario; the card's documented nuance is
    /// that monster-flag 'Q' cells intentionally pair with monster_party
    /// entries, which this scenario never creates), and conversely every 'C'
    /// cell carries a chest entry, every 'M' cell a monster_party entry and
    /// every '*' cell a decor entry. The override-vs-preferred split is
    /// MEASURED (a chest cell whose pre-bind tile was not '.' went through
    /// the override path) and reported.
    /// </summary>
    private static void SequentialChestBindsKeepEntriesAndTilesConsistent()
    {
        DungeonFile dungeon = GenerateDungeon(60606);
        DungeonFile current = dungeon;
        ThemeDef crypt = ThemeCatalog.ById("crypt");
        int totalPreferred = 0;
        int totalOverrides = 0;

        for (int bind = 1; bind <= 3; bind++)
        {
            Quest quest = MakeQuest($"q_seq_{bind}",
            [
                new FlagDecl($"seq_chest_{bind}_a", FlagPurpose.Chest, "the first sequential chest"),
                new FlagDecl($"seq_chest_{bind}_b", FlagPurpose.Chest, "the second sequential chest"),
            ]);
            string ctx = $"sequential bind {bind}";

            // Pre-bind state (the measurement baseline for this call).
            Grid[] gridsBefore = current.Floors.Select(Parse).ToArray();

            DungeonFile bound = QuestBinder.BindQuest(current, quest, new SeededRng(bind * 37 + 11));
            current = bound;

            // This call's placements: the last 2 of the accumulated flags.
            Checks.Equal(2 * bind, bound.Flags.Count,
                $"{ctx}: the flags array accumulates (original + 2 per bind)");
            var triples = new HashSet<(int Floor, int X, int Y)>();
            for (int i = bound.Flags.Count - 2; i < bound.Flags.Count; i++)
            {
                FlagPlacement p = bound.Flags[i];
                string pctx = $"{ctx}: placement '{p.Name}'";
                Checks.Equal("chest", p.Purpose, $"{pctx}: the purpose is chest");
                Checks.True(p.PartyId is null, $"{pctx}: PartyId is null");
                Checks.True(triples.Add((p.Floor, p.X, p.Y)),
                    $"{pctx}: the (floor,x,y) triple is new (no reuse within the call)");

                Grid grid = Parse(bound.Floors[p.Floor]);
                var cell = new Point(p.X, p.Y);
                Checks.Equal(TileCode.Chest, grid.Get(p.X, p.Y), $"{pctx}: the tile is 'C'");
                Checks.Equal(1, WalkableDegree(grid, cell), $"{pctx}: the cell is a degree-1 dead end");

                FeatureEntry? entry = FindFeatureAt(bound.Floors[p.Floor], cell);
                Checks.NotNull(entry, $"{pctx}: a chest feature sits at the cell");
                if (entry is not null)
                {
                    Checks.Equal("chest", entry.Kind, $"{pctx}: the entry kind is 'chest'");
                    Checks.True(crypt.ItemPool.Contains(entry.ItemId ?? ""),
                        $"{pctx}: the chest item '{entry.ItemId}' lies in the crypt pool");
                }

                // Measurement: the pre-bind tile — '.' → the preferred path;
                // anything else (a feature tile) → the override path.
                if (gridsBefore[p.Floor].Get(p.X, p.Y) == TileCode.Floor)
                {
                    totalPreferred++;
                }
                else
                {
                    totalOverrides++;
                }
            }

            // File-wide entry↔tile consistency + connectivity (both floors).
            foreach (FloorFile floor in bound.Floors)
            {
                Grid grid = Parse(floor);
                foreach (FeatureEntry feature in floor.Features)
                {
                    TileCode expected = feature.Kind switch
                    {
                        "chest" => TileCode.Chest,
                        "decor" => TileCode.Decor,
                        "monster_party" => TileCode.MonsterSpawn,
                        _ => TileCode.Wall, // unknown kind — the equality fails loudly
                    };
                    Checks.Equal(expected, grid.Get(feature.X, feature.Y),
                        $"{ctx}, floor {floor.Index}: feature '{feature.Kind}' at "
                            + $"({feature.X},{feature.Y}) sits on its kind's tile");
                }
                for (int y = 0; y < grid.Height; y++)
                {
                    for (int x = 0; x < grid.Width; x++)
                    {
                        var cell = new Point(x, y);
                        switch (grid.Get(x, y))
                        {
                            case TileCode.Chest:
                                Checks.True(FindFeatureAt(floor, cell) is { Kind: "chest" },
                                    $"{ctx}, floor {floor.Index}: the 'C' cell ({x},{y}) carries a chest entry");
                                break;
                            case TileCode.MonsterSpawn:
                                Checks.True(FindFeatureAt(floor, cell) is { Kind: "monster_party" },
                                    $"{ctx}, floor {floor.Index}: the 'M' cell ({x},{y}) carries a monster_party entry");
                                break;
                            case TileCode.Decor:
                                Checks.True(FindFeatureAt(floor, cell) is { Kind: "decor" },
                                    $"{ctx}, floor {floor.Index}: the '*' cell ({x},{y}) carries a decor entry");
                                break;
                            case TileCode.QuestTrigger:
                                Checks.True(false,
                                    $"{ctx}, floor {floor.Index}: no 'Q' cell exists in the chest-only scenario");
                                break;
                        }
                    }
                }

                Point? root = FindEntranceRuleRoot(floor);
                Checks.True(root is not null,
                    $"{ctx}, floor {floor.Index}: the entrance rule found a root cell");
                if (root is not null)
                {
                    Checks.True(DungeonGenerator.ValidateFloor(floor, root.Value),
                        $"{ctx}, floor {floor.Index}: ValidateFloor passes after the sequential bind");
                }
            }
        }

        Console.WriteLine($"[T3.3 override] sequential chest binds: {totalPreferred} preferred "
            + $"(pre-tile '.'), {totalOverrides} override (pre-tile feature tile)");
    }

    /// <summary>
    /// Asserts one placement's invariants per purpose: the tile; the degree
    /// rule (chest: degree-1 dead end; door: corridor degree ≥ 2 — tile swaps
    /// between walkable codes never change degrees); the feature entry
    /// (chest: a theme-pool item, no level/party; monster: monster_party at
    /// the dungeon level with the placement's party id); the PartyId rule
    /// (non-null only for monster); the tile-only rule for door/teleport (no
    /// feature entry — §12.7); and the monster party id itself (the quest's
    /// boss party when set, else the clamped band's parties).
    /// </summary>
    private static void AssertPlacementInvariants(DungeonFile bound, Quest quest, FlagPlacement p, string ctx)
    {
        Grid grid = Parse(bound.Floors[p.Floor]);
        var cell = new Point(p.X, p.Y);
        int degree = WalkableDegree(grid, cell);
        string pctx = $"{ctx}: placement '{p.Name}' ({p.Purpose}) at floor {p.Floor} ({p.X},{p.Y})";

        switch (p.Purpose)
        {
            case "chest":
                Checks.Equal(TileCode.Chest, grid.Get(p.X, p.Y), $"{pctx}: the tile is 'C'");
                Checks.Equal(1, degree, $"{pctx}: the cell is a degree-1 dead end post-bind");
                Checks.True(p.PartyId is null, $"{pctx}: PartyId is null");
                FeatureEntry? chestEntry = FindFeatureAt(bound.Floors[p.Floor], cell);
                Checks.NotNull(chestEntry, $"{pctx}: a chest feature sits at the cell");
                if (chestEntry is not null)
                {
                    Checks.Equal("chest", chestEntry.Kind, $"{pctx}: the entry kind is 'chest'");
                    Checks.True(chestEntry.Level is null && chestEntry.PartyId is null,
                        $"{pctx}: the chest entry carries no level/party");
                    ThemeDef theme = ThemeCatalog.ById(bound.ThemeId);
                    Checks.True(theme.ItemPool.Contains(chestEntry.ItemId ?? ""),
                        $"{pctx}: the chest item '{chestEntry.ItemId}' lies in theme '{theme.Id}' pool");
                }
                break;

            case "door":
                Checks.Equal(TileCode.LockedDoor, grid.Get(p.X, p.Y), $"{pctx}: the tile is 'D'");
                Checks.True(degree >= 2, $"{pctx}: the cell is a corridor cell (degree ≥ 2) post-bind");
                Checks.True(p.PartyId is null, $"{pctx}: PartyId is null");
                Checks.True(FindFeatureAt(bound.Floors[p.Floor], cell) is null,
                    $"{pctx}: a locked door carries no feature entry (§12.7)");
                break;

            case "teleport":
                Checks.Equal(TileCode.Teleport, grid.Get(p.X, p.Y), $"{pctx}: the tile is 'T'");
                Checks.True(p.PartyId is null, $"{pctx}: PartyId is null");
                Checks.True(FindFeatureAt(bound.Floors[p.Floor], cell) is null,
                    $"{pctx}: a teleport carries no feature entry (§12.7)");
                break;

            case "monster":
                Checks.Equal(TileCode.QuestTrigger, grid.Get(p.X, p.Y), $"{pctx}: the tile is 'Q'");
                Checks.NotNull(p.PartyId, $"{pctx}: the monster placement carries a party id");
                FeatureEntry? monsterEntry = FindFeatureAt(bound.Floors[p.Floor], cell);
                Checks.NotNull(monsterEntry, $"{pctx}: a monster_party feature sits at the cell");
                if (monsterEntry is not null)
                {
                    Checks.Equal("monster_party", monsterEntry.Kind,
                        $"{pctx}: the entry kind is 'monster_party'");
                    Checks.Equal(bound.Level, monsterEntry.Level,
                        $"{pctx}: the feature carries the dungeon level {bound.Level}");
                    Checks.Equal(p.PartyId, monsterEntry.PartyId,
                        $"{pctx}: the feature carries the placement's party id");
                }

                // The party id itself: the quest's boss party when set (no
                // draw), else the clamped band's parties (POC convention).
                if (quest.BossId is not null)
                {
                    Checks.Equal("boss_" + quest.BossId, p.PartyId,
                        $"{pctx}: the party id is the quest's boss party");
                }
                else
                {
                    int bandIndex = Math.Clamp(bound.Level / 10, 0, 2);
                    var bandPartyIds = new HashSet<string>(
                        ThemeCatalog.ById(bound.ThemeId)
                            .Bands.First(b => b.LevelBandIndex == bandIndex).Parties.Select(party => party.Id));
                    Checks.True(bandPartyIds.Contains(p.PartyId ?? ""),
                        $"{pctx}: the party id '{p.PartyId}' lies in the band-{bandIndex} parties");
                }
                break;
        }
    }

    /// <summary>The suite's synthetic dungeon: 2 floors, crypt theme, level 12.</summary>
    private static DungeonFile GenerateDungeon(long seed) =>
        DungeonGenerator.Generate(new DungeonRequest(DungeonId, "crypt", 2, 12, seed, Name: "The Binding Test"));

    /// <summary>
    /// A synthetic quest (the card's values: Kind "story", Giver
    /// "castle_ruler", Dungeon = the generated dungeon's id, Status
    /// "active", Visible true — irrelevant to the binding).
    /// </summary>
    private static Quest MakeQuest(string id, IReadOnlyList<FlagDecl> flags, string? bossId = null) =>
        new(id, "The Test Quest", "A synthetic quest for the binder suite.", "story", "castle_ruler",
            DungeonId, flags, new QuestReward(50, [new InventoryItem("bone_dust", 1)]), bossId, "active", true, 2);

    /// <summary>The 4 purpose declarations in A.6 order: chest, door, teleport, monster.</summary>
    private static FlagDecl[] AllPurposeDecls() =>
    [
        new FlagDecl("found_crypt_relic", FlagPurpose.Chest, "recover the relic"),
        new FlagDecl("unseal_crypt_door", FlagPurpose.Door, "open the sealed door"),
        new FlagDecl("reach_ossuary", FlagPurpose.Teleport, "reach the ossuary"),
        new FlagDecl("slain_crypt_warden", FlagPurpose.Monster, "slay the warden"),
    ];

    /// <summary>Parses a floor's Tiles string into a grid.</summary>
    private static Grid Parse(FloorFile floor) => Grid.FromRowStrings(floor.Tiles.Split('\n'));

    /// <summary>The first feature entry at <paramref name="cell"/>, or null.</summary>
    private static FeatureEntry? FindFeatureAt(FloorFile floor, Point cell) =>
        floor.Features.FirstOrDefault(f => f.X == cell.X && f.Y == cell.Y);

    /// <summary>The number of walkable orthogonal neighbors of <paramref name="cell"/>.</summary>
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
    /// Counts the plain-Floor degree-1 cells — the chest binder's preferred
    /// candidates (walkable cells with exactly one walkable orthogonal
    /// neighbor, plain Floor tile, no feature entry; the tile filter excludes
    /// entrance/exit cells by construction).
    /// </summary>
    private static int CountPlainFloorDeadEnds(Grid grid, IReadOnlyList<FeatureEntry> features)
    {
        int count = 0;
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) != TileCode.Floor) { continue; }
                if (WalkableDegree(grid, new Point(x, y)) != 1) { continue; }
                if (features.Any(f => f.X == x && f.Y == y)) { continue; }
                count++;
            }
        }
        return count;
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
}
