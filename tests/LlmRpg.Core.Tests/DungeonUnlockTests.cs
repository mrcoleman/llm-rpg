using System.Text.Json;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// M9 acceptance suite — dungeon unlock progression (owner playtest feedback:
// "When I go to the labyrinth entrance, it gives me a choice of 3 dungeons.
// The initial states of all but one dungeon should be hidden. They should
// unlock as the game progresses."). D-M9-1 (owner-confirmed 2026-12-25,
// plan R9.2): QuestOps.IsTravelable = index "accessible" AND no !Visible
// referencing quest (the story gate — unchanged, §12.5) AND no POSTED
// (visible + "hidden") referencing quest UNLESS some other quest referencing
// the same dungeon is already unlocked (visible + status != "hidden" — per
// the D1 invariant a story quest or an accepted side quest; the barkeep
// escape — a posted def bound onto quest 1's dungeon must not lock the
// story dungeon). Owner-approved deviation (plan rule 8 / m7 rule 10):
// D2's "a posted side quest never locks its dungeon" is SUPERSEDED for the
// inline side dungeons.
//
// Sections:
//   1. FreshCampaignShowsExactlyOneTravelableDungeon — over two dispatch
//      seeds: the travelable set is EXACTLY quest 1's dungeon; every other
//      accessible index entry is locked; the hidden story quests stay
//      !Visible (the story gate's raw state).
//   2. PostedSideQuestLocksInlineDungeonUntilAccepted — the inline side
//      dungeons are locked while posted; the barkeep (posted, bound onto
//      quest 1's dungeon) does NOT lock it (the escape); AcceptQuest on an
//      inline side quest unlocks its dungeon; accepting the barkeep changes
//      nothing (its dungeon was already travelable via the story gate).
//   3. StoryTurnInUnlocksTheNextStoryDungeon — fire quest 1's declared flags
//      → EvaluateQuests → ready_to_turn_in → TurnIn: the successor's dungeon
//      becomes travelable; quest 1's completed dungeon stays re-enterable
//      (§12.5 resume); quest 3's dungeon stays locked (hidden successor).
//   4. SideQuestProgressionKeepsItsDungeonReenterable — accept → travelable;
//      fire its flags → EvaluateQuests → ready_to_turn_in → still
//      travelable; TurnIn → completed → still travelable.
//   5. HandBuiltEdgeCases — a standalone dungeon (no quest reference) stays
//      travelable; a posted + an accepted quest on the SAME dungeon →
//      travelable (the escape); an accepted side quest on a HIDDEN story
//      dungeon → LOCKED (the story gate wins — §12.5, the option-A vs
//      option-B divergence); a !Visible + non-hidden anomaly → locked;
//      non-accessible / unknown → false.
//   6. DeterminismAndIdempotence — repeated queries on one world agree; the
//      same seed in two roots yields identical travelable sets; the rule
//      mutates nothing (the STJ re-serialization pattern).
//
// Every campaign-level test runs on a Guid-named temp root under
// Path.GetTempPath()/opencode (created/cleaned per test in finally) — the
// real data dir is NEVER touched. The rule is NEVER rebuilt here — only
// QuestOps.IsTravelable is read (the ArcLifecycleTests contract).

/// <summary>
/// M9 acceptance — the dungeon unlock progression over the seeded
/// campaigns and the hand-built edge cases: fresh campaign = exactly one
/// travelable dungeon; posted side quests lock their inline dungeons until
/// accepted; the story turn-in unlocks the next story dungeon; completed /
/// ready quests keep their dungeons re-enterable; determinism + purity.
/// </summary>
public static class DungeonUnlockTests
{
    public static void Run()
    {
        FreshCampaignShowsExactlyOneTravelableDungeon();
        PostedSideQuestLocksInlineDungeonUntilAccepted();
        StoryTurnInUnlocksTheNextStoryDungeon();
        SideQuestProgressionKeepsItsDungeonReenterable();
        HandBuiltEdgeCases();
        DeterminismAndIdempotence();
    }

    // ---- Dispatch seeds (the CampaignFactoryTests set's representatives —
    // a 4-quest stub arc and the 8-quest maximum) ----
    private const long FourQuestSeed = 4242L;
    private const long MaxQuestSeed = 2633L;

    /// <summary>
    /// Section 1 — a fresh campaign shows EXACTLY ONE travelable dungeon:
    /// quest 1's (the visible+active story quest's). Every other accessible
    /// index entry is locked: the story 2..N dungeons by their !Visible
    /// quests (the story gate), the 2 inline side dungeons by their POSTED
    /// quests (the M9 posted lock — the owner's "all but one dungeon should
    /// be hidden"). The barkeep def (posted, bound onto quest 1's dungeon)
    /// does not add a row (no new index entry) and does not lock the story
    /// dungeon (the escape).
    /// </summary>
    private static void FreshCampaignShowsExactlyOneTravelableDungeon()
    {
        foreach (long seed in new[] { FourQuestSeed, MaxQuestSeed })
        {
            string root = NewTempRoot();
            try
            {
                SaveRepository repo = new(root);
                CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                    "m9-fresh", null, seed, repo, null));
                string ctx = $"seed {seed}";

                StoryArcFile arc = repo.ReadArc(summary.Id);
                WorldState world = repo.ReadWorld(summary.Id);
                Quest firstStory = arc.Quests.First(q => q.Kind == "story");

                // The travelable set is EXACTLY quest 1's dungeon.
                List<string> travelable = TravelableSet(world);
                Checks.Equal(1, travelable.Count,
                    $"{ctx}: a fresh campaign shows exactly ONE travelable dungeon (the owner's ask)");
                Checks.Equal(firstStory.Dungeon, travelable[0],
                    $"{ctx}: the one travelable dungeon is quest 1's");

                // Every other accessible entry is locked — and the lock's
                // cause is the expected one (story gate vs posted lock).
                foreach (DungeonIndexEntry entry in world.Dungeons)
                {
                    if (entry.Id == firstStory.Dungeon)
                    {
                        continue;
                    }

                    Checks.True(!QuestOps.IsTravelable(world, entry.Id),
                        $"{ctx}: '{entry.Id}' is locked on a fresh campaign");

                    QuestEntry? storyGate = world.Quests.FirstOrDefault(q =>
                        q.Dungeon == entry.Id && !q.Visible);
                    QuestEntry? postedGate = world.Quests.FirstOrDefault(q =>
                        q.Dungeon == entry.Id && q.Visible && q.Status == "hidden");
                    Checks.True(storyGate is not null || postedGate is not null,
                        $"{ctx}: '{entry.Id}' is locked by a story-gate or posted reference (no orphan locks)");
                }

                // The raw story-gate state: quest 1 visible+active; 2..N
                // !Visible+hidden (the M9 rule reads these rows).
                List<Quest> storyQuests = [.. arc.Quests.Where(q => q.Kind == "story")];
                Checks.True(storyQuests.Count >= 2, $"{ctx}: the stub arc carries a multi-quest story chain");
                for (int k = 0; k < storyQuests.Count; k++)
                {
                    QuestEntry row = world.Quests.First(q => q.Id == storyQuests[k].Id);
                    Checks.Equal(k == 0, row.Visible,
                        $"{ctx}: story quest {k + 1} visible iff quest 1 (the story gate's raw state)");
                    Checks.Equal(k == 0 ? "active" : "hidden", row.Status,
                        $"{ctx}: story quest {k + 1} status (the story gate's raw state)");
                }
            }
            finally
            {
                CleanupTempRoot(root);
            }
        }
    }

    /// <summary>
    /// Section 2 — the posted lock + the escape, on a fresh campaign: the
    /// 2 inline side dungeons (veteran_patron / inn_patron — each referenced
    /// ONLY by its own posted quest) are LOCKED while posted; the barkeep
    /// (posted, bound onto quest 1's dungeon) does NOT lock it — quest 1's
    /// visible+active row is the unlocked reference (the escape; without it
    /// a fresh campaign would show ZERO rows). AcceptQuest on an inline side
    /// quest (hidden → active) unlocks its dungeon; accepting the barkeep
    /// leaves quest 1's dungeon travelable (it already was).
    /// </summary>
    private static void PostedSideQuestLocksInlineDungeonUntilAccepted()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "m9-posted", null, FourQuestSeed, repo, null));
            string ctx = "posted-lock";

            StoryArcFile arc = repo.ReadArc(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            Quest firstStory = arc.Quests.First(q => q.Kind == "story");
            List<Quest> sideQuests = [.. arc.Quests.Where(q => q.Kind == "side")];
            Checks.Equal(3, sideQuests.Count, $"{ctx}: the 3 catalog side quests seed");

            Quest barkeep = sideQuests.First(q => q.Dungeon == firstStory.Dungeon);
            List<Quest> inlineSides = [.. sideQuests.Where(q => q.Dungeon != firstStory.Dungeon)];
            Checks.Equal(2, inlineSides.Count, $"{ctx}: the 2 inline side defs (barkeep binds quest 1's dungeon)");

            // The inline side dungeons are locked while posted.
            foreach (Quest side in inlineSides)
            {
                Checks.True(!QuestOps.IsTravelable(world, side.Dungeon),
                    $"{ctx}: the posted side quest '{side.Id}' locks '{side.Dungeon}' (the M9 posted lock)");
            }

            // The escape: the posted barkeep does NOT lock quest 1's dungeon.
            Checks.True(QuestOps.IsTravelable(world, firstStory.Dungeon),
                $"{ctx}: the posted barkeep does not lock quest 1's dungeon (the story-gate escape)");

            // Accept each inline side quest → its dungeon unlocks.
            foreach (Quest side in inlineSides)
            {
                world = QuestOps.AcceptQuest(world, side.Id);
                Checks.Equal("active", world.Quests.First(q => q.Id == side.Id).Status,
                    $"{ctx}: '{side.Id}' accepted (hidden → active)");
                Checks.True(QuestOps.IsTravelable(world, side.Dungeon),
                    $"{ctx}: accepting '{side.Id}' unlocks '{side.Dungeon}' (the request-board beat)");
            }

            // The barkeep accept changes nothing (its dungeon was already
            // travelable via the story gate; the posted lock never applied).
            world = QuestOps.AcceptQuest(world, barkeep.Id);
            Checks.True(QuestOps.IsTravelable(world, firstStory.Dungeon),
                $"{ctx}: quest 1's dungeon stays travelable after the barkeep accept");
            Checks.Equal(TravelableSet(world).Count, 3,
                $"{ctx}: all 3 dungeons travelable after the 2 inline accepts (the barkeep adds no row)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Section 3 — the story turn-in beat: fire quest 1's declared flags
    /// (SetFlag — the D4 union) → EvaluateQuests promotes quest 1 to
    /// ready_to_turn_in → TurnIn completes it + unlocks the successor
    /// visible+active (D1 auto-offer). The successor's dungeon becomes
    /// travelable (its !Visible gate lifted); quest 1's completed dungeon
    /// stays re-enterable (§12.5 resume — the completed row stays visible);
    /// quest 3's dungeon stays locked (its successor row is still
    /// !Visible+hidden).
    /// </summary>
    private static void StoryTurnInUnlocksTheNextStoryDungeon()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "m9-turnin", null, FourQuestSeed, repo, null));
            string ctx = "turn-in";

            StoryArcFile arc = repo.ReadArc(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);
            List<Quest> storyQuests = [.. arc.Quests.Where(q => q.Kind == "story")];
            Checks.True(storyQuests.Count >= 3, $"{ctx}: the arc carries 3+ story quests (the q3-stays-locked check)");

            Quest q1 = storyQuests[0];
            Quest q2 = storyQuests[1];
            Quest q3 = storyQuests[2];

            // Fire quest 1's declared flags → evaluate → ready_to_turn_in.
            foreach (FlagDecl flag in q1.Flags)
            {
                world = QuestOps.SetFlag(world, flag.Name);
            }

            world = QuestOps.EvaluateQuests(arc, world);
            Checks.Equal("ready_to_turn_in", world.Quests.First(q => q.Id == q1.Id).Status,
                $"{ctx}: quest 1 promoted to ready_to_turn_in");

            (WorldState completed, InventoryFile _) = QuestOps.TurnIn(arc, world, inv, q1.Id);
            Checks.Equal("completed", completed.Quests.First(q => q.Id == q1.Id).Status,
                $"{ctx}: quest 1 completed");

            // The successor unlocks: visible+active → its dungeon travelable.
            QuestEntry q2Row = completed.Quests.First(q => q.Id == q2.Id);
            Checks.True(q2Row.Visible, $"{ctx}: the successor is visible (D1 auto-offer)");
            Checks.Equal("active", q2Row.Status, $"{ctx}: the successor is active (D1 auto-offer)");
            Checks.True(QuestOps.IsTravelable(completed, q2.Dungeon),
                $"{ctx}: the story turn-in unlocks quest 2's dungeon ('{q2.Dungeon}')");

            // Quest 1's completed dungeon stays re-enterable (§12.5 resume —
            // the completed row stays visible; the barkeep's posted lock
            // never applies thanks to the escape).
            Checks.True(QuestOps.IsTravelable(completed, q1.Dungeon),
                $"{ctx}: quest 1's completed dungeon stays re-enterable (§12.5)");

            // Quest 3's dungeon stays locked (its row is still !Visible+hidden).
            QuestEntry q3Row = completed.Quests.First(q => q.Id == q3.Id);
            Checks.True(!q3Row.Visible && q3Row.Status == "hidden",
                $"{ctx}: quest 3 stays !Visible+hidden (the chain advances one step at a time)");
            Checks.True(!QuestOps.IsTravelable(completed, q3.Dungeon),
                $"{ctx}: quest 3's dungeon stays locked until its own unlock");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Section 4 — the side-quest progression keeps its dungeon re-enterable:
    /// accept → travelable; fire its declared flags → EvaluateQuests promotes
    /// it ready_to_turn_in → STILL travelable (the posted lock is gone and
    /// the ready row is an unlocked reference); TurnIn → completed → STILL
    /// travelable (§12.5 resume — the completed row stays visible). A side
    /// turn-in unlocks no story successor (the request board is not the story
    /// chain — the D5 story-only filter).
    /// </summary>
    private static void SideQuestProgressionKeepsItsDungeonReenterable()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "m9-side", null, FourQuestSeed, repo, null));
            string ctx = "side-progression";

            StoryArcFile arc = repo.ReadArc(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);
            Quest side = arc.Quests.First(q => q.Kind == "side" && q.Dungeon != arc.Quests[0].Dungeon);

            world = QuestOps.AcceptQuest(world, side.Id);
            Checks.True(QuestOps.IsTravelable(world, side.Dungeon),
                $"{ctx}: the accepted side quest's dungeon is travelable");

            foreach (FlagDecl flag in side.Flags)
            {
                world = QuestOps.SetFlag(world, flag.Name);
            }

            world = QuestOps.EvaluateQuests(arc, world);
            Checks.Equal("ready_to_turn_in", world.Quests.First(q => q.Id == side.Id).Status,
                $"{ctx}: the side quest promoted to ready_to_turn_in");
            Checks.True(QuestOps.IsTravelable(world, side.Dungeon),
                $"{ctx}: a ready_to_turn_in side quest keeps its dungeon travelable (no re-lock)");

            (WorldState completed, InventoryFile _) = QuestOps.TurnIn(arc, world, inv, side.Id);
            Checks.Equal("completed", completed.Quests.First(q => q.Id == side.Id).Status,
                $"{ctx}: the side quest completed");
            Checks.True(QuestOps.IsTravelable(completed, side.Dungeon),
                $"{ctx}: a completed side quest keeps its dungeon re-enterable (§12.5 resume)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Hand-built edge-case fixture ids ----
    private const string StoryDg = "dg_crypt_90";       // visible+active story ref
    private const string SideDg = "dg_ember_91";        // posted + accepted side refs
    private const string HiddenStoryDg = "dg_frost_92"; // !Visible story ref
    private const string GateStoryDg = "dg_crypt_93";   // hidden story + accepted side (gate wins)
    private const string CompletedSideDg = "dg_frost_94"; // completed side ref
    private const string AnomalyDg = "dg_ember_95";    // !Visible + non-hidden anomaly
    private const string StandaloneDg = "dg_crypt_96"; // no quest reference
    private const string SealedDg = "dg_sealed_97";    // non-accessible

    /// <summary>
    /// Section 5 — the hand-built edge cases (the QuestOpsTests fixture
    /// pattern): a standalone dungeon (no quest reference — the
    /// create_dungeon path) stays travelable; a posted + an accepted quest
    /// on the SAME dungeon → travelable (the escape); an accepted side quest
    /// on a HIDDEN story dungeon → LOCKED (the !Visible story gate wins —
    /// §12.5 "story dungeons appear only when their quest is visible"; the
    /// option-A vs option-B divergence the owner pinned); a !Visible +
    /// non-hidden anomaly → locked (the story gate keys on visibility only);
    /// non-accessible → false; unknown id → false (a query, not a
    /// validation).
    /// </summary>
    private static void HandBuiltEdgeCases()
    {
        WorldState world = new(
            Flags: [],
            Quests:
            [
                new QuestEntry("q_story", "active", true, StoryDg),
                new QuestEntry("q_side_posted", "hidden", true, SideDg),
                new QuestEntry("q_side_accepted", "active", true, SideDg),
                new QuestEntry("q_hidden_story", "hidden", false, HiddenStoryDg),
                new QuestEntry("q_gate_story", "hidden", false, GateStoryDg),
                new QuestEntry("q_gate_side", "active", true, GateStoryDg),
                new QuestEntry("q_completed_side", "completed", true, CompletedSideDg),
                new QuestEntry("q_anomaly", "active", false, AnomalyDg),
            ],
            Dungeons:
            [
                new DungeonIndexEntry(StoryDg, "crypt", 1, 3, "accessible"),
                new DungeonIndexEntry(SideDg, "ember", 1, 1, "accessible"),
                new DungeonIndexEntry(HiddenStoryDg, "frost", 1, 9, "accessible"),
                new DungeonIndexEntry(GateStoryDg, "crypt", 1, 15, "accessible"),
                new DungeonIndexEntry(CompletedSideDg, "frost", 1, 1, "accessible"),
                new DungeonIndexEntry(AnomalyDg, "ember", 1, 3, "accessible"),
                new DungeonIndexEntry(StandaloneDg, "crypt", 1, 3, "accessible"),
                new DungeonIndexEntry(SealedDg, "crypt", 1, 3, "sealed"),
            ]);

        Checks.True(QuestOps.IsTravelable(world, StoryDg),
            "edge: a visible+active story quest's dungeon is travelable");
        Checks.True(QuestOps.IsTravelable(world, SideDg),
            "edge: a posted + an accepted quest on the same dungeon → travelable (the escape)");
        Checks.True(!QuestOps.IsTravelable(world, HiddenStoryDg),
            "edge: a !Visible story quest locks its dungeon (the story gate)");
        Checks.True(!QuestOps.IsTravelable(world, GateStoryDg),
            "edge: an accepted side quest does NOT unlock a hidden story dungeon (the gate wins — §12.5)");
        Checks.True(QuestOps.IsTravelable(world, CompletedSideDg),
            "edge: a completed side quest keeps its dungeon re-enterable (§12.5 resume)");
        Checks.True(!QuestOps.IsTravelable(world, AnomalyDg),
            "edge: a !Visible + non-hidden anomaly is locked (the gate keys on visibility)");
        Checks.True(QuestOps.IsTravelable(world, StandaloneDg),
            "edge: a standalone dungeon (no quest reference) stays travelable (no blocker)");
        Checks.True(!QuestOps.IsTravelable(world, SealedDg),
            "edge: a non-accessible index entry is not travelable");
        Checks.True(!QuestOps.IsTravelable(world, "dg_nope_99"),
            "edge: an unknown dungeon id is not travelable (a query, not a validation)");
    }

    /// <summary>
    /// Section 6 — determinism + idempotence + purity: repeated queries on
    /// one world agree (the rule is a pure function of the records); the
    /// same seed created into two roots yields identical travelable sets
    /// (Appendix A.1 rule 6); the rule mutates nothing (the STJ
    /// re-serialization comparison — the QuestOpsTests purity pattern).
    /// </summary>
    private static void DeterminismAndIdempotence()
    {
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        try
        {
            SaveRepository repoA = new(rootA);
            SaveRepository repoB = new(rootB);
            CampaignSummary a = new CampaignFactory().Create(new CampaignOptions(
                "m9-det", null, FourQuestSeed, repoA, null));
            CampaignSummary b = new CampaignFactory().Create(new CampaignOptions(
                "m9-det", null, FourQuestSeed, repoB, null));

            WorldState worldA = repoA.ReadWorld(a.Id);
            WorldState worldB = repoB.ReadWorld(b.Id);

            // Purity first: the rule leaves its inputs untouched.
            string worldBefore = JsonSerializer.Serialize(worldA);
            List<string> probe = [.. worldA.Dungeons.Select(d => d.Id)];
            foreach (string id in probe)
            {
                _ = QuestOps.IsTravelable(worldA, id);
                _ = QuestOps.IsTravelable(worldA, id); // idempotent — same answer twice
            }

            Checks.True(worldBefore == JsonSerializer.Serialize(worldA),
                "determinism: IsTravelable leaves the world untouched (the STJ pattern)");

            // Idempotence across the full index.
            List<string> setA = TravelableSet(worldA);
            Checks.True(setA.SequenceEqual(TravelableSet(worldA)),
                "determinism: the travelable set is stable across repeated queries");

            // Cross-root determinism (same seed → identical worlds → identical sets).
            Checks.True(
                JsonSerializer.Serialize(worldA) == JsonSerializer.Serialize(worldB),
                "determinism: the same seed produces identical world.json records");
            List<string> setB = TravelableSet(worldB);
            Checks.True(setA.SequenceEqual(setB),
                "determinism: the same seed produces identical travelable sets");
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
        }
    }

    // ---- Fixture plumbing (the suite-local idioms) ----

    /// <summary>
    /// The travelable set of <paramref name="world"/> — every index entry
    /// (index order) that <see cref="QuestOps.IsTravelable"/> admits (the
    /// LabyrinthScene list's shape, headless).
    /// </summary>
    private static List<string> TravelableSet(WorldState world) =>
        [.. world.Dungeons
            .Where(entry => QuestOps.IsTravelable(world, entry.Id))
            .Select(entry => entry.Id)];

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-m9-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
