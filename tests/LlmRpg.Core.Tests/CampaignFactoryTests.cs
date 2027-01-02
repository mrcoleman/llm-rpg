using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for the campaign factory (T4.3, spec §6.2 / §5.2 / Appendix A.5):
// the end-to-end creation invariants — the exact A.5 file set (current +
// campaign/party/inventory/world/story-arc + one dungeon file per DISTINCT
// arc dungeon id — the barkeep side def reuses quest 1's file, the 2 inline
// defs add theirs, T2.2 — no .tmp anywhere), every carved dungeon passing
// ValidateFloor with the D5 entrance-rule root and carrying one bound
// FlagPlacement per DECLARED flag of every quest pointing at it (names/
// purposes echoing the declarations, floor indices in range, the tile at
// each placement matching its purpose), the world state (flags empty, the
// story quest entries echoing the arc with the D10 visibility rule + the
// 3 posted side quests visible+hidden — D1/T2.2, the dungeon index: the
// story entries + the 2 inline side dungeons), the reader round-trips
// (meta/arc/party/inventory + the current pointer), cross-root determinism
// for the same seed (byte-identical files; different seed → different id),
// the IArcGenerator seam (an injected tiny arc + the default stub), the
// guards (negative seed →
// ArgumentOutOfRangeException before any IO; an unparseable dungeon id →
// ArgumentException with the pointer never set; the null-seed TickCount
// path), and a 5-seed sweep holding every invariant. T2.1 adds the
// full-character party check (PartyHoldsFullCharactersWithD6Keys):
// ReadParty round-trips every persisted Character field and each
// character object in party.json carries exactly the D6 key set
// (id/name/race/class_id/level/exp/hp/tp/equipment/resistances/duty/
// faith) with no base_class key. T2.2 adds SideQuestSeedingAcrossSeeds
// (seeds 0/1/4242/99999): the 3 catalog side quests seed every time
// (arc + world echoes, posted states), no flag collisions (D4), byte-level
// determinism (side dungeon files included) and the walk rule's travelable
// find (QuestOps.IsTravelable — the first pick is quest 1's dg_crypt_01;
// the side dungeons stay travelable, D2). The story-scoped invariants
// (Arc.Quests.Count / dungeonFileCount / DungeonIds.Count / the [4..8]
// arc-length bound) are Kind=="story"-filtered per the T2.2 card.
//
// Every test runs on a Guid-named temp root under
// Path.GetTempPath()/opencode (created/cleaned per test) — the real data
// dir is NEVER touched.

/// <summary>
/// Suite for <see cref="CampaignFactory"/> (T4.3): the end-to-end campaign
/// creation — the A.5 file set, the bound-dungeon and world invariants, the
/// reader round-trips, cross-root determinism, the arc seam, the guards and
/// a multi-seed sweep. T2.1 adds the full-character party.json check (D6
/// keys, no base_class). T2.2 adds the side-quest seeding assertions (D9 —
/// the 3 catalog defs across seeds 0/1/4242/99999: posted states, no flag
/// collisions, determinism, the travelable find) and scopes the
/// story-shaped invariants to Kind=="story".
/// </summary>
public static class CampaignFactoryTests
{
    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise (non-null; the null case runs in the guards test).</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixture seed — 12345 = 0x3039, so the id is campaign_00003039.</summary>
    private const long FixtureSeed = 12345;

    /// <summary>The dungeon-id shape carrying the theme (the factory's contract mirror).</summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_(\w+)_\d{2}$", RegexOptions.Compiled);

    public static void Run()
    {
        FullCreationProducesA5Layout();        // card a
        BoundDungeonsSatisfyQuestInvariants();  // card b
        WorldStateMatchesArc();                 // card c
        ReadersReturnCreatedData();             // card d
        SameSeedIsDeterministicAcrossRoots();   // card e
        ArcSeam();                              // card f
        GuardsAndNullSeed();                    // card g
        MultiSeedSweep();                       // card h
        PartyHoldsFullCharactersWithD6Keys();   // T2.1
        SideQuestSeedingAcrossSeeds();          // T2.2
    }

    /// <summary>
    /// Card a — the full creation on a fixed seed: the id is
    /// <c>campaign_&lt;seed:x8&gt;</c> (computed, not hardcoded), the tree
    /// holds EXACTLY the A.5 set — campaigns/current + campaign.json +
    /// party.json + inventory.json + world.json + story/arc.json + one
    /// dungeons/&lt;id&gt;.json per DISTINCT arc dungeon id (T2.2/D9 — the
    /// barkeep def reuses quest 1's file, the 2 inline defs add an ember +
    /// a frost file) — the dungeon file count equals the story quests + the
    /// inline side dungeons, DungeonIds echoes the STORY arc order
    /// (story-scoped — the side dungeons seed after the loop), and NO .tmp
    /// file lingers anywhere (the atomic rename leaves none behind).
    /// </summary>
    private static void FullCreationProducesA5Layout()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            // The id: campaign_<seed:x8> (D4 — computed in-test).
            Checks.Equal($"campaign_{FixtureSeed:x8}", summary.Id,
                "the campaign id is campaign_<seed:x8>");

            // The EXACT A.5 file set (sorted ordinal; RelativeFiles sorts).
            string[] actual = RelativeFiles(root);
            var expected = new List<string>
            {
                "campaigns/current",
                $"campaigns/{summary.Id}/campaign.json",
                $"campaigns/{summary.Id}/inventory.json",
                $"campaigns/{summary.Id}/party.json",
                $"campaigns/{summary.Id}/story/arc.json",
                $"campaigns/{summary.Id}/world.json",
            };
            expected.AddRange(summary.Arc.Quests
                .Select(q => $"campaigns/{summary.Id}/dungeons/{q.Dungeon}.json")
                .Distinct(StringComparer.Ordinal));
            expected.Sort(StringComparer.Ordinal);
            Checks.True(actual.SequenceEqual(expected),
                $"the exact A.5 file set — got: {string.Join(", ", actual)}");

            // The counts (T2.2 — story-scoped): the dungeon file count = the
            // story quests + the inline side dungeons; DungeonIds echoes the
            // STORY arc order (the side dungeons seed after the loop).
            int storyCount = summary.Arc.Quests.Count(q => q.Kind == "story");
            int inlineCount = SideQuestCatalog.All.Count(d =>
                d.Dungeon is SideQuestDungeonTarget.InlineDungeon);
            int dungeonFileCount = actual.Count(f => f.Contains("/dungeons/", StringComparison.Ordinal));
            Checks.Equal(storyCount + inlineCount, dungeonFileCount,
                "the dungeon file count = the story dungeons + the inline side dungeons");
            Checks.Equal(storyCount, summary.DungeonIds.Count,
                "DungeonIds count equals the STORY quest count (story-scoped — T2.2)");
            for (int i = 0; i < storyCount; i++)
            {
                Checks.Equal(summary.Arc.Quests[i].Dungeon, summary.DungeonIds[i],
                    $"DungeonIds[{i}] echoes the story arc order");
            }

            // No .tmp files linger anywhere (atomic tmp + rename).
            Checks.True(!actual.Any(f => f.EndsWith(".tmp", StringComparison.Ordinal)),
                "no .tmp files linger after creation");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Card b — every generated dungeon (ReadDungeon): every floor passes
    /// <see cref="DungeonGenerator.ValidateFloor"/> with the D5 entrance-rule
    /// root (the small root scan mirrored in-test), and the bound placements
    /// satisfy the quests: one check per DISTINCT dungeon file — a file can
    /// carry MULTIPLE quests' placements (T2.2/D9 — the barkeep def binds
    /// onto quest 1's file), so the expected declarations are the flags of
    /// every quest pointing at the file, concatenated in quest order:
    /// Flags.Count matches, the names equal the declared names (set
    /// equality), each placement's purpose echoes its declaration, the floor
    /// index is within the dungeon's floor count, and the tile at (x, y) on
    /// that floor matches the purpose (chest → 'C', door → 'D', teleport →
    /// 'T', monster → 'Q').
    /// </summary>
    private static void BoundDungeonsSatisfyQuestInvariants()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            foreach (string dungeonId in DistinctDungeonIds(summary.Arc))
            {
                List<Quest> questsOnFile =
                    [.. summary.Arc.Quests.Where(q => q.Dungeon == dungeonId)];
                DungeonFile dungeon = repo.ReadDungeon(summary.Id, dungeonId);
                string ctx = $"dungeon '{dungeonId}' ({questsOnFile.Count} quest(s))";

                AssertFloorsValidate(dungeon, ctx);
                AssertBoundPlacements(dungeon, questsOnFile, ctx);
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Card c — world.json via ReadWorld: flags empty; one quest entry per
    /// arc quest echoing id/status/visible/dungeon — the STORY entries with
    /// the D10 rule (quest 0 visible + "active", the rest invisible +
    /// "hidden") and the 3 side entries posted visible + "hidden" (D1 —
    /// T2.2/D9); the dungeon index carries the story entries (level
    /// <see cref="LevelScaling.StoryLevel"/>(k)) + the 2 inline side
    /// dungeons (level 1 — the creation-time party average, D6), each with
    /// the parsed theme, the generated floor count and the "accessible"
    /// status (the shared helper asserts the split).
    /// </summary>
    private static void WorldStateMatchesArc()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            AssertWorldInvariants(repo, summary.Id, repo.ReadWorld(summary.Id), summary.Arc, "world");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Card d — the readers return the created data: campaign.json (every
    /// field — name, premise, castle_variant == the arc's, day 1 / phase
    /// "town" / story_step 0 / status "active", seed), story/arc.json
    /// (field-wise quest equality including Floors — Quest holds lists, so
    /// record equality is not usable), party.json (8 characters, the 6/2
    /// active/reserves split, ids char_01..char_08, element-wise equal to
    /// <see cref="StartingRoster.Generate"/>(seed)), inventory.json (100 gold
    /// / 0 amber shards / no items — D6) and ReadCurrentCampaign() ==
    /// summary.Id.
    /// </summary>
    private static void ReadersReturnCreatedData()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            // campaign.json — scalars only; every field checked explicitly.
            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);
            Checks.Equal(CampaignName, meta.Name, "meta: name");
            Checks.Equal(Premise, meta.Premise, "meta: premise");
            Checks.Equal(summary.Arc.CastleVariant, meta.CastleVariant,
                "meta: castle_variant is the arc's");
            Checks.Equal(1, meta.Day, "meta: day");
            Checks.Equal("town", meta.Phase, "meta: phase");
            Checks.Equal(0, meta.StoryStep, "meta: story_step");
            Checks.Equal("active", meta.Status, "meta: status");
            Checks.Equal(FixtureSeed, meta.Seed, "meta: seed");

            // story/arc.json — field-wise per quest (the SaveRepositoryTests
            // pattern: Quest holds lists, so record equality is not usable);
            // flags/reward items element-wise, Floors included.
            StoryArcFile arc = repo.ReadArc(summary.Id);
            Checks.Equal(summary.Arc.CastleVariant, arc.CastleVariant, "arc: castle_variant");
            Checks.Equal(summary.Arc.Quests.Count, arc.Quests.Count, "arc: quest count");
            for (int i = 0; i < summary.Arc.Quests.Count; i++)
            {
                Quest before = summary.Arc.Quests[i];
                Quest after = arc.Quests[i];
                string qctx = $"arc quest {i}";
                Checks.Equal(before.Id, after.Id, $"{qctx}: id");
                Checks.Equal(before.Title, after.Title, $"{qctx}: title");
                Checks.Equal(before.Description, after.Description, $"{qctx}: description");
                Checks.Equal(before.Kind, after.Kind, $"{qctx}: kind");
                Checks.Equal(before.Giver, after.Giver, $"{qctx}: giver");
                Checks.Equal(before.Dungeon, after.Dungeon, $"{qctx}: dungeon");
                Checks.True(before.BossId == after.BossId, $"{qctx}: boss_id");
                Checks.Equal(before.Status, after.Status, $"{qctx}: status");
                Checks.Equal(before.Visible, after.Visible, $"{qctx}: visible");
                Checks.Equal(before.Floors, after.Floors, $"{qctx}: floors");
                Checks.Equal(before.Flags.Count, after.Flags.Count, $"{qctx}: flags count");
                for (int f = 0; f < before.Flags.Count; f++)
                {
                    Checks.Equal(before.Flags[f], after.Flags[f], $"{qctx}: flags[{f}]");
                }

                Checks.Equal(before.Reward.Gold, after.Reward.Gold, $"{qctx}: reward gold");
                Checks.Equal(before.Reward.Items.Count, after.Reward.Items.Count,
                    $"{qctx}: reward items count");
                for (int f = 0; f < before.Reward.Items.Count; f++)
                {
                    Checks.Equal(before.Reward.Items[f], after.Reward.Items[f],
                        $"{qctx}: reward items[{f}]");
                }
            }

            // party.json — the 8-recruit shape (6/2 active/reserves,
            // char_01..char_08) and element-wise equality with the
            // generator's output for the seed.
            PartyFile party = repo.ReadParty(summary.Id);
            PartyFile expected = StartingRoster.Generate(FixtureSeed);
            Checks.Equal(6, party.Active.Count, "party: Active count");
            Checks.Equal(2, party.Reserves.Count, "party: Reserves count");
            for (int i = 0; i < party.Active.Count; i++)
            {
                Checks.Equal($"char_{i + 1:00}", party.Active[i].Id, $"party: Active[{i}] id");
                Checks.Equal(expected.Active[i], party.Active[i],
                    $"party: Active[{i}] equals the roster");
            }

            for (int i = 0; i < party.Reserves.Count; i++)
            {
                Checks.Equal($"char_{i + 7:00}", party.Reserves[i].Id, $"party: Reserves[{i}] id");
                Checks.Equal(expected.Reserves[i], party.Reserves[i],
                    $"party: Reserves[{i}] equals the roster");
            }

            // inventory.json — D6: 100 gold / 0 amber shards / no items.
            InventoryFile inventory = repo.ReadInventory(summary.Id);
            Checks.Equal(100, inventory.Gold, "inventory: gold");
            Checks.Equal(0, inventory.AmberShards, "inventory: amber shards");
            Checks.Equal(0, inventory.Items.Count, "inventory: items");

            // The current pointer.
            Checks.Equal(summary.Id, repo.ReadCurrentCampaign(),
                "ReadCurrentCampaign() == summary.Id");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Card e — determinism: the same seed into TWO temp roots produces the
    /// same campaign id and BYTE-IDENTICAL files everywhere (the dungeon JSON
    /// bytes included — story AND side dungeons, T2.2 — compared with True,
    /// the strings are kilobytes each, as in the other suites); the arc
    /// re-serializes identically (STJ default options) and the meta is equal
    /// (scalar-only record). A different seed produces a different campaign
    /// id.
    /// </summary>
    private static void SameSeedIsDeterministicAcrossRoots()
    {
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        string rootC = NewTempRoot();
        try
        {
            CampaignSummary a = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, new SaveRepository(rootA), null));
            CampaignSummary b = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, new SaveRepository(rootB), null));

            // Same seed → same id (D4) and the same dungeon ids.
            Checks.Equal(a.Id, b.Id, "the same seed produces the same campaign id");
            Checks.True(a.DungeonIds.SequenceEqual(b.DungeonIds),
                "the dungeon ids echo the arc order");

            // Every saved file is byte-identical across the two roots — the
            // dungeon JSON bytes (the story AND the side dungeons — T2.2),
            // the arc/party/inventory serializations and the pointer included
            // (same seed → same content everywhere).
            string[] filesA = RelativeFiles(rootA);
            string[] filesB = RelativeFiles(rootB);
            Checks.True(filesA.SequenceEqual(filesB), "the two roots hold the same file set");
            foreach (string relative in filesA)
            {
                string textA = File.ReadAllText(Path.Combine(rootA, relative));
                string textB = File.ReadAllText(Path.Combine(rootB, relative));
                Checks.True(textA == textB, $"the file '{relative}' is byte-identical across roots");
            }

            // The side dungeon files are part of the compared set (T2.2 —
            // "identical files incl. side dungeons"): every side quest's
            // dungeon resolves to a file under both roots' dungeon dirs.
            foreach (Quest quest in a.Arc.Quests.Where(q => q.Kind == "side"))
            {
                string relative = $"campaigns/{a.Id}/dungeons/{quest.Dungeon}.json";
                Checks.True(filesA.Contains(relative, StringComparer.Ordinal),
                    $"the side dungeon file '{quest.Dungeon}' is in the compared file set");
            }

            // The arc re-serializes identically (STJ default options — the
            // established pattern); the meta is scalar-only → whole-record
            // equality works.
            Checks.Equal(JsonSerializer.Serialize(a.Arc), JsonSerializer.Serialize(b.Arc),
                "the arc re-serializes identically for the same seed");
            Checks.Equal(a.Meta, b.Meta, "the meta is equal for the same seed");

            // A different seed → a different campaign id.
            CampaignSummary other = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed + 1, new SaveRepository(rootC), null));
            Checks.True(a.Id != other.Id, "a different seed produces a different campaign id");
            Checks.Equal($"campaign_{FixtureSeed + 1:x8}", other.Id,
                "the different-seed id is campaign_<seed:x8>");
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
            CleanupTempRoot(rootC);
        }
    }

    /// <summary>
    /// Card f — the IArcGenerator seam: an injected tiny generator (one quest:
    /// dungeon "dg_frost_01", Floors 2, one monster FlagDecl, BossId null,
    /// Status "active" / Visible true) — the factory uses it (the request
    /// carries the options' name/seed/premise, the meta carries the injected
    /// castle variant, exactly one STORY dungeon is carved and bound, the
    /// world holds the injected story quest + the 3 posted side quests —
    /// T2.2/D9 seeds into EVERY campaign; the barkeep def binds onto the
    /// injected quest's file); the default (Arc null) falls back to the
    /// stub's behavior (STORY arc length 4–8, §6.1).
    /// </summary>
    private static void ArcSeam()
    {
        Quest quest = new(
            Id: "q_frost_probe",
            Title: "The Frost Probe",
            Description: "A single-quest arc for the factory seam test.",
            Kind: "story",
            Giver: "castle_ruler",
            Dungeon: "dg_frost_01",
            Flags: [new FlagDecl("slain_frost_warden", FlagPurpose.Monster, "the warden of the frost vault")],
            Reward: new QuestReward(50, []),
            BossId: null,
            Status: "active",
            Visible: true,
            Floors: 2);
        StoryArcFile fixedArc = new("royal", [quest]);

        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            FixedArcGenerator generator = new(fixedArc);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, generator));

            // The seam: the factory used the injected generator — the request
            // carries the options' name/seed/premise.
            Checks.NotNull(generator.LastRequest, "the injected generator received the request");
            if (generator.LastRequest is not null)
            {
                Checks.Equal(CampaignName, generator.LastRequest.CampaignName,
                    "the request carries the campaign name");
                Checks.Equal(FixtureSeed, generator.LastRequest.Seed,
                    "the request carries the seed");
                Checks.Equal(Premise, generator.LastRequest.Premise,
                    "the request carries the premise");
            }

            // The injected arc flows through: the meta's castle variant, the
            // single STORY quest (+ the 3 posted side quests — T2.2/D9), the
            // single story dungeon id (story-scoped — the side dungeons seed
            // after the loop).
            Checks.Equal("royal", summary.Meta.CastleVariant,
                "the meta carries the injected arc's castle variant");
            int storyCount = summary.Arc.Quests.Count(q => q.Kind == "story");
            Checks.Equal(1, storyCount, "the arc has the injected single STORY quest");
            Checks.Equal(SideQuestCatalog.All.Count,
                summary.Arc.Quests.Count - storyCount,
                "the arc carries the 3 posted side quests on top (T2.2/D9)");
            Checks.Equal(1, summary.DungeonIds.Count, "exactly one STORY dungeon was carved");
            Checks.Equal("dg_frost_01", summary.DungeonIds[0], "the dungeon id is the quest's");

            // The carved dungeon: valid floors; the bound placements cover
            // the injected quest's monster flag AND the barkeep def's chest
            // (T2.2/D9 — the barkeep binds onto quest 1's file = the
            // injected quest's dungeon).
            DungeonFile dungeon = repo.ReadDungeon(summary.Id, "dg_frost_01");
            AssertFloorsValidate(dungeon, "custom-arc dungeon");
            List<Quest> onFrostFile =
                [.. summary.Arc.Quests.Where(q => q.Dungeon == "dg_frost_01")];
            Checks.Equal(2, onFrostFile.Count,
                "the frost file carries the injected story quest + the barkeep side quest");
            AssertBoundPlacements(dungeon, onFrostFile, "custom-arc dungeon");

            // world.json: the injected story quest + the 3 posted side
            // quests (T2.2/D9 — seeded into EVERY campaign).
            WorldState world = repo.ReadWorld(summary.Id);
            Checks.Equal(1 + SideQuestCatalog.All.Count, world.Quests.Count,
                "the world holds the injected story quest + the 3 posted side quests");
            Checks.Equal("q_frost_probe", world.Quests[0].Id, "the first entry is the injected quest");
            Checks.True(world.Quests[0].Visible, "the injected quest is visible");
            Checks.Equal("active", world.Quests[0].Status, "the injected quest is active");
            for (int s = 0; s < SideQuestCatalog.All.Count; s++)
            {
                QuestEntry side = world.Quests[1 + s];
                Checks.Equal(SideQuestCatalog.All[s].Id, side.Id,
                    $"side {s}: the entry is the catalog def's quest");
                Checks.True(side.Visible, $"side {s}: the posted quest is visible (D1)");
                Checks.Equal("hidden", side.Status,
                    $"side {s}: the posted status is hidden (D1)");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }

        // The default (Arc null): the StubArcGenerator behavior — the STORY
        // arc length lies in [4..8] (§6.1; the 3 side quests seed on top —
        // T2.2/D9).
        string defaultRoot = NewTempRoot();
        try
        {
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, new SaveRepository(defaultRoot), null));
            int defaultStoryCount = summary.Arc.Quests.Count(q => q.Kind == "story");
            Checks.Between(defaultStoryCount, 4, 8,
                "the default (Arc null) STORY arc length lies in [4..8] (§6.1)");
        }
        finally
        {
            CleanupTempRoot(defaultRoot);
        }
    }

    /// <summary>
    /// Card g — the guards: a negative PROVIDED seed throws
    /// <see cref="ArgumentOutOfRangeException"/> before any IO (the root is
    /// never created); an unparseable dungeon id in a custom arc throws
    /// <see cref="ArgumentException"/> and the current pointer is never set
    /// (the pointer is the last write); a NULL seed runs (the TickCount
    /// path) and completes with a well-formed campaign id.
    /// </summary>
    private static void GuardsAndNullSeed()
    {
        // A negative provided seed → ArgumentOutOfRangeException, before IO.
        string root = NewTempRoot();
        try
        {
            Checks.True(ThrowsExact<ArgumentOutOfRangeException>(() => new CampaignFactory().Create(
                new CampaignOptions(CampaignName, null, -5, new SaveRepository(root), null))),
                "a negative provided seed throws ArgumentOutOfRangeException");
            Checks.True(!Directory.Exists(root),
                "the negative-seed guard fires before any IO");
        }
        finally
        {
            CleanupTempRoot(root);
        }

        // An unparseable dungeon id in a custom arc → ArgumentException (the
        // theme contract); the failed creation never set the pointer.
        string badRoot = NewTempRoot();
        try
        {
            Quest badQuest = new(
                Id: "q_bad",
                Title: "The Bad Id",
                Description: "An unparseable dungeon id.",
                Kind: "story",
                Giver: "castle_ruler",
                Dungeon: "not_a_dungeon_id",
                Flags: [new FlagDecl("bad_flag", FlagPurpose.Chest, "no tile here")],
                Reward: new QuestReward(10, []),
                BossId: null,
                Status: "active",
                Visible: true,
                Floors: 1);
            FixedArcGenerator generator = new(new StoryArcFile("royal", [badQuest]));
            Checks.True(ThrowsExact<ArgumentException>(() => new CampaignFactory().Create(
                new CampaignOptions(CampaignName, null, FixtureSeed, new SaveRepository(badRoot), generator))),
                "an unparseable dungeon id throws ArgumentException");
            Checks.True(new SaveRepository(badRoot).ReadCurrentCampaign() is null,
                "the failed creation never set the current pointer");
        }
        finally
        {
            CleanupTempRoot(badRoot);
        }

        // Seed null → the TickCount path runs: a well-formed campaign id,
        // the pointer set, and the stub arc's length bound.
        string tickRoot = NewTempRoot();
        try
        {
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, null, new SaveRepository(tickRoot), null));
            Checks.True(Regex.IsMatch(summary.Id, "^campaign_[0-9a-f]{8,}$"),
                $"the TickCount seed produced a well-formed id ('{summary.Id}')");
            Checks.Equal(summary.Id, new SaveRepository(tickRoot).ReadCurrentCampaign(),
                "the TickCount campaign is the current one");
            int tickStoryCount = summary.Arc.Quests.Count(q => q.Kind == "story");
            Checks.Between(tickStoryCount, 4, 8,
                "the TickCount STORY arc length lies in [4..8] (§6.1 — the side quests seed on top, T2.2)");
        }
        finally
        {
            CleanupTempRoot(tickRoot);
        }
    }

    /// <summary>
    /// Card h — the multi-seed sweep (5 seeds, including one above 2^32 so
    /// the id grows past 8 hex digits): every campaign holds the id shape,
    /// the §6.1 STORY arc-length bound (the 3 side quests seed on top —
    /// T2.2/D9), every dungeon validating with the D5 root and carrying the
    /// bound placements of every quest pointing at it (the shared invariant
    /// helpers — T2.2 grouping), and the world state matching the arc (the
    /// story/side split).
    /// </summary>
    private static void MultiSeedSweep()
    {
        long[] seeds = [1L, 977L, 12345L, 1_000_000L, 4_294_967_299L]; // the last > 2^32
        foreach (long seed in seeds)
        {
            string root = NewTempRoot();
            try
            {
                SaveRepository repo = new(root);
                CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                    CampaignName, Premise, seed, repo, null));
                string ctx = $"seed {seed}";

                // The id is campaign_<seed:x8> (8+ hex digits — deterministic).
                Checks.Equal($"campaign_{seed:x8}", summary.Id, $"{ctx}: the campaign id");

                // §6.1: the STORY arc length lies in [4..8] (the 3 catalog
                // side quests seed on top — T2.2/D9).
                int storyCount = summary.Arc.Quests.Count(q => q.Kind == "story");
                Checks.Between(storyCount, 4, 8, $"{ctx}: the story arc length");

                // Every dungeon validates and carries the bound placements of
                // every quest pointing at it (the shared invariant helpers —
                // T2.2 grouping: the barkeep def shares quest 1's file).
                foreach (string dungeonId in DistinctDungeonIds(summary.Arc))
                {
                    List<Quest> questsOnFile =
                        [.. summary.Arc.Quests.Where(q => q.Dungeon == dungeonId)];
                    DungeonFile dungeon = repo.ReadDungeon(summary.Id, dungeonId);
                    string dctx = $"{ctx}, dungeon '{dungeonId}'";
                    AssertFloorsValidate(dungeon, dctx);
                    AssertBoundPlacements(dungeon, questsOnFile, dctx);
                }

                // The world state matches the arc (the shared helper — the
                // story/side split + the story+inline index).
                AssertWorldInvariants(repo, summary.Id, repo.ReadWorld(summary.Id), summary.Arc, ctx);
            }
            finally
            {
                CleanupTempRoot(root);
            }
        }
    }

    /// <summary>
    /// T2.1 card — party.json holds FULL characters: create on a temp root,
    /// <see cref="SaveRepository.ReadParty"/> round-trips every persisted
    /// <see cref="Character"/> field (whole-record equality against
    /// <see cref="StartingRoster.Generate"/>(seed) — Character holds only
    /// scalar and nested scalar records, so it covers all twelve fields —
    /// plus a field-wise spot-check so a failure points at the field), and
    /// each raw character object in party.json carries EXACTLY the D6 key
    /// set (id/name/race/class_id/level/exp/hp/tp/equipment/resistances/
    /// duty/faith) with NO <c>base_class</c> key anywhere in the file.
    /// </summary>
    private static void PartyHoldsFullCharactersWithD6Keys()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            // The read-back party equals the generated roster — whole-record
            // equality covers EVERY persisted field (id/name/race/class_id/
            // level/exp/hp/tp/equipment/resistances/duty/faith).
            PartyFile party = repo.ReadParty(summary.Id);
            PartyFile expected = StartingRoster.Generate(FixtureSeed);
            Checks.Equal(6, party.Active.Count, "party: Active count");
            Checks.Equal(2, party.Reserves.Count, "party: Reserves count");
            for (int i = 0; i < party.Active.Count; i++)
            {
                Checks.Equal(expected.Active[i], party.Active[i],
                    $"party: Active[{i}] full-character round-trip");
            }

            for (int i = 0; i < party.Reserves.Count; i++)
            {
                Checks.Equal(expected.Reserves[i], party.Reserves[i],
                    $"party: Reserves[{i}] full-character round-trip");
            }

            // Field-wise spot-check of one character (so a failure points at
            // the field rather than the whole record).
            Character rolled = expected.Active[0];
            Character hero = party.Active[0];
            string ctx = "party: Active[0] fields";
            Checks.Equal(rolled.Id, hero.Id, $"{ctx}: id");
            Checks.Equal(rolled.Name, hero.Name, $"{ctx}: name");
            Checks.Equal(rolled.Race, hero.Race, $"{ctx}: race");
            Checks.Equal(rolled.ClassId, hero.ClassId, $"{ctx}: class_id");
            Checks.Equal(rolled.Level, hero.Level, $"{ctx}: level");
            Checks.Equal(rolled.Exp, hero.Exp, $"{ctx}: exp");
            Checks.Equal(rolled.Hp, hero.Hp, $"{ctx}: hp");
            Checks.Equal(rolled.Tp, hero.Tp, $"{ctx}: tp");
            Checks.Equal(rolled.Duty, hero.Duty, $"{ctx}: duty");
            Checks.Equal(rolled.Faith, hero.Faith, $"{ctx}: faith");
            Checks.Equal(rolled.Equipment.Weapon, hero.Equipment.Weapon, $"{ctx}: equipment.weapon");
            Checks.Equal(rolled.Equipment.Shield, hero.Equipment.Shield, $"{ctx}: equipment.shield");
            Checks.Equal(rolled.Equipment.Head, hero.Equipment.Head, $"{ctx}: equipment.head");
            Checks.Equal(rolled.Equipment.Armor, hero.Equipment.Armor, $"{ctx}: equipment.armor");
            Checks.Equal(rolled.Equipment.Accessory, hero.Equipment.Accessory, $"{ctx}: equipment.accessory");
            Checks.Equal(rolled.Resistances.Slash, hero.Resistances.Slash, $"{ctx}: resistances.slash");
            Checks.Equal(rolled.Resistances.Blunt, hero.Resistances.Blunt, $"{ctx}: resistances.blunt");
            Checks.Equal(rolled.Resistances.Pierce, hero.Resistances.Pierce, $"{ctx}: resistances.pierce");
            Checks.Equal(rolled.Resistances.Fire, hero.Resistances.Fire, $"{ctx}: resistances.fire");
            Checks.Equal(rolled.Resistances.Ice, hero.Resistances.Ice, $"{ctx}: resistances.ice");
            Checks.Equal(rolled.Resistances.Volt, hero.Resistances.Volt, $"{ctx}: resistances.volt");
            Checks.Equal(rolled.Resistances.Holy, hero.Resistances.Holy, $"{ctx}: resistances.holy");
            Checks.Equal(rolled.Resistances.Dark, hero.Resistances.Dark, $"{ctx}: resistances.dark");

            // The raw party.json: no base_class key anywhere, and every
            // character object carries EXACTLY the D6 key set.
            string partyJson = File.ReadAllText(
                Path.Combine(root, "campaigns", summary.Id, "party.json"));
            Checks.True(!partyJson.Contains("\"base_class\"", StringComparison.Ordinal),
                "party.json has no base_class key");

            string[] expectedKeys =
            [
                "id", "name", "race", "class_id", "level", "exp", "hp", "tp",
                "equipment", "resistances", "duty", "faith",
                "gender", "portrait", "stat_bonus",
            ];
            using JsonDocument doc = JsonDocument.Parse(partyJson);
            foreach (JsonElement group in new[]
            {
                doc.RootElement.GetProperty("active"),
                doc.RootElement.GetProperty("reserves"),
            })
            {
                foreach (JsonElement character in group.EnumerateArray())
                {
                    var actual = new HashSet<string>(
                        character.EnumerateObject().Select(p => p.Name), StringComparer.Ordinal);
                    Checks.True(actual.SetEquals(expectedKeys),
                        $"party.json character keys are exactly the D6 set — got: {string.Join(", ", actual.OrderBy(k => k, StringComparer.Ordinal))}");
                }
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// T2.2 card — the side-quest seeding across the dispatch's seeds
    /// (0, 1, 4242, 99999): 3 side quests seeded EVERY time (the arc + the
    /// world echoes — ids/givers/titles match the catalog defs, posted
    /// visible+hidden per D1), no flag collisions (every catalog flag name
    /// appears exactly once across the arc — side-vs-story AND side-vs-side,
    /// D4), determinism (same seed → byte-identical files across two roots,
    /// the side dungeon files included), and the poc2-walk travelable find
    /// (WalkCommand.SelectTravelableDungeon's semantics via
    /// QuestOps.IsTravelable — the M9 rule, D-M9-1): the FIRST travelable
    /// index entry is quest 1's dg_crypt_01 (the stub's deterministic
    /// starter theme) — and on a fresh campaign it is the ONLY travelable
    /// entry: the inline side dungeons are locked while their quests sit
    /// posted (the M9 posted lock — D2 superseded, owner-approved deviation),
    /// while the barkeep def (posted, bound onto quest 1's dungeon) does not
    /// lock it (the story-gate escape); accepting an inline side quest
    /// unlocks its dungeon (the request-board beat).
    /// </summary>
    private static void SideQuestSeedingAcrossSeeds()
    {
        long[] seeds = [0L, 1L, 4242L, 99999L];
        foreach (long seed in seeds)
        {
            string rootA = NewTempRoot();
            string rootB = NewTempRoot();
            try
            {
                SaveRepository repoA = new(rootA);
                SaveRepository repoB = new(rootB);
                CampaignSummary a = new CampaignFactory().Create(new CampaignOptions(
                    CampaignName, Premise, seed, repoA, null));
                CampaignSummary b = new CampaignFactory().Create(new CampaignOptions(
                    CampaignName, Premise, seed, repoB, null));
                string ctx = $"seed {seed}";

                // --- 3 side quests seeded every time (arc + world echoes) ---
                List<Quest> sideQuests = [.. a.Arc.Quests.Where(q => q.Kind == "side")];
                Checks.Equal(SideQuestCatalog.All.Count, sideQuests.Count,
                    $"{ctx}: the arc holds the 3 catalog side quests (D9)");
                WorldState worldA = repoA.ReadWorld(a.Id);
                for (int s = 0; s < sideQuests.Count; s++)
                {
                    SideQuestDef def = SideQuestCatalog.All[s];
                    Quest quest = sideQuests[s];
                    string qctx = $"{ctx}: side quest {s} ('{def.Title}')";
                    Checks.Equal(def.Id, quest.Id, $"{qctx}: the id is the def's pin (D3)");
                    Checks.Equal(def.Title, quest.Title, $"{qctx}: the title is the def's");
                    Checks.Equal(def.Giver, quest.Giver, $"{qctx}: the giver is the def's (M3 roster)");
                    Checks.True(quest.Visible, $"{qctx}: the quest is visible (D1 — posted)");
                    Checks.Equal("hidden", quest.Status, $"{qctx}: the status is hidden (D1 — posted)");

                    QuestEntry? echo = worldA.Quests.FirstOrDefault(e => e.Id == quest.Id);
                    Checks.NotNull(echo, $"{qctx}: the world echo exists");
                    if (echo is null) { continue; }
                    Checks.True(echo.Visible, $"{qctx}: the echo is visible (D1)");
                    Checks.Equal("hidden", echo.Status, $"{qctx}: the echo status is hidden (D1)");
                    Checks.Equal(quest.Dungeon, echo.Dungeon,
                        $"{qctx}: the echo dungeon matches the arc");
                }

                // --- no flag collisions (D4): every catalog name appears
                // exactly once across the arc (its own quest's declaration;
                // no stub quest declares it — side-vs-story AND side-vs-side) ---
                var nameCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (Quest quest in a.Arc.Quests)
                {
                    foreach (FlagDecl flag in quest.Flags)
                    {
                        nameCounts[flag.Name] = nameCounts.GetValueOrDefault(flag.Name) + 1;
                    }
                }

                foreach (SideQuestDef def in SideQuestCatalog.All)
                {
                    foreach (FlagDecl flag in def.Flags)
                    {
                        Checks.Equal(1, nameCounts.GetValueOrDefault(flag.Name),
                            $"{ctx}: '{flag.Name}' appears exactly once across the arc (D4 — no collision)");
                    }
                }

                // --- determinism: byte-identical files across the two roots
                // (the side dungeon files included — T2.2) ---
                string[] filesA = RelativeFiles(rootA);
                string[] filesB = RelativeFiles(rootB);
                Checks.True(filesA.SequenceEqual(filesB),
                    $"{ctx}: the two roots hold the same file set");
                foreach (string relative in filesA)
                {
                    string textA = File.ReadAllText(Path.Combine(rootA, relative));
                    string textB = File.ReadAllText(Path.Combine(rootB, relative));
                    Checks.True(textA == textB,
                        $"{ctx}: the file '{relative}' is byte-identical across roots");
                }

                foreach (Quest quest in sideQuests)
                {
                    Checks.True(filesA.Contains(
                        $"campaigns/{a.Id}/dungeons/{quest.Dungeon}.json", StringComparer.Ordinal),
                        $"{ctx}: the side dungeon file '{quest.Dungeon}' is in the file set");
                }

                // --- the travelable find (poc2 walk on a fresh fixture) ---
                string? firstTravelable = null;
                foreach (DungeonIndexEntry entry in worldA.Dungeons)
                {
                    if (QuestOps.IsTravelable(worldA, entry.Id))
                    {
                        firstTravelable = entry.Id;
                        break;
                    }
                }

                Checks.NotNull(firstTravelable,
                    $"{ctx}: the walk rule finds a travelable dungeon (poc2 walk)");
                Checks.Equal("dg_crypt_01", firstTravelable,
                    $"{ctx}: the first travelable is quest 1's dungeon (the stub's starter theme — deterministic)");
                Checks.Equal(a.Arc.Quests[0].Dungeon, firstTravelable,
                    $"{ctx}: the first travelable echoes the arc quest 0's dungeon");

                // M9 (D-M9-1 — owner-approved deviation, D2 superseded): the
                // inline side dungeons are LOCKED while their quests sit
                // posted; the barkeep def (posted, bound onto quest 1's
                // dungeon) does NOT lock it — quest 1's visible+active row is
                // the unlocked reference (the story-gate escape).
                string quest1Dungeon = a.Arc.Quests[0].Dungeon;
                foreach (Quest quest in sideQuests)
                {
                    if (quest.Dungeon != quest1Dungeon)
                    {
                        Checks.True(!QuestOps.IsTravelable(worldA, quest.Dungeon),
                            $"{ctx}: the side dungeon '{quest.Dungeon}' is locked while posted (M9)");
                    }
                    else
                    {
                        Checks.True(QuestOps.IsTravelable(worldA, quest.Dungeon),
                            $"{ctx}: the barkeep's posted quest does not lock quest 1's dungeon (the story-gate escape)");
                    }
                }

                // Accepting each inline side quest (hidden → active) unlocks
                // its dungeon — the request-board beat.
                WorldState afterAccepts = worldA;
                foreach (Quest quest in sideQuests.Where(q => q.Dungeon != quest1Dungeon))
                {
                    afterAccepts = QuestOps.AcceptQuest(afterAccepts, quest.Id);
                    Checks.True(QuestOps.IsTravelable(afterAccepts, quest.Dungeon),
                        $"{ctx}: accepting '{quest.Id}' unlocks '{quest.Dungeon}' (M9)");
                }
            }
            finally
            {
                CleanupTempRoot(rootA);
                CleanupTempRoot(rootB);
            }
        }
    }

    // ---- Shared invariant helpers ----

    /// <summary>
    /// Every floor of <paramref name="dungeon"/> passes
    /// <see cref="DungeonGenerator.ValidateFloor"/> with the D5 entrance-rule
    /// root (floor index 0 → the 'E' cell, index &gt; 0 → the 'U' cell — the
    /// small root scan mirrored in-test, the QuestBinderTests pattern).
    /// </summary>
    private static void AssertFloorsValidate(DungeonFile dungeon, string ctx)
    {
        foreach (FloorFile floor in dungeon.Floors)
        {
            Point? root = FindEntranceRuleRoot(floor);
            Checks.True(root is not null,
                $"{ctx}, floor {floor.Index}: the entrance rule found a root cell");
            if (root is null) { continue; }
            Checks.True(DungeonGenerator.ValidateFloor(floor, root.Value),
                $"{ctx}, floor {floor.Index}: ValidateFloor passes");
        }
    }

    /// <summary>
    /// The bound-file invariants over EVERY quest pointing at the file
    /// (T2.2 — a file can carry multiple quests' placements: the barkeep
    /// def binds onto quest 1's file): the expected declarations are the
    /// quests' flags concatenated in quest order — <c>Flags.Count</c>
    /// matches, the placement names equal the declared names (set
    /// equality), each placement's purpose echoes its declaration, the
    /// floor index lies in [0..floorCount-1], and the tile at (x, y) on
    /// that floor matches the purpose (chest → 'C', door → 'D', teleport →
    /// 'T', monster → 'Q').
    /// </summary>
    private static void AssertBoundPlacements(DungeonFile dungeon, IReadOnlyList<Quest> quests, string ctx)
    {
        var expected = new List<FlagDecl>();
        foreach (Quest quest in quests)
        {
            expected.AddRange(quest.Flags);
        }

        Checks.Equal(expected.Count, dungeon.Flags.Count,
            $"{ctx}: one placement per declared flag");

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
        }
    }

    /// <summary>
    /// The world-state invariants: flags empty; one quest entry per arc
    /// quest echoing id/status/visible/dungeon — the STORY entries with the
    /// D10 rule (quest 0 visible + "active", the rest invisible + "hidden")
    /// and the 3 side entries posted visible + "hidden" (D1 — T2.2/D9, ids/
    /// givers echoing the catalog defs); the dungeon index carries the story
    /// entries (one per story quest — level <see cref="LevelScaling.StoryLevel"/>(k))
    /// + the inline side dungeons (level 1 — the creation-time party
    /// average, D6/§6.3), each with the parsed theme, the generated floor
    /// count and the "accessible" status.
    /// </summary>
    private static void AssertWorldInvariants(
        SaveRepository repo, string campaignId, WorldState world, StoryArcFile arc, string ctx)
    {
        Checks.Equal(0, world.Flags.Count, $"{ctx}: the world flags start empty");
        Checks.Equal(arc.Quests.Count, world.Quests.Count,
            $"{ctx}: one quest entry per arc quest");

        // The story entries (D10): quest 0 visible + active, the rest
        // invisible + hidden.
        int storyCount = arc.Quests.Count(q => q.Kind == "story");
        for (int k = 0; k < storyCount; k++)
        {
            Quest quest = arc.Quests[k];
            QuestEntry entry = world.Quests[k];
            string qctx = $"{ctx}: story quest entry {k} ('{entry.Id}')";
            Checks.Equal(quest.Id, entry.Id, $"{qctx}: the id echoes the arc");
            Checks.Equal(quest.Status, entry.Status, $"{qctx}: the status echoes the arc");
            Checks.Equal(quest.Visible, entry.Visible, $"{qctx}: the visibility echoes the arc");
            Checks.Equal(quest.Dungeon, entry.Dungeon, $"{qctx}: the dungeon id echoes the arc");
            Checks.Equal(k == 0, entry.Visible, $"{qctx}: story quest 0 visible / the rest hidden (D10)");
            Checks.Equal(k == 0 ? "active" : "hidden", entry.Status,
                $"{qctx}: story quest 0 active / the rest hidden (D10)");
        }

        // The side entries (T2.2 — D1 birth state): visible + hidden —
        // "posted" on the giver's board (the accept step is T3.5's); the ids
        // and givers echo the catalog defs (seeding order).
        int sideCount = arc.Quests.Count - storyCount;
        Checks.Equal(SideQuestCatalog.All.Count, sideCount,
            $"{ctx}: the arc carries the 3 catalog side quests (D9)");
        for (int k = 0; k < sideCount; k++)
        {
            Quest quest = arc.Quests[storyCount + k];
            QuestEntry entry = world.Quests[storyCount + k];
            string qctx = $"{ctx}: side quest entry {k} ('{entry.Id}')";
            Checks.Equal(SideQuestCatalog.All[k].Id, quest.Id,
                $"{qctx}: the id is the catalog def's pin (D3)");
            Checks.Equal(SideQuestCatalog.All[k].Giver, quest.Giver,
                $"{qctx}: the giver is the def's (M3 roster)");
            Checks.Equal(quest.Id, entry.Id, $"{qctx}: the entry echoes the arc id");
            Checks.Equal(quest.Dungeon, entry.Dungeon, $"{qctx}: the entry echoes the arc dungeon");
            Checks.True(entry.Visible, $"{qctx}: the posted quest is visible (D1)");
            Checks.Equal("hidden", entry.Status, $"{qctx}: the posted status is hidden (D1)");
        }

        // The dungeon index: the story entries (one per story quest) + the
        // inline side dungeons (T2.2/D9 — the barkeep def reuses quest 1's
        // file, no new entry).
        int inlineCount = SideQuestCatalog.All.Count(d =>
            d.Dungeon is SideQuestDungeonTarget.InlineDungeon);
        Checks.Equal(storyCount + inlineCount, world.Dungeons.Count,
            $"{ctx}: one index entry per story dungeon + per inline side dungeon");

        for (int k = 0; k < storyCount; k++)
        {
            Quest quest = arc.Quests[k];
            DungeonFile dungeon = repo.ReadDungeon(campaignId, quest.Dungeon);
            DungeonIndexEntry index = world.Dungeons[k];
            string dctx = $"{ctx}: dungeon index {k} ('{index.Id}')";
            Checks.Equal(quest.Dungeon, index.Id, $"{dctx}: the id is the story quest's dungeon");
            Checks.Equal(ParseTheme(quest.Dungeon), index.ThemeId,
                $"{dctx}: the theme is parsed from the id");
            Checks.Equal(dungeon.Floors.Count, index.Floors,
                $"{dctx}: the floor count is the generated dungeon's");
            Checks.Equal(LevelScaling.StoryLevel(k), index.Level,
                $"{dctx}: the level is StoryLevel({k})");
            Checks.Equal("accessible", index.Status, $"{dctx}: the status is accessible");
        }

        // The inline side index entries (catalog seeding order — the
        // barkeep def adds none): theme + floors echo the def, level 1 =
        // the creation-time party average (D6/§6.3), the floor count is the
        // carved dungeon's.
        int inlineIdx = storyCount;
        foreach (SideQuestDef def in SideQuestCatalog.All)
        {
            if (def.Dungeon is not SideQuestDungeonTarget.InlineDungeon inline)
            {
                continue;
            }

            DungeonIndexEntry index = world.Dungeons[inlineIdx];
            inlineIdx++;
            string dctx = $"{ctx}: side dungeon index '{index.Id}'";
            Checks.True(Regex.IsMatch(index.Id, $"^dg_{Regex.Escape(inline.ThemeId)}_\\d{{2}}$"),
                $"{dctx}: the id is dg_{inline.ThemeId}_<NN> (D6)");
            Checks.Equal(inline.ThemeId, index.ThemeId,
                $"{dctx}: the theme is the def's");
            Checks.Equal(inline.Floors, index.Floors,
                $"{dctx}: the floor count is the def's");
            DungeonFile sideDungeon = repo.ReadDungeon(campaignId, index.Id);
            Checks.Equal(sideDungeon.Floors.Count, index.Floors,
                $"{dctx}: the floor count is the carved dungeon's");
            Checks.Equal(1, index.Level,
                $"{dctx}: the level is 1 — the creation-time party average (D6/§6.3)");
            Checks.Equal("accessible", index.Status, $"{dctx}: the status is accessible");
        }
    }

    /// <summary>
    /// A tiny injected <see cref="IArcGenerator"/> for the seam test: returns
    /// the fixed arc verbatim and records the request it received.
    /// </summary>
    private sealed class FixedArcGenerator(StoryArcFile arc) : IArcGenerator
    {
        /// <summary>The request the factory passed in (null before the first Generate).</summary>
        public ArcRequest? LastRequest { get; private set; }

        /// <inheritdoc/>
        public StoryArcFile Generate(ArcRequest request)
        {
            LastRequest = request;
            return arc;
        }
    }

    // ---- Helpers ----

    /// <summary>
    /// The DISTINCT dungeon ids of <paramref name="arc"/>'s quests, in arc
    /// order (T2.2 — a file can be referenced by multiple quests: the
    /// barkeep side def binds onto quest 1's dungeon; <see
    /// cref="Enumerable.Distinct"/> keeps first-occurrence order).
    /// </summary>
    private static string[] DistinctDungeonIds(StoryArcFile arc) =>
        [.. arc.Quests.Select(q => q.Dungeon).Distinct(StringComparer.Ordinal)];

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-campaignfactory-" + Guid.NewGuid().ToString("N"));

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
    /// exist).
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

    /// <summary>
    /// The test-side mirror of the generator's entrance rule (D5): floor
    /// index 0 → the first 'E' cell (row-major); index &gt; 0 → the first 'U'
    /// cell. Null when the rule tile is missing.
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

    /// <summary>The theme parsed from a dungeon id (the factory's contract mirror).</summary>
    private static string ParseTheme(string dungeonId)
    {
        Match match = DungeonIdPattern.Match(dungeonId);
        Checks.True(match.Success,
            $"the dungeon id '{dungeonId}' matches ^dg_(\\w+)_\\d{{2}}$");
        return match.Groups[1].Value;
    }

    /// <summary>
    /// True when <paramref name="action"/> throws EXACTLY
    /// <typeparamref name="TException"/> (not a subclass — e.g. a plain
    /// ArgumentException must not satisfy an ArgumentOutOfRangeException check
    /// and vice versa).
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
