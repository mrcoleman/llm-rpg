using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;

namespace LlmRpg.Core.Tests;

// Suite encoding the M3 acceptance gate's HEADLESS half (T4.1 — the §20 M3
// row "Conversations in character; hints reference real dungeon state; <5%
// invalid after repair" + §18 Core testing): every check drives Core
// DIRECTLY — no CLI, no window, no model — over a REAL seeded campaign
// (CampaignFactory) on Guid-named temp roots under Path.GetTempPath()/
// opencode (created/cleaned per section) — the real data dir is NEVER
// touched. The inference-side halves (grammar validity, context caps, the
// <5% invalid-after-repair measurement) live in the golden harness
// (tests/LlmRpg.Inference.Headless — T2.1–T2.8); this suite encodes the
// Core-side gate end-to-end, which no unit suite does (they drive hand-built
// records one layer at a time).
//
// The four sections (the T4.1 card's Do list, one private method per item):
//   1. ActionProtocolLoop — a recorded-style action array (§13.2's A.3
//      shape, every id DERIVED from the fixture) over the seeded campaign:
//      parse → ActionValidator.Validate → ActionExecutor.Execute with a
//      recording dialog callback. The sound actions land (the flag in the
//      NEW world's Flags, gold moved per the live tables); the invalid
//      take_item (the owned-check bound — an item the party does not own) is
//      rejected and the SOUND REST SURVIVES and executes (D1's mixed-array
//      rule — "a bad take_item doesn't cancel the display_dialog beside
//      it"); the display_dialog lines arrive in array order;
//      Applied.Count + Rejected.Count == the executed count; and the three
//      quest types pass validation but are REJECTED at execution with the
//      named context-less reason ("{type} requires quest context" — the
//      loop's Execute call carries no QuestActionContext; M4 T2.3 swapped
//      the milestone rejects for the handler seam).
//   2. RealStateSemantics — ids from the fixture's REAL dungeon/quest/flag/
//      theme/item sets validate CLEAN; the R6 hallucination corpus
//      (fabricated item/dungeon/quest/theme/boss ids) is rejected with named
//      errors — the "hints reference real dungeon state" guarantee on the
//      validation side (D13).
//   3. DialogMemoryLoop — turns append through DialogMemory.Append (the
//      §13.5 rolling record + quest-scoped excerpts, oldest-out trims with
//      bounds derived from the caps); the file round-trips through the save
//      repository (write → re-read → equal); reload → continuation works
//      (a second Append on the RELOADED memory sees the prior turns and
//      appends correctly).
//   4. DeterminismAndPurity — the same fixed seed writes byte-identical
//      campaign files; the same inputs produce equal outputs (the
//      validation result + the execution outcome compare equal); the
//      validator and executor leave EVERY input unchanged — the raw reply,
//      the WorldState instance (its Flags list contents AND that the
//      returned world is not it), the InventoryFile instance — asserted
//      after every call.
//
// Per D7 the assertions are invariants, bounds and derived deltas — every
// id is DERIVED from the fixture's real loaded sets (the factory-written
// world.json / story-arc.json) or the live catalog tables (ItemCatalog /
// ThemeCatalog / BossCatalog), never a hardcoded id that could drift on a
// retune; the hallucination corpus is fabricated strings (they MUST be
// rejected — that is the guarantee under test, section 2). Fixed seeds
// only — no wall clock, no System.Random (CI-safe). THIS GREEN RUN IS THE
// M3 HEADLESS SIGN-OFF EVIDENCE (suite count 39 → 40); the output tail is
// recorded in the phase-4 commit.

/// <summary>
/// Suite encoding the §20 M3 acceptance gate's headless half (T4.1 — the
/// sign-off evidence): the action-protocol loop over a real seeded campaign,
/// the real-state semantic guarantees (the R6 hallucination corpus), the
/// §13.5 dialog-memory loop through the save repository, and the
/// determinism + purity contracts — all driven headlessly through Core
/// directly (no CLI, no window, no model).
/// </summary>
public static class M3AcceptanceTests
{
    // ═══ Fixture constants (the ONE block — the M2 acceptance suite's idiom) ═══

    /// <summary>The fixture campaign name (mirrors CampaignFactoryTests).</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise (mirrors CampaignFactoryTests).</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixture seed — 12345 = 0x3039, so the id is campaign_00003039.</summary>
    private const long FixtureSeed = 12345;

    /// <summary>The recorded array's give_item gold qty — a documented fixture parameter (an input value, not a derived id).</summary>
    private const int FixtureGiveGold = 10;

    /// <summary>The invalid take_item's qty — one more than the zero owned (the owned-check bound violation, §13.7 step 3).</summary>
    private const int UnownedTakeQty = 1;

    /// <summary>The dialog rolling cap — the §13.5 store's CALLER tunable (the production cap is RaonOptions.MaxHistoryTurns·2, T2.7); the fixture pins a small cap so the oldest-out trim is exercised.</summary>
    private const int DialogMaxRolling = 4;

    /// <summary>The dialog per-quest excerpt cap — the caller tunable (§13.5's STORE cap; the last-5 WINDOW selection is ContextBuilder's job, T2.2 — never asserted here).</summary>
    private const int DialogMaxPerQuest = 3;

    /// <summary>The recorded array's first dialog line (§13.2's A.3 example, verbatim — the text is fixture content, not an id).</summary>
    private const string LineOneText = "Aye, the crypts stir at night — the warden fears cold iron. Take this salve.";

    /// <summary>The recorded array's second dialog line — the survivor BESIDE the invalid take_item (D1's rule made visible through the callback).</summary>
    private const string LineTwoText = "The salve is yours — use it well.";

    /// <summary>
    /// The ActionValidator's snake_case flag pattern (a test-side mirror —
    /// the CampaignFactoryTests DungeonIdPattern precedent): the fixture
    /// precondition asserts every arc flag name matches it, so a retune
    /// that breaks the vocabulary fails loudly at the fixture, not deep in
    /// a validation assert.
    /// </summary>
    private static readonly Regex SnakeCasePattern = new("^[a-z][a-z0-9_]*$", RegexOptions.Compiled);

    public static void Run()
    {
        ActionProtocolLoop();    // 1 — parse → validate → execute over the seeded campaign
        RealStateSemantics();    // 2 — real ids validate clean; the hallucination corpus is rejected
        DialogMemoryLoop();      // 3 — append → trim → repo round-trip → reload continuation
        DeterminismAndPurity();  // 4 — same seed/inputs → equal outputs; every input untouched
    }

    // ═══ 1 — action-protocol loop (§20: the action engine; §13.2 "executed
    // in order"; §13.7's per-action rule; D1's M3 handler scope) ═══

    /// <summary>
    /// The recorded-style action array over the seeded campaign: a valid
    /// display_dialog + set_flag + give_item, ONE deliberately invalid
    /// take_item (an item the party does not own — the owned-check bound,
    /// the invalidity the code's ownership check actually catches), a second
    /// display_dialog beside it, and the three M4 types. Parse → validate →
    /// execute (recording dialog callback): the sound actions land (the flag
    /// in the NEW world, gold moved per the live tables), the invalid
    /// take_item is rejected and the sound rest survives and executes (D1's
    /// mixed-array rule), the dialog lines arrive in array order, every
    /// executed action lands in exactly one list, and the M4 types are
    /// rejected at execution with the milestone-naming reason even though
    /// they pass validation.
    /// </summary>
    private static void ActionProtocolLoop()
    {
        string root = NewTempRoot();
        try
        {
            Fixture fixture = NewFixture(root);
            try
            {
                ValidationContext ctx = new(fixture.CleanWorld, fixture.Inventory, fixture.Arc);

                // The derived picks: the set_flag/add_quest flag names from the
                // fixture's real (unset) arc-flag vocabulary, the invalid
                // take_item's id from the live catalog (an item the party
                // does not own — the fixture holds no items, D6).
                string[] flags = UnsetFlagNames(fixture, 3,
                    "protocol loop: the arc declares three unset flag names");
                string unownedItem = UnownedCatalogItemId(fixture,
                    "protocol loop: the catalog holds an item the party does not own");
                string raw = RecordedActionArray(fixture, flags[0], flags[1], flags[2], unownedItem);
                int owned = Owned(fixture.Inventory, unownedItem);

                // --- validate (§13.7 steps 1–3) ---
                ActionResult result = ActionValidator.Validate(raw, ctx);

                // The mixed array is not Accepted — the invalid take_item is
                // the ONE error, and it is the owned-check bound (semantic).
                Checks.True(!result.Accepted, "protocol loop: the mixed array is not Accepted");
                Checks.Equal(1, result.Errors.Count,
                    "protocol loop: exactly one error — the invalid take_item");
                ActionValidationError error = result.Errors[0];
                Checks.Equal("semantic", error.Code,
                    "protocol loop: the invalid take_item is a semantic (ownership) violation");
                Checks.Equal(3, error.ActionIndex,
                    "protocol loop: the error points at the take_item's array index");
                Checks.Equal($"take_item qty {UnownedTakeQty} exceeds the {owned} owned", error.Message,
                    "protocol loop: the error names the owned bound (derived from the live inventory)");
                Checks.Equal(
                    $"Your last reply was invalid: {error.Message}. Reply with the JSON array only.",
                    result.RepairPrompt,
                    "protocol loop: the repair prompt is the §13.7 step-4 wording from the first error");

                // The sound rest survives (8 raw − 1 invalid), keeping the
                // input order — the display_dialogs beside the bad take_item
                // are the D1 headline.
                Checks.Equal(7, result.Actions.Count,
                    "protocol loop: the sound rest survives (8 raw − 1 invalid)");
                Checks.Equal(
                    "DisplayDialogAction,SetFlagAction,GiveItemAction,DisplayDialogAction,AddQuestAction,CreateDungeonAction,CompleteQuestAction",
                    string.Join(",", result.Actions.Select(a => a.GetType().Name)),
                    "protocol loop: the sound list keeps the input order minus the invalid take_item");
                Checks.Equal(LineOneText, ((DisplayDialogAction)result.Actions[0]).Text,
                    "protocol loop: the first survivor is the first display_dialog");
                Checks.Equal(LineTwoText, ((DisplayDialogAction)result.Actions[3]).Text,
                    "protocol loop: the display_dialog BESIDE the bad take_item survives");

                // --- execute (§13.2 "executed in order"; recording callback) ---
                List<DisplayDialogAction> delivered = [];
                ExecutionOutcome outcome = ActionExecutor.Execute(
                    result.Actions, fixture.CleanWorld, fixture.Inventory, delivered.Add);

                // The dialog lines arrive in array order via the callback.
                Checks.Equal(2, delivered.Count, "protocol loop: both display_dialog lines fired");
                Checks.Equal(LineOneText, delivered[0].Text,
                    "protocol loop: the first line delivered first");
                Checks.Equal(LineTwoText, delivered[1].Text,
                    "protocol loop: the line beside the bad take_item delivered second");

                // The sound actions land: the flag in the NEW world's Flags,
                // gold moved per the live tables, the shards/stacks untouched
                // (the invalid take moved nothing).
                Checks.True(outcome.World.Flags.Contains(flags[0]),
                    "protocol loop: the set_flag landed in the NEW world's Flags");
                Checks.Equal(fixture.CleanWorld.Flags.Count + 1, outcome.World.Flags.Count,
                    "protocol loop: exactly one flag appended");
                Checks.Equal(fixture.Inventory.Gold + FixtureGiveGold, outcome.Inventory.Gold,
                    "protocol loop: the give_item moved gold by the qty");
                Checks.Equal(fixture.Inventory.AmberShards, outcome.Inventory.AmberShards,
                    "protocol loop: the shards are untouched");
                Checks.Equal(fixture.Inventory.Items.Count, outcome.Inventory.Items.Count,
                    "protocol loop: the item stacks are untouched (the invalid take moved nothing)");

                // Every executed action lands in exactly one list; the two
                // dialogs + the flag + the gold give applied, the three M4
                // types rejected.
                Checks.Equal(result.Actions.Count, outcome.Applied.Count + outcome.Rejected.Count,
                    "protocol loop: every executed action lands in exactly one list");
                Checks.Equal(4, outcome.Applied.Count,
                    "protocol loop: the two dialogs + the flag + the gold give applied");
                Checks.Equal(3, outcome.Rejected.Count,
                    "protocol loop: the three M4 types rejected");

                // The Applied list mirrors the sound subsequence (reference
                // identity — the executor keeps the input instances).
                Checks.True(ReferenceEquals(outcome.Applied[0].Action, result.Actions[0]),
                    "protocol loop: Applied[0] is the first display_dialog");
                Checks.True(ReferenceEquals(outcome.Applied[1].Action, result.Actions[1]),
                    "protocol loop: Applied[1] is the set_flag");
                Checks.True(ReferenceEquals(outcome.Applied[2].Action, result.Actions[2]),
                    "protocol loop: Applied[2] is the give_item");
                Checks.True(ReferenceEquals(outcome.Applied[3].Action, result.Actions[3]),
                    "protocol loop: Applied[3] is the second display_dialog");

                // The quest types are rejected with the named context-less
                // reason (the exact strings from ActionExecutor's pinned
                // format — the loop's Execute call carries NO
                // QuestActionContext; the engine wires one on its worker
                // task at T4.1) while the dialogs beside them still fired.
                Checks.True(ReferenceEquals(outcome.Rejected[0].Action, result.Actions[4]),
                    "protocol loop: Rejected[0] is the add_quest");
                Checks.True(ReferenceEquals(outcome.Rejected[1].Action, result.Actions[5]),
                    "protocol loop: Rejected[1] is the create_dungeon");
                Checks.True(ReferenceEquals(outcome.Rejected[2].Action, result.Actions[6]),
                    "protocol loop: Rejected[2] is the complete_quest");
                Checks.Equal("add_quest requires quest context", outcome.Rejected[0].Reason,
                    "protocol loop: the add_quest context-less reason");
                Checks.Equal("create_dungeon requires quest context", outcome.Rejected[1].Reason,
                    "protocol loop: the create_dungeon context-less reason");
                Checks.Equal("complete_quest requires quest context", outcome.Rejected[2].Reason,
                    "protocol loop: the complete_quest context-less reason");
            }
            finally
            {
                CleanupTempRoot(fixture.Root);
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 2 — real-state semantics (§20: "hints reference real dungeon
    // state"; D13 — the context carries REAL state; §19.1 R6 — ids only ever
    // come from passed lists) ═══

    /// <summary>
    /// The validation-side "hints reference real dungeon state" guarantee:
    /// ids from the fixture's REAL dungeon/quest/flag/theme/item sets
    /// validate CLEAN (every §13.2 type's happy path against the live
    /// universes); the R6 hallucination corpus — fabricated item/dungeon/
    /// quest/theme/boss ids — is rejected with named semantic errors. The
    /// flag row's actual M3 contract is encoded too: an undeclared
    /// snake_case name validates clean (the lore-flag rule — §13.2; the
    /// declared-flag rule is M4's QuestOps domain), while the reserved
    /// "castle_variant" is rejected in dialog mode.
    /// </summary>
    private static void RealStateSemantics()
    {
        string root = NewTempRoot();
        try
        {
            Fixture fixture = NewFixture(root);
            try
            {
                ValidationContext ctx = new(fixture.CleanWorld, fixture.Inventory, fixture.Arc);

                // The clean side — every id from the fixture's REAL sets
                // validates clean (Accepted, zero errors, every action sound).
                string[] flags = UnsetFlagNames(fixture, 2,
                    "real-state: the arc declares two unset flag names");
                string declaredFlag = fixture.Arc.Quests[0].Flags[0].Name;
                string cleanArray = CleanRealStateArray(fixture, declaredFlag, flags[0], flags[1]);
                ActionResult clean = ActionValidator.Validate(cleanArray, ctx);

                Checks.True(clean.Accepted, "real-state: the real-id array is Accepted");
                Checks.Equal(0, clean.Errors.Count, "real-state: the real-id array has zero errors");
                Checks.Equal(8, clean.Actions.Count,
                    "real-state: every real-id action is sound");
                Checks.Equal(string.Empty, clean.RepairPrompt,
                    "real-state: an Accepted result carries no repair prompt");

                // The hallucination corpus — fabricated ids are rejected with
                // named semantic errors (the R6 guarantee under test).
                AssertFabricatedRejected(ctx,
                    """[ { "type": "give_item", "item_id": "sealed_letter", "qty": 1 } ]""",
                    "sealed_letter", "real-state: the fabricated item id");
                AssertFabricatedRejected(ctx, FabricatedDungeonArray(),
                    "dg_shaft_99", "real-state: the fabricated dungeon id");
                AssertFabricatedRejected(ctx,
                    """[ { "type": "complete_quest", "quest_id": "q_shaft_99" } ]""",
                    "q_shaft_99", "real-state: the fabricated quest id");
                AssertFabricatedRejected(ctx,
                    """[ { "type": "create_dungeon", "theme_id": "shaft", "floors": 2 } ]""",
                    "shaft", "real-state: the fabricated theme id");
                AssertFabricatedRejected(ctx, FabricatedBossArray(fixture.DungeonId),
                    "shaft_wyrm", "real-state: the fabricated boss id");

                // The flag row's actual M3 contract: a free (undeclared)
                // snake_case name validates CLEAN — §13.2 "free flags become
                // lore flags" (the declared-flag rule is M4's QuestOps
                // domain — the validator's documented M3 scope); the reserved
                // "castle_variant" is Chronicler-mode only.
                ActionResult freeFlag = ActionValidator.Validate(
                    """[ { "type": "set_flag", "flag": "shaft_omen", "value": true } ]""", ctx);
                Checks.True(freeFlag.Accepted,
                    "real-state: an undeclared snake_case flag validates clean (the lore-flag rule — M4 enforces declared flags)");

                ActionResult reserved = ActionValidator.Validate(
                    """[ { "type": "set_flag", "flag": "castle_variant", "value": true } ]""", ctx);
                Checks.True(!reserved.Accepted,
                    "real-state: the reserved castle_variant flag is rejected in dialog mode");
                Checks.Equal("semantic", reserved.Errors[0].Code,
                    "real-state: the reserved-flag error is semantic");
            }
            finally
            {
                CleanupTempRoot(fixture.Root);
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 3 — dialog-memory loop (§13.5's two stores; §5.2's
    // dialog/<npc_id>.json; D11's fresh-NPC null read) ═══

    /// <summary>
    /// The §13.5 dialog-memory loop over the seeded campaign's real npc id
    /// (the quest's giver) and real quest id: turns append through
    /// <see cref="DialogMemory.Append"/> (the rolling record + the
    /// quest-scoped excerpt, both trimming oldest-out with bounds derived
    /// from the caps); the file round-trips through the save repository
    /// (write → re-read → equal, landing the exact §5.2 dialog path); and
    /// reload → continuation works — a second Append on the RELOADED memory
    /// sees the prior turns and appends correctly (scoped and unscoped).
    /// </summary>
    private static void DialogMemoryLoop()
    {
        string root = NewTempRoot();
        try
        {
            Fixture fixture = NewFixture(root);
            try
            {
                SaveRepository repo = new(root);

                // The turn script — six turns (four scoped to the fixture's
                // real quest, two unscoped), days derived from the campaign
                // meta. The npc id is the quest's giver (§7.1's stable id).
                DialogTurn[] turns =
                [
                    Turn("player", "The roads are quiet tonight.", fixture.Day),
                    Turn(fixture.NpcId, "Quiet nights never last long.", fixture.Day, fixture.QuestId),
                    Turn("player", "Tell me about the ward.", fixture.Day, fixture.QuestId),
                    Turn(fixture.NpcId, "It broke at the third bell — come see.", fixture.Day + 1, fixture.QuestId),
                    Turn("player", "I'll bring the lantern.", fixture.Day + 1),
                    Turn(fixture.NpcId, "Bring the lantern. The dark bites.", fixture.Day + 1, fixture.QuestId),
                ];

                // The append loop — both stores trim oldest-out at the caps.
                DialogFile original = DialogFile.Fresh(fixture.NpcId);
                string freshJson = JsonSerializer.Serialize(original);
                DialogFile file = original;
                foreach (DialogTurn turn in turns)
                {
                    file = DialogMemory.Append(file, turn, DialogMaxRolling, DialogMaxPerQuest);
                }

                // The rolling record: the LAST DialogMaxRolling turns survive
                // (bounds derived from the cap, never a magic count).
                Checks.Equal(Math.Min(turns.Length, DialogMaxRolling), file.Rolling.Count,
                    "dialog loop: the rolling record trims to the cap");
                for (int i = 0; i < file.Rolling.Count; i++)
                {
                    Checks.Equal(turns[turns.Length - file.Rolling.Count + i], file.Rolling[i],
                        $"dialog loop: rolling[{i}] is the oldest surviving turn");
                }

                // The quest-scoped excerpt: ONE excerpt (the scoped quest
                // only — unscoped turns create none), holding the LAST
                // DialogMaxPerQuest scoped turns (bounds derived).
                Checks.Equal(1, file.QuestExcerpts.Count,
                    "dialog loop: one excerpt — the scoped quest only");
                QuestExcerpt excerpt = file.QuestExcerpts[0];
                Checks.Equal(fixture.QuestId, excerpt.QuestId,
                    "dialog loop: the excerpt is the fixture's real quest");
                DialogTurn[] scoped = [.. turns.Where(t => t.QuestId == fixture.QuestId)];
                Checks.Equal(Math.Min(scoped.Length, DialogMaxPerQuest), excerpt.Turns.Count,
                    "dialog loop: the excerpt trims to the cap");
                for (int i = 0; i < excerpt.Turns.Count; i++)
                {
                    Checks.Equal(scoped[scoped.Length - excerpt.Turns.Count + i], excerpt.Turns[i],
                        $"dialog loop: excerpt turns[{i}] is the oldest surviving scoped turn");
                }

                // The version + npc id survive Append (the output keeps the
                // input's — Append never re-stamps them).
                Checks.Equal(DialogFile.CurrentVersion, file.Version,
                    "dialog loop: the save version survives Append");
                Checks.Equal(fixture.NpcId, file.NpcId,
                    "dialog loop: the npc id survives Append");

                // Purity — the input file survives every Append (JSON
                // snapshot + a NEW outcome instance).
                Checks.Equal(freshJson, JsonSerializer.Serialize(original),
                    "dialog loop: the input file survives every Append");
                Checks.True(!ReferenceEquals(file, original),
                    "dialog loop: the outcome is a NEW file");

                // The round-trip through the repository — write → re-read →
                // equal (serialization equality, the M2 CheckSameJson idiom
                // for the list-carrying record), landing the exact §5.2 path.
                repo.WriteDialog(fixture.CampaignId, file);
                DialogFile? read = repo.ReadDialog(fixture.CampaignId, fixture.NpcId);
                Checks.NotNull(read, "dialog loop: the written file reads back");
                Checks.Equal(JsonSerializer.Serialize(file), JsonSerializer.Serialize(read),
                    "dialog loop: the file re-reads equal what was written");
                Checks.True(RelativeFiles(root).Contains(
                        $"campaigns/{fixture.CampaignId}/dialog/{fixture.NpcId}.json"),
                    "dialog loop: the file lands the exact §5.2 dialog path");

                // Reload → continuation: a second Append on the RELOADED
                // memory sees the prior turns and appends correctly. The
                // reloaded rolling was FULL, so the scoped continuation
                // evicts the oldest and keeps the prior turns that still fit.
                DialogFile reloaded = read!;
                DialogTurn scopedContinuation = Turn(
                    fixture.NpcId, "The vault door groans open.", turns[^1].Day, fixture.QuestId);
                DialogFile afterScoped = DialogMemory.Append(
                    reloaded, scopedContinuation, DialogMaxRolling, DialogMaxPerQuest);

                Checks.Equal(DialogMaxRolling, afterScoped.Rolling.Count,
                    "dialog loop: the continuation rolling stays at the cap");
                Checks.Equal(scopedContinuation, afterScoped.Rolling[^1],
                    "dialog loop: the scoped continuation turn is last");
                Checks.Equal(turns[3], afterScoped.Rolling[0],
                    "dialog loop: the oldest surviving prior turn is visible after reload");

                Checks.Equal(1, afterScoped.QuestExcerpts.Count,
                    "dialog loop: still one excerpt after the continuation");
                QuestExcerpt contExcerpt = afterScoped.QuestExcerpts[0];
                Checks.Equal(Math.Min(scoped.Length + 1, DialogMaxPerQuest), contExcerpt.Turns.Count,
                    "dialog loop: the continuation excerpt stays at the cap");
                Checks.Equal(scopedContinuation, contExcerpt.Turns[^1],
                    "dialog loop: the scoped continuation is last in the excerpt");
                Checks.Equal(turns[3], contExcerpt.Turns[0],
                    "dialog loop: the prior scoped turn survives in the excerpt after reload");

                // The unscoped continuation — Rolling only, the excerpt
                // untouched (the §13.5 shape: unscoped turns touch no
                // excerpt).
                DialogTurn unscopedContinuation = Turn("player", "Any word from the roads?", turns[^1].Day);
                DialogFile afterUnscoped = DialogMemory.Append(
                    afterScoped, unscopedContinuation, DialogMaxRolling, DialogMaxPerQuest);

                Checks.Equal(DialogMaxRolling, afterUnscoped.Rolling.Count,
                    "dialog loop: the unscoped continuation rolling stays at the cap");
                Checks.Equal(unscopedContinuation, afterUnscoped.Rolling[^1],
                    "dialog loop: the unscoped continuation is last in Rolling");
                Checks.Equal(contExcerpt.Turns.Count, afterUnscoped.QuestExcerpts[0].Turns.Count,
                    "dialog loop: the unscoped continuation touches no excerpt");
                Checks.Equal(contExcerpt.Turns[^1], afterUnscoped.QuestExcerpts[0].Turns[^1],
                    "dialog loop: the excerpt's last turn is untouched");
            }
            finally
            {
                CleanupTempRoot(fixture.Root);
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 4 — determinism + purity (§18: seeded generator invariants, save
    // round-trips; the pure-op contract — A.1 rule 6) ═══

    /// <summary>
    /// Determinism + purity: the SAME fixed seed in TWO temp roots writes
    /// byte-identical campaign files; the same inputs produce equal outputs
    /// (the validation result and the execution outcome compare equal — the
    /// ActionValidatorTests/ActionExecutorTests precedent); and the
    /// validator + executor leave EVERY input unchanged — the raw reply, the
    /// WorldState instance (its Flags list contents AND that the returned
    /// world is not it), the InventoryFile instance — asserted after every
    /// call.
    /// </summary>
    private static void DeterminismAndPurity()
    {
        // (a) Same seed → byte-identical campaign files (the M2 determinism
        // precedent — every file under the root compared).
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        try
        {
            CampaignSummary a = CreateCampaign(rootA, FixtureSeed);
            CampaignSummary b = CreateCampaign(rootB, FixtureSeed);
            Checks.Equal(a.Id, b.Id,
                "determinism: the same seed produces the same campaign id");
            string[] filesA = RelativeFiles(rootA);
            Checks.True(filesA.SequenceEqual(RelativeFiles(rootB)),
                "determinism: the two roots hold the same file set");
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

        // (b) Same inputs → equal outputs + (c) purity — the protocol loop
        // runs twice against the SAME inputs; every input survives every
        // call untouched.
        string root = NewTempRoot();
        try
        {
            Fixture fixture = NewFixture(root);
            try
            {
                ValidationContext ctx = new(fixture.CleanWorld, fixture.Inventory, fixture.Arc);
                string[] flags = UnsetFlagNames(fixture, 3,
                    "determinism: the arc declares three unset flag names");
                string unownedItem = UnownedCatalogItemId(fixture,
                    "determinism: the catalog holds an item the party does not own");
                string raw = RecordedActionArray(fixture, flags[0], flags[1], flags[2], unownedItem);

                // The purity snapshots — the raw reply, the world (Flags
                // contents + whole record), the inventory.
                string rawBefore = raw;
                string flagsBefore = string.Join("|", fixture.CleanWorld.Flags);
                string worldBefore = JsonSerializer.Serialize(fixture.CleanWorld);
                string inventoryBefore = JsonSerializer.Serialize(fixture.Inventory);

                // Call 1 — validate. The raw reply + the ctx survive untouched.
                ActionResult first = ActionValidator.Validate(raw, ctx);
                Checks.Equal(rawBefore, raw,
                    "purity: the raw reply survives the validator");
                Checks.Equal(flagsBefore, string.Join("|", fixture.CleanWorld.Flags),
                    "purity: Validate never mutates the world's Flags");
                Checks.Equal(worldBefore, JsonSerializer.Serialize(fixture.CleanWorld),
                    "purity: Validate never mutates the world");
                Checks.Equal(inventoryBefore, JsonSerializer.Serialize(fixture.Inventory),
                    "purity: Validate never mutates the inventory");

                // Call 2 — execute. The world + inventory survive; the
                // outcome carries NEW instances (the give composed a fresh
                // inventory; the Flags list was copied).
                List<DisplayDialogAction> firstDelivered = [];
                ExecutionOutcome firstOutcome = ActionExecutor.Execute(
                    first.Actions, fixture.CleanWorld, fixture.Inventory, firstDelivered.Add);
                Checks.Equal(flagsBefore, string.Join("|", fixture.CleanWorld.Flags),
                    "purity: Execute never mutates the world's Flags");
                Checks.Equal(worldBefore, JsonSerializer.Serialize(fixture.CleanWorld),
                    "purity: Execute never mutates the world");
                Checks.Equal(inventoryBefore, JsonSerializer.Serialize(fixture.Inventory),
                    "purity: Execute never mutates the inventory");
                Checks.True(!ReferenceEquals(firstOutcome.World, fixture.CleanWorld),
                    "purity: the outcome world is a NEW instance (not the input)");
                Checks.True(!ReferenceEquals(firstOutcome.World.Flags, fixture.CleanWorld.Flags),
                    "purity: the outcome Flags is a NEW list (copy-on-write)");
                Checks.True(!ReferenceEquals(firstOutcome.Inventory, fixture.Inventory),
                    "purity: the outcome inventory is a NEW instance (the give composed)");

                // Call 3 + 4 — the determinism re-runs (same inputs → equal
                // outputs); the inputs still survive every call.
                ActionResult second = ActionValidator.Validate(raw, ctx);
                Checks.Equal(first.Accepted, second.Accepted,
                    "determinism: the same input produces the same Accepted");
                Checks.Equal(JsonSerializer.Serialize(first.Errors), JsonSerializer.Serialize(second.Errors),
                    "determinism: the same input produces identical errors");
                Checks.Equal(JsonSerializer.Serialize(first.Actions), JsonSerializer.Serialize(second.Actions),
                    "determinism: the same input produces identical sound actions");
                Checks.Equal(first.RepairPrompt, second.RepairPrompt,
                    "determinism: the same input produces the same repair prompt");

                List<DisplayDialogAction> secondDelivered = [];
                ExecutionOutcome secondOutcome = ActionExecutor.Execute(
                    first.Actions, fixture.CleanWorld, fixture.Inventory, secondDelivered.Add);
                Checks.Equal(JsonSerializer.Serialize(firstOutcome), JsonSerializer.Serialize(secondOutcome),
                    "determinism: the same input produces an identical execution outcome");
                Checks.Equal(firstDelivered.Count, secondDelivered.Count,
                    "determinism: the callback fired equally");
                Checks.Equal(
                    string.Join("|", firstDelivered.Select(d => d.Text)),
                    string.Join("|", secondDelivered.Select(d => d.Text)),
                    "determinism: the callback saw the same lines in the same order");

                Checks.Equal(flagsBefore, string.Join("|", fixture.CleanWorld.Flags),
                    "purity: the world's Flags survive every call");
                Checks.Equal(worldBefore, JsonSerializer.Serialize(fixture.CleanWorld),
                    "purity: the world survives every call");
                Checks.Equal(inventoryBefore, JsonSerializer.Serialize(fixture.Inventory),
                    "purity: the inventory survives every call");
            }
            finally
            {
                CleanupTempRoot(fixture.Root);
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Fixture builders + derived picks ----

    /// <summary>
    /// The seeded-campaign fixture (the CampaignFactoryTests pattern): a
    /// fresh campaign on <paramref name="root"/>, the factory-written world/
    /// arc/inventory/meta read back, and the target ids DERIVED — never
    /// hardcoded. Quest 0 is the stub's deterministic active quest (D10);
    /// its dungeon is the first matching world index row (its theme parsed
    /// from the id); the npc id is the quest's giver (§7.1's stable id).
    /// <see cref="Fixture.CleanWorld"/> flips the target quest's declared
    /// flags into the world (the §13.2 complete_quest precondition — the
    /// fresh factory world starts with empty flags; the ActionValidatorTests
    /// fixture precedent). Asserts the fixture's own preconditions so a
    /// retune fails loudly here, not deep in a section.
    /// </summary>
    private static Fixture NewFixture(string root)
    {
        SaveRepository repo = new(root);
        CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
            CampaignName, Premise, FixtureSeed, repo, null));

        WorldState plainWorld = repo.ReadWorld(summary.Id);
        StoryArcFile arc = repo.ReadArc(summary.Id);
        InventoryFile inventory = repo.ReadInventory(summary.Id);
        CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);

        // The targets — DERIVED from the factory-written files.
        QuestEntry target = plainWorld.Quests[0];
        Checks.Equal("active", target.Status, "fixture: quest 0 is active (D10)");
        Quest targetArcQuest = arc.Quests[0];
        Checks.Equal(target.Id, targetArcQuest.Id,
            "fixture: the world entry echoes the arc quest");
        Checks.True(targetArcQuest.Flags.Count > 0,
            "fixture: the target quest declares flags");
        Checks.True(inventory.Gold > 0,
            "fixture: the inventory owns gold (the give/take gold path)");
        Checks.Equal(0, inventory.Items.Count,
            "fixture: the starter inventory holds no items (D6 — the unowned-item derivation)");
        Checks.True(arc.Quests.Count > 1,
            "fixture: the arc holds more than the active quest (the unset-flag derivation)");
        Checks.True(arc.Quests.SelectMany(q => q.Flags).All(f => SnakeCasePattern.IsMatch(f.Name)),
            "fixture: every arc flag name is snake_case (the validator's pattern mirror)");

        DungeonIndexEntry? targetRow = plainWorld.Dungeons.FirstOrDefault(d => d.Id == target.Dungeon);
        Checks.NotNull(targetRow,
            "fixture: the target quest's dungeon is in the world index");
        if (targetRow is null)
        {
            throw new InvalidOperationException(
                "fixture: no world index row for the target quest's dungeon");
        }

        // The clean ctx's world: the target quest's declared flags flipped in
        // (§13.2's complete_quest precondition).
        WorldState cleanWorld = new(
            [.. plainWorld.Flags, .. targetArcQuest.Flags.Select(f => f.Name)],
            plainWorld.Quests,
            plainWorld.Dungeons);

        return new Fixture(
            root, summary.Id, meta.Day, arc, inventory, cleanWorld,
            target.Id, target.Dungeon, targetRow.ThemeId, targetArcQuest.Giver);
    }

    /// <summary>
    /// The first <paramref name="count"/> DISTINCT arc flag names NOT already
    /// in the clean world's Flags (the fixture's real unset flag vocabulary —
    /// the set_flag/add_quest derivation). A miss records the failure and
    /// throws (the FindSeed idiom).
    /// </summary>
    private static string[] UnsetFlagNames(Fixture fixture, int count, string what)
    {
        string[] names = [.. fixture.Arc.Quests
            .SelectMany(q => q.Flags)
            .Select(f => f.Name)
            .Distinct(StringComparer.Ordinal)
            .Where(name => !fixture.CleanWorld.Flags.Contains(name))
            .Take(count)];
        Checks.Equal(count, names.Length, what);
        if (names.Length < count)
        {
            throw new InvalidOperationException(
                $"{what}: the arc declares fewer unset flags than needed");
        }

        return names;
    }

    /// <summary>
    /// The first catalog item the party does NOT own (the invalid take_item's
    /// id — the owned-check bound; the fixture holds no items, D6, so any
    /// catalog id qualifies). A miss records the failure and throws (the
    /// FindSeed idiom).
    /// </summary>
    private static string UnownedCatalogItemId(Fixture fixture, string what)
    {
        ItemDef? item = ItemCatalog.All.FirstOrDefault(i => Owned(fixture.Inventory, i.Id) == 0);
        Checks.NotNull(item, what);
        return item?.Id ?? throw new InvalidOperationException(
            $"{what}: the catalog holds no item the party does not own");
    }

    /// <summary>
    /// The recorded-style action array (§13.2's A.3 shape) — every id DERIVED
    /// from the fixture or the live tables: the set_flag + add_quest flag
    /// names from the real unset arc vocabulary, the give_item the gold
    /// pseudo-id, the invalid take_item an unowned catalog id, the
    /// add_quest reward a catalog treasure, the add_quest dungeon +
    /// complete_quest id the fixture's real active quest + its dungeon, the
    /// create_dungeon theme the fixture's dungeon index row. The dialog
    /// lines + the quest title/description are fixture content (the A.3
    /// example's own text — not ids).
    /// </summary>
    private static string RecordedActionArray(
        Fixture fixture, string setFlagName, string questFlagOne, string questFlagTwo, string unownedItemId)
    {
        string rewardItemId = ItemCatalog.All.First(item => item.Type == "treasure").Id;
        return $$"""
            [
              { "type": "display_dialog",
                "text": "{{LineOneText}}",
                "mood": "grim" },
              { "type": "set_flag", "flag": "{{setFlagName}}", "value": true },
              { "type": "give_item", "item_id": "gold", "qty": {{FixtureGiveGold}} },
              { "type": "take_item", "item_id": "{{unownedItemId}}", "qty": {{UnownedTakeQty}} },
              { "type": "display_dialog",
                "text": "{{LineTwoText}}" },
              { "type": "add_quest", "quest": {
                  "title": "The Amber Rubies",
                  "description": "Recover three amber rubies from the chest in the Forgotten Crypts.",
                  "dungeon": "{{fixture.DungeonId}}",
                  "new_dungeon": null,
                  "flags": [
                    { "name": "{{questFlagOne}}", "purpose": "chest", "detail": "dead-end chest, floor 2" },
                    { "name": "{{questFlagTwo}}", "purpose": "monster", "detail": "special warden, floor 1" }
                  ],
                  "reward": { "gold": 800, "items": [ { "item_id": "{{rewardItemId}}", "qty": 1 } ] },
                  "boss_id": null
              } },
              { "type": "create_dungeon", "theme_id": "{{fixture.ThemeId}}", "floors": 2, "name": "The Sunken Catacombs" },
              { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" }
            ]
            """;
    }

    /// <summary>
    /// The clean real-state array — every id from the fixture's REAL sets:
    /// the set_flag the target quest's declared flag, the give/take the gold
    /// pseudo-id + a catalog id, the create_dungeon the fixture's theme, the
    /// add_quest the real dungeon + unset flag names + a catalog treasure,
    /// the complete_quest the real active quest id. All eight actions
    /// validate clean against the clean ctx.
    /// </summary>
    private static string CleanRealStateArray(Fixture fixture, string declaredFlag, string questFlagOne, string questFlagTwo)
    {
        string catalogItemId = ItemCatalog.All[0].Id;
        string treasureItemId = ItemCatalog.All.First(item => item.Type == "treasure").Id;
        return $$"""
            [
              { "type": "display_dialog", "text": "The roads are safer with you abroad." },
              { "type": "set_flag", "flag": "{{declaredFlag}}", "value": true },
              { "type": "give_item", "item_id": "gold", "qty": 1 },
              { "type": "give_item", "item_id": "{{catalogItemId}}", "qty": 1 },
              { "type": "take_item", "item_id": "gold", "qty": 1 },
              { "type": "create_dungeon", "theme_id": "{{fixture.ThemeId}}", "floors": 2 },
              { "type": "add_quest", "quest": {
                  "title": "The Ember Patrol",
                  "description": "Walk the ember road and report what stirs.",
                  "dungeon": "{{fixture.DungeonId}}",
                  "new_dungeon": null,
                  "flags": [
                    { "name": "{{questFlagOne}}", "purpose": "door", "detail": "the sealed door" },
                    { "name": "{{questFlagTwo}}", "purpose": "teleport", "detail": "the beacon glow" }
                  ],
                  "reward": { "gold": 100, "items": [ { "item_id": "{{treasureItemId}}", "qty": 1 } ] },
                  "boss_id": null
              } },
              { "type": "complete_quest", "quest_id": "{{fixture.QuestId}}" }
            ]
            """;
    }

    /// <summary>
    /// A fabricated-dungeon add_quest (the R6 corpus entry): the dungeon id
    /// "dg_shaft_99" is fabricated (not in the world index); every other
    /// field is valid scaffolding, so the ONE error is the unknown dungeon.
    /// </summary>
    private static string FabricatedDungeonArray() =>
        """
        [ { "type": "add_quest", "quest": {
            "title": "The Amber Rubies",
            "description": "Recover three amber rubies from the chest in the Forgotten Crypts.",
            "dungeon": "dg_shaft_99",
            "new_dungeon": null,
            "flags": [ { "name": "rubies_recovered", "purpose": "chest", "detail": "dead-end chest" } ],
            "reward": { "gold": 100, "items": [] },
            "boss_id": null
        } } ]
        """;

    /// <summary>
    /// A fabricated-boss add_quest (the R6 corpus entry): the boss_id
    /// "shaft_wyrm" is fabricated (not in the boss catalog); the dungeon is
    /// the fixture's REAL id (so the ONE error is the unknown boss).
    /// </summary>
    private static string FabricatedBossArray(string dungeonId) => $$"""
        [ { "type": "add_quest", "quest": {
            "title": "The Ember Patrol",
            "description": "Walk the ember road and report what stirs.",
            "dungeon": "{{dungeonId}}",
            "new_dungeon": null,
            "flags": [ { "name": "ash_patrol", "purpose": "monster", "detail": "the patrol" } ],
            "reward": { "gold": 100, "items": [] },
            "boss_id": "shaft_wyrm"
        } } ]
        """;

    // ---- Assertion + IO helpers ----

    /// <summary>
    /// Asserts a fabricated-id array is rejected with exactly ONE named
    /// semantic error (the R6 guarantee — the error names the hallucinated
    /// id; the id universe is the rejection channel, §13.7 step 3).
    /// </summary>
    private static void AssertFabricatedRejected(ValidationContext ctx, string json, string fabricatedId, string what)
    {
        ActionResult result = ActionValidator.Validate(json, ctx);
        Checks.True(!result.Accepted, $"{what}: the fabricated id is rejected");
        Checks.Equal(1, result.Errors.Count, $"{what}: exactly one named error");
        Checks.Equal("semantic", result.Errors[0].Code,
            $"{what}: the error is semantic (the id universe — R6)");
        Checks.True(result.Errors[0].Message.Contains(fabricatedId, StringComparison.Ordinal),
            $"{what}: the error names the fabricated id ('{result.Errors[0].Message}')");
    }

    /// <summary>A dialog turn — the fixture's who/text/day/quest_id carrier (QuestId defaults to null — unscoped).</summary>
    private static DialogTurn Turn(string who, string text, int day, string? questId = null) =>
        new(who, text, day, questId);

    /// <summary>The summed stack quantity the inventory holds of <paramref name="itemId"/> (the ownership bound's catalog branch).</summary>
    private static int Owned(InventoryFile inventory, string itemId) =>
        inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty);

    /// <summary>
    /// Creates a campaign on a fresh repository over <paramref name="root"/>
    /// (the M2 acceptance suite's fixture idiom).
    /// </summary>
    private static CampaignSummary CreateCampaign(string root, long seed) =>
        new CampaignFactory().Create(new CampaignOptions(
            CampaignName, Premise, seed, new SaveRepository(root), null));

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-m3acceptance-" + Guid.NewGuid().ToString("N"));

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
    /// ordinal '/'-separated relative paths (the CampaignFactoryTests
    /// idiom — empty when the root does not exist).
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

    /// <summary>The seeded-campaign fixture's derived state (the section inputs).</summary>
    /// <param name="Root">The temp root the campaign was created on.</param>
    /// <param name="CampaignId">The campaign id.</param>
    /// <param name="Day">The campaign day (the factory writes Day 1).</param>
    /// <param name="Arc">The full story arc (the flag + giver vocabulary).</param>
    /// <param name="Inventory">The D6 starter inventory (100 gold / 0 shards / no items).</param>
    /// <param name="CleanWorld">The plain world with the target quest's flags flipped in.</param>
    /// <param name="QuestId">The target (active) quest's id.</param>
    /// <param name="DungeonId">The target quest's dungeon id.</param>
    /// <param name="ThemeId">The target dungeon's theme (the world index row).</param>
    /// <param name="NpcId">The dialog npc id (the target quest's giver).</param>
    private sealed record Fixture(
        string Root,
        string CampaignId,
        int Day,
        StoryArcFile Arc,
        InventoryFile Inventory,
        WorldState CleanWorld,
        string QuestId,
        string DungeonId,
        string ThemeId,
        string NpcId);
}
