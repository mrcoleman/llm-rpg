using System.Text.Json;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for QuestOps (M4 T1.2/T1.3, spec D1/D2/D3/D4/D7 — §11.1/§12.5/§6.1/
// §11.3/§13.2): the D3 id scheme (slug + collision suffix, StubArcGenerator's
// Slug rules), AddQuest's FULL validation set (EVERY bad field throws naming
// it — the card's list: kind/giver/description/floors/flag count/name/
// reserved/collision/dungeon shape/unknown theme/reward item/gold/dup id/
// unknown dungeon), the D1 birth states + world echoes, AcceptQuest (posted
// side → active; story → "story quests are auto-offered" throw; wrong states
// → id+state throws), EvaluateQuests promotion (all-fired → ready; partial /
// completed / invisible untouched; posted side with fired flags promotes —
// D1), TurnIn (the §13.2 reading — ready_to_turn_in OR active+all-flags —
// completed + ApplyRewards grant + the D1 story-successor unlock visible+
// active; side/final turn-ins unlock NOTHING; every bad precondition throws
// naming the id), SetFlag (declared fires + the checklist ticks via
// Evaluate; lore appends; union-idempotent; reserved/bad-name throws), the
// VisibleQuests filter, the M9 IsTravelable (D-M9-1 — a posted side quest
// LOCKS its dungeon until accepted; the story-gate escape keeps a posted
// def bound onto quest 1's dungeon from locking the story dungeon — the
// M9 acceptance suite is DungeonUnlockTests) — purity (inputs unchanged,
// the STJ re-serialization pattern) and determinism.

/// <summary>
/// Suite for <see cref="QuestOps"/> (M4 T1.2/T1.3): the id scheme, the
/// add_quest validation set, the D1 birth states, accept, flag evaluation,
/// the turn-in loop (reward + successor unlock), set_flag, visibility and
/// the M9 travelable rule (D-M9-1 — unlock progression).
/// </summary>
public static class QuestOpsTests
{
    public static void Run()
    {
        AssignQuestIdFollowsSlugAndCollisionRules();
        AddQuestRejectsEveryBadField();
        BirthsFollowD1();
        AcceptQuestAcceptsPostedSideQuestsOnly();
        EvaluateQuestsPromotesFullyFiredQuests();
        TurnInCompletesRewardAndUnlocksTheStorySuccessor();
        TurnInAcceptsActiveWithAllFlagsFired();
        SideAndFinalStoryTurnInsUnlockNothing();
        TurnInRejectsEveryBadPrecondition();
        SetFlagFiresDeclaredAndLoreFlags();
        SetFlagIsIdempotentAndRejectsInvalidNames();
        VisibleQuestsFiltersToVisibleRows();
        IsTravelableAppliesTheM9UnlockRule();
        EveryOpLeavesItsInputsUntouched();
        EveryOpIsDeterministic();
    }

    // Fixture dungeon ids — the world index below carries all four; only
    // dg_sealed_01 is non-accessible (the IsTravelable false case).
    private const string Crypt = "dg_crypt_01";
    private const string Ember = "dg_ember_01";
    private const string Frost = "dg_frost_01";
    private const string Sealed = "dg_sealed_01";

    /// <summary>
    /// The hand-built fixture arc: story quest 1 (visible+active, the §11.3
    /// worked-example shape), story quest 2 (invisible+hidden — the 2..N
    /// birth state) and a posted side quest (visible+hidden — D1). The
    /// declared flag names are fixture-local; the stub-derived tests derive
    /// theirs.
    /// </summary>
    private static StoryArcFile BuildFixtureArc() => new(
        "ramparts",
        [
            new Quest(
                Id: "q_story_one",
                Title: "The Amber Rubies",
                Description: "Recover the amber rubies from the crypt chest.",
                Kind: "story",
                Giver: QuestOps.RulerGiverId,
                Dungeon: Crypt,
                Flags:
                [
                    new FlagDecl("rubies_recovered", FlagPurpose.Chest, "the dead-end chest holds the rubies"),
                    new FlagDecl("slain_crypt_warden", FlagPurpose.Monster, "the warden guards the vault"),
                ],
                Reward: new QuestReward(800, [new InventoryItem("amber_ruby", 1)]),
                BossId: null,
                Status: "active",
                Visible: true,
                Floors: 2),
            new Quest(
                Id: "q_story_two",
                Title: "Embers of the Deep",
                Description: "Relight the ember beacon below.",
                Kind: "story",
                Giver: QuestOps.RulerGiverId,
                Dungeon: Ember,
                Flags: [new FlagDecl("ember_beacon_lit", FlagPurpose.Door, "the beacon door opens")],
                Reward: new QuestReward(300, []),
                BossId: null,
                Status: "hidden",
                Visible: false,
                Floors: 1),
            new Quest(
                Id: "q_posted_side",
                Title: "A Whisper at the Inn",
                Description: "Follow the inn patron's whisper.",
                Kind: "side",
                Giver: "barkeep",
                Dungeon: Frost,
                Flags: [new FlagDecl("inn_whisper_lead", FlagPurpose.Teleport, "the patron's lead")],
                Reward: new QuestReward(120, []),
                BossId: null,
                Status: "hidden",
                Visible: true,
                Floors: 1),
        ]);

    /// <summary>
    /// The hand-built fixture world: the three fixture quest echoes plus the
    /// four-dungeon index (three accessible + one sealed). The posted side
    /// quest targets Frost — an ACCESSIBLE dungeon — so the M9 posted-lock
    /// check (posted side quest → LOCKED until accepted) has its fixture;
    /// the escape's fixture is the campaign-level barkeep case
    /// (DungeonUnlockTests — a posted def bound onto quest 1's dungeon does
    /// not lock the story dungeon).
    /// </summary>
    private static WorldState BuildFixtureWorld() => new(
        Flags: [],
        Quests:
        [
            new QuestEntry("q_story_one", "active", true, Crypt),
            new QuestEntry("q_story_two", "hidden", false, Ember),
            new QuestEntry("q_posted_side", "hidden", true, Frost),
        ],
        Dungeons:
        [
            new DungeonIndexEntry(Crypt, "crypt", 2, 5, "accessible"),
            new DungeonIndexEntry(Ember, "ember", 1, 3, "accessible"),
            new DungeonIndexEntry(Frost, "frost", 1, 3, "accessible"),
            new DungeonIndexEntry(Sealed, "crypt", 2, 5, "sealed"),
        ]);

    /// <summary>
    /// The valid base quest for the AddQuest validation cases: a side quest
    /// on the fixture's Frost dungeon, a clean flag name (outside the
    /// fixture arc's declared set), a catalog reward item — every field
    /// valid, so each test case corrupts EXACTLY ONE field.
    /// </summary>
    private static Quest BuildValidQuest() => new(
        Id: "q_test_quest",
        Title: "The Test Quest",
        Description: "A validation fixture quest.",
        Kind: "side",
        Giver: "barkeep",
        Dungeon: Frost,
        Flags: [new FlagDecl("fresh_flag", FlagPurpose.Chest, "a fresh detail")],
        Reward: new QuestReward(50, [new InventoryItem("potion_minor_heal", 1)]),
        BossId: null,
        Status: "hidden",
        Visible: false,
        Floors: 1);

    /// <summary>
    /// Asserts AddQuest throws for <paramref name="quest"/> and that the
    /// throw NAMES the field (<paramref name="expectedParamName"/>) and the
    /// offender (<paramref name="expectedMessagePart"/>).
    /// </summary>
    private static void AssertAddQuestThrows(Quest quest, string expectedParamName, string expectedMessagePart, string what)
    {
        StoryArcFile arc = BuildFixtureArc();
        WorldState world = BuildFixtureWorld();
        try
        {
            QuestOps.AddQuest(arc, world, quest);
            Checks.True(false, $"{what}: AddQuest should have thrown");
        }
        catch (ArgumentException ex)
        {
            Checks.Equal(expectedParamName, ex.ParamName ?? "<null>", $"{what}: the throw names the field");
            Checks.True(ex.Message.Contains(expectedMessagePart, StringComparison.Ordinal),
                $"{what}: the message names the offender \"{expectedMessagePart}\"");
        }
    }

    /// <summary>
    /// D3 — the engine-assigned id scheme: q_{slug(title)} with the
    /// StubArcGenerator Slug rules (lowercase, non-alphanumerics → '_',
    /// runs collapse, leading/trailing trimmed — "Winter's Maw" →
    /// "winter_s_maw"), plus the _2/_3… collision suffix against existing
    /// arc ids (lowest free suffix — deterministic).
    /// </summary>
    private static void AssignQuestIdFollowsSlugAndCollisionRules()
    {
        StoryArcFile empty = new("ramparts", []);

        Checks.Equal("q_the_amber_rubies", QuestOps.AssignQuestId(empty, "The Amber Rubies"),
            "a free title yields q_{slug(title)}");
        Checks.Equal("q_winter_s_maw", QuestOps.AssignQuestId(empty, "Winter's Maw"),
            "the slug rule matches StubArcGenerator's documented example");
        Checks.Equal("q_the_amber_rubies", QuestOps.AssignQuestId(empty, "The  Amber   Rubies!"),
            "runs collapse, punctuation → '_', trailing '_' trimmed");

        // Collision suffix: q_the_amber_rubies taken → _2; both taken → _3.
        Quest minimal = BuildFixtureArc().Quests[0];
        StoryArcFile takenBase = new("ramparts", [minimal with { Id = "q_the_amber_rubies" }]);
        StoryArcFile takenBaseAndTwo = new("ramparts",
            [minimal with { Id = "q_the_amber_rubies" }, minimal with { Id = "q_the_amber_rubies_2" }]);

        Checks.Equal("q_the_amber_rubies_2", QuestOps.AssignQuestId(takenBase, "The Amber Rubies"),
            "a taken base id yields the _2 suffix");
        Checks.Equal("q_the_amber_rubies_3", QuestOps.AssignQuestId(takenBaseAndTwo, "The Amber Rubies"),
            "a taken base+_2 yields the _3 suffix");
        Checks.Equal("q_the_amber_rubies_4", QuestOps.AssignQuestId(
            new("ramparts", [.. takenBaseAndTwo.Quests, minimal with { Id = "q_the_amber_rubies_3" }]), "The Amber Rubies"),
            "the suffix walk continues to the lowest free id");
    }

    /// <summary>
    /// The card's FULL validation list — every bad field throws NAMING it
    /// (ParamName + the offender in the message): bad kind, giver (story
    /// mismatch / side empty / side non-snake_case), description, floors
    /// (0 and 5), flag count (0 and 5), flag name (not snake_case), reserved
    /// name, collision (cross-quest AND intra-quest repeat), dungeon shape,
    /// unknown theme, reward item, gold &lt; 0, dup id, unknown dungeon.
    /// </summary>
    private static void AddQuestRejectsEveryBadField()
    {
        AssertAddQuestThrows(BuildValidQuest() with { Kind = "main" },
            "quest.Kind", "main", "bad kind");

        AssertAddQuestThrows(BuildValidQuest() with { Kind = "story", Giver = "barkeep" },
            "quest.Giver", "barkeep", "story quest with a non-Ruler giver");
        AssertAddQuestThrows(BuildValidQuest() with { Giver = "" },
            "quest.Giver", "Side quest giver", "side quest with an empty giver");
        AssertAddQuestThrows(BuildValidQuest() with { Giver = "Bad Giver" },
            "quest.Giver", "Bad Giver", "side quest with a non-snake_case giver");

        AssertAddQuestThrows(BuildValidQuest() with { Description = "" },
            "quest.Description", "description", "empty description");

        AssertAddQuestThrows(BuildValidQuest() with { Floors = 0 },
            "quest.Floors", "floors", "floors below 1");
        AssertAddQuestThrows(BuildValidQuest() with { Floors = 5 },
            "quest.Floors", "floors", "floors above 4");

        AssertAddQuestThrows(BuildValidQuest() with { Flags = [] },
            "quest.Flags", "flags", "zero flags");
        AssertAddQuestThrows(BuildValidQuest() with
            {
                Flags =
                [
                    new FlagDecl("flag_one", FlagPurpose.Chest, "d"),
                    new FlagDecl("flag_two", FlagPurpose.Door, "d"),
                    new FlagDecl("flag_three", FlagPurpose.Teleport, "d"),
                    new FlagDecl("flag_four", FlagPurpose.Monster, "d"),
                    new FlagDecl("flag_five", FlagPurpose.Chest, "d"),
                ],
            },
            "quest.Flags", "flags", "five flags");

        AssertAddQuestThrows(BuildValidQuest() with
            {
                Flags = [new FlagDecl("Rubies", FlagPurpose.Chest, "uppercase is not snake_case")],
            },
            "quest.Flags", "Rubies", "flag name violating the snake_case rule");

        AssertAddQuestThrows(BuildValidQuest() with
            {
                Flags = [new FlagDecl(FlagRegistry.ReservedCastleVariant, FlagPurpose.Chest, "reserved")],
            },
            "quest.Flags", "reserved", "reserved flag name");

        AssertAddQuestThrows(BuildValidQuest() with
            {
                Flags = [new FlagDecl("rubies_recovered", FlagPurpose.Chest, "declared by quest 1")],
            },
            "quest.Flags", "rubies_recovered", "cross-quest flag collision (D4)");
        AssertAddQuestThrows(BuildValidQuest() with
            {
                Flags =
                [
                    new FlagDecl("fresh_flag", FlagPurpose.Chest, "d"),
                    new FlagDecl("fresh_flag", FlagPurpose.Door, "d"),
                ],
            },
            "quest.Flags", "fresh_flag", "intra-quest flag repeat (D4)");

        AssertAddQuestThrows(BuildValidQuest() with
            {
                Reward = new QuestReward(50, [new InventoryItem("excalibur", 1)]),
            },
            "quest.Reward.Items", "excalibur", "reward item outside the catalog");

        AssertAddQuestThrows(BuildValidQuest() with
            {
                Reward = new QuestReward(-5, []),
            },
            "quest.Reward.Gold", "-5", "negative reward gold");

        AssertAddQuestThrows(BuildValidQuest() with { Id = "q_story_one" },
            "quest.Id", "q_story_one", "duplicate quest id in the arc");

        // Well-shaped + known theme but NOT in the world index — the
        // ordering-contract violation (the caller resolves dungeons first).
        AssertAddQuestThrows(BuildValidQuest() with { Dungeon = "dg_crypt_1" },
            "quest.Dungeon", "dg_crypt_1", "dungeon id violating the dg_<theme>_<NN> shape");
        AssertAddQuestThrows(BuildValidQuest() with { Dungeon = "dg_moss_01" },
            "quest.Dungeon", "moss", "unknown theme in the dungeon id");
        AssertAddQuestThrows(BuildValidQuest() with { Dungeon = "dg_crypt_99" },
            "quest.Dungeon", "dg_crypt_99", "unknown dungeon (not in the world index)");
    }

    /// <summary>
    /// D1 birth states + echoes: story → visible+active (the Ruler
    /// auto-offers — no accept step); side → visible+hidden ("posted" on
    /// the giver's board). The Quest appends to arc.Quests and the
    /// QuestEntry echo (id/status/visible/dungeon) to world.Quests. The
    /// caller's Status/Visible are OVERWRITTEN — the engine owns the
    /// lifecycle. RulerGiverId matches the M3 roster id.
    /// </summary>
    private static void BirthsFollowD1()
    {
        Checks.Equal("castle_ruler", QuestOps.RulerGiverId,
            "RulerGiverId matches the M3 roster id (assets/npcs.json)");

        // Story birth: the caller passes a bogus state — the birth wins.
        Quest story = BuildValidQuest() with
        {
            Id = "q_story_added",
            Kind = "story",
            Giver = QuestOps.RulerGiverId,
            Status = "completed",
            Visible = false,
        };
        (StoryArcFile arc, WorldState world) = QuestOps.AddQuest(BuildFixtureArc(), BuildFixtureWorld(), story);

        Checks.Equal(4, arc.Quests.Count, "the story quest appends to the arc");
        Quest born = arc.Quests[3];
        Checks.Equal("active", born.Status, "story birth is active (D1 — auto-offered)");
        Checks.True(born.Visible, "story birth is visible (D1)");
        Checks.Equal("q_story_added", born.Id, "the arc row keeps the quest id");

        Checks.Equal(4, world.Quests.Count, "the story echo appends to the world");
        QuestEntry echo = world.Quests[3];
        Checks.Equal("q_story_added", echo.Id, "the echo carries the quest id");
        Checks.Equal("active", echo.Status, "the echo carries the birth status");
        Checks.True(echo.Visible, "the echo carries the birth visibility");
        Checks.Equal(story.Dungeon, echo.Dungeon, "the echo carries the dungeon");

        // Side birth: posted — visible + hidden.
        Quest side = BuildValidQuest();
        (StoryArcFile sideArc, WorldState sideWorld) = QuestOps.AddQuest(BuildFixtureArc(), BuildFixtureWorld(), side);

        Quest bornSide = sideArc.Quests[3];
        Checks.Equal("hidden", bornSide.Status, "side birth is hidden (D1 — posted on the giver's board)");
        Checks.True(bornSide.Visible, "side birth is visible (D1 — posted rows ARE visible)");
        QuestEntry sideEcho = sideWorld.Quests[3];
        Checks.Equal("hidden", sideEcho.Status, "the side echo carries the posted status");
        Checks.True(sideEcho.Visible, "the side echo carries the posted visibility");
    }

    /// <summary>
    /// AcceptQuest: a posted side quest (visible+hidden) → active (the other
    /// rows untouched). Story quests are auto-offered (D1) — the visible+
    /// active state throws "story quests are auto-offered". Wrong states
    /// (invisible, completed) throw naming the id + state; an unknown id
    /// throws KeyNotFoundException naming the id (the catalog idiom).
    /// </summary>
    private static void AcceptQuestAcceptsPostedSideQuestsOnly()
    {
        WorldState world = BuildFixtureWorld();

        // Happy path: the posted side quest accepts.
        WorldState accepted = QuestOps.AcceptQuest(world, "q_posted_side");
        QuestEntry row = accepted.Quests[2];
        Checks.Equal("active", row.Status, "a posted side quest accepts → active (D1)");
        Checks.True(row.Visible, "accept keeps the row visible");
        Checks.Equal("active", accepted.Quests[0].Status, "accept leaves the story row untouched");
        Checks.Equal("hidden", accepted.Quests[1].Status, "accept leaves the hidden story row untouched");

        // Story throw: the visible+active story state (D1 — auto-offered).
        try
        {
            QuestOps.AcceptQuest(world, "q_story_one");
            Checks.True(false, "AcceptQuest on a story quest should have thrown");
        }
        catch (InvalidOperationException ex)
        {
            Checks.True(ex.Message.Contains("story quests are auto-offered", StringComparison.Ordinal),
                "the story accept throw says \"story quests are auto-offered\" (D1)");
            Checks.True(ex.Message.Contains("q_story_one", StringComparison.Ordinal),
                "the story accept throw names the quest id");
        }

        // Wrong states: invisible (the 2..N story birth) and completed.
        try
        {
            QuestOps.AcceptQuest(world, "q_story_two");
            Checks.True(false, "AcceptQuest on an invisible quest should have thrown");
        }
        catch (InvalidOperationException ex)
        {
            Checks.True(ex.Message.Contains("q_story_two", StringComparison.Ordinal),
                "the invisible-quest throw names the id");
            Checks.True(ex.Message.Contains("hidden", StringComparison.Ordinal),
                "the invisible-quest throw names the state");
        }

        WorldState withCompleted = world with
        {
            Quests = [.. world.Quests, new QuestEntry("q_done", "completed", true, Frost)],
        };
        try
        {
            QuestOps.AcceptQuest(withCompleted, "q_done");
            Checks.True(false, "AcceptQuest on a completed quest should have thrown");
        }
        catch (InvalidOperationException ex)
        {
            Checks.True(ex.Message.Contains("q_done", StringComparison.Ordinal),
                "the completed-quest throw names the id");
            Checks.True(ex.Message.Contains("completed", StringComparison.Ordinal),
                "the completed-quest throw names the state");
        }

        // Unknown id: the catalog idiom — KeyNotFoundException naming it.
        try
        {
            QuestOps.AcceptQuest(world, "q_nope");
            Checks.True(false, "AcceptQuest on an unknown id should have thrown");
        }
        catch (KeyNotFoundException ex)
        {
            Checks.True(ex.Message.Contains("q_nope", StringComparison.Ordinal),
                "the unknown-id throw names the id");
        }
    }

    /// <summary>
    /// EvaluateQuests promotion: visible + status ∈ {hidden, active} + ALL
    /// declared flags fired → ready_to_turn_in. Partial firing leaves the
    /// quest unchanged; completed and invisible rows stay untouched even
    /// with flags fired; a POSTED side quest with fired flags promotes (D1 —
    /// the hidden status is acceptable while posted).
    /// </summary>
    private static void EvaluateQuestsPromotesFullyFiredQuests()
    {
        StoryArcFile arc = BuildFixtureArc();

        // All-fired: story quest 1 (both flags) promotes.
        WorldState allFired = BuildFixtureWorld() with
        {
            Flags = ["rubies_recovered", "slain_crypt_warden"],
        };
        WorldState evaluated = QuestOps.EvaluateQuests(arc, allFired);
        Checks.Equal("ready_to_turn_in", evaluated.Quests[0].Status,
            "all flags fired → ready_to_turn_in");
        Checks.Equal("hidden", evaluated.Quests[1].Status,
            "the unfired quest stays unchanged");
        Checks.Equal("hidden", evaluated.Quests[2].Status,
            "the unfired posted side quest stays unchanged");

        // Partial firing: one of two flags → unchanged.
        WorldState partial = allFired with { Flags = ["rubies_recovered"] };
        evaluated = QuestOps.EvaluateQuests(arc, partial);
        Checks.Equal("active", evaluated.Quests[0].Status,
            "partial firing leaves the quest unchanged");

        // Posted side quest with fired flags promotes (D1).
        WorldState sideFired = BuildFixtureWorld() with { Flags = ["inn_whisper_lead"] };
        evaluated = QuestOps.EvaluateQuests(arc, sideFired);
        Checks.Equal("ready_to_turn_in", evaluated.Quests[2].Status,
            "a posted side quest with fired flags promotes (D1)");

        // Invisible + completed rows stay untouched even with ALL flags fired.
        WorldState everythingFired = BuildFixtureWorld() with
        {
            Flags = ["rubies_recovered", "slain_crypt_warden", "ember_beacon_lit", "inn_whisper_lead"],
        };
        evaluated = QuestOps.EvaluateQuests(arc, everythingFired);
        Checks.Equal("ready_to_turn_in", evaluated.Quests[0].Status,
            "the fired story quest promotes");
        Checks.Equal("hidden", evaluated.Quests[1].Status,
            "the invisible quest stays hidden even with its flag fired");
        Checks.Equal("ready_to_turn_in", evaluated.Quests[2].Status,
            "the fired posted side quest promotes");

        WorldState completed = BuildFixtureWorld() with
        {
            Quests =
            [
                new QuestEntry("q_story_one", "completed", true, Crypt),
                new QuestEntry("q_story_two", "hidden", false, Ember),
                new QuestEntry("q_posted_side", "completed", true, Frost),
            ],
            Flags = ["rubies_recovered", "slain_crypt_warden", "inn_whisper_lead"],
        };
        evaluated = QuestOps.EvaluateQuests(arc, completed);
        Checks.Equal("completed", evaluated.Quests[0].Status,
            "a completed quest stays completed");
        Checks.Equal("completed", evaluated.Quests[2].Status,
            "a completed side quest stays completed");
    }

    /// <summary>
    /// Asserts TurnIn throws <paramref name="expectedType"/> for
    /// <paramref name="questId"/> against the fixture arc and that the
    /// throw NAMES the id (<paramref name="expectedMessagePart"/>).
    /// </summary>
    private static void AssertTurnInThrows(StoryArcFile arc, WorldState world, string questId, Type expectedType, string expectedMessagePart, string what)
    {
        try
        {
            QuestOps.TurnIn(arc, world, new InventoryFile(0, 0, []), questId);
            Checks.True(false, $"{what}: TurnIn should have thrown");
        }
        catch (Exception ex)
        {
            Checks.Equal(expectedType, ex.GetType(), $"{what}: the throw type");
            Checks.True(ex.Message.Contains(expectedMessagePart, StringComparison.Ordinal),
                $"{what}: the message names \"{expectedMessagePart}\"");
        }
    }

    /// <summary>
    /// Turn-in happy path (T1.3): the ready_to_turn_in quest (promoted via
    /// EvaluateQuests) completes; the reward lands via ApplyRewards (gold +
    /// items — an already-held stack MERGES; shards are NOT a §11.1 reward
    /// field); the STORY successor unlocks visible+active (D1 auto-offer);
    /// the other rows stay untouched. Completed rows stay visible — the
    /// journal dims them (D1/§16), it does not hide them.
    /// </summary>
    private static void TurnInCompletesRewardAndUnlocksTheStorySuccessor()
    {
        StoryArcFile arc = BuildFixtureArc();
        WorldState world = QuestOps.EvaluateQuests(arc, BuildFixtureWorld() with
        {
            Flags = ["rubies_recovered", "slain_crypt_warden"],
        });
        Checks.Equal("ready_to_turn_in", world.Quests[0].Status, "the fixture promotes before turn-in");

        InventoryFile inv = new(100, 7, [new InventoryItem("amber_ruby", 1)]);
        (WorldState turnedIn, InventoryFile rewarded) = QuestOps.TurnIn(arc, world, inv, "q_story_one");

        QuestEntry row = turnedIn.Quests[0];
        Checks.Equal("completed", row.Status, "turn-in completes the quest");
        Checks.True(row.Visible, "the completed row stays visible (the journal DIMS completed rows — D1/§16)");

        // Reward (D7): gold + items land; the held amber_ruby stack merges.
        Checks.Equal(900, rewarded.Gold, "the reward gold lands in the inventory (800 + 100)");
        Checks.Equal(7, rewarded.AmberShards, "shards are NOT a §11.1 reward field — unchanged");
        Checks.Equal(1, rewarded.Items.Count, "no new stacks appear — amber_ruby merges");
        Checks.Equal(2, rewarded.Items[0].Qty, "the held amber_ruby stack merges with the reward stack");

        // Story successor unlock (D1 auto-offer — §6.1: the Ruler offers it).
        QuestEntry successor = turnedIn.Quests[1];
        Checks.Equal("q_story_two", successor.Id, "the successor is the next story quest in arc order");
        Checks.Equal("active", successor.Status, "the story successor unlocks active (D1 — auto-offered)");
        Checks.True(successor.Visible, "the story successor unlocks visible (D1)");
        Checks.Equal("hidden", turnedIn.Quests[2].Status, "the posted side quest row is untouched");
        Checks.True(turnedIn.Quests[2].Visible, "the posted side quest keeps its visibility");

        // NEW records — the inputs survive (asserted in depth below).
        Checks.True(!ReferenceEquals(turnedIn, world), "TurnIn returns a NEW world");
        Checks.True(!ReferenceEquals(rewarded, inv), "TurnIn returns a NEW inventory");
    }

    /// <summary>
    /// The §13.2 reading (T1.3 card): an <c>active</c> quest with ALL flags
    /// fired is turn-in-able directly — mid-dialog a fired quest is still
    /// active (EvaluateQuests lands the promotion outside dialog; the
    /// active+all-flags acceptance keeps the M3 validator and the T2.3
    /// handler in step). The successor still unlocks.
    /// </summary>
    private static void TurnInAcceptsActiveWithAllFlagsFired()
    {
        StoryArcFile arc = BuildFixtureArc();
        WorldState world = BuildFixtureWorld() with
        {
            Flags = ["rubies_recovered", "slain_crypt_warden"],
        };
        Checks.Equal("active", world.Quests[0].Status, "the fixture quest is still active (no Evaluate)");

        (WorldState turnedIn, InventoryFile _) = QuestOps.TurnIn(arc, world, new InventoryFile(0, 0, []), "q_story_one");

        Checks.Equal("completed", turnedIn.Quests[0].Status,
            "§13.2 reading: active + ALL flags fired → turn-in accepted");
        Checks.Equal("active", turnedIn.Quests[1].Status, "the successor unlocks active");
        Checks.True(turnedIn.Quests[1].Visible, "the successor unlocks visible");
    }

    /// <summary>
    /// The no-unlock cases (T1.3 card): a SIDE turn-in unlocks NOTHING (the
    /// story chain survives — accept → fire → promote → turn in); the
    /// story-only filter (D5 — appended side quests never break the chain)
    /// skips an interleaved side quest; the FINAL story quest has no
    /// successor.
    /// </summary>
    private static void SideAndFinalStoryTurnInsUnlockNothing()
    {
        StoryArcFile arc = BuildFixtureArc();

        // Side turn-in: posted → accepted → flag fired → promoted → turned
        // in. NO unlock — q_story_two must stay hidden+INVISIBLE.
        WorldState accepted = QuestOps.AcceptQuest(BuildFixtureWorld(), "q_posted_side");
        WorldState sideReady = QuestOps.EvaluateQuests(arc, accepted with { Flags = ["inn_whisper_lead"] });
        Checks.Equal("ready_to_turn_in", sideReady.Quests[2].Status,
            "the side quest promotes once its flag fires (D1)");

        (WorldState sideTurnedIn, InventoryFile sideRewarded) =
            QuestOps.TurnIn(arc, sideReady, new InventoryFile(50, 0, []), "q_posted_side");

        Checks.Equal("completed", sideTurnedIn.Quests[2].Status, "the side quest completes");
        Checks.Equal(170, sideRewarded.Gold, "the side reward gold lands (120 + 50)");
        Checks.Equal("hidden", sideTurnedIn.Quests[1].Status,
            "SIDE turn-in unlocks NOTHING — the story chain is untouched");
        Checks.True(!sideTurnedIn.Quests[1].Visible,
            "the next story quest stays INVISIBLE after a side turn-in");
        Checks.Equal("active", sideTurnedIn.Quests[0].Status, "the story quest 1 row is untouched");

        // Story-only filter (D5): a side quest appended BETWEEN story 1 and
        // story 2 — turning in story 1 still unlocks story 2 (the filter
        // skips the side quest; it does not stop at it).
        Quest interleavedSide = BuildValidQuest() with { Id = "q_appended_side" };
        StoryArcFile interleaved = new("ramparts", [arc.Quests[0], interleavedSide, arc.Quests[1]]);
        WorldState interleavedWorld = new(
            Flags: ["rubies_recovered", "slain_crypt_warden"],
            Quests:
            [
                new QuestEntry("q_story_one", "ready_to_turn_in", true, Crypt),
                new QuestEntry("q_appended_side", "active", true, Frost),
                new QuestEntry("q_story_two", "hidden", false, Ember),
            ],
            Dungeons: BuildFixtureWorld().Dungeons);

        (WorldState chainHeld, InventoryFile _) =
            QuestOps.TurnIn(interleaved, interleavedWorld, new InventoryFile(0, 0, []), "q_story_one");

        Checks.Equal("completed", chainHeld.Quests[0].Status, "story 1 completes");
        Checks.Equal("active", chainHeld.Quests[1].Status, "the appended side quest row is untouched");
        Checks.Equal("active", chainHeld.Quests[2].Status,
            "the story-only filter skips the interleaved side quest — story 2 unlocks");
        Checks.True(chainHeld.Quests[2].Visible, "story 2 unlocks visible despite the interleaved side quest");

        // Final story quest: no successor — completing it unlocks NOTHING.
        StoryArcFile finalArc = new("ramparts", [arc.Quests[1]]);
        WorldState finalWorld = new(
            Flags: ["ember_beacon_lit"],
            Quests: [new QuestEntry("q_story_two", "ready_to_turn_in", true, Ember)],
            Dungeons: BuildFixtureWorld().Dungeons);

        (WorldState finalResult, InventoryFile _) =
            QuestOps.TurnIn(finalArc, finalWorld, new InventoryFile(0, 0, []), "q_story_two");

        Checks.Equal("completed", finalResult.Quests[0].Status, "the final story quest completes");
        Checks.Equal(1, finalResult.Quests.Count, "no successor row appears — the final quest unlocks nothing");
    }

    /// <summary>
    /// Turn-in rejects (T1.3 card) — EACH throw names the id: active
    /// WITHOUT all flags fired (one of two), hidden (the invisible story
    /// 2..N birth AND the posted side shape), completed (double turn-in),
    /// unknown id (the catalog idiom — KeyNotFoundException).
    /// </summary>
    private static void TurnInRejectsEveryBadPrecondition()
    {
        StoryArcFile arc = BuildFixtureArc();

        // Active without all flags fired (one of two).
        WorldState partial = BuildFixtureWorld() with { Flags = ["rubies_recovered"] };
        AssertTurnInThrows(arc, partial, "q_story_one", typeof(InvalidOperationException), "q_story_one",
            "active without all flags fired");

        // Hidden — the invisible story 2..N birth AND the posted side shape.
        AssertTurnInThrows(arc, BuildFixtureWorld(), "q_story_two", typeof(InvalidOperationException), "q_story_two",
            "hidden (invisible story 2..N)");
        AssertTurnInThrows(arc, BuildFixtureWorld(), "q_posted_side", typeof(InvalidOperationException), "q_posted_side",
            "hidden (posted side quest)");

        // Completed — the arc carries the quest too (the completed guard,
        // not the missing-arc-content guard, is what fires).
        StoryArcFile withDoneArc = arc with
        {
            Quests = [.. arc.Quests, BuildValidQuest() with { Id = "q_done" }],
        };
        WorldState withCompleted = BuildFixtureWorld() with
        {
            Quests = [.. BuildFixtureWorld().Quests, new QuestEntry("q_done", "completed", true, Frost)],
        };
        AssertTurnInThrows(withDoneArc, withCompleted, "q_done", typeof(InvalidOperationException), "q_done",
            "completed");

        // Unknown id — the catalog idiom (KeyNotFoundException naming it).
        AssertTurnInThrows(arc, BuildFixtureWorld(), "q_nope", typeof(KeyNotFoundException), "q_nope",
            "unknown");
    }

    /// <summary>
    /// SetFlag (D4/§13.2): a DECLARED name fires the quest flag
    /// legitimately (§11.2 door row — "or set the flag in dialog") — the
    /// fired set grows AND the quest's checklist ticks via EvaluateQuests;
    /// an undeclared valid name becomes a LORE flag (§11.2 free-form) —
    /// the derived Lore view carries it.
    /// </summary>
    private static void SetFlagFiresDeclaredAndLoreFlags()
    {
        StoryArcFile arc = BuildFixtureArc();
        WorldState world = BuildFixtureWorld();

        // Declared fires: the fired set grows.
        WorldState declared = QuestOps.SetFlag(world, "rubies_recovered");
        Checks.Equal(1, declared.Flags.Count, "a declared flag fires — the fired set grows");
        Checks.True(declared.Flags.Contains("rubies_recovered"), "the declared name lands in world.Flags");
        Checks.True(!ReferenceEquals(declared, world), "SetFlag returns a NEW world");

        // The quest's checklist ticks via EvaluateQuests (both flags fired).
        WorldState bothDeclared = QuestOps.SetFlag(declared, "slain_crypt_warden");
        WorldState evaluated = QuestOps.EvaluateQuests(arc, bothDeclared);
        Checks.Equal("ready_to_turn_in", evaluated.Quests[0].Status,
            "the declared firing ticks the quest's checklist (EvaluateQuests promotes)");

        // Lore appends: undeclared but valid → the fired set; the derived
        // Lore view (fired − declared) carries it.
        WorldState withLore = QuestOps.SetFlag(declared, "heard_the_crypt_rumor");
        Checks.Equal(2, withLore.Flags.Count, "a lore flag appends — the fired set grows");
        Checks.True(FlagRegistry.Lore(withLore, arc).Contains("heard_the_crypt_rumor"),
            "the lore flag shows up in the derived Lore view");
    }

    /// <summary>
    /// SetFlag guards (T1.3 card): the fired-set union is IDEMPOTENT (the
    /// D12 merge pattern — the same name fired twice lands ONCE, lore AND
    /// declared); the reserved <c>castle_variant</c> throws (§6.2 —
    /// Chronicler mode only, D4); a bad name throws (snake_case rule). The
    /// input world survives every throw path untouched.
    /// </summary>
    private static void SetFlagIsIdempotentAndRejectsInvalidNames()
    {
        WorldState world = BuildFixtureWorld();

        // Union idempotent: the SAME lore name fired twice lands once.
        WorldState once = QuestOps.SetFlag(world, "heard_the_crypt_rumor");
        WorldState twice = QuestOps.SetFlag(once, "heard_the_crypt_rumor");
        Checks.Equal(1, twice.Flags.Count, "union idempotent — the same name twice lands once");
        Checks.Equal(1, twice.Flags.Count(f => f == "heard_the_crypt_rumor"),
            "the fired set carries the name exactly once");

        // Re-firing an already-fired DECLARED name also lands once.
        WorldState declaredOnce = QuestOps.SetFlag(world, "rubies_recovered");
        WorldState declaredTwice = QuestOps.SetFlag(declaredOnce, "rubies_recovered");
        Checks.Equal(1, declaredTwice.Flags.Count, "re-firing a declared flag lands once (idempotent)");

        // Reserved: castle_variant throws (§6.2 — Chronicler mode only).
        try
        {
            QuestOps.SetFlag(world, FlagRegistry.ReservedCastleVariant);
            Checks.True(false, "SetFlag on castle_variant should have thrown");
        }
        catch (ArgumentException ex)
        {
            Checks.Equal("name", ex.ParamName ?? "<null>", "the reserved-flag throw names the parameter");
            Checks.True(ex.Message.Contains("castle_variant", StringComparison.Ordinal),
                "the reserved-flag throw names the flag");
            Checks.True(ex.Message.Contains("reserved", StringComparison.Ordinal),
                "the reserved-flag throw says reserved (§6.2/D4)");
        }

        // Bad name: not snake_case → throws naming the offender.
        try
        {
            QuestOps.SetFlag(world, "Bad Name");
            Checks.True(false, "SetFlag on a bad name should have thrown");
        }
        catch (ArgumentException ex)
        {
            Checks.Equal("name", ex.ParamName ?? "<null>", "the bad-name throw names the parameter");
            Checks.True(ex.Message.Contains("Bad Name", StringComparison.Ordinal),
                "the bad-name throw names the offender");
        }

        Checks.Equal(0, world.Flags.Count, "the input world survives every SetFlag throw path untouched");
    }

    /// <summary>
    /// VisibleQuests — the journal base filter (D1/§16 "visible quests
    /// only"): the visible rows in world order; invisible rows excluded;
    /// an empty world yields an empty list.
    /// </summary>
    private static void VisibleQuestsFiltersToVisibleRows()
    {
        WorldState world = BuildFixtureWorld();

        IReadOnlyList<QuestEntry> visible = QuestOps.VisibleQuests(world);
        Checks.Equal(2, visible.Count, "only the visible rows are returned");
        Checks.Equal("q_story_one", visible[0].Id, "the visible rows keep world order");
        Checks.Equal("q_posted_side", visible[1].Id, "the posted side quest is visible (D1)");
        Checks.True(visible.All(q => q.Visible), "every returned row is visible");

        Checks.Equal(0, QuestOps.VisibleQuests(new WorldState([], [], [])).Count,
            "an empty world yields no visible rows");
    }

    /// <summary>
    /// IsTravelable — the M9 rule (D-M9-1 — owner-approved deviation, plan
    /// rule 8 / m7 rule 10: D2's "a posted side quest never locks its
    /// dungeon" is SUPERSEDED for the inline side dungeons): accessible +
    /// no !Visible referencing quest (the story gate) + no POSTED
    /// (visible+hidden) referencing quest unless another reference is
    /// already unlocked. THE KEY CHECK: the posted side quest on dg_frost_01
    /// LOCKS it until AcceptQuest flips it active — then the dungeon is
    /// travelable. Invisible story quest → false; non-accessible dungeon →
    /// false; unknown id → false (a query, not a validation). The escape's
    /// campaign-level fixture (the barkeep bound onto quest 1's dungeon) is
    /// pinned by DungeonUnlockTests.
    /// </summary>
    private static void IsTravelableAppliesTheM9UnlockRule()
    {
        WorldState world = BuildFixtureWorld();

        Checks.True(QuestOps.IsTravelable(world, Crypt),
            "accessible + visible story quest → travelable");

        // THE M9 KEY CHECK (flipped from D2's — owner-approved deviation):
        // the posted side quest references dg_frost_01 (visible+hidden) —
        // the dungeon is LOCKED while the quest sits on the request board.
        Checks.True(!QuestOps.IsTravelable(world, Frost),
            "M9 KEY CHECK: a posted side quest locks its dungeon until accepted");

        // Accepting the posted quest (hidden → active) unlocks it.
        WorldState accepted = QuestOps.AcceptQuest(world, "q_posted_side");
        Checks.True(QuestOps.IsTravelable(accepted, Frost),
            "M9: accepting the posted side quest unlocks its dungeon");

        Checks.True(!QuestOps.IsTravelable(world, Ember),
            "an invisible story quest locks its dungeon");
        Checks.True(!QuestOps.IsTravelable(world, Sealed),
            "a non-accessible dungeon is not travelable");
        Checks.True(!QuestOps.IsTravelable(world, "dg_nope_99"),
            "an unknown dungeon id is not travelable");
    }

    /// <summary>
    /// Purity (the M1 InventoryOps pattern — the STJ re-serialization
    /// comparison for list-holding records): every op leaves its inputs
    /// untouched across a full exercise of the API (including the throw
    /// paths, which prove less than a clean call); AddQuest returns NEW
    /// records (not the input references) with the inputs' counts intact.
    /// </summary>
    private static void EveryOpLeavesItsInputsUntouched()
    {
        StoryArcFile arc = BuildFixtureArc();
        WorldState world = BuildFixtureWorld();
        InventoryFile inv = new(100, 7, [new InventoryItem("amber_ruby", 1)]);

        string arcBefore = JsonSerializer.Serialize(arc);
        string worldBefore = JsonSerializer.Serialize(world);
        string invBefore = JsonSerializer.Serialize(inv);

        QuestOps.AssignQuestId(arc, "The Amber Rubies");
        (StoryArcFile newArc, WorldState newWorld) = QuestOps.AddQuest(arc, world, BuildValidQuest());
        QuestOps.AcceptQuest(world, "q_posted_side");
        QuestOps.EvaluateQuests(arc, world);
        QuestOps.VisibleQuests(world);
        QuestOps.IsTravelable(world, Crypt);

        // T1.3 ops — happy paths (TurnIn on a fired world; SetFlag append +
        // the idempotent no-op path — results held so the CONTENT is
        // asserted, the inputs must survive untouched below).
        WorldState fired = world with { Flags = ["rubies_recovered", "slain_crypt_warden"] };
        QuestOps.TurnIn(arc, fired, inv, "q_story_one");
        WorldState appended = QuestOps.SetFlag(fired, "heard_the_crypt_rumor");
        WorldState noop = QuestOps.SetFlag(appended, "heard_the_crypt_rumor"); // idempotent no-op

        try
        {
            QuestOps.AddQuest(arc, world, BuildValidQuest() with { Id = "q_story_one" }); // throw path
            Checks.True(false, "the duplicate-id AddQuest should have thrown");
        }
        catch (ArgumentException)
        {
            // expected — the inputs must still be untouched below.
        }

        try
        {
            QuestOps.SetFlag(fired, FlagRegistry.ReservedCastleVariant); // throw path
            Checks.True(false, "the reserved SetFlag should have thrown");
        }
        catch (ArgumentException)
        {
            // expected.
        }

        Checks.Equal(arcBefore, JsonSerializer.Serialize(arc),
            "the arc survives every op untouched");
        Checks.Equal(worldBefore, JsonSerializer.Serialize(world),
            "the world survives every op untouched");
        Checks.Equal(invBefore, JsonSerializer.Serialize(inv),
            "the inventory survives TurnIn untouched");
        Checks.Equal(3, arc.Quests.Count, "the input arc keeps its quest count");
        Checks.Equal(3, world.Quests.Count, "the input world keeps its quest count");
        Checks.Equal(2, fired.Flags.Count, "the fired world survives TurnIn untouched");
        Checks.Equal(3, appended.Flags.Count, "the SetFlag append lands in the RETURNED record (the input stays at 2)");
        Checks.Equal(3, noop.Flags.Count, "the idempotent no-op returns a new record with the same content");

        Checks.True(!ReferenceEquals(newArc, arc), "AddQuest returns a NEW arc");
        Checks.True(!ReferenceEquals(newWorld, world), "AddQuest returns a NEW world");
        Checks.True(!ReferenceEquals(newArc.Quests, arc.Quests), "AddQuest returns a NEW quest list");
        Checks.True(!ReferenceEquals(newWorld.Quests, world.Quests), "AddQuest returns a NEW quest-entry list");
    }

    /// <summary>
    /// Determinism (asserted, never assumed — no RNG in the file): the same
    /// inputs always produce the same outputs — AddQuest/AcceptQuest/
    /// EvaluateQuests/TurnIn/SetFlag results serialize identically across
    /// runs, and AssignQuestId is stable.
    /// </summary>
    private static void EveryOpIsDeterministic()
    {
        StoryArcFile arc = BuildFixtureArc();
        WorldState world = BuildFixtureWorld();
        Quest quest = BuildValidQuest();

        (StoryArcFile arc1, WorldState world1) = QuestOps.AddQuest(arc, world, quest);
        (StoryArcFile arc2, WorldState world2) = QuestOps.AddQuest(arc, world, quest);
        Checks.Equal(JsonSerializer.Serialize(arc1), JsonSerializer.Serialize(arc2),
            "AddQuest is deterministic (the arc)");
        Checks.Equal(JsonSerializer.Serialize(world1), JsonSerializer.Serialize(world2),
            "AddQuest is deterministic (the world)");

        Checks.Equal(
            JsonSerializer.Serialize(QuestOps.AcceptQuest(world, "q_posted_side")),
            JsonSerializer.Serialize(QuestOps.AcceptQuest(world, "q_posted_side")),
            "AcceptQuest is deterministic");

        WorldState fired = world with { Flags = ["rubies_recovered", "slain_crypt_warden"] };
        Checks.Equal(
            JsonSerializer.Serialize(QuestOps.EvaluateQuests(arc, fired)),
            JsonSerializer.Serialize(QuestOps.EvaluateQuests(arc, fired)),
            "EvaluateQuests is deterministic");

        Checks.Equal(QuestOps.AssignQuestId(arc, "The Amber Rubies"),
            QuestOps.AssignQuestId(arc, "The Amber Rubies"),
            "AssignQuestId is deterministic");

        // T1.3 ops — the same inputs always produce the same outputs
        // (the `fired` world above doubles as the TurnIn fixture).
        InventoryFile inv = new(100, 7, [new InventoryItem("amber_ruby", 1)]);
        (WorldState turnIn1, InventoryFile inv1) = QuestOps.TurnIn(arc, fired, inv, "q_story_one");
        (WorldState turnIn2, InventoryFile inv2) = QuestOps.TurnIn(arc, fired, inv, "q_story_one");
        Checks.Equal(JsonSerializer.Serialize(turnIn1), JsonSerializer.Serialize(turnIn2),
            "TurnIn is deterministic (the world)");
        Checks.Equal(JsonSerializer.Serialize(inv1), JsonSerializer.Serialize(inv2),
            "TurnIn is deterministic (the inventory)");

        Checks.Equal(
            JsonSerializer.Serialize(QuestOps.SetFlag(fired, "heard_the_crypt_rumor")),
            JsonSerializer.Serialize(QuestOps.SetFlag(fired, "heard_the_crypt_rumor")),
            "SetFlag is deterministic");
    }
}