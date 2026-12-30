using System.Text.Json;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite encoding the §20 M4 acceptance gate's HEADLESS half (T4.3 — the
// sign-off evidence for "Quests & flags: add_quest + inline dungeon creation,
// flag binding, give/take/complete, reward + next-quest loop, journal
// visibility | Worked example (§11.3) playable end-to-end" + §18 Core
// testing): every check drives Core DIRECTLY — no CLI, no window, no model —
// on Guid-named temp roots under Path.GetTempPath()/opencode (created and
// cleaned per section) — the real data dir is NEVER touched.
//
// The four sections (the card's Do list, one private method per section):
//   1. WorkedExampleEndToEnd — §11.3 verbatim over a hand-built fixture: a
//      2-floor crypt dungeon (DungeonGenerator, fixed seed) + "The Amber
//      Rubies" (title, §11.3's description, flags rubies_recovered/chest +
//      slain_crypt_warden/monster, gold+items reward) bound via
//      QuestDungeons.BindExisting and added via QuestOps.AddQuest (story
//      birth — the Ruler's offer, D1) + a second story quest standing in the
//      fixture (§11.3 step 4's add_quest(next) — D1 unlock, see the fixture
//      note below). The dive pairs DungeonRunner (state Spawn) with
//      WalkTour.FindPath per floor and the WalkCommand stairs/door handling
//      pattern: the chest step fires rubies_recovered (ChestOpened before
//      FlagSet); the Q step emits MonsterMarker and SimulateVictory fires
//      slain_crypt_warden (FlagSet before SimulatedVictory); the D12 union
//      merge lands both flags in world.json; reload → EvaluateQuests →
//      ready_to_turn_in; TurnIn → completed + reward + the next story quest
//      visible+active; IsTravelable(quest 2's dungeon) is false before the
//      unlock and true after (D8).
//   2. StubArcLifecycle — CampaignFactory at a fixed seed: story quest 1
//      active+visible, story quests 2..N hidden+invisible, the 3 D9 posted
//      side quests visible+hidden; fire quest 1's seeded flags through the
//      runner (all four §11.2 purpose rules: chest / monster / door /
//      teleport — whichever the seed declares); D12 union merge; Evaluate →
//      ready; TurnIn → quest 2 unlocked + reward; posted side quest accept →
//      active; persistence round-trips (WriteWorld/WriteArc → ReadWorld/
//      ReadArc; statuses / visibility / side quests survive; no .tmp).
//   3. ExecutorSeam — through ActionExecutor.Execute with a QuestActionContext:
//      add_quest inline (carve+bind+index; D6 scheme) and existing-bind;
//      create_dungeon standalone (unbound); complete_quest happy (active +
//      all flags fired — the T1.3/T2.3 reading); complete_quest precondition
//      reject (missing flags); M3-shipped display_dialog / set_flag / give /
//      take still execute beside the quest actions; a rejected quest action
//      leaves its neighbours sound (m3.md D1 mixed-array rule); inputs pure.
//   4. DeterminismAndPurity — the same fixed seed writes byte-identical
//      campaign files (incl. the seeded side quests + their inline dungeons);
//      the M4 domain ops (QuestDungeons bind/create, QuestOps add/evaluate/
//      accept/turnIn/setFlag) are pure (inputs survive byte-identical) and
//      deterministic (same inputs → equal outputs).
//
// Fixture notes (recorded judgment calls):
//   - §11.3 step 4's "add_quest(next)" is modeled per D1: the successor story
//     quest must exist in story/arc.json (arc order AFTER the worked-example
//     quest) with a world echo hidden+invisible before the turn-in — TurnIn
//     only UNLOCKS it (visible+active) and requires the world row to exist.
//     QuestOps.AddQuest births a story quest visible+active (D1), so the
//     second story quest is hand-appended to the fixture arc/world with the
//     StubArcGenerator 2..N birth state (hidden+invisible), after the
//     worked-example quest is added via AddQuest.
//   - The worked-example reward item is "amber_ruby" ×1 (the §15.2
//     worked-example item present in the live ItemCatalog; "ring_of_vigor"
//     in the §13.2 sketch is not in ItemCatalog and AddQuest validates
//     membership — D7). Gold is the §13.2 example's 800.
//   - The crypt fixture declares only chest + monster flag purposes (§11.3
//     verbatim); the dive helper still implements the stairs / TryUnlockDoor
//     / teleport-warp handling of WalkCommand so the Section-2 stub flag
//     set (ANY of the four purposes) fires cleanly.
//   - The suite does NOT call ActionValidator (the executor accepts already-
//     validated or hand-built action arrays); the T4.2-flagged
//     ValidateCompleteQuest active-vs-ready_to_turn_in tension is therefore
//     out of this suite's surface and is recorded in the card report, not
//     fixed here.
//
// Fixed seeds only — no wall clock, no System.Random. THIS GREEN RUN IS THE
// M4 HEADLESS SIGN-OFF EVIDENCE (suite count 45 → 46; the plan's §2.3
// "41 → 42" is the pre-rebase numbering).

/// <summary>
/// Suite encoding the §20 M4 acceptance gate's headless half (T4.3 — the
/// sign-off evidence): the §11.3 worked example end-to-end (bind → dive →
/// D12 merge → reload → evaluate → turn-in → unlock → travelable), the
/// seeded stub-arc lifecycle, the M3/M4 executor seam, and the determinism +
/// purity contracts — all driven headlessly through Core directly.
/// </summary>
public static class M4AcceptanceTests
{
    // ═══ Fixture constants (the ONE block — the M2/M3 acceptance suite idiom) ═══

    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise.</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixed campaign seed (mirrors the M2/M3 acceptance suites — 12345 = 0x3039).</summary>
    private const long FixtureSeed = 12345;

    /// <summary>The fixed seed of the §11.3 worked-example crypt dungeon.</summary>
    private const long WorkedExampleSeed = 4242;

    /// <summary>The fixed seed of the Section 3 executor fixture.</summary>
    private const long ExecutorSeed = 4242;

    /// <summary>The party average level of the executor fixture (§6.3 — passes through the D6 clamp).</summary>
    private const int ExecutorPartyLevel = 3;

    /// <summary>The worked-example crypt dungeon id (§11.3).</summary>
    private const string CryptDungeonId = "dg_crypt_01";

    /// <summary>The second story quest's dungeon id (a fixture-owned ember dungeon).</summary>
    private const string NextDungeonId = "dg_ember_01";

    /// <summary>The §11.3 worked-example quest title.</summary>
    private const string WorkedExampleTitle = "The Amber Rubies";

    /// <summary>The §11.3 / §13.2 worked-example quest description.</summary>
    private const string WorkedExampleDescription =
        "Recover three amber rubies from the chest in the Forgotten Crypts.";

    /// <summary>The worked-example reward gold (§13.2's 800).</summary>
    private const int WorkedExampleGold = 800;

    /// <summary>The worked-example chest flag name (§11.3).</summary>
    private const string ChestFlag = "rubies_recovered";

    /// <summary>The worked-example monster flag name (§11.3).</summary>
    private const string MonsterFlag = "slain_crypt_warden";

    /// <summary>The dive re-path / alignment budget (the WalkCommand caps are 8 and 16; one shared defensive cap here).</summary>
    private const int MaxDiveOps = 64;

    public static void Run()
    {
        WorkedExampleEndToEnd();    // 1 — §11.3 verbatim (headless gate half)
        StubArcLifecycle();         // 2 — seeded campaign lifecycle through the runner
        ExecutorSeam();             // 3 — ActionExecutor.Execute quest seam
        DeterminismAndPurity();     // 4 — same seed identical files; pure ops
    }

    // ═══ 1 — §11.3 verbatim: bind → dive → merge → reload → evaluate →
    // turn-in → unlock → travelable ═══

    /// <summary>
    /// The §11.3 worked example end-to-end over a hand-built fixture:
    /// DungeonGenerator carves the 2-floor crypt (fixed seed); QuestBinder
    /// binds "The Amber Rubies" (rubies_recovered/chest +
    /// slain_crypt_warden/monster, 800 gold + amber_ruby ×1) via
    /// QuestDungeons.BindExisting; QuestOps.AddQuest appends the story quest
    /// (birth visible+active — the Ruler's offer, D1). A second story quest
    /// stands in the fixture hidden+invisible (arc order after quest 1 —
    /// §11.3 step 4's add_quest(next) per D1). The dive spawns a
    /// DungeonRunner (state Spawn) and walks each placement with
    /// WalkTour.FindPath per floor + the WalkCommand stairs/door pattern:
    /// the chest step fires rubies_recovered; the Q step + SimulateVictory
    /// fires slain_crypt_warden; the D12 union merge lands both in
    /// world.json; reload → EvaluateQuests → ready_to_turn_in; TurnIn →
    /// completed + reward + next story quest visible+active; IsTravelable
    /// (quest 2's dungeon) false before the unlock and true after (D8).
    /// </summary>
    private static void WorkedExampleEndToEnd()
    {
        string root = NewTempRoot();
        try
        {
            const string campaignId = "campaign_m4acceptance";
            SaveRepository repo = new(root);
            repo.EnsureCampaignDir(campaignId);

            // ---- The fixture dungeon: a fixed-seed 2-floor crypt ----
            DungeonFile carved = DungeonGenerator.Generate(new DungeonRequest(
                Id: CryptDungeonId, ThemeId: "crypt", Floors: 2, Level: 1, Seed: WorkedExampleSeed));
            Checks.Equal(CryptDungeonId, carved.Id, "worked example: the carved crypt carries its id");
            Checks.Equal("crypt", carved.ThemeId, "worked example: the carved crypt's theme");
            Checks.Equal(2, carved.Floors.Count, "worked example: the candidate crypt has 2 floors");
            Checks.Equal(0, carved.Flags.Count, "worked example: the generator leaves flags empty (QuestBinder appends)");

            // ---- The worked-example quest (title/description/flags/reward verbatim) ----
            Quest amber = new(
                Id: "q_the_amber_rubies",
                Title: WorkedExampleTitle,
                Description: WorkedExampleDescription,
                Kind: "story",
                Giver: QuestOps.RulerGiverId,
                Dungeon: CryptDungeonId,
                Flags:
                [
                    new FlagDecl(ChestFlag, FlagPurpose.Chest, "dead-end chest, floor 2"),
                    new FlagDecl(MonsterFlag, FlagPurpose.Monster, "special warden, floor 1"),
                ],
                Reward: new QuestReward(WorkedExampleGold, [new InventoryItem("amber_ruby", 1)]),
                BossId: null,
                Status: "hidden", // overwritten by AddQuest's D1 story birth
                Visible: false,
                Floors: 2);

            // Bind the flags onto the carved crypt (the existing-dungeon path).
            DungeonFile bound = QuestDungeons.BindExisting(carved, amber, WorkedExampleSeed, existingDungeonCount: 0);
            Checks.Equal(0, carved.Flags.Count, "worked example: BindExisting leaves the carved input untouched");
            Checks.Equal(2, bound.Flags.Count, "worked example: one placement per declared flag");
            FlagPlacement chestPlacement = bound.Flags.First(p => p.Name == ChestFlag);
            FlagPlacement monsterPlacement = bound.Flags.First(p => p.Name == MonsterFlag);
            Checks.Equal("chest", chestPlacement.Purpose, "worked example: rubies_recovered is a chest placement");
            Checks.Equal("monster", monsterPlacement.Purpose, "worked example: slain_crypt_warden is a monster placement");
            repo.WriteDungeon(campaignId, CryptDungeonId, bound);

            // The world/arc before AddQuest: the crypt index entry only.
            DungeonIndexEntry cryptEntry = new(
                bound.Id, bound.ThemeId, bound.Floors.Count, bound.Level, bound.Status);
            WorldState world = new([], [], [cryptEntry]);
            StoryArcFile arc = new("royal", []);

            // AddQuest: the story birth (visible+active — the Ruler's offer, D1).
            (arc, world) = QuestOps.AddQuest(arc, world, amber);
            Checks.Equal(1, arc.Quests.Count, "worked example: AddQuest appends the arc content");
            Checks.Equal(amber.Id, arc.Quests[0].Id, "worked example: the arc keeps the quest id");
            Checks.Equal("active", world.Quests[0].Status,
                "worked example: story birth is active (D1 — the Ruler auto-offers)");
            Checks.True(world.Quests[0].Visible, "worked example: story birth is visible (D1)");

            // ---- The second story quest (§11.3 step 4's add_quest(next)) --------
            // D1 unlock: the successor must exist in the arc AFTER quest 1 with
            // a world echo hidden+invisible (the StubArcGenerator 2..N birth
            // state; AddQuest's story birth is always visible+active).
            DungeonFile nextCarved = DungeonGenerator.Generate(new DungeonRequest(
                Id: NextDungeonId, ThemeId: "ember", Floors: 1, Level: 1, Seed: WorkedExampleSeed + 1));
            repo.WriteDungeon(campaignId, NextDungeonId, nextCarved);
            string nextQuestId = QuestOps.AssignQuestId(arc, "The Ember Vault");
            Quest nextQuest = new(
                Id: nextQuestId,
                Title: "The Ember Vault",
                Description: "Descend into the ember vault and break the warden's seal.",
                Kind: "story",
                Giver: QuestOps.RulerGiverId,
                Dungeon: NextDungeonId,
                Flags: [new FlagDecl("ember_seal_broken", FlagPurpose.Door, "the sealed vault door")],
                Reward: new QuestReward(300, []),
                BossId: null,
                Status: "hidden",
                Visible: false,
                Floors: 1);
            arc = arc with { Quests = [.. arc.Quests, nextQuest] };
            world = world with
            {
                Quests = [.. world.Quests, new QuestEntry(nextQuestId, "hidden", false, NextDungeonId)],
                Dungeons =
                [
                    .. world.Dungeons,
                    new DungeonIndexEntry(nextCarved.Id, nextCarved.ThemeId, nextCarved.Floors.Count, nextCarved.Level, nextCarved.Status),
                ],
            };

            // Persist the initial campaign files (arc/world/inventory) so the
            // reload half reads them from disk.
            InventoryFile inv = new(100, 0, []);
            repo.WriteWorld(campaignId, world);
            repo.WriteArc(campaignId, arc);
            repo.WriteInventory(campaignId, inv);

            // D8 before the flags/unlock: crypt travelable; quest 2's dungeon
            // is NOT (an invisible story quest references it).
            Checks.True(QuestOps.IsTravelable(world, CryptDungeonId),
                "worked example: the active story quest's dungeon is travelable (D8)");
            Checks.True(!QuestOps.IsTravelable(world, NextDungeonId),
                "worked example: quest 2's dungeon is NOT travelable while quest 2 is invisible (D8)");

            // ---- The dive: DungeonRunner (state Spawn) + WalkTour.FindPath ----
            DungeonRunner runner = new(bound, DungeonState.Spawn(bound));
            Checks.Equal(0, runner.FloorIndex, "dive: Spawn lands on floor 0");
            Checks.Equal(0, runner.State.StepsTaken, "dive: Spawn starts with zero steps");
            Checks.Equal(0, runner.State.Flags.Count, "dive: Spawn starts with no fired flags");

            // (a) Chest step → chest flag fires (ChestOpened then FlagSet).
            List<TileEvent> chestEvents = DiveTo(
                runner, (chestPlacement.Floor, chestPlacement.X, chestPlacement.Y),
                "worked example: chest step");
            Checks.True(runner.State.Flags.Contains(ChestFlag, StringComparer.Ordinal),
                "worked example: the chest step fires rubies_recovered");
            Checks.True(chestEvents.Any(e => e.Kind == TileEventKind.ChestOpened),
                "worked example: opening the chest emits ChestOpened");
            Checks.True(chestEvents.Any(e => e.Kind == TileEventKind.FlagSet && e.Detail == ChestFlag),
                "worked example: the chest emits FlagSet(rubies_recovered)");
            Checks.True(runner.State.OpenedChests.Contains(
                    DungeonCells.CellKey(chestPlacement.Floor, chestPlacement.X, chestPlacement.Y)),
                "worked example: the chest cell is recorded as opened");
            Checks.True(!runner.State.Flags.Contains(MonsterFlag, StringComparer.Ordinal),
                "worked example: the monster flag has not fired after the chest step");
            int chestOpenedIndex = IndexOfEvent(chestEvents, TileEventKind.ChestOpened, string.Empty);
            int chestFlagIndex = IndexOfFlagSet(chestEvents, ChestFlag);
            Checks.True(chestOpenedIndex >= 0 && chestFlagIndex > chestOpenedIndex,
                "worked example: ChestOpened precedes the chest FlagSet");

            // (b) Q step + SimulateVictory → monster flag fires.
            List<TileEvent> monsterEvents = DiveTo(
                runner, (monsterPlacement.Floor, monsterPlacement.X, monsterPlacement.Y),
                "worked example: warden trigger step");
            Checks.Equal(monsterPlacement.Floor, runner.FloorIndex,
                "worked example: the runner stands on the warden's floor");
            Checks.Equal((monsterPlacement.X, monsterPlacement.Y), runner.Position,
                "worked example: the runner stands on the warden's Q cell");
            Checks.Equal(TileCode.QuestTrigger, runner.CurrentGrid.Get(runner.Position.X, runner.Position.Y),
                "worked example: the monster placement is a QuestTrigger ('Q') tile");
            Checks.True(monsterEvents.Any(e => e.Kind == TileEventKind.MonsterMarker),
                "worked example: stepping onto Q emits MonsterMarker");
            Checks.True(!runner.State.Flags.Contains(MonsterFlag, StringComparer.Ordinal),
                "worked example: stepping onto Q alone does not fire the monster flag (battle not won yet)");
            Checks.True(runner.SimulateVictory(),
                "worked example: SimulateVictory on the uncleared Q cell returns true");
            List<TileEvent> victoryEvents = [.. runner.DrainEvents()];
            Checks.True(victoryEvents.Any(e => e.Kind == TileEventKind.FlagSet && e.Detail == MonsterFlag),
                "worked example: SimulateVictory fires FlagSet(slain_crypt_warden)");
            Checks.True(victoryEvents.Any(e => e.Kind == TileEventKind.SimulatedVictory),
                "worked example: SimulateVictory emits SimulatedVictory");
            int monsterFlagIndex = IndexOfFlagSet(victoryEvents, MonsterFlag);
            int simulatedVictoryIndex = IndexOfEvent(victoryEvents, TileEventKind.SimulatedVictory, string.Empty);
            Checks.True(monsterFlagIndex >= 0 && simulatedVictoryIndex > monsterFlagIndex,
                "worked example: FlagSet precedes SimulatedVictory (pinned order)");
            Checks.True(runner.State.Flags.Contains(MonsterFlag, StringComparer.Ordinal),
                "worked example: the monster flag is now fired");
            Checks.True(runner.State.ClearedCells.Contains(
                    DungeonCells.CellKey(monsterPlacement.Floor, monsterPlacement.X, monsterPlacement.Y)),
                "worked example: the Q cell is recorded as cleared");
            Checks.True(!runner.SimulateVictory(),
                "worked example: re-simulating a cleared cell returns false (once-only)");

            // ---- D12 union merge → world.json ----
            runner.Save(repo, campaignId);
            Checks.True(RelativeFiles(root).Contains(
                    $"campaigns/{campaignId}/dungeons/{CryptDungeonId}.state.json"),
                "dive: runner.Save lands dungeons/<id>.state.json");

            WorldState diskWorld = repo.ReadWorld(campaignId);
            List<string> mergedFlags = MergeFlags(diskWorld.Flags, runner.State.Flags);
            WorldState mergedWorld = diskWorld with { Flags = mergedFlags };
            repo.WriteWorld(campaignId, mergedWorld);
            WorldState reloaded = repo.ReadWorld(campaignId);
            Checks.True(reloaded.Flags.Contains(ChestFlag, StringComparer.Ordinal),
                "D12 merge: rubies_recovered persisted to world.json");
            Checks.True(reloaded.Flags.Contains(MonsterFlag, StringComparer.Ordinal),
                "D12 merge: slain_crypt_warden persisted to world.json");
            Checks.Equal(
                string.Join(",", mergedFlags),
                string.Join(",", MergeFlags(reloaded.Flags, runner.State.Flags)),
                "D12 merge: repeating the union is idempotent (no duplicates)");

            // The saved state resumes through DungeonRunner.Load identically.
            DungeonRunner resumed = DungeonRunner.Load(repo, campaignId, CryptDungeonId);
            Checks.Equal(
                string.Join(",", runner.State.Flags),
                string.Join(",", resumed.State.Flags),
                "D12: the saved runner state resumes with the fired flags");

            // ---- Reload → EvaluateQuests → ready_to_turn_in ----
            StoryArcFile reloadedArc = repo.ReadArc(campaignId);
            Checks.Equal("active", reloaded.Quests[0].Status,
                "reload: fired flags alone do not change status — EvaluateQuests promotes (D11)");
            WorldState evaluated = QuestOps.EvaluateQuests(reloadedArc, reloaded);
            Checks.Equal("ready_to_turn_in", evaluated.Quests[0].Status,
                "reload + EvaluateQuests: the worked-example quest is ready_to_turn_in");
            Checks.Equal("hidden", evaluated.Quests[1].Status,
                "reload + EvaluateQuests: the second story quest stays hidden");
            Checks.True(!evaluated.Quests[1].Visible,
                "reload + EvaluateQuests: the second story quest stays invisible");
            Checks.True(!QuestOps.IsTravelable(evaluated, NextDungeonId),
                "D8: quest 2's dungeon is still not travelable before the unlock");

            // ---- TurnIn → completed + reward + next story quest visible+active ----
            InventoryFile inventory = repo.ReadInventory(campaignId);
            (WorldState completed, InventoryFile rewarded) =
                QuestOps.TurnIn(reloadedArc, evaluated, inventory, amber.Id);
            Checks.Equal("completed", completed.Quests[0].Status,
                "turn-in: the worked-example quest completes");
            Checks.True(completed.Quests[0].Visible,
                "turn-in: the completed row stays visible (the journal dims it)");
            Checks.Equal(nextQuestId, completed.Quests[1].Id,
                "turn-in: the successor is the next story quest in arc order");
            Checks.Equal("active", completed.Quests[1].Status,
                "turn-in: the next story quest unlocks active (D1 auto-offer)");
            Checks.True(completed.Quests[1].Visible,
                "turn-in: the next story quest unlocks visible (D1 auto-offer)");
            Checks.Equal(inventory.Gold + WorkedExampleGold, rewarded.Gold,
                "turn-in: the reward gold lands via ApplyRewards");
            Checks.Equal(1, HeldQty(rewarded, "amber_ruby"),
                "turn-in: the reward item (amber_ruby ×1) lands");
            Checks.Equal(inventory.AmberShards, rewarded.AmberShards,
                "turn-in: shards are not a §11.1 reward field — untouched");
            Checks.True(QuestOps.IsTravelable(completed, NextDungeonId),
                "D8: IsTravelable(quest 2's dungeon) is true after the story unlock");
            Checks.True(QuestOps.IsTravelable(completed, CryptDungeonId),
                "D8: the crypt remains travelable after turn-in");
            Checks.Equal(2, QuestOps.VisibleQuests(completed).Count,
                "journal visibility: both story rows are now visible");

            // Persist the turn-in outcome and re-read it.
            repo.WriteWorld(campaignId, completed);
            repo.WriteInventory(campaignId, rewarded);
            WorldState persistedWorld = repo.ReadWorld(campaignId);
            Checks.Equal("completed", persistedWorld.Quests[0].Status,
                "persistence: the completed status survives reload");
            Checks.Equal("active", persistedWorld.Quests[1].Status,
                "persistence: the unlocked active status survives reload");
            Checks.True(persistedWorld.Quests[1].Visible,
                "persistence: the unlocked visibility survives reload");
            Checks.Equal(1, HeldQty(repo.ReadInventory(campaignId), "amber_ruby"),
                "persistence: the granted reward item survives reload");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 2 — seeded campaign lifecycle (stub arc + D9 side quests) ═══

    /// <summary>
    /// The seeded campaign lifecycle: CampaignFactory (fixed seed) writes the
    /// stub arc + the 3 D9 side quests; story quest 1 is active+visible,
    /// story quests 2..N hidden+invisible, the 3 side quests visible+hidden
    /// ("posted"). Quest 1's seeded flags fire through a spawned
    /// DungeonRunner driving the placements with WalkTour.FindPath per floor
    /// and the WalkCommand stairs/door pattern — the loop handles ANY
    /// declared purpose (chest / door / monster / teleport). The fired flags
    /// merge into world.json (D12 union); Evaluate → ready_to_turn_in; TurnIn
    /// → completed + reward + story quest 2 unlocked visible+active +
    /// IsTravelable(quest 2's dungeon) true; a posted side quest accepts to
    /// active — M9 (D-M9-1): locked while posted, its dungeon unlocks on
    /// accept; WriteWorld/WriteArc → ReadWorld/ReadArc round-trip preserves
    /// statuses / visibility / side quests; no .tmp lingers.
    /// </summary>
    private static void StubArcLifecycle()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(
                new CampaignOptions(CampaignName, Premise, FixtureSeed, repo, null));
            string campaignId = summary.Id;

            WorldState world = repo.ReadWorld(campaignId);
            StoryArcFile arc = repo.ReadArc(campaignId);
            InventoryFile inventory = repo.ReadInventory(campaignId);

            List<Quest> storyQuests = [.. arc.Quests.Where(q => q.Kind == "story")];
            List<Quest> sideQuests = [.. arc.Quests.Where(q => q.Kind == "side")];
            Checks.True(storyQuests.Count is >= 2 and <= 8,
                "lifecycle: the stub arc holds 2..8 story quests (§6.1)");
            Checks.Equal(3, sideQuests.Count, "lifecycle: the 3 D9 side quests seed into every campaign (T2.2)");
            Checks.Equal(arc.Quests.Count, world.Quests.Count,
                "lifecycle: every arc quest has a world echo (D5)");

            // Story births per D1: quest 1 active+visible; 2..N hidden+invisible.
            for (int i = 0; i < storyQuests.Count; i++)
            {
                QuestEntry row = world.Quests.First(q => q.Id == storyQuests[i].Id);
                bool isFirst = i == 0;
                Checks.Equal(isFirst ? "active" : "hidden", row.Status,
                    $"lifecycle: story quest #{i + 1} ('{storyQuests[i].Id}') birth status (D1)");
                Checks.Equal(isFirst, row.Visible,
                    $"lifecycle: story quest #{i + 1} ('{storyQuests[i].Id}') birth visibility (D1)");
            }

            // The 3 posted side quests (D9) — visible+hidden, pinned catalog ids.
            foreach (SideQuestDef def in SideQuestCatalog.All)
            {
                Quest side = sideQuests.First(q => q.Id == def.Id);
                QuestEntry row = world.Quests.First(q => q.Id == def.Id);
                Checks.Equal("side", side.Kind, $"lifecycle: side quest '{def.Id}' is side-kind");
                Checks.Equal(def.Giver, side.Giver, $"lifecycle: side quest '{def.Id}' carries its catalog giver");
                Checks.True(row.Visible, $"lifecycle: side quest '{def.Id}' is posted visible (D1)");
                Checks.Equal("hidden", row.Status, $"lifecycle: side quest '{def.Id}' is posted hidden (D1)");
            }

            // Journal base filter: visible rows only (story 1 + the 3 posted sides).
            Checks.Equal(1 + sideQuests.Count, QuestOps.VisibleQuests(world).Count,
                "lifecycle: VisibleQuests returns every visible row (story 1 + 3 posted side quests)");

            // Accept one posted side quest whose dungeon differs from quest 1's
            // (so its row is untouched by the dive) → active (D1); M9
            // (D-M9-1): its dungeon is locked while posted and the accept
            // unlocks it (the request-board beat).
            Quest sideToAccept = sideQuests.First(q => q.Dungeon != storyQuests[0].Dungeon);
            Checks.True(!QuestOps.IsTravelable(world, sideToAccept.Dungeon),
                "lifecycle: the side quest's dungeon is locked while posted (M9 — D-M9-1)");
            world = QuestOps.AcceptQuest(world, sideToAccept.Id);
            Checks.Equal("active", world.Quests.First(q => q.Id == sideToAccept.Id).Status,
                "lifecycle: accepting a posted side quest flips it active (D1)");
            Checks.True(QuestOps.IsTravelable(world, sideToAccept.Dungeon),
                "lifecycle: accepting the side quest unlocks its dungeon (M9 — D-M9-1)");

            // ---- Fire quest 1's seeded flags via the runner (any purpose set) ----
            Quest first = storyQuests[0];
            string dungeonId = first.Dungeon;
            DungeonFile dungeonFile = repo.ReadDungeon(campaignId, dungeonId);
            HashSet<string> firstFlagNames = [.. first.Flags.Select(f => f.Name)];
            Checks.True(first.Flags.Count > 0, "lifecycle: quest 1 declares flags");
            Checks.Equal(first.Flags.Count,
                dungeonFile.Flags.Count(p => firstFlagNames.Contains(p.Name)),
                "lifecycle: every quest-1 flag has a placement on its dungeon");

            DungeonRunner runner = new(dungeonFile, DungeonState.Spawn(dungeonFile));
            foreach (FlagPlacement placement in dungeonFile.Flags.Where(p => firstFlagNames.Contains(p.Name)))
            {
                string what = $"lifecycle: dive to {placement.Name} ({placement.Purpose})";
                List<TileEvent> events = DiveTo(runner, (placement.Floor, placement.X, placement.Y), what);
                if (placement.Purpose == "monster")
                {
                    Checks.True(runner.SimulateVictory(),
                        $"{what}: SimulateVictory on the monster placement's Q cell returns true");
                    runner.DrainEvents();
                }

                // Teleport / door / chest fire on the step (the dive helper
                // unlocks a locked door with TryUnlockDoor + re-issue).
                Checks.True(runner.State.Flags.Contains(placement.Name, StringComparer.Ordinal),
                    $"{what}: the '{placement.Purpose}' flag fired via the runner");
                _ = events;
            }

            foreach (FlagDecl flag in first.Flags)
            {
                Checks.True(runner.State.Flags.Contains(flag.Name, StringComparer.Ordinal),
                    $"lifecycle: quest-1 flag '{flag.Name}' ({flag.Purpose}) fired");
            }

            // ---- D12 union merge → world.json → EvaluateQuests ----
            runner.Save(repo, campaignId);
            WorldState mergedWorld = world with { Flags = MergeFlags(world.Flags, runner.State.Flags) };
            repo.WriteWorld(campaignId, mergedWorld);

            WorldState reloadedWorld = repo.ReadWorld(campaignId);
            StoryArcFile reloadedArc = repo.ReadArc(campaignId);
            WorldState evaluated = QuestOps.EvaluateQuests(reloadedArc, reloadedWorld);
            Checks.Equal("ready_to_turn_in", evaluated.Quests.First(q => q.Id == first.Id).Status,
                "lifecycle: EvaluateQuests promotes quest 1 to ready_to_turn_in");
            Quest nextStory = storyQuests[1];
            QuestEntry nextBefore = evaluated.Quests.First(q => q.Id == nextStory.Id);
            Checks.Equal("hidden", nextBefore.Status, "lifecycle: story quest 2 stays hidden before turn-in");
            Checks.True(!nextBefore.Visible, "lifecycle: story quest 2 stays invisible before turn-in");
            Checks.True(!QuestOps.IsTravelable(evaluated, nextStory.Dungeon),
                "lifecycle: quest 2's dungeon is not travelable before the unlock (D8)");

            // ---- TurnIn → completed + reward + quest 2 unlocked ----
            InventoryFile currentInv = repo.ReadInventory(campaignId);
            (WorldState completed, InventoryFile rewarded) =
                QuestOps.TurnIn(reloadedArc, evaluated, currentInv, first.Id);
            Checks.Equal("completed", completed.Quests.First(q => q.Id == first.Id).Status,
                "lifecycle: turn-in completes quest 1");
            Checks.Equal(currentInv.Gold + first.Reward.Gold, rewarded.Gold,
                "lifecycle: the quest-1 reward gold lands via ApplyRewards");
            foreach (InventoryItem item in first.Reward.Items)
            {
                Checks.Equal(item.Qty, HeldQty(rewarded, item.ItemId),
                    $"lifecycle: the quest-1 reward item '{item.ItemId}' lands");
            }

            QuestEntry nextAfter = completed.Quests.First(q => q.Id == nextStory.Id);
            Checks.Equal("active", nextAfter.Status, "lifecycle: turn-in unlocks story quest 2 active (D1)");
            Checks.True(nextAfter.Visible, "lifecycle: turn-in unlocks story quest 2 visible (D1)");
            Checks.True(QuestOps.IsTravelable(completed, nextStory.Dungeon),
                "lifecycle: IsTravelable(quest 2's dungeon) is true after turn-in (D8)");
            Checks.Equal("active", completed.Quests.First(q => q.Id == sideToAccept.Id).Status,
                "lifecycle: the accepted side quest stays active across the turn-in");

            // ---- Persistence round-trip (statuses / visibility / side quests) ----
            repo.WriteWorld(campaignId, completed);
            repo.WriteInventory(campaignId, rewarded);
            repo.WriteArc(campaignId, reloadedArc);
            CheckSameJson(completed, repo.ReadWorld(campaignId),
                "lifecycle: world.json round-trips equal (statuses, visibility, side quests)");
            CheckSameJson(reloadedArc, repo.ReadArc(campaignId),
                "lifecycle: story/arc.json round-trips equal (side quests included)");
            WorldState persisted = repo.ReadWorld(campaignId);
            Checks.Equal("completed", persisted.Quests.First(q => q.Id == first.Id).Status,
                "lifecycle: completed status survives reload");
            Checks.Equal("active", persisted.Quests.First(q => q.Id == nextStory.Id).Status,
                "lifecycle: unlocked quest-2 status survives reload");
            Checks.True(persisted.Quests.First(q => q.Id == nextStory.Id).Visible,
                "lifecycle: unlocked quest-2 visibility survives reload");
            Checks.Equal(sideQuests.Count, persisted.Quests.Count(q => q.Visible
                && reloadedArc.Quests.First(a => a.Id == q.Id).Kind == "side"),
                "lifecycle: all 3 side quests survive reload (visible rows)");
            Checks.True(!RelativeFiles(root).Any(f => f.EndsWith(".tmp", StringComparison.Ordinal)),
                "lifecycle: no .tmp file lingers under the root (atomic writes)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 3 — executor seam (ActionExecutor.Execute with a QuestActionContext) ═══

    /// <summary>
    /// The M4 executor seam over hand-built records: one mixed array executed
    /// through <see cref="ActionExecutor.Execute"/> with a
    /// <see cref="QuestActionContext"/> — M3-shipped display_dialog /
    /// set_flag / give_item / take_item + add_quest (existing-bind), add_quest
    /// (inline "new" — carve+bind+index, D6 scheme), create_dungeon
    /// (standalone, unbound), complete_quest (happy — active + all flags
    /// fired) and a rejected complete_quest (unknown id) beside a sound
    /// display_dialog (m3.md D1 mixed-array rule). A second fixture proves
    /// the complete_quest precondition reject (missing flags) leaves the
    /// neighbours sound and the state untouched. All inputs survive.
    /// </summary>
    private static void ExecutorSeam()
    {
        const string targetDungeonId = "dg_crypt_01";
        const string storyId = "q_probe_story";
        const string errandTitle = "The Executor's Errand";
        const string vaultTitle = "The Cold Vault";
        const string unboundFrostId = "dg_frost_01";
        const string carvedCryptId = "dg_crypt_02";
        const string missingQuestId = "q_missing_quest";

        DungeonFile targetFile = DungeonGenerator.Generate(new DungeonRequest(
            Id: targetDungeonId, ThemeId: "crypt", Floors: 2, Level: ExecutorPartyLevel, Seed: ExecutorSeed));
        Quest story = new(
            Id: storyId,
            Title: "The Probe Story",
            Description: "Clear the probe crypt and return to the Ruler.",
            Kind: "story",
            Giver: QuestOps.RulerGiverId,
            Dungeon: targetDungeonId,
            Flags:
            [
                new FlagDecl("probe_door_open", FlagPurpose.Door, "the probe door"),
                new FlagDecl("probe_warp_seen", FlagPurpose.Teleport, "the probe warp"),
            ],
            Reward: new QuestReward(250, [new InventoryItem("amber_ruby", 1)]),
            BossId: null,
            Status: "active",
            Visible: true,
            Floors: 2);
        StoryArcFile arc = new("royal", [story]);
        WorldState world = new(
            Flags: ["probe_door_open", "probe_warp_seen"],
            Quests: [new QuestEntry(storyId, "active", true, targetDungeonId)],
            Dungeons:
            [
                new DungeonIndexEntry(
                    targetFile.Id, targetFile.ThemeId, targetFile.Floors.Count, targetFile.Level, targetFile.Status),
            ]);
        InventoryFile inventory = new(100, 0, []);

        string errandId = QuestOps.AssignQuestId(arc, errandTitle);
        string vaultId = QuestOps.AssignQuestId(
            arc with { Quests = [.. arc.Quests, story with { Id = errandId, Title = errandTitle }] },
            vaultTitle);

        List<DisplayDialogAction> delivered = [];
        GameAction[] actions =
        [
            new DisplayDialogAction("The crypt wing opens at your word."),
            new SetFlagAction("executor_lore_note", new FlagValue(true, null)),
            new GiveItemAction("gold", 15),
            new TakeItemAction("gold", 5),
            new AddQuestAction(new QuestSpec(
                errandTitle,
                "Bind a new errand onto the existing crypt.",
                targetDungeonId,
                null,
                [new QuestFlagSpec("errand_chest_flag", FlagPurpose.Chest, "the errand's dead-end chest")],
                new QuestReward(90, [new InventoryItem("potion_minor_heal", 1)]),
                null)),
            new AddQuestAction(new QuestSpec(
                vaultTitle,
                "Carve a fresh crypt for the vault errand.",
                "new",
                new NewDungeonSpec("crypt", 2),
                [new QuestFlagSpec("vault_monster_flag", FlagPurpose.Monster, "the vault's warden")],
                new QuestReward(120, []),
                null)),
            new CreateDungeonAction("frost", 1, "The Cold Wing"),
            new CompleteQuestAction(storyId),
            new CompleteQuestAction(missingQuestId),
            new DisplayDialogAction("The Ruler's seal is set on the crypt."),
        ];

        // Purity snapshots (the executor + handler are pure transforms — D10).
        string arcBefore = Json(arc);
        string worldBefore = Json(world);
        string inventoryBefore = Json(inventory);
        string targetBefore = Json(targetFile);

        QuestActionContext context = new(
            ExecutorSeed, ExecutorPartyLevel, arc, world, inventory, [targetFile]);
        ExecutionOutcome outcome = ActionExecutor.Execute(
            actions, world, inventory, delivered.Add, context);

        // ---- Applied / rejected partition (every action lands in exactly one) ----
        Checks.Equal(actions.Length, outcome.Applied.Count + outcome.Rejected.Count,
            "executor: every action lands in exactly one list");
        Checks.Equal(9, outcome.Applied.Count,
            "executor: the sound actions apply (dialog/set_flag/give/take/2×add_quest/create_dungeon/complete_quest/dialog)");
        Checks.Equal(1, outcome.Rejected.Count,
            "executor: the unknown complete_quest is the only rejection");

        // Dialog lines delivered in array order via the callback.
        Checks.Equal(2, delivered.Count, "executor: both display_dialog lines fired");
        Checks.Equal("The crypt wing opens at your word.", delivered[0].Text,
            "executor: the first dialog line is delivered first");
        Checks.Equal("The Ruler's seal is set on the crypt.", delivered[1].Text,
            "executor: the dialog beside the rejected action still fired (D1)");

        // ---- M3-shipped handlers beside the quest actions ----
        Checks.True(outcome.World.Flags.Contains("probe_door_open", StringComparer.Ordinal),
            "executor: the pre-fired probe flag survives");
        Checks.True(outcome.World.Flags.Contains("executor_lore_note", StringComparer.Ordinal),
            "executor: set_flag appended the lore flag");
        Checks.Equal(3, outcome.World.Flags.Count, "executor: exactly one flag appended");
        Checks.Equal(100 + 15 - 5 + 250, outcome.Inventory.Gold,
            "executor: give +15, take -5, and the complete_quest reward +250 compose (360)");
        Checks.Equal(1, HeldQty(outcome.Inventory, "amber_ruby"),
            "executor: the complete_quest reward item lands");
        Checks.Equal(0, outcome.Inventory.AmberShards,
            "executor: shards are untouched (not a reward field)");

        // ---- add_quest (existing bind + inline carve) ----
        Checks.NotNull(outcome.Arc, "executor: the arc evolved through add_quest");
        if (outcome.Arc is not null)
        {
            Checks.Equal(3, outcome.Arc.Quests.Count, "executor: two quests appended to the arc");
            Quest errand = outcome.Arc.Quests[1];
            Quest vault = outcome.Arc.Quests[2];
            Checks.Equal(errandId, errand.Id, "executor: the existing-bind add_quest gets the D3 engine id");
            Checks.Equal("side", errand.Kind, "executor: add_quest builds the pinned side kind");
            Checks.Equal("hidden", errand.Status, "executor: side birth is hidden (D1 posted)");
            Checks.True(errand.Visible, "executor: side birth is visible (D1 posted)");
            Checks.Equal(targetDungeonId, errand.Dungeon, "executor: existing-bind targets the known dungeon");
            Checks.Equal(vaultId, vault.Id, "executor: the inline add_quest gets the D3 engine id");
            Checks.Equal(carvedCryptId, vault.Dungeon, "executor: inline add_quest resolves dg_crypt_02 (D6)");
            Checks.Equal(2, vault.Floors, "executor: inline floors follow new_dungeon");
        }

        // ---- create_dungeon standalone + index entries ----
        Checks.Equal(3, outcome.World.Dungeons.Count,
            "executor: the inline carve + the standalone carve each append one index entry");
        if (outcome.World.Dungeons.Count == 3)
        {
            DungeonIndexEntry carved = outcome.World.Dungeons[1];
            DungeonIndexEntry standalone = outcome.World.Dungeons[2];
            Checks.Equal(carvedCryptId, carved.Id, "executor: inline dungeon id is the D6 max+1 (dg_crypt_02)");
            Checks.Equal("crypt", carved.ThemeId, "executor: inline dungeon theme");
            Checks.Equal(2, carved.Floors, "executor: inline dungeon floors");
            Checks.Equal(ExecutorPartyLevel, carved.Level, "executor: inline dungeon level = party average (§6.3)");
            Checks.Equal("accessible", carved.Status, "executor: inline dungeon status is accessible");
            Checks.Equal(unboundFrostId, standalone.Id, "executor: create_dungeon standing alone gets dg_frost_01");
            Checks.Equal("frost", standalone.ThemeId, "executor: standalone theme");
            Checks.Equal(1, standalone.Floors, "executor: standalone floors");
            Checks.Equal(ExecutorPartyLevel, standalone.Level, "executor: standalone level = party average");
            Checks.Equal("accessible", standalone.Status, "executor: standalone status is accessible");
        }

        // ---- DungeonWrites: existing-bound, inline-bound, standalone-unbound ----
        Checks.NotNull(outcome.DungeonWrites, "executor: DungeonWrites carries the files to persist");
        IReadOnlyList<(string Path, DungeonFile File)> writes = outcome.DungeonWrites ?? [];
        Checks.Equal(3, writes.Count, "executor: three dungeon files to write");
        if (writes.Count == 3)
        {
            Checks.Equal($"dungeons/{targetDungeonId}.json", writes[0].Path,
                "executor: the existing-bind write path");
            Checks.Equal(1, writes[0].File.Flags.Count,
                "executor: the existing-bind file carries the errand's placement");
            Checks.Equal("errand_chest_flag", writes[0].File.Flags[0].Name,
                "executor: the existing-bind placement is the errand's flag");
            Checks.Equal($"dungeons/{carvedCryptId}.json", writes[1].Path,
                "executor: the inline carve write path");
            Checks.Equal(1, writes[1].File.Flags.Count,
                "executor: the inline file carries the vault's placement");
            Checks.Equal("vault_monster_flag", writes[1].File.Flags[0].Name,
                "executor: the inline placement is the vault's flag");
            Checks.Equal($"dungeons/{unboundFrostId}.json", writes[2].Path,
                "executor: the standalone carve write path");
            Checks.Equal(0, writes[2].File.Flags.Count,
                "executor: the standalone create_dungeon file is UNBOUND (no flags)");
        }

        // ---- complete_quest happy + the pinned detail lines ----
        Checks.Equal("completed", outcome.World.Quests.First(q => q.Id == storyId).Status,
            "executor: complete_quest completes the active quest with all flags fired");
        Checks.Equal("hidden", outcome.World.Quests.First(q => q.Id == errandId).Status,
            "executor: the errand side quest keeps its posted hidden state");
        Checks.Equal("hidden", outcome.World.Quests.First(q => q.Id == vaultId).Status,
            "executor: the vault side quest keeps its posted hidden state");
        Checks.Equal("dialog delivered", outcome.Applied[0].Detail, "executor: dialog detail");
        Checks.Equal("flag 'executor_lore_note' set", outcome.Applied[1].Detail, "executor: set_flag detail");
        Checks.Equal("gold +15", outcome.Applied[2].Detail, "executor: give_item detail");
        Checks.Equal("gold -5", outcome.Applied[3].Detail, "executor: take_item detail");
        Checks.Equal($"Quest '{errandTitle}' added ({errandId}) — dungeon '{targetDungeonId}' flags bound onto.",
            outcome.Applied[4].Detail, "executor: add_quest existing-bind detail");
        Checks.Equal($"Quest '{vaultTitle}' added ({vaultId}) — dungeon '{carvedCryptId}' carved and bound.",
            outcome.Applied[5].Detail, "executor: add_quest inline detail");
        Checks.Equal($"Dungeon '{unboundFrostId}' carved — 1 floors at level {ExecutorPartyLevel}.",
            outcome.Applied[6].Detail, "executor: create_dungeon detail");
        Checks.Equal($"Quest '{storyId}' completed — reward granted.",
            outcome.Applied[7].Detail, "executor: complete_quest detail");
        Checks.Equal("dialog delivered", outcome.Applied[8].Detail,
            "executor: the dialog after the rejected action applied");

        // The rejected complete_quest carries its named handler failure.
        RejectedAction rejected = outcome.Rejected[0];
        Checks.True(ReferenceEquals(rejected.Action, actions[8]),
            "executor: the rejected action is the unknown complete_quest");
        Checks.True(rejected.Reason.StartsWith("KeyNotFoundException:", StringComparison.Ordinal),
            $"executor: the rejection is the handler's named KeyNotFoundException (got '{rejected.Reason}')");
        Checks.True(rejected.Reason.Contains(missingQuestId, StringComparison.Ordinal),
            "executor: the rejection names the unknown quest id");

        // ---- Purity: every input survives the mixed execution ----
        Checks.Equal(arcBefore, Json(arc), "executor purity: the arc is untouched");
        Checks.Equal(worldBefore, Json(world), "executor purity: the world is untouched");
        Checks.Equal(inventoryBefore, Json(inventory), "executor purity: the inventory is untouched");
        Checks.Equal(targetBefore, Json(targetFile), "executor purity: the target dungeon file is untouched");

        // ---- complete_quest precondition reject (missing flags), neighbours sound ----
        WorldState unfiredWorld = new(
            Flags: [],
            Quests: [new QuestEntry(storyId, "active", true, targetDungeonId)],
            Dungeons: [new DungeonIndexEntry(
                targetFile.Id, targetFile.ThemeId, targetFile.Floors.Count, targetFile.Level, targetFile.Status)]);
        InventoryFile freshInventory = new(100, 0, []);
        List<DisplayDialogAction> rejectDelivered = [];
        GameAction[] preconditionActions =
        [
            new DisplayDialogAction("Before the sealed door."),
            new CompleteQuestAction(storyId),
            new DisplayDialogAction("The Ruler waits for the work to be done."),
        ];
        QuestActionContext preconditionCtx = new(
            ExecutorSeed, ExecutorPartyLevel, arc, unfiredWorld, freshInventory, [targetFile]);
        string rejectArcBefore = Json(arc);
        string rejectWorldBefore = Json(unfiredWorld);
        string rejectInvBefore = Json(freshInventory);
        ExecutionOutcome rejectedOutcome = ActionExecutor.Execute(
            preconditionActions, unfiredWorld, freshInventory, rejectDelivered.Add, preconditionCtx);
        Checks.Equal(2, rejectedOutcome.Applied.Count,
            "executor reject: both display_dialog neighbours still apply (D1 mixed-array rule)");
        Checks.Equal(1, rejectedOutcome.Rejected.Count,
            "executor reject: the unready complete_quest is rejected");
        Checks.Equal(2, rejectDelivered.Count, "executor reject: both dialog lines were delivered");
        Checks.Equal("Before the sealed door.", rejectDelivered[0].Text, "executor reject: first line");
        Checks.Equal("The Ruler waits for the work to be done.", rejectDelivered[1].Text,
            "executor reject: the neighbour line after the rejected action");
        string preconditionReason = rejectedOutcome.Rejected[0].Reason;
        Checks.True(preconditionReason.StartsWith("InvalidOperationException:", StringComparison.Ordinal),
            $"executor reject: the precondition rejection is the handler's InvalidOperationException (got '{preconditionReason}')");
        Checks.True(preconditionReason.Contains("probe_door_open", StringComparison.Ordinal)
            && preconditionReason.Contains("probe_warp_seen", StringComparison.Ordinal),
            "executor reject: the reason names the unset flags");
        Checks.Equal("active", rejectedOutcome.World.Quests.First(q => q.Id == storyId).Status,
            "executor reject: the quest stays active");
        Checks.Equal(100, rejectedOutcome.Inventory.Gold,
            "executor reject: the reward is not granted on a rejected complete_quest");
        Checks.True(rejectedOutcome.Arc is null, "executor reject: the arc is unchanged (null)");
        Checks.Equal(rejectArcBefore, Json(arc), "executor reject purity: the arc is untouched");
        Checks.Equal(rejectWorldBefore, Json(unfiredWorld), "executor reject purity: the world is untouched");
        Checks.Equal(rejectInvBefore, Json(freshInventory), "executor reject purity: the inventory is untouched");
    }

    // ═══ 4 — determinism + purity ═══

    private static void DeterminismAndPurity()
    {
        SameSeedCampaignFilesAreByteIdentical();
        DomainOpsArePureAndDeterministic();
    }

    /// <summary>
    /// The same fixed seed in TWO temp roots writes byte-identical campaign
    /// files — every file under the root, including the seeded side-quest
    /// dungeons (D9/D6) and story/arc.json / world.json (side quests
    /// included). No wall clock, no System.Random.
    /// </summary>
    private static void SameSeedCampaignFilesAreByteIdentical()
    {
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        try
        {
            CampaignSummary a = new CampaignFactory().Create(
                new CampaignOptions(CampaignName, Premise, FixtureSeed, new SaveRepository(rootA), null));
            CampaignSummary b = new CampaignFactory().Create(
                new CampaignOptions(CampaignName, Premise, FixtureSeed, new SaveRepository(rootB), null));
            Checks.Equal(a.Id, b.Id, "determinism: the same seed produces the same campaign id");
            string[] filesA = RelativeFiles(rootA);
            string[] filesB = RelativeFiles(rootB);
            Checks.True(filesA.SequenceEqual(filesB),
                "determinism: the two roots hold the same file set (incl. side-quest dungeons)");
            Checks.True(filesA.Any(f => f.EndsWith("story/arc.json", StringComparison.Ordinal)),
                "determinism: the campaign writes story/arc.json");
            foreach (string relative in filesA)
            {
                string textA = File.ReadAllText(Path.Combine(rootA, relative));
                string textB = File.ReadAllText(Path.Combine(rootB, relative));
                Checks.True(textA == textB,
                    $"determinism: '{relative}' is byte-identical across same-seed campaigns");
            }
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
        }
    }

    /// <summary>
    /// Purity + same-input determinism across the M4 domain ops: with
    /// hand-built fixture records and JSON snapshots, BindExisting /
    /// CreateForQuest / CreateStandalone, AddQuest, EvaluateQuests,
    /// AcceptQuest, SetFlag and TurnIn each return NEW records and leave
    /// every input byte-identical; re-running the deterministic transforms
    /// over equal inputs yields equal outputs.
    /// </summary>
    private static void DomainOpsArePureAndDeterministic()
    {
        DungeonFile carved = DungeonGenerator.Generate(new DungeonRequest(
            Id: CryptDungeonId, ThemeId: "crypt", Floors: 1, Level: 2, Seed: FixtureSeed));

        Quest storyOne = new(
            Id: "q_story_one",
            Title: WorkedExampleTitle,
            Description: WorkedExampleDescription,
            Kind: "story",
            Giver: QuestOps.RulerGiverId,
            Dungeon: CryptDungeonId,
            Flags:
            [
                new FlagDecl(ChestFlag, FlagPurpose.Chest, "the dead-end chest"),
                new FlagDecl(MonsterFlag, FlagPurpose.Monster, "the warden trigger"),
            ],
            Reward: new QuestReward(WorkedExampleGold, [new InventoryItem("amber_ruby", 1)]),
            BossId: null,
            Status: "active",
            Visible: true,
            Floors: 1);

        Quest storyTwo = new(
            Id: "q_story_two",
            Title: "The Next Vigil",
            Description: "Guard the vault after the crypt falls.",
            Kind: "story",
            Giver: QuestOps.RulerGiverId,
            Dungeon: NextDungeonId,
            Flags: [new FlagDecl("vault_door_open", FlagPurpose.Door, "the vault door")],
            Reward: new QuestReward(300, []),
            BossId: null,
            Status: "hidden",
            Visible: false,
            Floors: 1);

        StoryArcFile emptyArc = new("royal", []);
        WorldState baseWorld = new(
            [], [],
            [new DungeonIndexEntry(carved.Id, carved.ThemeId, carved.Floors.Count, carved.Level, carved.Status)]);
        InventoryFile baseInv = new(100, 5, [new InventoryItem("potion_minor_heal", 2)]);

        // ---- QuestDungeons.BindExisting: pure + deterministic ----
        string carvedBefore = Json(carved);
        string storyBefore = Json(storyOne);
        DungeonFile bound = QuestDungeons.BindExisting(carved, storyOne, FixtureSeed, 0);
        DungeonFile boundAgain = QuestDungeons.BindExisting(carved, storyOne, FixtureSeed, 0);
        Checks.Equal(carvedBefore, Json(carved), "purity: BindExisting leaves the input dungeon untouched");
        Checks.Equal(storyBefore, Json(storyOne), "purity: BindExisting leaves the input quest untouched");
        Checks.Equal(Json(bound), Json(boundAgain), "determinism: BindExisting equal inputs → equal file");
        Checks.Equal(2, bound.Flags.Count, "BindExisting: one placement per declared flag");

        // ---- QuestDungeons.CreateForQuest / CreateStandalone: pure + deterministic ----
        Quest inlineProbe = storyTwo with { Dungeon = "crypt", Floors = 2, Title = "The Inline Probe" };
        string inlineBefore = Json(inlineProbe);
        string baseWorldBefore = Json(baseWorld);
        QuestDungeonResult inlineA = QuestDungeons.CreateForQuest(inlineProbe, 3, FixtureSeed, baseWorld, emptyArc);
        QuestDungeonResult inlineB = QuestDungeons.CreateForQuest(inlineProbe, 3, FixtureSeed, baseWorld, emptyArc);
        Checks.Equal(inlineBefore, Json(inlineProbe), "purity: CreateForQuest leaves the quest untouched");
        Checks.Equal(baseWorldBefore, Json(baseWorld), "purity: CreateForQuest leaves the world untouched");
        Checks.Equal(inlineA.DungeonId, inlineB.DungeonId, "determinism: CreateForQuest id stable");
        Checks.Equal(Json(inlineA.Bound), Json(inlineB.Bound), "determinism: CreateForQuest file bytes stable");
        Checks.Equal(inlineA.NewIndexEntry, inlineB.NewIndexEntry, "determinism: CreateForQuest index entry stable");

        QuestDungeonResult standaloneA = QuestDungeons.CreateStandalone(
            "frost", 1, "The Cold Wing", 3, FixtureSeed, baseWorld, emptyArc);
        QuestDungeonResult standaloneB = QuestDungeons.CreateStandalone(
            "frost", 1, "The Cold Wing", 3, FixtureSeed, baseWorld, emptyArc);
        Checks.Equal(baseWorldBefore, Json(baseWorld), "purity: CreateStandalone leaves the world untouched");
        Checks.Equal(standaloneA.DungeonId, standaloneB.DungeonId, "determinism: CreateStandalone id stable");
        Checks.Equal(Json(standaloneA.Bound), Json(standaloneB.Bound), "determinism: CreateStandalone file bytes stable");
        Checks.Equal(0, standaloneA.Bound.Flags.Count, "CreateStandalone leaves the carved file unbound");

        // ---- QuestOps.AddQuest: pure, D1 birth, deterministic ----
        string emptyArcBefore = Json(emptyArc);
        (StoryArcFile arc1, WorldState world1) = QuestOps.AddQuest(emptyArc, baseWorld, storyOne);
        (StoryArcFile arc1b, WorldState world1b) = QuestOps.AddQuest(emptyArc, baseWorld, storyOne);
        Checks.Equal(emptyArcBefore, Json(emptyArc), "purity: AddQuest leaves the arc untouched");
        Checks.Equal(baseWorldBefore, Json(baseWorld), "purity: AddQuest leaves the world untouched");
        Checks.Equal(Json(arc1), Json(arc1b), "determinism: AddQuest arc stable");
        Checks.Equal(Json(world1), Json(world1b), "determinism: AddQuest world stable");
        Checks.Equal("active", world1.Quests[0].Status, "AddQuest: story quest born active (D1)");
        Checks.True(world1.Quests[0].Visible, "AddQuest: story quest born visible (D1)");

        // Successor fixture: second story quest hidden+invisible in arc order
        // AFTER story 1; both story-1 flags fired.
        StoryArcFile arc2 = arc1 with { Quests = [.. arc1.Quests, storyTwo] };
        WorldState world2 = world1 with
        {
            Flags = [ChestFlag, MonsterFlag],
            Quests =
            [
                .. world1.Quests,
                new QuestEntry(storyTwo.Id, "hidden", false, NextDungeonId),
            ],
            Dungeons =
            [
                .. world1.Dungeons,
                new DungeonIndexEntry(NextDungeonId, "ember", 1, 1, "accessible"),
            ],
        };

        // ---- QuestOps.EvaluateQuests: pure, promotes story 1 only ----
        string arc2Before = Json(arc2);
        string world2Before = Json(world2);
        WorldState evaluated = QuestOps.EvaluateQuests(arc2, world2);
        Checks.Equal(arc2Before, Json(arc2), "purity: EvaluateQuests leaves the arc untouched");
        Checks.Equal(world2Before, Json(world2), "purity: EvaluateQuests leaves the world untouched");
        Checks.Equal("ready_to_turn_in", evaluated.Quests[0].Status,
            "EvaluateQuests promotes the fully-fired visible story quest");
        Checks.Equal("hidden", evaluated.Quests[1].Status,
            "EvaluateQuests leaves the invisible story successor untouched");

        // ---- QuestOps.TurnIn: pure + deterministic, reward + unlock ----
        string evaluatedBefore = Json(evaluated);
        string invBefore = Json(baseInv);
        (WorldState completedA, InventoryFile rewardedA) =
            QuestOps.TurnIn(arc2, evaluated, baseInv, storyOne.Id);
        (WorldState completedB, InventoryFile rewardedB) =
            QuestOps.TurnIn(arc2, evaluated, baseInv, storyOne.Id);
        Checks.Equal(evaluatedBefore, Json(evaluated), "purity: TurnIn leaves the world untouched");
        Checks.Equal(arc2Before, Json(arc2), "purity: TurnIn leaves the arc untouched");
        Checks.Equal(invBefore, Json(baseInv), "purity: TurnIn leaves the inventory untouched");
        Checks.Equal(Json(completedA), Json(completedB), "determinism: TurnIn world stable");
        Checks.Equal(Json(rewardedA), Json(rewardedB), "determinism: TurnIn inventory stable");
        Checks.Equal("completed", completedA.Quests[0].Status, "TurnIn: the quest completes");
        Checks.Equal("active", completedA.Quests[1].Status, "TurnIn: the story successor unlocks active (D1)");
        Checks.True(completedA.Quests[1].Visible, "TurnIn: the story successor unlocks visible (D1)");
        Checks.Equal(100 + WorkedExampleGold, rewardedA.Gold, "TurnIn: reward gold lands");
        Checks.Equal(1, HeldQty(rewardedA, "amber_ruby"), "TurnIn: reward item lands");
        Checks.Equal(2, HeldQty(rewardedA, "potion_minor_heal"), "TurnIn: the held stack is untouched");

        // ---- QuestOps.AcceptQuest: pure ----
        WorldState posted = new(
            Flags: [],
            Quests:
            [
                new QuestEntry("q_story_one", "active", true, CryptDungeonId),
                new QuestEntry("q_posted_side", "hidden", true, CryptDungeonId),
            ],
            Dungeons: baseWorld.Dungeons);
        string postedBefore = Json(posted);
        WorldState accepted = QuestOps.AcceptQuest(posted, "q_posted_side");
        Checks.Equal(postedBefore, Json(posted), "purity: AcceptQuest leaves the world untouched");
        Checks.Equal("active", accepted.Quests[1].Status, "AcceptQuest flips the posted side quest active (D1)");
        Checks.Equal("active", accepted.Quests[0].Status, "AcceptQuest leaves the story row untouched");

        // ---- QuestOps.SetFlag: pure, union idempotent ----
        string flagsWorldBefore = Json(baseWorld);
        WorldState flaggedOnce = QuestOps.SetFlag(baseWorld, ChestFlag);
        WorldState flaggedTwice = QuestOps.SetFlag(flaggedOnce, ChestFlag);
        Checks.Equal(flagsWorldBefore, Json(baseWorld), "purity: SetFlag leaves the world untouched");
        Checks.Equal(1, flaggedOnce.Flags.Count(f => f == ChestFlag), "SetFlag appends the flag once");
        Checks.Equal(1, flaggedTwice.Flags.Count(f => f == ChestFlag),
            "SetFlag union is idempotent (D12 pattern — no duplicate)");
    }

    // ---- Dive helpers (the WalkCommand stairs/door/teleport pattern) ----

    /// <summary>
    /// Walks <paramref name="runner"/> to <paramref name="target"/>: aligns
    /// floors via the stairs cells (<see cref="TileCode.StairsDown"/> /
    /// <see cref="TileCode.StairsUp"/>, with the leave-and-reenter rule when
    /// standing on the only stairs cell), paths per floor with
    /// <see cref="WalkTour.FindPath"/> (strict BFS first, locked-allow
    /// second), handles a blocked locked door with
    /// <see cref="DungeonRunner.TryUnlockDoor"/> + re-issued move, and
    /// re-paths after any stairs/teleport warp. A target whose placements
    /// have all fired (e.g. a teleport pad crossed or warped onto) is done.
    /// Returns the drained tile events encountered along the way.
    /// </summary>
    private static List<TileEvent> DiveTo(
        DungeonRunner runner, (int Floor, int X, int Y) target, string what)
    {
        var collected = new List<TileEvent>();
        int budget = MaxDiveOps;
        while (budget-- > 0)
        {
            if (TargetPlacementsFired(runner, target))
            {
                return collected;
            }

            if (runner.FloorIndex != target.Floor)
            {
                AlignOneFloor(runner, target.Floor, collected, what);
                continue;
            }

            if (runner.Position == (target.X, target.Y))
            {
                return collected;
            }

            IReadOnlyList<Direction>? path =
                WalkTour.FindPath(runner.CurrentGrid, runner.Position, (target.X, target.Y), allowLocked: false)
                ?? WalkTour.FindPath(runner.CurrentGrid, runner.Position, (target.X, target.Y), allowLocked: true);
            Checks.NotNull(path, $"{what}: WalkTour.FindPath reaches the target on floor {target.Floor}");
            if (path is null)
            {
                return collected;
            }

            bool warped = WalkDirections(runner, path, collected, what);
            if (!warped)
            {
                Checks.Equal((target.X, target.Y), runner.Position, $"{what}: the target cell is reached");
                Checks.Equal(target.Floor, runner.FloorIndex, $"{what}: the target floor is reached");
                return collected;
            }
        }

        Checks.True(false, $"{what}: the dive reaches the target within the re-path budget");
        return collected;
    }

    /// <summary>
    /// True when at least one <see cref="FlagPlacement"/> sits on
    /// <paramref name="target"/> and every flag placed there has already
    /// fired (a teleport pad's step-and-warp fires its flag before the warp).
    /// </summary>
    private static bool TargetPlacementsFired(DungeonRunner runner, (int Floor, int X, int Y) target)
    {
        bool any = false;
        foreach (FlagPlacement placement in runner.Dungeon.Flags)
        {
            if (placement.Floor != target.Floor || placement.X != target.X || placement.Y != target.Y)
            {
                continue;
            }

            any = true;
            if (!runner.State.Flags.Contains(placement.Name, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return any;
    }

    /// <summary>
    /// One floor-alignment hop: walks to a stairs cell leading toward
    /// <paramref name="targetFloor"/> (<see cref="TileCode.StairsDown"/> when
    /// going deeper, <see cref="TileCode.StairsUp"/> when going back), or
    /// leaves-and-reenters when the runner already stands on the only stairs
    /// cell (the WalkCommand pin-5h pattern). The step onto the stairs cell
    /// fires the floor transition (D3), so the caller's DiveTo loop re-checks
    /// the floor.
    /// </summary>
    private static void AlignOneFloor(
        DungeonRunner runner, int targetFloor, List<TileEvent> collected, string what)
    {
        TileCode stairsTile = targetFloor > runner.FloorIndex ? TileCode.StairsDown : TileCode.StairsUp;
        List<(int X, int Y)> stairsCells = FindTileCells(runner.CurrentGrid, stairsTile);
        Checks.True(stairsCells.Count > 0, $"{what}: the current floor carries a {stairsTile} stairs tile");
        if (stairsCells.Count == 0)
        {
            return;
        }

        (int X, int Y)? stairsCell = null;
        foreach ((int X, int Y) cell in stairsCells)
        {
            if (cell != runner.Position)
            {
                stairsCell = cell;
                break;
            }
        }

        if (stairsCell is (int sx, int sy))
        {
            IReadOnlyList<Direction>? path =
                WalkTour.FindPath(runner.CurrentGrid, runner.Position, (sx, sy), allowLocked: false)
                ?? WalkTour.FindPath(runner.CurrentGrid, runner.Position, (sx, sy), allowLocked: true);
            Checks.NotNull(path, $"{what}: WalkTour.FindPath reaches the stairs cell");
            if (path is not null)
            {
                WalkDirections(runner, path, collected, what);
            }

            return;
        }

        // Standing on the ONLY stairs cell: step off in N/E/S/W order, then
        // step back ONTO the cell so the stairs warp fires (pin 5h).
        bool crossed = false;
        foreach (Direction dir in new[] { Direction.North, Direction.East, Direction.South, Direction.West })
        {
            int floorBefore = runner.FloorIndex;
            StepResult result = runner.Move(dir);
            collected.AddRange(runner.DrainEvents());
            if (result != StepResult.Moved)
            {
                continue;
            }

            if (runner.FloorIndex != floorBefore)
            {
                crossed = true; // the leave step itself warped — the loop re-aligns
                break;
            }

            Direction back = DungeonRunner.Opposite(dir);
            StepResult backResult = runner.Move(back);
            if (backResult == StepResult.BlockedLockedDoor)
            {
                Checks.True(runner.TryUnlockDoor(back), $"{what}: the locked door unlocks via TryUnlockDoor");
                backResult = runner.Move(back);
            }

            collected.AddRange(runner.DrainEvents());
            Checks.Equal(StepResult.Moved, backResult, $"{what}: the leave-and-reenter step back onto the stairs moves");
            crossed = true;
            break;
        }

        Checks.True(crossed, $"{what}: the runner can leave the stairs cell and re-enter it");
    }

    /// <summary>
    /// Walks the direction sequence through <see cref="DungeonRunner.Move"/>:
    /// a blocked locked door triggers the D5 simulated key hand-off
    /// (<see cref="DungeonRunner.TryUnlockDoor"/> + re-issued move); events
    /// are drained after every step; returns true when a step warped
    /// (stairs / teleport) — the position/floor differs from the expected
    /// step — so the caller re-paths.
    /// </summary>
    private static bool WalkDirections(
        DungeonRunner runner, IReadOnlyList<Direction> path, List<TileEvent> collected, string what)
    {
        foreach (Direction dir in path)
        {
            int floorBefore = runner.FloorIndex;
            (int X, int Y) posBefore = runner.Position;
            StepResult result = runner.Move(dir);
            if (result == StepResult.BlockedLockedDoor)
            {
                Checks.True(runner.TryUnlockDoor(dir),
                    $"{what}: TryUnlockDoor unlocks a locked door on the path (D5)");
                result = runner.Move(dir);
            }

            Checks.Equal(StepResult.Moved, result,
                $"{what}: every WalkTour path step moves (path cells are walkable)");
            collected.AddRange(runner.DrainEvents());

            (int dx, int dy) = DungeonRunner.Delta(dir);
            (int X, int Y) expected = (posBefore.X + dx, posBefore.Y + dy);
            if (runner.FloorIndex != floorBefore || runner.Position != expected)
            {
                return true; // a stairs or teleport warp moved the party off the path
            }
        }

        return false;
    }

    /// <summary>Every cell on <paramref name="grid"/> holding <paramref name="tile"/>, row-major (y outer, x inner).</summary>
    private static List<(int X, int Y)> FindTileCells(Grid grid, TileCode tile)
    {
        var cells = new List<(int X, int Y)>();
        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                if (grid.Get(x, y) == tile)
                {
                    cells.Add((x, y));
                }
            }
        }

        return cells;
    }

    /// <summary>
    /// The D12 union merge (the WalkCommand snippet): existing world flags
    /// keep their order; fired runner flags append in order when absent.
    /// </summary>
    private static List<string> MergeFlags(
        IReadOnlyList<string> worldFlags, IReadOnlyList<string> firedFlags)
    {
        var merged = new List<string>(worldFlags);
        foreach (string flag in firedFlags)
        {
            if (!merged.Contains(flag, StringComparer.Ordinal))
            {
                merged.Add(flag);
            }
        }

        return merged;
    }

    /// <summary>Index of the first event of <paramref name="kind"/> (optionally matching a FlagSet <paramref name="flagName"/>; empty matches any) — -1 when absent.</summary>
    private static int IndexOfEvent(List<TileEvent> events, TileEventKind kind, string flagName)
    {
        for (int i = 0; i < events.Count; i++)
        {
            if (events[i].Kind != kind)
            {
                continue;
            }

            if (flagName.Length == 0 || events[i].Detail == flagName)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Index of the first <see cref="TileEventKind.FlagSet"/> carrying <paramref name="flagName"/> — -1 when absent.</summary>
    private static int IndexOfFlagSet(List<TileEvent> events, string flagName) =>
        IndexOfEvent(events, TileEventKind.FlagSet, flagName);

    // ---- IO / assertion helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the fixture creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-m4acceptance-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Every file under <paramref name="root"/> as a sorted forward-slash relative path.</summary>
    private static string[] RelativeFiles(string root)
    {
        if (!Directory.Exists(root))
        {
            return [];
        }

        return
        [
            .. Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .OrderBy(f => f, StringComparer.Ordinal),
        ];
    }

    /// <summary>The summed stack quantity the inventory holds of <paramref name="itemId"/>.</summary>
    private static int HeldQty(InventoryFile inventory, string itemId) =>
        inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty);

    /// <summary>Default-options JSON (the models' [JsonPropertyName] attributes handle snake_case).</summary>
    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    /// <summary>Serialization-equality assertion for list-carrying records (record equality is reference-based on lists).</summary>
    private static void CheckSameJson<T>(T expected, T actual, string what) =>
        Checks.Equal(Json(expected), Json(actual), what);
}
