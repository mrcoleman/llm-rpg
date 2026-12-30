using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for QuestDungeons (M4 T1.4, D6): the inline new_dungeon creation +
// the existing-bind entry. Card a — the id scheme (dg_{theme}_{NN}, NN =
// max+1 per theme across BOTH id sources — hand-built fixtures per source,
// the mixed case, malformed-id skips, the fresh-theme 01 start — plus the
// card's no-collision check against a factory-created fixture's ids and the
// sequential-growth case). Card b — determinism (same seed → byte-identical
// files via the T3.1 serializer; the D6 carve-seed echo). Card c — the
// bound-file invariants (every flag has a FlagPlacement on a WALKABLE tile;
// chest placements on degree-1 cells — the QuestBinderTests per-purpose
// pattern). Card d — the index entry fields (id/theme/floors/level/
// "accessible"). Card e — the level clamp (0→1, 200→100, in-range pass).
// Card f — BindExisting appends (original placements preserved, scalars
// echo). Card g — purity (inputs never mutated — world/arc/quest for the
// inline path, the input file for the bind path). Card h — floors 1–4
// honored. Card i — unknown theme throws KeyNotFoundException (the
// generator precedent — the inline path and the bind path's propagation).
//
// The factory-fixture part of card a runs on a Guid-named temp root under
// Path.GetTempPath()/opencode (created/cleaned per test) — the real data
// dir is NEVER touched (the CampaignFactoryTests pattern).

/// <summary>
/// Suite for <see cref="QuestDungeons"/> (T1.4): the D6 id scheme, the
/// seed-stream determinism, the bound-file invariants, the index entry, the
/// level clamp, the append semantics of the bind path, purity and the
/// guards.
/// </summary>
public static class QuestDungeonsTests
{
    /// <summary>The fixture campaign seed (the CampaignFactoryTests precedent — 12345 = 0x3039).</summary>
    private const long FixtureSeed = 12345;

    /// <summary>
    /// The dungeon-id shape with the NN capture — the CampaignFactory
    /// contract plus the 2-digit NN group the D6 scan parses (the production
    /// pattern's test-side mirror).
    /// </summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_(\w+)_(\d{2})$", RegexOptions.Compiled);

    public static void Run()
    {
        IdSchemeAssignsMaxPlusOneWithoutCollision(); // card a
        CreationIsDeterministicPerSeed();            // card b
        BoundFileHoldsQuestInvariants();             // card c
        IndexEntryCarriesAssignedFields();           // card d
        LevelClampsToOneHundred();                   // card e
        BindExistingAppendsAndPreserves();           // card f
        PurityLeavesInputsUntouched();               // card g
        FloorsOneThroughFourAreHonored();            // card h
        UnknownThemeThrowsKeyNotFound();             // card i
    }

    /// <summary>
    /// Card a — the id scheme: NN = the 2-digit max existing NN for the
    /// theme across world.json's index + arc.json's quest dungeon ids, +1.
    /// Hand-built fixtures pin each source in isolation (arc-only,
    /// world-only), the mixed case (both contribute — 05 + 09 → 10), the
    /// malformed-id skips (a non-shape id counts for no theme) and the
    /// fresh-theme 01 start (the stub's 1-based precedent). The card's
    /// no-collision check runs against a factory-created fixture (seed
    /// 12345): for EVERY v1 theme the assigned id is max+1 over the
    /// fixture's ids and collides with none of them; appending the first
    /// result's index entry (the caller's job) grows the next NN by one.
    /// </summary>
    private static void IdSchemeAssignsMaxPlusOneWithoutCollision()
    {
        // (1) Hand-built fixtures — the arc source in isolation (a malformed
        // id in the arc is skipped by the scan).
        StoryArcFile arcWithIds = new("royal",
        [
            MakeArcQuest("dg_frost_07"),
            MakeArcQuest("dg_crypt_02"),
            MakeArcQuest("not_a_dungeon_id"), // malformed — no NN to count
        ]);
        WorldState emptyWorld = new([], [], []);
        string arcCtx = "id scheme, arc-source ids";

        Checks.Equal("dg_frost_08",
            QuestDungeons.CreateForQuest(MakeQuest("frost", 1, SingleChest()), 5, 4242, emptyWorld, arcWithIds).DungeonId,
            $"{arcCtx}: frost max 07 → 08");
        Checks.Equal("dg_crypt_03",
            QuestDungeons.CreateForQuest(MakeQuest("crypt", 1, SingleChest()), 5, 4242, emptyWorld, arcWithIds).DungeonId,
            $"{arcCtx}: crypt max 02 → 03");
        Checks.Equal("dg_ember_01",
            QuestDungeons.CreateForQuest(MakeQuest("ember", 1, SingleChest()), 5, 4242, emptyWorld, arcWithIds).DungeonId,
            $"{arcCtx}: a theme with no existing id starts at 01");

        // (2) The world source in isolation (a malformed index id is skipped).
        WorldState worldWithIds = new([], [],
        [
            new DungeonIndexEntry("dg_crypt_05", "crypt", 2, 3, "accessible"),
            new DungeonIndexEntry("dg_ember_01", "ember", 1, 1, "accessible"),
            new DungeonIndexEntry("dg_quest_bind", "crypt", 1, 1, "accessible"), // non-shape id — skipped
        ]);
        StoryArcFile emptyArc = new("royal", []);
        string worldCtx = "id scheme, world-source ids";

        Checks.Equal("dg_crypt_06",
            QuestDungeons.CreateForQuest(MakeQuest("crypt", 1, SingleChest()), 5, 4242, worldWithIds, emptyArc).DungeonId,
            $"{worldCtx}: crypt max 05 → 06 (the malformed id does not count)");
        Checks.Equal("dg_ember_02",
            QuestDungeons.CreateForQuest(MakeQuest("ember", 1, SingleChest()), 5, 4242, worldWithIds, emptyArc).DungeonId,
            $"{worldCtx}: ember max 01 → 02");

        // (3) The mixed case — BOTH sources contribute (world 05 + arc 09 → 10).
        WorldState mixedWorld = new([], [], [new DungeonIndexEntry("dg_crypt_05", "crypt", 2, 3, "accessible")]);
        StoryArcFile mixedArc = new("royal", [MakeArcQuest("dg_crypt_09")]);
        Checks.Equal("dg_crypt_10",
            QuestDungeons.CreateForQuest(MakeQuest("crypt", 1, SingleChest()), 5, 4242, mixedWorld, mixedArc).DungeonId,
            "id scheme, mixed sources: max(05, 09) + 1 → 10");

        // (4) The card's no-collision check — against a factory-created
        // fixture's ids (every v1 theme: max+1 over the fixture, colliding
        // with none; sequential creation grows NN by one).
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Quest Dungeon Id Fixture", "The id-scheme fixture premise.", FixtureSeed, repo, null));
            WorldState fixtureWorld = repo.ReadWorld(summary.Id);

            var fixtureIds = new HashSet<string>(summary.DungeonIds, StringComparer.Ordinal);
            foreach (DungeonIndexEntry entry in fixtureWorld.Dungeons)
            {
                fixtureIds.Add(entry.Id);
            }

            foreach (ThemeDef theme in ThemeCatalog.V1)
            {
                int max = MaxNNForTheme(fixtureIds, theme.Id);
                string expected = $"dg_{theme.Id}_{max + 1:00}";
                QuestDungeonResult result = QuestDungeons.CreateForQuest(
                    MakeQuest(theme.Id, 2, SingleChest()), 5, FixtureSeed, fixtureWorld, summary.Arc);
                string ctx = $"factory fixture, theme '{theme.Id}'";
                Checks.Equal(expected, result.DungeonId,
                    $"{ctx}: NN = max existing ({max}) + 1");
                Checks.True(!fixtureIds.Contains(result.DungeonId),
                    $"{ctx}: the assigned id collides with no fixture id");
            }

            // Sequential growth: append the first crypt result's index entry
            // (the caller's job — the op is pure) → the next crypt creation
            // takes NN+1 and still collides with nothing.
            QuestDungeonResult first = QuestDungeons.CreateForQuest(
                MakeQuest("crypt", 2, SingleChest()), 5, FixtureSeed, fixtureWorld, summary.Arc);
            int cryptMax = MaxNNForTheme(fixtureIds, "crypt");
            Checks.Equal($"dg_crypt_{cryptMax + 1:00}", first.DungeonId,
                "the first sequential crypt id is fixture max + 1");
            Checks.NotNull(first.NewIndexEntry, "the first result carries an index entry to append");
            WorldState grown = first.NewIndexEntry is DungeonIndexEntry appended
                ? fixtureWorld with { Dungeons = [.. fixtureWorld.Dungeons, appended] }
                : fixtureWorld;
            QuestDungeonResult second = QuestDungeons.CreateForQuest(
                MakeQuest("crypt", 2, SingleChest()), 5, FixtureSeed, grown, summary.Arc);
            Checks.Equal($"dg_crypt_{cryptMax + 2:00}", second.DungeonId,
                "the sequential crypt id grows by one over the appended entry");
            Checks.True(!fixtureIds.Contains(second.DungeonId),
                "the grown id still collides with no fixture id");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Card b — determinism: identical inputs (quest, level, campaign seed,
    /// world, arc) → BYTE-IDENTICAL bound files (ToJson via the T3.1
    /// serializer) and identical ids/index entries; the D6 carve-seed echo
    /// (the file's seed field IS Mix(campaignSeed, 3000 + dungeonCountBefore));
    /// BindExisting likewise (same dungeon/quest/seed/count → identical
    /// bytes). A different campaign seed: no assertion (the house pattern) —
    /// the run itself must not throw.
    /// </summary>
    private static void CreationIsDeterministicPerSeed()
    {
        long seed = 4242;
        WorldState world = new([], [], []);
        StoryArcFile arc = new("royal", []);
        Quest quest = MakeQuest("ember", 2, AllPurposeDecls());
        string ctx = "inline determinism";

        QuestDungeonResult a = QuestDungeons.CreateForQuest(quest, 7, seed, world, arc);
        QuestDungeonResult b = QuestDungeons.CreateForQuest(quest, 7, seed, world, arc);

        Checks.True(DungeonFileIo.ToJson(a.Bound) == DungeonFileIo.ToJson(b.Bound),
            $"{ctx}: identical (quest, level, seed, world, arc) → byte-identical file");
        Checks.Equal(a.DungeonId, b.DungeonId, $"{ctx}: the assigned id is identical");
        Checks.Equal(a.NewIndexEntry, b.NewIndexEntry, $"{ctx}: the index entry is identical");

        // The D6 carve-stream echo: the file's seed field is the documented
        // stream (dungeonCountBefore = the empty index's 0).
        Checks.Equal(SeededRng.Mix(seed, 3000 + world.Dungeons.Count), a.Bound.Seed,
            $"{ctx}: the carve seed is Mix(campaignSeed, 3000 + dungeonCountBefore)");

        // BindExisting determinism (same inputs → identical bytes).
        DungeonFile dungeon = GenerateDungeon(31337);
        Quest bindQuest = MakeQuest("dg_bind_probe", 2, AllPurposeDecls());
        DungeonFile b1 = QuestDungeons.BindExisting(dungeon, bindQuest, seed, 0);
        DungeonFile b2 = QuestDungeons.BindExisting(dungeon, bindQuest, seed, 0);
        Checks.True(DungeonFileIo.ToJson(b1) == DungeonFileIo.ToJson(b2),
            $"{ctx}: BindExisting — identical (dungeon, quest, seed, count) → byte-identical file");

        // A different campaign seed: no assertion (the card) — the run
        // itself must not throw.
        QuestDungeons.CreateForQuest(quest, 7, seed + 1, world, arc);
        QuestDungeons.BindExisting(dungeon, bindQuest, seed + 1, 0);
    }

    /// <summary>
    /// Card c — the bound-file invariants: one FlagPlacement per quest flag
    /// (declaration order, distinct cells); EVERY placement's cell is a
    /// WALKABLE tile; chest placements sit on degree-1 cells; the
    /// per-purpose tile/feature/degree/party invariants (the
    /// QuestBinderTests pattern — chest 'C' + theme-pool entry, door 'D'
    /// corridor degree ≥ 2, teleport 'T', monster 'Q' + monster_party in the
    /// clamped band).
    /// </summary>
    private static void BoundFileHoldsQuestInvariants()
    {
        Quest quest = MakeQuest("ember", 2, AllPurposeDecls());
        QuestDungeonResult result = QuestDungeons.CreateForQuest(quest, 12, 4242,
            new WorldState([], [], []), new StoryArcFile("royal", []));
        DungeonFile bound = result.Bound;
        string ctx = "bound invariants";

        // One placement per declaration, in declaration order; distinct cells.
        Checks.Equal(quest.Flags.Count, bound.Flags.Count,
            $"{ctx}: one placement per quest flag");
        var triples = new HashSet<(int Floor, int X, int Y)>();
        for (int i = 0; i < quest.Flags.Count; i++)
        {
            FlagPlacement p = bound.Flags[i];
            FlagDecl decl = quest.Flags[i];
            string pctx = $"{ctx}: placement {i} ('{p.Name}')";
            Checks.Equal(decl.Name, p.Name, $"{pctx}: the name echoes the declaration");
            Checks.Equal(decl.Purpose.ToString().ToLowerInvariant(), p.Purpose,
                $"{pctx}: the purpose serializes snake_case");
            Checks.True(p.Floor >= 0 && p.Floor < bound.Floors.Count,
                $"{pctx}: the floor index {p.Floor} lies in [0..{bound.Floors.Count - 1}]");
            triples.Add((p.Floor, p.X, p.Y));
        }
        Checks.Equal(quest.Flags.Count, triples.Count,
            $"{ctx}: all placements sit on distinct cells (no reuse within the bind)");

        // The card's two named checks (walkable tile; chest degree-1) inside
        // the full per-purpose pattern.
        foreach (FlagPlacement p in bound.Flags)
        {
            Grid grid = Parse(bound.Floors[p.Floor]);
            Checks.True(grid.IsWalkable(p.X, p.Y),
                $"{ctx}: placement '{p.Name}' sits on a walkable tile");
            AssertPlacementInvariants(bound, quest, p, ctx);
        }
    }

    /// <summary>
    /// Card d — the index entry fields: id == the assigned id, theme, floors
    /// == quest.Floors == the bound file's count, level == the
    /// caller-passed dungeonLevel, status "accessible"; the bound file echoes
    /// the scheme (id/theme/level) and the D6 carve seed.
    /// </summary>
    private static void IndexEntryCarriesAssignedFields()
    {
        Quest quest = MakeQuest("frost", 3, SingleChest("entry_chest_relic"));
        QuestDungeonResult result = QuestDungeons.CreateForQuest(quest, 7, 999,
            new WorldState([], [], []), new StoryArcFile("royal", []));
        DungeonIndexEntry? entry = result.NewIndexEntry;
        string ctx = "index entry";

        Checks.NotNull(entry, $"{ctx}: the result carries an index entry");
        if (entry is not null)
        {
            Checks.Equal(result.DungeonId, entry.Id, $"{ctx}: the id is the assigned id");
            Checks.Equal("frost", entry.ThemeId, $"{ctx}: the theme");
            Checks.Equal(3, entry.Floors, $"{ctx}: the floors == quest.Floors");
            Checks.Equal(result.Bound.Floors.Count, entry.Floors,
                $"{ctx}: the floors == the bound file's floor count");
            Checks.Equal(7, entry.Level, $"{ctx}: the level == the caller-passed dungeonLevel");
            Checks.Equal("accessible", entry.Status, $"{ctx}: the status");
        }

        Checks.Equal(result.DungeonId, result.Bound.Id, $"{ctx}: the bound file carries the assigned id");
        Checks.Equal("frost", result.Bound.ThemeId, $"{ctx}: the bound file's theme");
        Checks.Equal(7, result.Bound.Level, $"{ctx}: the bound file's level");
        Checks.Equal(SeededRng.Mix(999, 3000), result.Bound.Seed,
            $"{ctx}: the D6 carve-seed echo (empty index → 3000 + 0)");
    }

    /// <summary>
    /// Card e — the level clamp (D6): 0 → 1, 200 → 100 (bound file AND
    /// index entry); an in-range level passes through unchanged.
    /// </summary>
    private static void LevelClampsToOneHundred()
    {
        WorldState emptyWorld = new([], [], []);
        StoryArcFile emptyArc = new("royal", []);
        IReadOnlyList<FlagDecl> single = SingleChest();

        QuestDungeonResult low = QuestDungeons.CreateForQuest(MakeQuest("crypt", 1, single), 0, 5, emptyWorld, emptyArc);
        Checks.Equal(1, low.Bound.Level, "the clamp: dungeonLevel 0 → 1 (the bound file)");
        Checks.Equal(1, low.NewIndexEntry?.Level, "the clamp: the index entry's level clamps too");

        QuestDungeonResult high = QuestDungeons.CreateForQuest(MakeQuest("crypt", 1, single), 200, 5, emptyWorld, emptyArc);
        Checks.Equal(100, high.Bound.Level, "the clamp: dungeonLevel 200 → 100 (the bound file)");
        Checks.Equal(100, high.NewIndexEntry?.Level, "the clamp: 200 on the index entry");

        QuestDungeonResult mid = QuestDungeons.CreateForQuest(MakeQuest("crypt", 1, single), 55, 5, emptyWorld, emptyArc);
        Checks.Equal(55, mid.Bound.Level, "the clamp: an in-range level passes through");
    }

    /// <summary>
    /// Card f — BindExisting appends: the first bind lands the quest's
    /// placements; a second bind on the bound result ACCUMULATES (the
    /// original placements preserved — record equality, order — followed by
    /// the new ones); the file scalars echo (the binder's <c>with</c> keeps
    /// them — seed/id/theme/level/floor count).
    /// </summary>
    private static void BindExistingAppendsAndPreserves()
    {
        DungeonFile dungeon = GenerateDungeon(6060);
        Quest q1 = MakeQuest("dg_bind_probe", 2,
        [
            new FlagDecl("bind_chest_relic", FlagPurpose.Chest, "the first chest"),
            new FlagDecl("bind_warden_slaying", FlagPurpose.Monster, "the warden"),
        ]);
        Quest q2 = MakeQuest("dg_bind_probe", 2,
        [
            new FlagDecl("bind_door_locket", FlagPurpose.Door, "the door"),
            new FlagDecl("bind_teleport_rift", FlagPurpose.Teleport, "the rift"),
        ]);
        string ctx = "bind appends";

        DungeonFile bound1 = QuestDungeons.BindExisting(dungeon, q1, 4242, 0);
        Checks.Equal(2, bound1.Flags.Count, $"{ctx}: the first bind appends 2 placements");

        DungeonFile bound2 = QuestDungeons.BindExisting(bound1, q2, 4242, 0);
        Checks.Equal(4, bound2.Flags.Count,
            $"{ctx}: the second bind accumulates (original + 2)");

        // The original placements preserved (record equality, same order).
        for (int i = 0; i < 2; i++)
        {
            Checks.Equal(bound1.Flags[i], bound2.Flags[i],
                $"{ctx}: the original placement {i} is preserved");
        }

        // The new placements appended, echoing q2's declarations.
        for (int i = 0; i < 2; i++)
        {
            FlagPlacement p = bound2.Flags[2 + i];
            Checks.Equal(q2.Flags[i].Name, p.Name,
                $"{ctx}: the appended placement {i} keeps the declaration name");
            Checks.Equal(q2.Flags[i].Purpose.ToString().ToLowerInvariant(), p.Purpose,
                $"{ctx}: the appended placement {i} keeps the purpose");
        }

        // The scalars echo (the binder's `with` preserves them).
        Checks.Equal(dungeon.Seed, bound2.Seed, $"{ctx}: the seed echoes");
        Checks.Equal(dungeon.Id, bound2.Id, $"{ctx}: the id echoes");
        Checks.Equal(dungeon.ThemeId, bound2.ThemeId, $"{ctx}: the theme echoes");
        Checks.Equal(dungeon.Level, bound2.Level, $"{ctx}: the level echoes");
        Checks.Equal(dungeon.Floors.Count, bound2.Floors.Count, $"{ctx}: the floor count echoes");
    }

    /// <summary>
    /// Card g — purity: CreateForQuest leaves world/arc/quest untouched (the
    /// index count + entries unchanged, the arc ids unchanged, the quest's
    /// Dungeon placeholder intact, the assigned id appended NOWHERE);
    /// BindExisting leaves the input file untouched (tiles/features/flags —
    /// the QuestBinderTests pattern) and returns a NEW record.
    /// </summary>
    private static void PurityLeavesInputsUntouched()
    {
        // (1) CreateForQuest — the records are inputs, never outputs.
        Quest quest = MakeQuest("crypt", 2, AllPurposeDecls());
        WorldState world = new([], [], [new DungeonIndexEntry("dg_crypt_01", "crypt", 2, 3, "accessible")]);
        StoryArcFile arc = new("royal", [MakeArcQuest("dg_crypt_02")]);
        string ctx = "purity";

        var dungeonsBefore = world.Dungeons.ToList();
        var arcIdsBefore = arc.Quests.Select(q => q.Id).ToList();

        QuestDungeonResult result = QuestDungeons.CreateForQuest(quest, 7, 4242, world, arc);

        Checks.True(world.Dungeons.SequenceEqual(dungeonsBefore),
            $"{ctx}: world.Dungeons is unchanged");
        Checks.Equal(1, world.Dungeons.Count,
            $"{ctx}: the index count is unchanged (the entry is appended by the CALLER)");
        Checks.True(arc.Quests.Select(q => q.Id).SequenceEqual(arcIdsBefore),
            $"{ctx}: the arc quest ids are unchanged");
        Checks.Equal("crypt", quest.Dungeon,
            $"{ctx}: the input quest's Dungeon placeholder is untouched");
        Checks.True(!world.Dungeons.Any(d => d.Id == result.DungeonId),
            $"{ctx}: the assigned id is appended nowhere (pure)");

        // (2) BindExisting — the input file is untouched.
        DungeonFile dungeon = GenerateDungeon(7070);
        string[] tilesBefore = dungeon.Floors.Select(f => f.Tiles).ToArray();
        List<FeatureEntry>[] featuresBefore = dungeon.Floors.Select(f => f.Features.ToList()).ToArray();
        int flagsBefore = dungeon.Flags.Count;

        Quest bindQuest = MakeQuest("dg_bind_probe", 2, AllPurposeDecls());
        DungeonFile bound = QuestDungeons.BindExisting(dungeon, bindQuest, 4242, 0);

        for (int i = 0; i < dungeon.Floors.Count; i++)
        {
            Checks.Equal(tilesBefore[i], dungeon.Floors[i].Tiles,
                $"{ctx}: floor {i}'s Tiles string is unchanged");
            Checks.True(dungeon.Floors[i].Features.SequenceEqual(featuresBefore[i]),
                $"{ctx}: floor {i}'s feature list is unchanged");
        }
        Checks.Equal(flagsBefore, dungeon.Flags.Count,
            $"{ctx}: the input file's flags count is unchanged");
        Checks.True(!ReferenceEquals(bound, dungeon),
            $"{ctx}: the bound file is a NEW record");
    }

    /// <summary>
    /// Card h — floors 1–4 honored: for each count in [1..4] the bound file
    /// holds exactly quest.Floors floors (indices 0..floors-1 echoing), the
    /// index entry carries the same count, and every placement's floor
    /// index lies in range.
    /// </summary>
    private static void FloorsOneThroughFourAreHonored()
    {
        for (int floors = 1; floors <= 4; floors++)
        {
            Quest quest = MakeQuest("frost", floors, AllPurposeDecls());
            QuestDungeonResult result = QuestDungeons.CreateForQuest(quest, 9, 31337,
                new WorldState([], [], []), new StoryArcFile("royal", []));
            string ctx = $"floors {floors}";

            Checks.Equal(floors, result.Bound.Floors.Count,
                $"{ctx}: the bound file holds quest.Floors floors");
            Checks.Equal(floors, result.NewIndexEntry?.Floors,
                $"{ctx}: the index entry's floor count");
            for (int i = 0; i < floors; i++)
            {
                Checks.Equal(i, result.Bound.Floors[i].Index,
                    $"{ctx}: floor {i}'s index echoes");
            }
            foreach (FlagPlacement p in result.Bound.Flags)
            {
                Checks.True(p.Floor >= 0 && p.Floor < floors,
                    $"{ctx}: placement '{p.Name}' floor index lies in range");
            }
        }
    }

    /// <summary>
    /// Card i — unknown theme throws: the inline path (quest.Dungeon is not
    /// a ThemeCatalog id — "lava", and the "new" protocol sentinel) throws
    /// KeyNotFoundException (the generator precedent); the bind path
    /// propagates it from QuestBinder's up-front theme resolution (a
    /// hand-built lava-theme dungeon).
    /// </summary>
    private static void UnknownThemeThrowsKeyNotFound()
    {
        WorldState emptyWorld = new([], [], []);
        StoryArcFile emptyArc = new("royal", []);
        IReadOnlyList<FlagDecl> single = SingleChest("unknown_chest");

        Checks.True(ThrowsExact<KeyNotFoundException>(() => QuestDungeons.CreateForQuest(
            MakeQuest("lava", 1, single), 5, 4242, emptyWorld, emptyArc)),
            "an unknown theme throws KeyNotFoundException (the generator precedent)");
        Checks.True(ThrowsExact<KeyNotFoundException>(() => QuestDungeons.CreateForQuest(
            MakeQuest("new", 1, single), 5, 4242, emptyWorld, emptyArc)),
            "the \"new\" protocol sentinel is not a theme — KeyNotFoundException");

        // The bind path: QuestBinder resolves the theme up front (no RNG
        // draws precede it), so the KeyNotFoundException propagates through
        // the thin wrapper.
        string[] rows =
        [
            "#######",
            "#E...X#",
            "##.####",
            "##*####",
            "#######",
        ];
        FloorFile floor = new(0, 7, 5, string.Join("\n", rows),
            [new FeatureEntry("decor", 2, 3, Level: null, PartyId: null, ItemId: null)]);
        DungeonFile lavaDungeon = new("dg_lava_01", "The Lava Probe", "lava", 5, 4242, 12, 1,
            "accessible", [floor], []);
        Quest lavaQuest = MakeQuest("dg_lava_01", 1,
            [new FlagDecl("lava_chest", FlagPurpose.Chest, "the lava chest")]);
        Checks.True(ThrowsExact<KeyNotFoundException>(() =>
            QuestDungeons.BindExisting(lavaDungeon, lavaQuest, 4242, 0)),
            "BindExisting propagates the unknown-theme KeyNotFoundException");
    }

    // ---- Shared invariant helpers (the QuestBinderTests pattern) ----

    /// <summary>
    /// Asserts one placement's invariants per purpose: the tile; the degree
    /// rule (chest: degree-1 dead end; door: corridor degree ≥ 2); the
    /// feature entry (chest: a theme-pool item, no level/party; monster:
    /// monster_party at the dungeon level with the placement's party id);
    /// the PartyId rule (non-null only for monster); the tile-only rule for
    /// door/teleport (§12.7); and the monster party id (the quest's boss
    /// party when set, else the clamped band's parties).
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

    // ---- Fixture builders ----

    /// <summary>
    /// A synthetic inline quest (D9's inline giver; the binder reads only
    /// Flags/BossId — the Dungeon field carries the theme placeholder for
    /// the inline path, a full id for the bind path).
    /// </summary>
    private static Quest MakeQuest(string dungeonField, int floors, IReadOnlyList<FlagDecl> flags, string? bossId = null) =>
        new("q_inline_probe", "The Inline Probe", "A synthetic quest for the QuestDungeons suite.", "side",
            "veteran_patron", dungeonField, flags, new QuestReward(50, [new InventoryItem("bone_dust", 1)]),
            bossId, "hidden", false, floors);

    /// <summary>A synthetic arc quest (the NN-scan fixture — a full dungeon id).</summary>
    private static Quest MakeArcQuest(string dungeonId) =>
        new($"q_arc_{dungeonId}", "The Arc Fixture Quest", "An arc-id fixture for the NN scan.", "story",
            "castle_ruler", dungeonId,
            [new FlagDecl("arc_fixture_flag", FlagPurpose.Chest, "the fixture chest")],
            new QuestReward(10, []), null, "hidden", false, 1);

    /// <summary>A single chest declaration (the default flag set for the scheme/clamp fixtures).</summary>
    private static FlagDecl[] SingleChest(string name = "probe_chest_relic") =>
        [new FlagDecl(name, FlagPurpose.Chest, "the suite's single chest")];

    /// <summary>The 4 purpose declarations in A.6 order: chest, door, teleport, monster.</summary>
    private static FlagDecl[] AllPurposeDecls() =>
    [
        new FlagDecl("probe_chest_relic", FlagPurpose.Chest, "recover the relic"),
        new FlagDecl("probe_door_locket", FlagPurpose.Door, "open the sealed door"),
        new FlagDecl("probe_teleport_rift", FlagPurpose.Teleport, "reach the rift"),
        new FlagDecl("probe_warden_slaying", FlagPurpose.Monster, "slay the warden"),
    ];

    /// <summary>The suite's synthetic bind-target dungeon: 2 floors, crypt theme, level 12 (the QuestBinderTests pattern).</summary>
    private static DungeonFile GenerateDungeon(long seed) =>
        DungeonGenerator.Generate(new DungeonRequest("dg_bind_probe", "crypt", 2, 12, seed, Name: "The Bind Probe"));

    // ---- Helpers ----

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
    /// The max NN among <paramref name="ids"/> that are well-formed ids of
    /// <paramref name="themeId"/> (0 when none) — the test-side mirror of
    /// the D6 scan.
    /// </summary>
    private static int MaxNNForTheme(IEnumerable<string> ids, string themeId)
    {
        int max = 0;
        foreach (string id in ids)
        {
            Match match = DungeonIdPattern.Match(id);
            if (match.Success && string.Equals(match.Groups[1].Value, themeId, StringComparison.Ordinal))
            {
                max = Math.Max(max, int.Parse(match.Groups[2].Value));
            }
        }
        return max;
    }

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-questdungeons-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// True when <paramref name="action"/> throws EXACTLY
    /// <typeparamref name="TException"/> (not a subclass — the
    /// CampaignFactoryTests pattern).
    /// </summary>
    private static bool ThrowsExact<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (Exception ex)
        {
            return ex.GetType() == typeof(TException);
        }
    }
}