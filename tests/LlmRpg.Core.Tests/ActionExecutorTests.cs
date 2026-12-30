using System.Text.Json;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

// Suite for the §13.2 action executor (T1.3): ordered execution, per-action
// rejection/isolation (§13.7's rule — "a bad take_item doesn't cancel the
// display_dialog beside it"), the D1 M3 handler scope (display_dialog
// callback / set_flag idempotence / give_item / take_item ownership re-check;
// the three quest-dungeon types rejected with the milestone reason), purity
// (inputs survive every call byte-identical — snapshot-checked), and
// determinism (same input → equal outcome — the JSON-compare precedent of
// ActionValidatorTests' InputsNeverMutatedAndDeterministic).
//
// Fixture pattern: HAND-BUILT records (the card's allowance) — no temp root,
// no CampaignFactory: the executor touches only WorldState.Flags and the
// InventoryFile, so a one-flag world and a 100-gold / 0-shard / bone_dust×2
// inventory carry every case. Bounds are asserted as deltas against the
// input records (never magic constants where derivable); the Detail/Reason
// formats are asserted verbatim (they are the pinned contract, the file
// header of ActionExecutor.cs documents them).

/// <summary>
/// Suite for the §13.2 action executor (T1.3 + M4 T2.3 seam swap):
/// set_flag appends once and a re-set is idempotent; give/take move the
/// records correctly (bounds as deltas); take_item of an unowned/over-held
/// item is Rejected while the neighbours survive; the Applied/Rejected
/// order mirrors the input order (every action lands in exactly one list);
/// the three quest types are rejected with the named context-less reason
/// when NO QuestActionContext rides the call, and EXECUTE through the
/// handler seam when it does (the M3 handlers beside them keep running, a
/// throwing quest action is isolated — D1's mixed-array rule); handler and
/// callback throws are isolated per-action; the inputs are never mutated;
/// the same input always produces the same outcome.
/// </summary>
public static class ActionExecutorTests
{
    public static void Run()
    {
        SetFlagAppendsOnceAndResetsAreIdempotent();
        GiveMovesTheRecordsCorrectly();
        TakeUnownedIsRejectedAndTheRestSurvives();
        OrderIsPreservedAcrossAppliedAndRejected();
        QuestTypesWithoutContextAreRejectedWhileDialogsFire();
        QuestTypesExecuteThroughTheSeamWithQuestContext();
        RejectedQuestActionDoesNotCancelItsDialogNeighbour();
        HandlerAndCallbackFailuresAreIsolated();
        EmptyInputYieldsUnchangedCopiesOut();
        NullArgumentsThrow();
        InputsNeverMutatedAndDeterministic();
    }

    // ---- Fixture helpers (hand-built records — no CampaignFactory) ----

    /// <summary>A world carrying only <paramref name="flags"/> (quests/dungeons empty — no M3 handler touches them).</summary>
    private static WorldState NewWorld(params string[] flags) => new([.. flags], [], []);

    /// <summary>The standing inventory: 100 gold, 0 shards, one bone_dust ×2 stack (a catalog treasure — ItemCatalog id).</summary>
    private static InventoryFile NewInventory() => new(100, 0, [new InventoryItem("bone_dust", 2)]);

    /// <summary>The summed stack quantity the inventory holds of <paramref name="itemId"/> (the ownership bound's catalog branch).</summary>
    private static int Owned(InventoryFile inventory, string itemId) =>
        inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty);

    /// <summary>The joined flag list — the house list-comparison pattern (ActionValidatorTests).</summary>
    private static string FlagsKey(WorldState world) => string.Join("|", world.Flags);

    /// <summary>The joined item-stack list (id:qty rows) — the inventory-snapshot pattern.</summary>
    private static string ItemsKey(InventoryFile inventory) =>
        string.Join("|", inventory.Items.Select(item => $"{item.ItemId}:{item.Qty}"));

    /// <summary>A hand-built A.3-shaped add_quest (the context-less rejection's payload — no quest context rides the call).</summary>
    private static AddQuestAction NewAddQuest() =>
        new(new QuestSpec(
            "The Amber Rubies",
            "Recover three amber rubies from the chest in the Forgotten Crypts.",
            "dg_crypt_01",
            null,
            [],
            new QuestReward(0, []),
            null));

    /// <summary>
    /// The seam fixture (M4 T2.3): a quest context over the suite's
    /// hand-built world/inventory pattern — ONE turn-in-able side quest
    /// ("q_vault_probe": the world entry active+visible, its declared flag
    /// fired — the §13.2 reading QuestOps.TurnIn accepts), its dungeon
    /// indexed (the NN-scan floor), party level 3, campaign seed 4242.
    /// The context's World/Inv ARE the Execute call's world/inventory —
    /// the one-snapshot wiring the handler contract documents.
    /// </summary>
    private static QuestActionContext NewQuestContext() => new(
        CampaignSeed: 4242,
        PartyAvgLevel: 3,
        Arc: new StoryArcFile(
            "ramparts",
            [
                new Quest(
                    Id: "q_vault_probe",
                    Title: "The Vault Probe",
                    Description: "A side-quest fixture for the seam tests.",
                    Kind: "side",
                    Giver: "barkeep",
                    Dungeon: "dg_crypt_01",
                    Flags: [new FlagDecl("probe_vault_opened", FlagPurpose.Chest, "the vault flag")],
                    Reward: new QuestReward(75, [new InventoryItem("bone_dust", 2)]),
                    BossId: null,
                    Status: "hidden",
                    Visible: true,
                    Floors: 2),
            ]),
        World: new WorldState(
            ["gate_opened", "probe_vault_opened"],
            [new QuestEntry("q_vault_probe", "active", true, "dg_crypt_01")],
            [new DungeonIndexEntry("dg_crypt_01", "crypt", 2, 3, "accessible")]),
        Inv: NewInventory());

    /// <summary>
    /// A hand-built INLINE add_quest (dungeon "new" + the carve spec — the
    /// §13.2 new_dungeon block; the flag name stays outside the fixture
    /// quest's declared set — no campaign-wide collision, D4).
    /// </summary>
    private static AddQuestAction NewInlineAddQuest() =>
        new(new QuestSpec(
            "The Seam Probe",
            "Probe the freshly carved wing of the crypts.",
            "new",
            new NewDungeonSpec("crypt", 2),
            [new QuestFlagSpec("seam_chest_relic", FlagPurpose.Chest, "the suite's seam chest")],
            new QuestReward(40, [new InventoryItem("bone_dust", 1)]),
            null));

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// (the ActionValidatorTests pattern — a missing throw or a different type
    /// is recorded as a failure, never crashes the suite run).
    /// </summary>
    private static void Throws<TException>(Action action, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException)
        {
            // Expected — nothing to assert.
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---- The handlers (§13.2 / D1) ----

    /// <summary>
    /// set_flag: the first set appends; a re-set of the SAME flag (within one
    /// array AND across two calls) is idempotent — Applied with the
    /// "already set" Detail, no duplicate append. Two distinct flags land in
    /// input order. The input world survives untouched.
    /// </summary>
    private static void SetFlagAppendsOnceAndResetsAreIdempotent()
    {
        WorldState world = NewWorld("gate_opened");
        GameAction[] actions =
        [
            new SetFlagAction("bran_gave_frost_salve", new FlagValue(true, null)),
            new SetFlagAction("bran_gave_frost_salve", new FlagValue(false, null)), // re-set — idempotent
            new SetFlagAction("crypt_vault_opened", new FlagValue(true, null)),
        ];

        ExecutionOutcome outcome = ActionExecutor.Execute(actions, world, NewInventory());

        Checks.Equal(3, outcome.Applied.Count, "every set_flag is Applied (the re-set included)");
        Checks.Equal(0, outcome.Rejected.Count, "no set_flag is rejected");
        Checks.Equal("flag 'bran_gave_frost_salve' set", outcome.Applied[0].Detail, "the first set appends");
        Checks.Equal("flag 'bran_gave_frost_salve' already set", outcome.Applied[1].Detail, "a re-set says 'already set'");
        Checks.Equal("flag 'crypt_vault_opened' set", outcome.Applied[2].Detail, "a distinct flag appends");
        Checks.Equal("gate_opened|bran_gave_frost_salve|crypt_vault_opened", FlagsKey(outcome.World),
            "the flags append once each, in input order");
        Checks.Equal("gate_opened", FlagsKey(world), "the input world survives untouched");
        Checks.True(!ReferenceEquals(outcome.World, world), "the outcome world is a NEW instance");
        Checks.True(!ReferenceEquals(outcome.World.Flags, world.Flags), "the outcome Flags is a NEW list");

        // The re-set across two calls — idempotent against the outcome's world.
        ExecutionOutcome again = ActionExecutor.Execute([actions[0]], outcome.World, outcome.Inventory);
        Checks.Equal("flag 'bran_gave_frost_salve' already set", again.Applied[0].Detail,
            "a re-set across calls is idempotent");
        Checks.Equal("gate_opened|bran_gave_frost_salve|crypt_vault_opened", FlagsKey(again.World),
            "the re-set adds no duplicate");
    }

    /// <summary>
    /// give_item: gold and shards move the currency records by exactly the
    /// qty (bounds as deltas); a catalog id merges into the held stack
    /// (InventoryOps semantics) and a new id appends. The Detail lines are
    /// the pinned formats. The input inventory survives untouched.
    /// </summary>
    private static void GiveMovesTheRecordsCorrectly()
    {
        InventoryFile inventory = new(100, 5, [new InventoryItem("bone_dust", 2)]);
        int goldBefore = inventory.Gold;
        int shardsBefore = inventory.AmberShards;
        int boneDustBefore = Owned(inventory, "bone_dust");
        string itemsBefore = ItemsKey(inventory);

        ExecutionOutcome outcome = ActionExecutor.Execute(
            [
                new GiveItemAction("gold", 50),
                new GiveItemAction("shards", 3),
                new GiveItemAction("bone_dust", 2),  // the id is held — merges into the stack
                new GiveItemAction("amber_ruby", 1), // a new id — appends
            ],
            NewWorld(), inventory);

        Checks.Equal(4, outcome.Applied.Count, "all four gives are Applied");
        Checks.Equal(0, outcome.Rejected.Count, "no give is rejected");
        Checks.Equal("gold +50", outcome.Applied[0].Detail, "the gold Detail format");
        Checks.Equal("shards +3", outcome.Applied[1].Detail, "the shards Detail format");
        Checks.Equal("item 'bone_dust' ×2 added", outcome.Applied[2].Detail, "the catalog Detail format");
        Checks.Equal("item 'amber_ruby' ×1 added", outcome.Applied[3].Detail, "the appended-id Detail format");

        Checks.Equal(goldBefore + 50, outcome.Inventory.Gold, "gold moved by exactly the qty");
        Checks.Equal(shardsBefore + 3, outcome.Inventory.AmberShards, "shards moved by exactly the qty");
        Checks.Equal(boneDustBefore + 2, Owned(outcome.Inventory, "bone_dust"), "the held stack merged (summed)");
        Checks.Equal(1, Owned(outcome.Inventory, "amber_ruby"), "the new id appended");
        Checks.Equal(inventory.Items.Count + 1, outcome.Inventory.Items.Count,
            "the merge kept its stack, only the new id appended a row");
        Checks.True(!ReferenceEquals(outcome.Inventory, inventory), "the outcome inventory is a NEW instance");

        Checks.Equal(goldBefore, inventory.Gold, "the input gold survives");
        Checks.Equal(shardsBefore, inventory.AmberShards, "the input shards survive");
        Checks.Equal(itemsBefore, ItemsKey(inventory), "the input stacks survive");
    }

    /// <summary>
    /// take_item: the defensive ownership re-check — an over-held gold take
    /// and an unowned catalog take are Rejected with the pinned reason
    /// (naming the owned count), while the display_dialogs beside them and a
    /// later in-bounds take all survive (§13.7's rule). A partial take
    /// reduces the stack; a full take drops it. The input survives.
    /// </summary>
    private static void TakeUnownedIsRejectedAndTheRestSurvives()
    {
        InventoryFile inventory = NewInventory(); // 100 gold, 0 shards, bone_dust ×2
        DisplayDialogAction first = new("Aye, the crypts stir at night.");
        DisplayDialogAction second = new("Take what you can carry.");
        List<DisplayDialogAction> delivered = [];

        ExecutionOutcome outcome = ActionExecutor.Execute(
            [
                first,
                new TakeItemAction("gold", 150),       // owns 100 — rejected
                new TakeItemAction("ember_dust", 1),   // unowned catalog treasure — rejected
                second,
                new TakeItemAction("bone_dust", 2),    // owned — succeeds (the stack empties)
            ],
            NewWorld(), inventory, dialog => delivered.Add(dialog));

        Checks.Equal(3, outcome.Applied.Count, "the two dialogs and the in-bounds take survive");
        Checks.Equal(2, outcome.Rejected.Count, "the two over-held takes are rejected");
        Checks.True(ReferenceEquals(first, outcome.Applied[0].Action), "Applied[0] is the first dialog");
        Checks.True(ReferenceEquals(second, outcome.Applied[1].Action), "Applied[1] is the second dialog");
        Checks.Equal("item 'bone_dust' ×2 taken", outcome.Applied[2].Detail, "the successful take's Detail");
        Checks.Equal("take_item qty 150 exceeds the 100 owned", outcome.Rejected[0].Reason,
            "the over-held gold reason names the owned count");
        Checks.Equal("take_item qty 1 exceeds the 0 owned", outcome.Rejected[1].Reason,
            "the unowned-item reason names the owned count");
        Checks.Equal(2, delivered.Count, "both dialogs beside the rejects fired");
        Checks.True(ReferenceEquals(first, delivered[0]) && ReferenceEquals(second, delivered[1]),
            "the callback saw the dialogs in array order");

        Checks.Equal(100, outcome.Inventory.Gold, "the rejected takes moved no gold");
        Checks.Equal(0, outcome.Inventory.Items.Count, "the emptied stack was dropped");
        Checks.Equal(100, inventory.Gold, "the input gold survives");
        Checks.Equal("bone_dust:2", ItemsKey(inventory), "the input stacks survive");

        // The partial take — the stack reduces, it does not drop.
        InventoryFile partial = new(0, 0, [new InventoryItem("bone_dust", 3)]);
        ExecutionOutcome half = ActionExecutor.Execute([new TakeItemAction("bone_dust", 1)], NewWorld(), partial);
        Checks.Equal("item 'bone_dust' ×1 taken", half.Applied[0].Detail, "the partial take's Detail");
        Checks.Equal(2, Owned(half.Inventory, "bone_dust"), "the partial take reduced the stack");
        Checks.Equal(3, Owned(partial, "bone_dust"), "the partial take's input survives");
    }

    /// <summary>
    /// Ordering (§13.2 "executed in order"): a mixed array of sound and
    /// rejected actions keeps the input order — the Applied list mirrors the
    /// sound subsequence, the Rejected list the unsound one, and every input
    /// action lands in exactly one list (the invariant).
    /// </summary>
    private static void OrderIsPreservedAcrossAppliedAndRejected()
    {
        DisplayDialogAction d0 = new("The gate groans open.");
        SetFlagAction f1 = new("alpha_flag", new FlagValue(true, null));
        GiveItemAction g2 = new("gold", 10);
        AddQuestAction q3 = NewAddQuest();
        DisplayDialogAction d4 = new("The salve is yours.");
        TakeItemAction t5 = new("gold", 999); // owns 100 — rejected
        SetFlagAction f6 = new("beta_flag", new FlagValue(true, null));
        CreateDungeonAction c7 = new("crypt", 2, null);
        CompleteQuestAction x8 = new("q_amber_rubies");
        DisplayDialogAction d9 = new("Farewell, adventurer.");
        GameAction[] actions = [d0, f1, g2, q3, d4, t5, f6, c7, x8, d9];

        ExecutionOutcome outcome = ActionExecutor.Execute(actions, NewWorld(), NewInventory());

        Checks.Equal(6, outcome.Applied.Count, "six actions applied");
        Checks.Equal(4, outcome.Rejected.Count, "four actions rejected");
        Checks.Equal(actions.Length, outcome.Applied.Count + outcome.Rejected.Count,
            "every input action lands in exactly one list");

        GameAction[] expectedApplied = [d0, f1, g2, d4, f6, d9];
        GameAction[] expectedRejected = [q3, t5, c7, x8];
        for (int i = 0; i < expectedApplied.Length; i++)
        {
            Checks.True(ReferenceEquals(expectedApplied[i], outcome.Applied[i].Action),
                $"Applied[{i}] is input position {Array.IndexOf(actions, expectedApplied[i])}");
        }

        for (int i = 0; i < expectedRejected.Length; i++)
        {
            Checks.True(ReferenceEquals(expectedRejected[i], outcome.Rejected[i].Action),
                $"Rejected[{i}] is input position {Array.IndexOf(actions, expectedRejected[i])}");
        }

        Checks.Equal("alpha_flag|beta_flag", FlagsKey(outcome.World), "the flags appended in input order");
        Checks.Equal(110, outcome.Inventory.Gold, "the give applied, the rejected take moved nothing");
    }

    /// <summary>
    /// M4 T2.3 — the context-less bound: with NO QuestActionContext riding
    /// the call, add_quest / create_dungeon / complete_quest are Rejected
    /// with the named reason ("{type} requires quest context" — the M3
    /// milestone wording is gone; the types EXECUTE through the seam when
    /// the context rides, pinned below) while the display_dialogs beside
    /// them still fire, in order. The rejects leave NO partial state
    /// behind, and the quest path's trailing outcome fields carry their
    /// defaults (the M3 pass-through shape).
    /// </summary>
    private static void QuestTypesWithoutContextAreRejectedWhileDialogsFire()
    {
        WorldState world = NewWorld("gate_opened");
        InventoryFile inventory = NewInventory();
        DisplayDialogAction first = new("The guild book is open.");
        DisplayDialogAction last = new("Come back with the rubies.");
        List<DisplayDialogAction> delivered = [];

        ExecutionOutcome outcome = ActionExecutor.Execute(
            [
                first,
                NewAddQuest(),
                new CreateDungeonAction("crypt", 2, "The Sunken Catacombs"),
                new CompleteQuestAction("q_amber_rubies"),
                last,
            ],
            world, inventory, dialog => delivered.Add(dialog));

        Checks.Equal(2, outcome.Applied.Count, "only the two dialogs applied");
        Checks.True(ReferenceEquals(first, outcome.Applied[0].Action) && ReferenceEquals(last, outcome.Applied[1].Action),
            "the dialogs applied around the three rejects, in order");
        Checks.Equal(3, outcome.Rejected.Count, "the three quest types are rejected");
        Checks.Equal("add_quest requires quest context", outcome.Rejected[0].Reason, "the add_quest context-less reason");
        Checks.Equal("create_dungeon requires quest context", outcome.Rejected[1].Reason, "the create_dungeon context-less reason");
        Checks.Equal("complete_quest requires quest context", outcome.Rejected[2].Reason, "the complete_quest context-less reason");
        Checks.Equal(2, delivered.Count, "the dialogs beside the rejects fired");
        Checks.True(ReferenceEquals(first, delivered[0]) && ReferenceEquals(last, delivered[1]),
            "the callback saw the dialogs in array order");

        // No partial state from the rejects.
        Checks.Equal("gate_opened", FlagsKey(outcome.World), "the rejects appended no flag");
        Checks.Equal(100, outcome.Inventory.Gold, "the rejects moved no gold");
        Checks.Equal("bone_dust:2", ItemsKey(outcome.Inventory), "the rejects touched no stack");
        Checks.True(outcome.Arc is null, "the context-less run carries no arc (unchanged — the default)");
        Checks.True(outcome.DungeonWrites is { Count: 0 }, "the context-less run wrote no dungeons");
        Checks.Equal("gate_opened", FlagsKey(world), "the input world survives");
        Checks.Equal(100, inventory.Gold, "the input inventory survives");
    }

    /// <summary>
    /// M4 T2.3 — the seam swap itself: with a QuestActionContext riding
    /// the call, the three quest types EXECUTE through
    /// <see cref="QuestActionHandler"/> (no milestone rejects left) while
    /// the M3 handlers beside them keep running (set_flag/give/take — D10
    /// never rebuilds them). The working state threads through the quest
    /// actions (the NN scan grows past the inline carve), the outcome
    /// carries the evolved arc + the accumulated DungeonWrites (the
    /// bound file vs the UNBOUND standalone carve), and every quest
    /// Detail is the handler's pinned summary line. The inputs survive
    /// untouched (purity — JSON snapshots).
    /// </summary>
    private static void QuestTypesExecuteThroughTheSeamWithQuestContext()
    {
        QuestActionContext context = NewQuestContext();
        WorldState world = context.World;
        InventoryFile inventory = context.Inv;
        string worldBefore = JsonSerializer.Serialize(world);
        string inventoryBefore = JsonSerializer.Serialize(inventory);
        string arcBefore = JsonSerializer.Serialize(context.Arc);

        DisplayDialogAction first = new("The board by the door has fresh paper.");
        DisplayDialogAction last = new("The crypt grows another wing.");
        List<DisplayDialogAction> delivered = [];

        ExecutionOutcome outcome = ActionExecutor.Execute(
            [
                first,
                new SetFlagAction("seam_lore_flag", new FlagValue(true, null)),
                NewInlineAddQuest(),                        // "new" → carve + bind + index append
                new CreateDungeonAction("crypt", 2, "The Sunken Catacombs"), // standalone — unbound
                new GiveItemAction("gold", 10),
                new TakeItemAction("bone_dust", 1),
                new CompleteQuestAction("q_vault_probe"),  // active + all flags fired (§13.2 reading)
                last,
            ],
            world, inventory, delivered.Add, context);

        Checks.Equal(8, outcome.Applied.Count, "every action applied — the quest types included");
        Checks.Equal(0, outcome.Rejected.Count, "no rejection — the context rides");
        Checks.Equal("dialog delivered", outcome.Applied[0].Detail, "the first dialog's Detail");
        Checks.Equal("flag 'seam_lore_flag' set", outcome.Applied[1].Detail, "the set_flag beside the quest types ran");
        Checks.Equal("Quest 'The Seam Probe' added (q_the_seam_probe) — dungeon 'dg_crypt_02' carved and bound.",
            outcome.Applied[2].Detail, "the add_quest Detail (the NN scan grew past the fixture's dg_crypt_01)");
        Checks.Equal("Dungeon 'dg_crypt_03' carved — 2 floors at level 3.",
            outcome.Applied[3].Detail, "the create_dungeon Detail (the index grew past the inline carve)");
        Checks.Equal("gold +10", outcome.Applied[4].Detail, "the give beside the quest types ran");
        Checks.Equal("item 'bone_dust' ×1 taken", outcome.Applied[5].Detail, "the take beside the quest types ran");
        Checks.Equal("Quest 'q_vault_probe' completed — reward granted.",
            outcome.Applied[6].Detail, "the complete_quest Detail");
        Checks.Equal("dialog delivered", outcome.Applied[7].Detail, "the last dialog's Detail");

        Checks.Equal(2, delivered.Count, "both dialogs fired");
        Checks.True(ReferenceEquals(first, delivered[0]) && ReferenceEquals(last, delivered[1]),
            "the callback saw the dialogs in array order");

        // The working state threaded: the flag appended, the quest types
        // evolved the records, the reward landed.
        Checks.Equal("gate_opened|probe_vault_opened|seam_lore_flag", FlagsKey(outcome.World),
            "the flags appended in input order (the quest path preserved them)");
        Checks.Equal(185, outcome.Inventory.Gold, "the give moved +10, the turn-in reward +75");
        Checks.Equal(3, Owned(outcome.Inventory, "bone_dust"), "the take reduced, the reward granted (+2)");
        Checks.NotNull(outcome.Arc, "the add_quest evolved the arc");
        Checks.Equal(2, outcome.Arc!.Quests.Count, "the fixture quest + the seam quest");
        Quest seamQuest = outcome.Arc!.Quests[^1];
        Checks.Equal("q_the_seam_probe", seamQuest.Id, "the engine-assigned id (D3 — the title slug, article kept)");
        Checks.Equal("side", seamQuest.Kind, "the pinned kind (D5)");
        Checks.Equal("barkeep", seamQuest.Giver, "the pinned giver (§7's tavern row)");
        Checks.Equal("dg_crypt_02", seamQuest.Dungeon, "the assigned dungeon id (D6 — NN 02)");
        Checks.Equal("hidden", seamQuest.Status, "the D1 birth state (posted side)");
        Checks.True(seamQuest.Visible, "the D1 birth state (visible)");
        Checks.Equal(2, outcome.World.Quests.Count, "the world echoes appended");
        Checks.Equal("completed", outcome.World.Quests[0].Status, "the turn-in flipped the fixture entry");
        Checks.Equal(3, outcome.World.Dungeons.Count, "the fixture row + the inline carve + the standalone carve");
        Checks.NotNull(outcome.DungeonWrites, "the quest path carries the writes");
        Checks.Equal(2, outcome.DungeonWrites!.Count, "the inline carve + the standalone carve");
        Checks.Equal("dungeons/dg_crypt_02.json", outcome.DungeonWrites![0].Path, "the inline write path");
        Checks.Equal(1, outcome.DungeonWrites![0].File.Flags.Count, "the inline file carries the bound flag placement");
        Checks.Equal("dungeons/dg_crypt_03.json", outcome.DungeonWrites![1].Path, "the standalone write path");
        Checks.Equal("The Sunken Catacombs", outcome.DungeonWrites![1].File.Name, "the standalone file carries the action's name");
        Checks.Equal(0, outcome.DungeonWrites![1].File.Flags.Count, "the standalone carve is UNBOUND (no flag placements)");

        // Purity — the inputs survived byte-identical.
        Checks.True(!ReferenceEquals(outcome.World, world), "the outcome world is a NEW instance");
        Checks.Equal(worldBefore, JsonSerializer.Serialize(world), "Execute never mutates the world");
        Checks.Equal(inventoryBefore, JsonSerializer.Serialize(inventory), "Execute never mutates the inventory");
        Checks.Equal(arcBefore, JsonSerializer.Serialize(context.Arc), "the context arc snapshot survives");
    }

    /// <summary>
    /// M4 T2.3 — a quest action that THROWS (an unknown quest id — the
    /// TurnIn KeyNotFoundException) is isolated per-action: the
    /// RejectedAction summarizes the named reason while the
    /// display_dialogs beside it still fire and the SOUND quest action
    /// after it still executes (D1's mixed-array rule — "a bad take_item
    /// doesn't cancel the display_dialog beside it").
    /// </summary>
    private static void RejectedQuestActionDoesNotCancelItsDialogNeighbour()
    {
        QuestActionContext context = NewQuestContext();
        DisplayDialogAction first = new("The warden's ledger lies.");
        DisplayDialogAction second = new("Try the sealed door again.");
        List<DisplayDialogAction> delivered = [];

        ExecutionOutcome outcome = ActionExecutor.Execute(
            [
                first,
                new CompleteQuestAction("q_does_not_exist"), // unknown — throws, isolated
                new CompleteQuestAction("q_vault_probe"),    // turn-in-able — survives
                second,
            ],
            context.World, context.Inv, delivered.Add, context);

        Checks.Equal(3, outcome.Applied.Count, "the two dialogs + the sound turn-in applied");
        Checks.Equal(1, outcome.Rejected.Count, "the unknown quest is the only reject");
        Checks.True(ReferenceEquals(first, delivered[0]) && ReferenceEquals(second, delivered[1]),
            "the callback saw the dialogs in array order (the reject cancelled neither)");
        Checks.True(outcome.Rejected[0].Reason.Contains("KeyNotFoundException", StringComparison.Ordinal)
            && outcome.Rejected[0].Reason.Contains("q_does_not_exist", StringComparison.Ordinal),
            $"the reason summarizes the named throw ('{outcome.Rejected[0].Reason}')");
        Checks.Equal("Quest 'q_vault_probe' completed — reward granted.", outcome.Applied[1].Detail,
            "the sound turn-in after the reject executed");
        Checks.Equal(175, outcome.Inventory.Gold, "the turn-in reward landed (100 + 75)");
    }

    /// <summary>
    /// Per-action isolation (§13.2): a THROWING dialog callback becomes ONE
    /// RejectedAction (the exception summarized) while the rest of the array
    /// keeps executing — the next dialog still fires; the null-callback no-op
    /// and the defensive bounds (qty ≤ 0, an unknown catalog id on a
    /// hand-built array) reject without crashing the loop.
    /// </summary>
    private static void HandlerAndCallbackFailuresAreIsolated()
    {
        // A throwing callback — the guard around the invocation keeps the loop alive.
        DisplayDialogAction first = new("First line.");
        DisplayDialogAction second = new("Second line.");
        List<DisplayDialogAction> delivered = [];
        ExecutionOutcome throwing = ActionExecutor.Execute(
            [first, new SetFlagAction("salve_given", new FlagValue(true, null)), second],
            NewWorld(), NewInventory(),
            dialog =>
            {
                delivered.Add(dialog);
                if (delivered.Count == 1)
                {
                    throw new InvalidOperationException("the typewriter buffer is full");
                }
            });

        Checks.Equal(1, throwing.Rejected.Count, "the throwing dialog is the only reject");
        Checks.True(ReferenceEquals(first, throwing.Rejected[0].Action), "the rejected action is the first dialog");
        Checks.True(throwing.Rejected[0].Reason.Contains("InvalidOperationException", StringComparison.Ordinal)
            && throwing.Rejected[0].Reason.Contains("the typewriter buffer is full", StringComparison.Ordinal),
            $"the reason summarizes the exception ('{throwing.Rejected[0].Reason}')");
        Checks.Equal(2, throwing.Applied.Count, "the rest of the array survived");
        Checks.True(throwing.Applied[0].Action is SetFlagAction, "the set_flag beside the throw applied");
        Checks.True(ReferenceEquals(second, throwing.Applied[1].Action), "the dialog after the throw still fired");
        Checks.Equal(2, delivered.Count, "the callback ran for both dialogs (the throw did not abort the loop)");
        Checks.Equal("salve_given", FlagsKey(throwing.World), "the flag beside the throw appended");

        // The null callback — the line is an Applied no-op (the documented
        // contract: the executor's job ends at the callback boundary).
        ExecutionOutcome noSink = ActionExecutor.Execute(
            [new DisplayDialogAction("Nobody is listening.")], NewWorld(), NewInventory());
        Checks.Equal(1, noSink.Applied.Count, "a null-callback dialog is Applied");
        Checks.Equal("dialog delivered", noSink.Applied[0].Detail, "the null-callback Detail");
        Checks.Equal(0, noSink.Rejected.Count, "the null-callback dialog is not rejected");

        // The defensive bounds — a hand-built qty ≤ 0 and an unknown catalog
        // id reject per-action (the throw path), the state untouched.
        WorldState world = NewWorld();
        InventoryFile inventory = NewInventory();
        ExecutionOutcome zeroQty = ActionExecutor.Execute([new GiveItemAction("gold", 0)], world, inventory);
        Checks.Equal(0, zeroQty.Applied.Count, "a qty-0 give is rejected");
        Checks.Equal(1, zeroQty.Rejected.Count, "the qty-0 give is the only reject");
        Checks.True(zeroQty.Rejected[0].Reason.Contains("ArgumentOutOfRangeException", StringComparison.Ordinal)
            && zeroQty.Rejected[0].Reason.Contains("at least 1", StringComparison.Ordinal),
            $"the bound reason names the exception and the bound ('{zeroQty.Rejected[0].Reason}')");
        Checks.Equal(100, zeroQty.Inventory.Gold, "the rejected give moved no gold");

        ExecutionOutcome unknown = ActionExecutor.Execute([new GiveItemAction("sealed_letter", 1)], world, inventory);
        Checks.Equal(0, unknown.Applied.Count, "an unknown-id give is rejected");
        Checks.True(unknown.Rejected[0].Reason.Contains("KeyNotFoundException", StringComparison.Ordinal)
            && unknown.Rejected[0].Reason.Contains("sealed_letter", StringComparison.Ordinal),
            $"the unknown-id reason summarizes the catalog throw ('{unknown.Rejected[0].Reason}')");
        Checks.Equal("bone_dust:2", ItemsKey(unknown.Inventory), "the rejected give touched no stack");
    }

    /// <summary>
    /// The empty/null input contract: an empty array yields unchanged copies
    /// out with empty lists (the NEW world instance, the copied Flags list;
    /// the inventory — no op composed — is the documented input pass-through,
    /// immutable and never mutated).
    /// </summary>
    private static void EmptyInputYieldsUnchangedCopiesOut()
    {
        WorldState world = NewWorld("gate_opened");
        InventoryFile inventory = NewInventory();
        string flagsBefore = FlagsKey(world);
        string itemsBefore = ItemsKey(inventory);

        ExecutionOutcome outcome = ActionExecutor.Execute([], world, inventory);

        Checks.Equal(0, outcome.Applied.Count, "no actions applied");
        Checks.Equal(0, outcome.Rejected.Count, "no actions rejected");
        Checks.True(!ReferenceEquals(outcome.World, world), "the outcome world is a NEW instance");
        Checks.True(!ReferenceEquals(outcome.World.Flags, world.Flags), "the Flags list was copied");
        Checks.Equal(flagsBefore, FlagsKey(outcome.World), "the flags came out unchanged");
        Checks.True(ReferenceEquals(outcome.Inventory, inventory),
            "with no op composed the inventory is the documented input pass-through");
        Checks.Equal(flagsBefore, FlagsKey(world), "the input world survives");
        Checks.Equal(itemsBefore, ItemsKey(inventory), "the input inventory survives");
    }

    /// <summary>
    /// The programmer-error guards: a null actions list, world or inventory
    /// throws ArgumentNullException (the validator's null-guards precedent —
    /// never model input; model input degrades per-action instead).
    /// </summary>
    private static void NullArgumentsThrow()
    {
        WorldState world = NewWorld();
        InventoryFile inventory = NewInventory();

        Throws<ArgumentNullException>(
            () => ActionExecutor.Execute(null!, world, inventory), "a null actions list");
        Throws<ArgumentNullException>(
            () => ActionExecutor.Execute([], null!, inventory), "a null world");
        Throws<ArgumentNullException>(
            () => ActionExecutor.Execute([], world, null!), "a null inventory");
    }

    /// <summary>
    /// The card's purity + determinism checks: a mixed array (every handler
    /// type — sound and rejecting) runs twice against the SAME inputs; the
    /// two outcomes serialize identically (the list-equality precedent of
    /// ActionValidatorTests), and the inputs survive both runs byte-identical
    /// (JSON snapshots of the world and the inventory).
    /// </summary>
    private static void InputsNeverMutatedAndDeterministic()
    {
        WorldState world = NewWorld("gate_opened");
        InventoryFile inventory = NewInventory();
        string worldBefore = JsonSerializer.Serialize(world);
        string inventoryBefore = JsonSerializer.Serialize(inventory);

        GameAction[] actions =
        [
            new DisplayDialogAction("Aye, the crypts stir at night."),
            new SetFlagAction("bran_gave_frost_salve", new FlagValue(true, null)),
            new GiveItemAction("gold", 50),
            new GiveItemAction("bone_dust", 2),
            new TakeItemAction("bone_dust", 1),
            NewAddQuest(),                                          // contextless — rejected
            new TakeItemAction("gold", 999),                        // over-held — rejected
            new DisplayDialogAction("Take this salve."),
        ];

        List<DisplayDialogAction> firstDelivered = [];
        List<DisplayDialogAction> secondDelivered = [];
        ExecutionOutcome first = ActionExecutor.Execute(actions, world, inventory, firstDelivered.Add);
        ExecutionOutcome second = ActionExecutor.Execute(actions, world, inventory, secondDelivered.Add);

        Checks.Equal(6, first.Applied.Count, "the mixed array applies six actions");
        Checks.Equal(2, first.Rejected.Count, "the mixed array rejects two");
        Checks.Equal(
            JsonSerializer.Serialize(first), JsonSerializer.Serialize(second),
            "the same input produces an identical outcome (JSON)");
        for (int i = 0; i < first.Applied.Count; i++)
        {
            Checks.Equal(first.Applied[i].Detail, second.Applied[i].Detail, $"determinism: Applied[{i}] Detail");
        }

        for (int i = 0; i < first.Rejected.Count; i++)
        {
            Checks.Equal(first.Rejected[i].Reason, second.Rejected[i].Reason, $"determinism: Rejected[{i}] Reason");
        }

        Checks.Equal(firstDelivered.Count, secondDelivered.Count, "determinism: the callback fired equally");
        Checks.True(ReferenceEquals(firstDelivered[0], secondDelivered[0]), "determinism: the same dialog first");

        // Purity — the inputs survived both runs byte-identical.
        Checks.Equal(worldBefore, JsonSerializer.Serialize(world), "Execute never mutates the world");
        Checks.Equal(inventoryBefore, JsonSerializer.Serialize(inventory), "Execute never mutates the inventory");
        Checks.Equal("gate_opened|bran_gave_frost_salve", FlagsKey(first.World), "the first run appended its flag");
        Checks.Equal("gate_opened", FlagsKey(world), "the input world's flags are untouched");
        Checks.Equal(150, first.Inventory.Gold, "the first run moved gold by the give's qty");
        Checks.Equal(100, inventory.Gold, "the input gold is untouched");
    }
}
