using System.Text.Json;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for QuestActionHandler (M4 T2.3, D10/D3/D4/D6/D9 — §13.2's quest
// rows / §11.3 step 4): the three quest-action transforms over a
// hand-built QuestActionContext — add_quest INLINE (the D6 carve + bind +
// index append + the AddQuest echo: the engine-assigned id, the pinned
// side/barkeep build, the D1 birth state) + EXISTING (the bind appended
// onto the caller-supplied file — the index unchanged, the floors follow
// the target row), create_dungeon STANDALONE (carved + indexed, UNBOUND —
// the generator's empty Flags array, the action's name riding),
// complete_quest (the §13.2 reading → QuestOps.TurnIn: the reward grant,
// the completed status, a SIDE turn-in unlocking NOTHING), the named-
// reason guards (the missing carve spec / unknown dungeon / missing bind
// file / non-quest action / null arguments — the throws the executor's
// per-action isolation surfaces), purity (the inputs survive every call
// byte-identical — JSON snapshots; D10: the handler reads no files) and
// determinism (same input → identical result — the D6 seed streams).
//
// Fixture pattern: HAND-BUILT records (the QuestOpsTests pattern) + the
// generator-carved bind target (the QuestDungeonsTests pattern) — no
// CampaignFactory, no temp root for the T2.3 sections: the handler touches
// no files (D10 — DungeonWrites carries them; T4.1's application layer
// persists). The appended M4 T4.2 seam section uses a CampaignFactory
// fixture on a Guid-named temp root (cleaned per section) because the
// seam check IS the M4 catalog shape ("once M4's quests exist").

/// <summary>
/// Suite for <see cref="QuestActionHandler"/> (M4 T2.3) plus the M4 T4.2
/// dialog-memory quest-tagging seam: the three §13.2 quest-action
/// transforms — add_quest (inline carve+bind / existing bind),
/// create_dungeon (standalone carve, unbound) and complete_quest (the
/// §13.2 turn-in reading) — over the pure QuestActionContext, with the
/// named-reason guards, purity and determinism; and the D7 focus rule
/// under M4's catalog quests (quest 1 visible+active, posted side quests
/// visible+hidden) with quest-action turns still tagging their exchanges.
/// </summary>
public static class QuestActionHandlerTests
{
    public static void Run()
    {
        AddQuestInlineCarvesBindsAndIndexes();
        AddQuestExistingBindsOntoTheSuppliedFile();
        CreateDungeonStandaloneCarvesUnbound();
        CompleteQuestTurnsInAndGrantsTheReward();
        CompleteQuestPreconditionsThrowNamedReasons();
        GuardsThrowNamedReasons();
        InputsNeverMutatedAndDeterministic();
        M4QuestCatalogFocusAndTaggingSeam();
    }

    // ---- Fixture tunables (the one block, per the house rule) ----

    /// <summary>The campaign seed the D6 streams derive from.</summary>
    private const long Seed = 4242;

    /// <summary>The party average level the dungeon levels resolve from (§6.3 — clamped by QuestDungeons).</summary>
    private const int PartyLevel = 3;

    // ---- add_quest (D5/D3/D6 — §13.2's quest row) ----

    /// <summary>
    /// add_quest INLINE (§13.2's new_dungeon block): the D6 carve (fresh
    /// theme → dg_crypt_01, the party-average level) + the QuestBinder
    /// placement + the index entry appended BEFORE the AddQuest echo (the
    /// ordering contract); the quest builds as the pinned side/barkeep
    /// with the engine-assigned id (D3 — the article-preserving slug) and
    /// the D1 birth state; the BOUND file rides DungeonWrites at the
    /// repo-relative path; the summary line is the pinned format. The
    /// inputs survive.
    /// </summary>
    private static void AddQuestInlineCarvesBindsAndIndexes()
    {
        StoryArcFile arc = new("ramparts", []);
        WorldState world = new(["gate_opened"], [], []);
        InventoryFile inventory = NewInventory();
        QuestActionContext ctx = new(Seed, PartyLevel, arc, world, inventory);

        AddQuestAction action = new(new QuestSpec(
            "The Crypt Probe",
            "Probe the freshly carved wing of the crypts.",
            "new",
            new NewDungeonSpec("crypt", 2),
            [new QuestFlagSpec("crypt_probe_chest", FlagPurpose.Chest, "the suite's probe chest")],
            new QuestReward(60, [new InventoryItem("bone_dust", 1)]),
            null));

        QuestActionResult result = QuestActionHandler.ExecuteQuestAction(ctx, action);

        // The arc — the quest appended: the pinned build + the D3 id + D6's dungeon.
        Checks.NotNull(result.Arc, "the arc evolves");
        Checks.Equal(1, result.Arc!.Quests.Count, "one quest appended");
        Quest quest = result.Arc!.Quests[0];
        Checks.Equal("q_the_crypt_probe", quest.Id, "D3 — the engine-assigned id (the title slug, article kept)");
        Checks.Equal("The Crypt Probe", quest.Title, "the title rides through");
        Checks.Equal("side", quest.Kind, "D5 — the pinned kind");
        Checks.Equal("barkeep", quest.Giver, "§7's tavern row — the pinned giver");
        Checks.Equal("dg_crypt_01", quest.Dungeon, "D6 — the assigned id (the fresh theme starts at NN 01)");
        Checks.Equal(2, quest.Floors, "the floors ride the carve spec");
        Checks.Equal("hidden", quest.Status, "D1 birth — posted (hidden)");
        Checks.True(quest.Visible, "D1 birth — visible on the giver's board");
        Checks.Equal(1, quest.Flags.Count, "the flag declaration carried over");
        Checks.Equal("crypt_probe_chest", quest.Flags[0].Name, "the flag name rides through");
        Checks.Equal(60, quest.Reward.Gold, "the reward rides through");

        // The world — the echo + the index entry appended; the flags pass through.
        Checks.NotNull(result.World, "the world evolves");
        Checks.Equal(1, result.World!.Quests.Count, "the echo appended");
        QuestEntry echo = result.World!.Quests[0];
        Checks.Equal("q_the_crypt_probe", echo.Id, "the echo carries the id");
        Checks.Equal("hidden", echo.Status, "the echo carries the D1 status");
        Checks.True(echo.Visible, "the echo carries the D1 visibility");
        Checks.Equal("dg_crypt_01", echo.Dungeon, "the echo carries the resolved dungeon id");
        Checks.Equal(1, result.World.Dungeons.Count, "the index entry appended (before the echo — the ordering contract)");
        DungeonIndexEntry row = result.World!.Dungeons[0];
        Checks.Equal("dg_crypt_01", row.Id, "the index row id");
        Checks.Equal("crypt", row.ThemeId, "the index row theme");
        Checks.Equal(2, row.Floors, "the index row floors");
        Checks.Equal(PartyLevel, row.Level, "the index row level (the party average — clamped)");
        Checks.Equal("accessible", row.Status, "the index row status");
        Checks.Equal("gate_opened", string.Join("|", result.World!.Flags), "the flags pass through");

        // The writes — the BOUND file at the repo-relative path.
        Checks.True(result.Inv is null, "the inventory passes through (null = unchanged)");
        Checks.Equal(1, result.DungeonWrites.Count, "one dungeon file to write");
        (string Path, DungeonFile File) write = result.DungeonWrites[0];
        Checks.Equal("dungeons/dg_crypt_01.json", write.Path, "the repo-relative write path");
        Checks.Equal("dg_crypt_01", write.File.Id, "the file carries the assigned id");
        Checks.Equal("crypt", write.File.ThemeId, "the file carries the theme");
        Checks.Equal(2, write.File.Floors.Count, "the file carries the floor count");
        Checks.Equal(PartyLevel, write.File.Level, "the file carries the level");
        Checks.Equal("accessible", write.File.Status, "the file carries the status");
        Checks.Equal(1, write.File.Flags.Count, "the binder appended the flag placement");
        FlagPlacement placement = write.File.Flags[0];
        Checks.Equal("crypt_probe_chest", placement.Name, "the placement carries the flag name");
        Checks.Equal("chest", placement.Purpose, "the placement carries the snake_case purpose");

        // The summary line — the pinned format.
        Checks.Equal(1, result.Results.Count, "one summary line");
        Checks.Equal(
            "Quest 'The Crypt Probe' added (q_the_crypt_probe) — dungeon 'dg_crypt_01' carved and bound.",
            result.Results[0], "the add_quest inline summary line");

        // Purity — the inputs survive.
        Checks.Equal(0, arc.Quests.Count, "the input arc survives");
        Checks.Equal(0, world.Quests.Count, "the input world's echoes survive");
        Checks.Equal(0, world.Dungeons.Count, "the input world's index survives");
        Checks.Equal(100, inventory.Gold, "the input inventory survives");
    }

    /// <summary>
    /// add_quest EXISTING (§13.2's known-id case): the target must be in
    /// the world index AND the caller must carry its file (DungeonFiles —
    /// D10: the handler reads no files); the floors follow the target row
    /// (the CampaignFactory precedent); the binder APPENDS the placement
    /// onto the generated file (the index UNCHANGED — already indexed);
    /// the bound file rides DungeonWrites. The target file + the inputs
    /// survive.
    /// </summary>
    private static void AddQuestExistingBindsOntoTheSuppliedFile()
    {
        // The bind target — the generator-carved fixture (the QuestDungeonsTests pattern).
        DungeonFile target = DungeonGenerator.Generate(
            new DungeonRequest("dg_crypt_01", "crypt", 2, 3, 777, Name: "The Probe Target"));
        string targetBefore = JsonSerializer.Serialize(target);

        StoryArcFile arc = new("ramparts", []);
        WorldState world = new(
            ["gate_opened"],
            [],
            [new DungeonIndexEntry("dg_crypt_01", "crypt", 2, 3, "accessible")]);
        QuestActionContext ctx = new(Seed, PartyLevel, arc, world, NewInventory(), [target]);

        AddQuestAction action = new(new QuestSpec(
            "The Locket Run",
            "Recover the barkeep's lost locket from the crypts.",
            "dg_crypt_01",
            null,
            [new QuestFlagSpec("bind_probe_locket", FlagPurpose.Door, "the locket door")],
            new QuestReward(50, []),
            null));

        QuestActionResult result = QuestActionHandler.ExecuteQuestAction(ctx, action);

        Quest quest = result.Arc!.Quests[0];
        Checks.Equal("q_the_locket_run", quest.Id, "D3 — the engine-assigned id");
        Checks.Equal("dg_crypt_01", quest.Dungeon, "the known id rides through");
        Checks.Equal(2, quest.Floors, "the floors follow the target dungeon's index row");

        Checks.Equal(1, result.World!.Quests.Count, "the echo appended");
        Checks.Equal(1, result.World.Dungeons.Count, "the index is UNCHANGED (the dungeon is already indexed)");
        Checks.Equal("dg_crypt_01", result.World!.Dungeons[0].Id, "the index row survives");

        Checks.Equal(1, result.DungeonWrites.Count, "one dungeon file to write");
        Checks.Equal("dungeons/dg_crypt_01.json", result.DungeonWrites[0].Path, "the repo-relative write path");
        DungeonFile bound = result.DungeonWrites[0].File;
        Checks.Equal("dg_crypt_01", bound.Id, "the bound file carries the target id");
        Checks.Equal(2, bound.Floors.Count, "the floors survive the bind");
        Checks.Equal("The Probe Target", bound.Name, "the name survives the bind");
        Checks.Equal(1, bound.Flags.Count, "the binder APPENDED the placement (the generated file starts empty)");
        Checks.Equal("bind_probe_locket", bound.Flags[0].Name, "the placement carries the flag name");
        Checks.Equal("door", bound.Flags[0].Purpose, "the placement carries the snake_case purpose");

        Checks.Equal(
            "Quest 'The Locket Run' added (q_the_locket_run) — dungeon 'dg_crypt_01' flags bound onto.",
            result.Results[0], "the add_quest existing summary line");

        Checks.Equal(targetBefore, JsonSerializer.Serialize(target), "the target file survives the bind (purity)");
        Checks.Equal(0, arc.Quests.Count, "the input arc survives");
    }

    // ---- create_dungeon (D6 — §13.2's standalone row) ----

    /// <summary>
    /// create_dungeon STANDALONE (§13.2's questless row — m3.md D1 names
    /// it as arriving in M4; the §20 gate does not depend on it): the D6
    /// carve (the engine assigns id + level), the index entry appended,
    /// the carved file UNBOUND (the generator's empty Flags array — no
    /// QuestBinder), the action's name riding (null → the seeded
    /// NameFragments pick). The inputs survive.
    /// </summary>
    private static void CreateDungeonStandaloneCarvesUnbound()
    {
        StoryArcFile arc = new("ramparts", []);
        WorldState world = new(["gate_opened"], [], []);
        QuestActionContext ctx = new(Seed, PartyLevel, arc, world, NewInventory());

        QuestActionResult result = QuestActionHandler.ExecuteQuestAction(
            ctx, new CreateDungeonAction("crypt", 2, "The Sunken Catacombs"));

        Checks.True(result.Arc is null, "the arc is unchanged (no quest)");
        Checks.NotNull(result.World, "the world evolves");
        Checks.Equal(0, result.World!.Quests.Count, "no echo (standalone — no quest)");
        Checks.Equal(1, result.World.Dungeons.Count, "the index entry appended");
        DungeonIndexEntry row = result.World!.Dungeons[0];
        Checks.Equal("dg_crypt_01", row.Id, "D6 — the assigned id (the fresh theme starts at NN 01)");
        Checks.Equal("crypt", row.ThemeId, "the index row theme");
        Checks.Equal(2, row.Floors, "the index row floors");
        Checks.Equal(PartyLevel, row.Level, "the index row level (the party average — clamped)");
        Checks.Equal("accessible", row.Status, "the index row status");

        Checks.True(result.Inv is null, "the inventory passes through");
        Checks.Equal(1, result.DungeonWrites.Count, "one dungeon file to write");
        Checks.Equal("dungeons/dg_crypt_01.json", result.DungeonWrites[0].Path, "the repo-relative write path");
        DungeonFile carved = result.DungeonWrites[0].File;
        Checks.Equal("dg_crypt_01", carved.Id, "the file carries the assigned id");
        Checks.Equal("The Sunken Catacombs", carved.Name, "the action's name rides the carve");
        Checks.Equal(2, carved.Floors.Count, "the file carries the floor count");
        Checks.Equal(PartyLevel, carved.Level, "the file carries the level");
        Checks.Equal(0, carved.Flags.Count, "UNBOUND — no flag placements (the §13.2 standalone row)");
        Checks.Equal(
            "Dungeon 'dg_crypt_01' carved — 2 floors at level 3.",
            result.Results[0], "the create_dungeon summary line");

        // Purity — the inputs survive.
        Checks.Equal(0, arc.Quests.Count, "the input arc survives");
        Checks.Equal(0, world.Dungeons.Count, "the input world's index survives");

        // The null name — the seeded NameFragments pick (non-empty).
        QuestActionResult unnamed = QuestActionHandler.ExecuteQuestAction(
            new(Seed, PartyLevel, new("ramparts", []), new(["gate_opened"], [], []), NewInventory()),
            new CreateDungeonAction("crypt", 1, null));
        Checks.True(!string.IsNullOrEmpty(unnamed.DungeonWrites[0].File.Name),
            "the null name falls back to the seeded pick (non-empty)");
        Checks.Equal(1, unnamed.DungeonWrites[0].File.Floors.Count, "the floor count rides");
    }

    // ---- complete_quest (§11.3 step 4 — D1/D5/D7) ----

    /// <summary>
    /// complete_quest happy: the §13.2 reading (the world entry
    /// active+visible with EVERY declared flag fired — the T1.3 acceptance
    /// that keeps the M3 validator and this handler in step) →
    /// QuestOps.TurnIn: the entry flips to completed (stays visible — the
    /// journal DIMS completed rows), the reward grants via ApplyRewards,
    /// and a SIDE turn-in unlocks NOTHING (the story successor stays
    /// hidden+invisible). The inputs survive.
    /// </summary>
    private static void CompleteQuestTurnsInAndGrantsTheReward()
    {
        (StoryArcFile arc, WorldState world, InventoryFile inventory) = TurnInFixture();
        QuestActionContext ctx = new(Seed, PartyLevel, arc, world, inventory);

        QuestActionResult result = QuestActionHandler.ExecuteQuestAction(
            ctx, new CompleteQuestAction("q_vault_probe"));

        Checks.True(result.Arc is null, "the arc is unchanged (turn-in reads it)");
        Checks.NotNull(result.World, "the world evolves");
        QuestEntry turned = result.World!.Quests[0];
        Checks.Equal("completed", turned.Status, "the entry flipped to completed");
        Checks.True(turned.Visible, "completed stays visible (the journal DIMS completed rows — D1)");
        QuestEntry story = result.World!.Quests[1];
        Checks.Equal("hidden", story.Status, "a SIDE turn-in unlocks NOTHING (D1 — the board is not the story chain)");
        Checks.True(!story.Visible, "the story successor stays invisible");
        Checks.NotNull(result.Inv, "the inventory evolves (the reward)");
        Checks.Equal(175, result.Inv!.Gold, "the reward gold landed (100 + 75)");
        Checks.Equal(4, Owned(result.Inv!, "bone_dust"), "the reward items landed (2 + 2)");
        Checks.Equal(0, result.DungeonWrites.Count, "no dungeon writes");
        Checks.Equal(
            "Quest 'q_vault_probe' completed — reward granted.",
            result.Results[0], "the complete_quest summary line");

        // Purity — the inputs survive.
        Checks.Equal(100, inventory.Gold, "the input inventory survives");
        Checks.Equal(2, Owned(inventory, "bone_dust"), "the input stacks survive");
        Checks.Equal("active", world.Quests[0].Status, "the input world survives");
    }

    /// <summary>
    /// complete_quest preconditions (§13.2 — the throws the executor's
    /// per-action isolation surfaces as named RejectedActions): the
    /// unknown id (KeyNotFoundException), the active-without-all-flags
    /// entry (InvalidOperationException naming the id + the missing
    /// flags), the already-completed entry (the double-grant guard).
    /// Every throw names its offender; the inputs survive every failed call.
    /// </summary>
    private static void CompleteQuestPreconditionsThrowNamedReasons()
    {
        // (a) The unknown id — KeyNotFoundException naming it.
        (StoryArcFile arc, WorldState world, InventoryFile inventory) = TurnInFixture();
        QuestActionContext ctx = new(Seed, PartyLevel, arc, world, inventory);
        KeyNotFoundException? unknown = ThrowsExact<KeyNotFoundException>(
            () => QuestActionHandler.ExecuteQuestAction(ctx, new CompleteQuestAction("q_unknown")),
            "the unknown quest id throws KeyNotFoundException");
        Checks.True(unknown?.Message.Contains("q_unknown", StringComparison.Ordinal) == true,
            "the unknown-id throw names the id");

        // (b) Active with flags NOT all fired — the §13.2 bound, naming the id + the missing flag.
        StoryArcFile partialArc = new("ramparts",
        [
            new Quest(
                Id: "q_partial",
                Title: "The Partial Probe",
                Description: "A quest whose flags are only half fired.",
                Kind: "side",
                Giver: "barkeep",
                Dungeon: "dg_crypt_01",
                Flags:
                [
                    new FlagDecl("partial_a_opened", FlagPurpose.Chest, "the first flag"),
                    new FlagDecl("partial_b_opened", FlagPurpose.Door, "the second flag"),
                ],
                Reward: new QuestReward(10, []),
                BossId: null,
                Status: "hidden",
                Visible: true,
                Floors: 1),
        ]);
        WorldState partialWorld = new(
            ["partial_a_opened"],
            [new QuestEntry("q_partial", "active", true, "dg_crypt_01")],
            [new DungeonIndexEntry("dg_crypt_01", "crypt", 1, 3, "accessible")]);
        QuestActionContext partialCtx = new(Seed, PartyLevel, partialArc, partialWorld, NewInventory());

        InvalidOperationException? unfired = ThrowsExact<InvalidOperationException>(
            () => QuestActionHandler.ExecuteQuestAction(partialCtx, new CompleteQuestAction("q_partial")),
            "the unfired-flags entry throws InvalidOperationException");
        Checks.True(unfired is not null
            && unfired.Message.Contains("q_partial", StringComparison.Ordinal)
            && unfired.Message.Contains("cannot be turned in", StringComparison.Ordinal),
            "the unfired-flags throw names the id + the rule");
        Checks.True(unfired?.Message.Contains("partial_b_opened", StringComparison.Ordinal) == true,
            "the unfired-flags throw names the missing flag");

        // (c) Already completed — the double-grant guard.
        WorldState completedWorld = world with
        {
            Quests =
            [
                new QuestEntry("q_vault_probe", "completed", true, "dg_crypt_01"),
                new QuestEntry("q_story_next", "hidden", false, "dg_crypt_02"),
            ],
        };
        QuestActionContext completedCtx = new(Seed, PartyLevel, arc, completedWorld, inventory);
        InvalidOperationException? already = ThrowsExact<InvalidOperationException>(
            () => QuestActionHandler.ExecuteQuestAction(completedCtx, new CompleteQuestAction("q_vault_probe")),
            "the completed entry throws InvalidOperationException");
        Checks.True(already is not null
            && already.Message.Contains("q_vault_probe", StringComparison.Ordinal)
            && already.Message.Contains("already completed", StringComparison.Ordinal),
            "the double-grant guard names the id");
    }

    // ---- The named-reason guards (the executor's isolation surfaces) ----

    /// <summary>
    /// The handler's named-reason guards (the throws the executor's
    /// per-action isolation surfaces — m4.md T2.3 Do #3): the inline path
    /// without a carve spec, the unknown dungeon id, the existing id whose
    /// file the context does not carry (D10), a non-quest action, and the
    /// null arguments. Every throw names its offender.
    /// </summary>
    private static void GuardsThrowNamedReasons()
    {
        StoryArcFile arc = new("ramparts", []);
        WorldState world = new(["gate_opened"], [],
            [new DungeonIndexEntry("dg_crypt_01", "crypt", 2, 3, "accessible")]);
        QuestActionContext ctx = new(Seed, PartyLevel, arc, world, NewInventory());

        // (a) The inline path without the carve spec (the wire iff the validator enforces — a hand-built array can omit it).
        InvalidOperationException? noSpec = ThrowsExact<InvalidOperationException>(
            () => QuestActionHandler.ExecuteQuestAction(ctx, new AddQuestAction(new QuestSpec(
                "The No Spec Probe", "A hand-built add_quest without the carve spec.",
                "new", null,
                [new QuestFlagSpec("no_spec_flag", FlagPurpose.Chest, "the flag")],
                new QuestReward(10, []), null))),
            "the inline path without a carve spec throws");
        Checks.True(noSpec?.Message.Contains("new_dungeon", StringComparison.Ordinal) == true,
            "the missing-spec throw names the new_dungeon block");

        // (b) The unknown dungeon id (not "new", not in the index).
        ArgumentException? unknownDungeon = ThrowsExact<ArgumentException>(
            () => QuestActionHandler.ExecuteQuestAction(ctx, new AddQuestAction(new QuestSpec(
                "The Ghost Probe", "A hand-built add_quest onto an unknown dungeon.",
                "dg_ghost_99", null,
                [new QuestFlagSpec("ghost_flag", FlagPurpose.Chest, "the flag")],
                new QuestReward(10, []), null))),
            "the unknown dungeon id throws ArgumentException");
        Checks.True(unknownDungeon?.Message.Contains("dg_ghost_99", StringComparison.Ordinal) == true,
            "the unknown-dungeon throw names the id");

        // (c) The existing id whose file the context does not carry (D10).
        InvalidOperationException? noFile = ThrowsExact<InvalidOperationException>(
            () => QuestActionHandler.ExecuteQuestAction(ctx, new AddQuestAction(new QuestSpec(
                "The Fileless Probe", "A hand-built add_quest without the bind file.",
                "dg_crypt_01", null,
                [new QuestFlagSpec("fileless_flag", FlagPurpose.Chest, "the flag")],
                new QuestReward(10, []), null))),
            "the existing id without a bind file throws");
        Checks.True(noFile?.Message.Contains("dg_crypt_01", StringComparison.Ordinal) == true,
            "the missing-file throw names the dungeon id");

        // (d) The non-quest action (the handler's contract ends at the three types).
        ArgumentException? nonQuest = ThrowsExact<ArgumentException>(
            () => QuestActionHandler.ExecuteQuestAction(ctx, new SetFlagAction("some_flag", new FlagValue(true, null))),
            "a non-quest action throws ArgumentException");
        Checks.True(nonQuest?.Message.Contains("SetFlagAction", StringComparison.Ordinal) == true,
            "the non-quest throw names the actual type");

        // (e) The null arguments (the programmer-error guards).
        ThrowsExact<ArgumentNullException>(
            () => QuestActionHandler.ExecuteQuestAction(null!, new CompleteQuestAction("q_any")),
            "a null context throws ArgumentNullException");
        ThrowsExact<ArgumentNullException>(
            () => QuestActionHandler.ExecuteQuestAction(ctx, null!),
            "a null action throws ArgumentNullException");
    }

    // ---- Purity + determinism (the card's pair) ----

    /// <summary>
    /// The card's purity + determinism checks: every transform runs twice
    /// against FRESH equal inputs — the two results compare
    /// component-by-component (the arc/world JSON, the write paths + file
    /// JSON — the D6 streams are seed-derived; the tuple list never
    /// serializes as a whole), and the inputs survive both runs
    /// byte-identical (JSON snapshots — D10: the handler reads no files,
    /// so purity is total).
    /// </summary>
    private static void InputsNeverMutatedAndDeterministic()
    {
        // The inline add_quest — twice over fresh equal inputs.
        StoryArcFile arc = new("ramparts", []);
        WorldState world = new(["gate_opened"], [], []);
        InventoryFile inventory = NewInventory();
        string arcBefore = JsonSerializer.Serialize(arc);
        string worldBefore = JsonSerializer.Serialize(world);
        string inventoryBefore = JsonSerializer.Serialize(inventory);

        AddQuestAction inline = new(new QuestSpec(
            "The Crypt Probe",
            "Probe the freshly carved wing of the crypts.",
            "new",
            new NewDungeonSpec("crypt", 2),
            [new QuestFlagSpec("crypt_probe_chest", FlagPurpose.Chest, "the suite's probe chest")],
            new QuestReward(60, [new InventoryItem("bone_dust", 1)]),
            null));

        QuestActionContext ctx = new(Seed, PartyLevel, arc, world, inventory);
        QuestActionResult first = QuestActionHandler.ExecuteQuestAction(ctx, inline);
        QuestActionResult second = QuestActionHandler.ExecuteQuestAction(ctx, inline);

        Checks.Equal(JsonSerializer.Serialize(first.Arc), JsonSerializer.Serialize(second.Arc),
            "determinism: the same input produces an identical arc");
        Checks.Equal(JsonSerializer.Serialize(first.World), JsonSerializer.Serialize(second.World),
            "determinism: the same input produces an identical world");
        Checks.Equal(string.Join("|", first.DungeonWrites.Select(w => w.Path)),
            string.Join("|", second.DungeonWrites.Select(w => w.Path)),
            "determinism: the same write paths");
        Checks.Equal(JsonSerializer.Serialize(first.DungeonWrites[0].File),
            JsonSerializer.Serialize(second.DungeonWrites[0].File),
            "determinism: the same carved+bound file bytes (the D6 streams)");
        Checks.Equal(string.Join(" ; ", first.Results), string.Join(" ; ", second.Results),
            "determinism: the same summary lines");

        Checks.Equal(arcBefore, JsonSerializer.Serialize(arc), "the inline runs never mutate the arc");
        Checks.Equal(worldBefore, JsonSerializer.Serialize(world), "the inline runs never mutate the world");
        Checks.Equal(inventoryBefore, JsonSerializer.Serialize(inventory), "the inline runs never mutate the inventory");

        // The standalone carve — twice over fresh equal inputs.
        CreateDungeonAction carve = new("crypt", 2, "The Sunken Catacombs");
        QuestActionResult carveFirst = QuestActionHandler.ExecuteQuestAction(
            new(Seed, PartyLevel, new("ramparts", []), new(["gate_opened"], [], []), NewInventory()), carve);
        QuestActionResult carveSecond = QuestActionHandler.ExecuteQuestAction(
            new(Seed, PartyLevel, new("ramparts", []), new(["gate_opened"], [], []), NewInventory()), carve);

        Checks.Equal(JsonSerializer.Serialize(carveFirst.World), JsonSerializer.Serialize(carveSecond.World),
            "determinism: the standalone carve produces an identical world");
        Checks.Equal(JsonSerializer.Serialize(carveFirst.DungeonWrites[0].File),
            JsonSerializer.Serialize(carveSecond.DungeonWrites[0].File),
            "determinism: the standalone carve produces identical file bytes");

        // The existing bind — twice over the SAME generated target (the
        // target survives both runs; the bind stream is seed-derived).
        DungeonFile target = DungeonGenerator.Generate(
            new DungeonRequest("dg_crypt_01", "crypt", 2, 3, 777, Name: "The Probe Target"));
        string targetBefore = JsonSerializer.Serialize(target);
        AddQuestAction bind = new(new QuestSpec(
            "The Locket Run",
            "Recover the barkeep's lost locket from the crypts.",
            "dg_crypt_01",
            null,
            [new QuestFlagSpec("bind_probe_locket", FlagPurpose.Door, "the locket door")],
            new QuestReward(50, []),
            null));
        QuestActionContext bindCtx = new(
            Seed, PartyLevel, new("ramparts", []),
            new(["gate_opened"], [], [new DungeonIndexEntry("dg_crypt_01", "crypt", 2, 3, "accessible")]),
            NewInventory(), [target]);

        QuestActionResult bindFirst = QuestActionHandler.ExecuteQuestAction(bindCtx, bind);
        QuestActionResult bindSecond = QuestActionHandler.ExecuteQuestAction(bindCtx, bind);

        Checks.Equal(JsonSerializer.Serialize(bindFirst.DungeonWrites[0].File),
            JsonSerializer.Serialize(bindSecond.DungeonWrites[0].File),
            "determinism: the existing bind produces identical file bytes");
        Checks.Equal(targetBefore, JsonSerializer.Serialize(target),
            "determinism+purity: the bind target survives both runs");
    }

    // ---- M4 T4.2 — dialog-memory quest-tagging seam verification (§13.5) ----

    /// <summary>
    /// Seam verification under M4's quest actions (the §20 gate's §13.5 /
    /// §11.3 step 4 seam): a freshly created M4 campaign (CampaignFactory —
    /// the real D9 catalog seeding) puts quest 1 visible+active from creation
    /// with 3 posted side quests visible+hidden, and the D7 focus rule
    /// (extended to accept <c>ready_to_turn_in</c> — M4 T4.2) keeps picking
    /// quest 1. A quest-topic turn emitting <c>add_quest</c> still tags its
    /// exchange with quest 1 (the posted quest it creates does not steal
    /// focus); after the flags fire and <c>EvaluateQuests</c> promotes quest
    /// 1 to <c>ready_to_turn_in</c> (the §11.3 step 4 state) the focus is
    /// still quest 1; a turn emitting <c>complete_quest</c> still tags its
    /// exchange (with quest 1 — the quest it completes), and the TurnIn
    /// unlocks the next story quest visible+active, so the NEXT turn's focus
    /// and tag move to the successor. Every tagged exchange round-trips
    /// through the store (WriteDialog/ReadDialog) with its tag intact.
    /// </summary>
    private static void M4QuestCatalogFocusAndTaggingSeam()
    {
        string root = NewSeamTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "T42 Seam Campaign", "The crypts stir while the Ruler waits for proof.", Seed, repo, null));

            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);
            PartyFile party = repo.ReadParty(summary.Id);
            InventoryFile inventory = repo.ReadInventory(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            StoryArcFile arc = repo.ReadArc(summary.Id);

            // (c) M4 catalog shape: quest 1 visible+active from creation; the
            // 3 seeded side quests posted (visible+hidden); story 2 hidden.
            QuestEntry storyOne = world.Quests[0];
            Quest arcStoryOne = arc.Quests[0];
            Checks.Equal("story", arcStoryOne.Kind, "quest 1 is a story quest");
            Checks.Equal("active", storyOne.Status, "quest 1 is active from creation (D1)");
            Checks.True(storyOne.Visible, "quest 1 is visible from creation (D1)");
            Checks.Equal("story", arc.Quests[1].Kind, "quest 2 is the story successor (story chain precedes the side quests)");
            Checks.Equal("hidden", world.Quests[1].Status, "quest 2 starts hidden (D1)");
            Checks.True(!world.Quests[1].Visible, "quest 2 starts invisible (D1)");
            QuestEntry[] postedSides = [.. world.Quests.Where(q => q.Visible && q.Status == "hidden")];
            Checks.Equal(3, postedSides.Length, "the 3 seeded side quests are posted (visible+hidden — D1/D9)");
            Checks.Equal(storyOne.Id, FocusedQuestId(world),
                "the D7 focus rule (extended) picks quest 1 — the posted side quests never steal focus");

            // The add_quest turn: a request_work exchange emitting add_quest
            // (inline crypt carve) beside display_dialog.
            InventoryFile seamInv = inventory;
            WorldState seamWorld = world;
            StoryArcFile seamArc = arc;
            string addTurnTag = FocusedQuestId(seamWorld)!;
            Checks.Equal(storyOne.Id, addTurnTag, "the add_quest turn's tag is quest 1");

            const string addLine = "A locket is missing — bring it back and I will pay.";
            AddQuestAction addQuest = new(new QuestSpec(
                "The Seam Locket",
                "Recover the locket from the freshly carved crypt wing.",
                "new",
                new NewDungeonSpec("crypt", 2),
                [new QuestFlagSpec("t42_seam_locket_chest", FlagPurpose.Chest, "the seam chest")],
                new QuestReward(45, []),
                null));
            QuestActionContext addCtx = new(
                Seed, PartyAverageLevel(party), seamArc, seamWorld, seamInv);
            ExecutionOutcome addOutcome = ActionExecutor.Execute(
                [new DisplayDialogAction(addLine, ActionMood.Warm), addQuest],
                seamWorld, seamInv, onDisplayDialog: null, questContext: addCtx);

            Checks.Equal(2, addOutcome.Applied.Count, "add_quest turn: display_dialog + add_quest applied");
            Checks.Equal(0, addOutcome.Rejected.Count, "add_quest turn: nothing rejected");
            Checks.NotNull(addOutcome.Arc, "add_quest turn: the arc evolved");
            Checks.Equal(arc.Quests.Count + 1, addOutcome.Arc!.Quests.Count, "the new side quest appended to the arc");
            QuestEntry addEcho = addOutcome.World.Quests[^1];
            Checks.Equal("hidden", addEcho.Status, "add_quest births a posted side quest (D1)");
            Checks.True(addEcho.Visible, "the posted side quest is visible on the board");
            Checks.Equal(addTurnTag, FocusedQuestId(addOutcome.World),
                "the quest action does not disturb the focus (posted quest never steals it)");

            seamArc = addOutcome.Arc;
            seamWorld = addOutcome.World;
            seamInv = addOutcome.Inventory;

            // Persist this turn's tagged exchange through the store.
            string npcId = QuestOps.RulerGiverId;
            DialogFile file = DialogFile.Fresh(npcId);
            file = DialogMemory.Append(file, new DialogTurn("player", "Any work for me?", meta.Day, addTurnTag), 10, 20);
            file = DialogMemory.Append(file, new DialogTurn(npcId, addLine, meta.Day, addTurnTag), 10, 20);
            repo.WriteDialog(summary.Id, file);
            DialogFile? readAfterAdd = repo.ReadDialog(summary.Id, npcId);
            Checks.NotNull(readAfterAdd, "add_quest turn: the tagged file round-trips through WriteDialog/ReadDialog");
            Checks.Equal(1, readAfterAdd!.QuestExcerpts.Count, "one excerpt after the add_quest turn");
            Checks.Equal(addTurnTag, readAfterAdd.QuestExcerpts[0].QuestId,
                "the add_quest turn's excerpt is keyed by the turn's focused quest");
            Checks.Equal(2, readAfterAdd.QuestExcerpts[0].Turns.Count, "the player + npc pair lands in the excerpt");
            Checks.True(readAfterAdd.QuestExcerpts[0].Turns.All(t => t.QuestId == addTurnTag),
                "both persisted turns carry the focused quest tag");
            Checks.Equal(addLine, readAfterAdd.QuestExcerpts[0].Turns[1].Text, "the npc dialog line survives the store");

            // The §11.3 step 4 state: flags fire (the dive's D12 merge lives
            // in world.Flags) → EvaluateQuests promotes quest 1 to
            // ready_to_turn_in. The extended D7 focus rule still focuses it —
            // the M3 "active"-only predicate would return null here and drop
            // <quest_focus>, <recent_dialog> and the §13.5 tag for the
            // Ruler's completion conversation.
            WorldState fired = seamWorld;
            foreach (FlagDecl flag in arcStoryOne.Flags)
            {
                fired = QuestOps.SetFlag(fired, flag.Name);
            }

            WorldState ready = QuestOps.EvaluateQuests(seamArc, fired);
            Checks.Equal("ready_to_turn_in", ready.Quests.First(q => q.Id == storyOne.Id).Status,
                "§11.3 step 3: the flags promote quest 1 to ready_to_turn_in");
            string stepFourTag = FocusedQuestId(ready)!;
            Checks.Equal(storyOne.Id, stepFourTag,
                "§11.3 step 4: the focus rule (extended) still focuses the ready_to_turn_in quest");

            // The complete_quest turn: beside display_dialog, it completes
            // quest 1 (TurnIn: reward + story-successor unlock). The turn's
            // tag stays quest 1; the NEXT turn's focus moves to the successor.
            const string doneLine = "The ward is quiet at last — the next ruin calls you.";
            QuestActionContext doneCtx = new(
                Seed, PartyAverageLevel(party), seamArc, ready, seamInv);
            ExecutionOutcome doneOutcome = ActionExecutor.Execute(
                [new DisplayDialogAction(doneLine, ActionMood.Grim), new CompleteQuestAction(storyOne.Id)],
                ready, seamInv, onDisplayDialog: null, questContext: doneCtx);

            Checks.Equal(2, doneOutcome.Applied.Count, "complete_quest turn: display_dialog + complete_quest applied");
            Checks.Equal(0, doneOutcome.Rejected.Count, "complete_quest turn: nothing rejected");
            Checks.Equal("completed", doneOutcome.World.Quests.First(q => q.Id == storyOne.Id).Status,
                "quest 1 completes (TurnIn)");
            QuestEntry successor = doneOutcome.World.Quests.First(q => q.Id == arc.Quests[1].Id);
            Checks.Equal("active", successor.Status, "the story successor unlocks active (D1 auto-offer)");
            Checks.True(successor.Visible, "the story successor unlocks visible (D1 auto-offer)");
            Checks.Equal(seamInv.Gold + arcStoryOne.Reward.Gold, doneOutcome.Inventory.Gold,
                "the turn-in reward lands in the inventory");
            string successorTag = FocusedQuestId(doneOutcome.World)!;
            Checks.Equal(successor.Id, successorTag,
                "after the turn-in the focus moves to the unlocked story successor (completed quests excluded)");

            // Persist the step-4 exchange (tagged quest 1 — the quest it
            // completed) and the next turn (tagged with the successor — a NEW
            // excerpt). Both survive the store round-trip.
            file = DialogMemory.Append(
                readAfterAdd,
                new DialogTurn("player", "The warden is slain and the rubies are yours.", meta.Day + 1, stepFourTag),
                10, 20);
            file = DialogMemory.Append(
                file,
                new DialogTurn(npcId, doneLine, meta.Day + 1, stepFourTag),
                10, 20);
            repo.WriteDialog(summary.Id, file);
            DialogFile? readStepFour = repo.ReadDialog(summary.Id, npcId);
            Checks.NotNull(readStepFour, "the step-4 tagged file round-trips through WriteDialog/ReadDialog");
            QuestExcerpt storyOneExcerpt = readStepFour!.QuestExcerpts.Single(e => e.QuestId == storyOne.Id);
            Checks.Equal(4, storyOneExcerpt.Turns.Count,
                "the add_quest + complete_quest turns share the quest-1 excerpt (tag = the quest being discussed)");
            Checks.True(storyOneExcerpt.Turns.All(t => t.QuestId == storyOne.Id),
                "the step-4 turns keep the quest-1 tag through the store");

            file = DialogMemory.Append(
                readStepFour,
                new DialogTurn("player", "What lies in the next ruin?", meta.Day + 1, successorTag),
                10, 20);
            repo.WriteDialog(summary.Id, file);
            DialogFile? readNext = repo.ReadDialog(summary.Id, npcId);
            Checks.NotNull(readNext, "the successor-tagged turn round-trips through WriteDialog/ReadDialog");
            Checks.Equal(2, readNext!.QuestExcerpts.Count, "the successor turn opens a second excerpt (first-use order)");
            Checks.Equal(successor.Id, readNext.QuestExcerpts[1].QuestId,
                "the next turn's tag is the unlocked story successor");
            Checks.Equal(successorTag, readNext.QuestExcerpts[1].Turns[0].QuestId,
                "the successor tag survives the store round-trip");
        }
        finally
        {
            CleanupSeamTempRoot(root);
        }
    }

    // ---- Fixture helpers (hand-built records — no CampaignFactory, no temp root) ----

    /// <summary>
    /// The D7 focus rule with its M4 T4.2 extension, mirrored for the seam
    /// test: the FIRST visible quest in world order whose status is
    /// <c>active</c> or <c>ready_to_turn_in</c> — the identical predicate
    /// ContextBuilder.AppendQuestFocus / RaonDialogueEngine.FocusedQuestId /
    /// DialogScene.FindFocusQuest carry.
    /// </summary>
    private static string? FocusedQuestId(WorldState world)
    {
        foreach (QuestEntry entry in world.Quests)
        {
            if (entry.Visible && (entry.Status == "active" || entry.Status == "ready_to_turn_in"))
            {
                return entry.Id;
            }
        }

        return null;
    }

    /// <summary>The floor mean of the active party's levels (the ContextBuilder / DialogScene rule; 0 when empty).</summary>
    private static int PartyAverageLevel(PartyFile party)
    {
        if (party.Active.Count == 0)
        {
            return 0;
        }

        int sum = 0;
        foreach (Character character in party.Active)
        {
            sum += character.Level;
        }

        return sum / party.Active.Count;
    }

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (the M3 suite pattern — NOT created).</summary>
    private static string NewSeamTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-questactionseam-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the seam test's temp root if it exists.</summary>
    private static void CleanupSeamTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>The standing inventory: 100 gold, 0 shards, bone_dust ×2 (the ActionExecutorTests pattern).</summary>
    private static InventoryFile NewInventory() => new(100, 0, [new InventoryItem("bone_dust", 2)]);

    /// <summary>The summed stack quantity the inventory holds of <paramref name="itemId"/> (the house pattern).</summary>
    private static int Owned(InventoryFile inventory, string itemId) =>
        inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty);

    /// <summary>
    /// The turn-in fixture: a posted-turned-active side quest
    /// ("q_vault_probe" — the world entry active+visible, its declared
    /// flag fired: the §13.2 reading) + a story successor ("q_story_next"
    /// — hidden+invisible; a SIDE turn-in must NOT unlock it) + the
    /// standing inventory.
    /// </summary>
    private static (StoryArcFile Arc, WorldState World, InventoryFile Inventory) TurnInFixture() =>
        (
        new("ramparts",
        [
            new Quest(
                Id: "q_vault_probe",
                Title: "The Vault Probe",
                Description: "Open the vault and report back to the barkeep.",
                Kind: "side",
                Giver: "barkeep",
                Dungeon: "dg_crypt_01",
                Flags: [new FlagDecl("probe_vault_opened", FlagPurpose.Chest, "the vault flag")],
                Reward: new QuestReward(75, [new InventoryItem("bone_dust", 2)]),
                BossId: null,
                Status: "hidden",
                Visible: true,
                Floors: 2),
            new Quest(
                Id: "q_story_next",
                Title: "The Next Chapter",
                Description: "A story successor a side turn-in must not unlock.",
                Kind: "story",
                Giver: QuestOps.RulerGiverId,
                Dungeon: "dg_crypt_02",
                Flags: [new FlagDecl("story_next_lead", FlagPurpose.Door, "the story door")],
                Reward: new QuestReward(100, []),
                BossId: null,
                Status: "hidden",
                Visible: false,
                Floors: 1),
        ]),
        new(
            ["gate_opened", "probe_vault_opened"],
            [
                new QuestEntry("q_vault_probe", "active", true, "dg_crypt_01"),
                new QuestEntry("q_story_next", "hidden", false, "dg_crypt_02"),
            ],
            [
                new DungeonIndexEntry("dg_crypt_01", "crypt", 2, 3, "accessible"),
                new DungeonIndexEntry("dg_crypt_02", "crypt", 1, 3, "accessible"),
            ]),
        NewInventory());

    /// <summary>
    /// Runs <paramref name="action"/> expecting EXACTLY
    /// <typeparamref name="TException"/>, returning it for the
    /// named-reason assertions (a recorded failure — never a crash — on a
    /// miss; the ActionExecutorTests Throws pattern, extended with the
    /// throw itself).
    /// </summary>
    private static TException? ThrowsExact<TException>(Action action, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
            return null;
        }
        catch (TException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }
}
