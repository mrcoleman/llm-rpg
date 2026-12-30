using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Actions;

// ActionValidator (M3 T1.2, spec §13.7 steps 1–4 / §13.2 field-rules table /
// §13.6 grammar — DIALOG mode only; Chronicler/Epilogue are M6): the gate
// every LLM reply passes before the executor touches it. NEVER throws on
// model input:
//
//   - PARSE (§13.7 step 1) — PLAIN JsonSerializer (default options; every
//     converter is type-level) throws mid-array on a malformed document:
//     .NET 10 raises NotSupportedException for a MISSING "type"
//     discriminator and JsonException for an unknown discriminator value
//     (also bad enum tokens / bad FlagValue tokens / a non-array payload /
//     empty input — probed and pinned by ActionValidatorTests). Both
//     exception types degrade to ONE document-level "parse" error
//     (ActionIndex -1 — the documented convention: a failed document has no
//     per-action positions) and an empty Actions list: D1's "parse failure →
//     canned fallback for the whole turn". A "null" document deserializes
//     to a null array — also a parse error.
//   - SCHEMA/SEMANTIC (§13.7 steps 2–3) — PER-ACTION: every violation of an
//     action lands in Errors (Code "schema" = step 2: required fields, text
//     rules, snake_case flags, floors/qty bounds, description length, reward
//     caps; Code "semantic" = step 3: ids exist — the catalogs + WorldState
//     ARE the universes, R6 — quest flag uniqueness, complete_quest
//     preconditions, take_item ownership), and the sound actions survive in
//     Actions (D1's mixed-array rule: "a bad take_item doesn't cancel the
//     display_dialog beside it"). T1.3's executor executes exactly
//     ActionResult.Actions.
//
// DIALOG-mode rejections (§13.6 / §13.7 step 3): the string set_flag value
// and the reserved "castle_variant" flag are unconditionally rejected — the
// string form exists only for Chronicler call 1's castle_variant pick (§6.2).
//
// complete_quest with Arc == null: the precondition ("all its arc flags ∈
// World.Flags") cannot be verified → the action is REJECTED (§13.2's "else
// rejected" reading; stub campaigns always ship arc.json, so the real flow
// never hits it).
//
// Purity: the context is never mutated; the same input always produces the
// same result (no RNG, no clock — deterministic by construction).

/// <summary>
/// One validation violation (§13.7). <see cref="Code"/> is one of "parse"
/// (the whole document failed to deserialize — <see cref="ActionIndex"/> is
/// then the documented convention -1, a failed document has no per-action
/// positions), "schema" (§13.7 step 2: required fields, text rules,
/// snake_case flags, floors/qty bounds, description length, reward caps) or
/// "semantic" (§13.7 step 3: ids exist — theme/item/dungeon/quest/boss, the
/// catalogs + WorldState being the universes, R6 — quest flag uniqueness,
/// complete_quest preconditions, take_item ownership). <see
/// cref="Message"/> is the repair wording — it slots into the §13.7 step-4
/// sentence "Your last reply was invalid: {message}. Reply with the JSON
/// array only." <see cref="ActionIndex"/> is the action's position in the
/// array (-1 for a document-level parse error).
/// </summary>
public sealed record ActionValidationError(string Code, string Message, int ActionIndex);

/// <summary>
/// The outcome of <see cref="ActionValidator.Validate"/> (§13.7 steps 1–4).
/// <see cref="Accepted"/> = zero errors (the reply is sound as-is; an empty
/// action array also validates Accepted — zero actions is the executor's
/// fallback decision, D1, not a validation failure). Otherwise <see
/// cref="Actions"/> holds ONLY the sound actions (D1's mixed-array rule —
/// T1.3's executor executes exactly this list; it is empty for a parse
/// failure or an all-invalid array) and <see cref="Errors"/> the violations
/// (one document-level "parse" error, or one entry per violation — an action
/// with several violations contributes several). <see cref="RepairPrompt"/>
/// is the §13.7 step-4 retry wording built from the FIRST error ("Your last
/// reply was invalid: {message}. Reply with the JSON array only."); empty
/// when <see cref="Accepted"/> (nothing to repair).
/// </summary>
public sealed record ActionResult(
    bool Accepted,
    IReadOnlyList<GameAction> Actions,
    IReadOnlyList<ActionValidationError> Errors,
    string RepairPrompt);

/// <summary>
/// The live campaign state the semantic checks validate against (D13: the
/// context carries REAL state — §13.7 step 3's ids are checked against these
/// universes, R6). <see cref="World"/> is the live world.json state (the
/// dungeon index, the quest entries, the flipped flags); <see
/// cref="Inventory"/> the party inventory (the take_item ownership bound);
/// <see cref="Arc"/> the story arc — null makes complete_quest's precondition
/// (declared flags + arc content) unverifiable, so the action is rejected
/// (stub campaigns always ship arc.json; the real flow never hits the null
/// case).
/// </summary>
public sealed record ValidationContext(
    WorldState World,
    InventoryFile Inventory,
    StoryArcFile? Arc);

/// <summary>
/// The §13.2 action-protocol validator (M3 T1.2) — parse, schema and
/// semantic checks per §13.7 steps 1–4, DIALOG mode only (the string
/// set_flag value and the reserved "castle_variant" flag are unconditionally
/// rejected; Chronicler/Epilogue are M6). NEVER throws on model input: a
/// malformed document degrades to one "parse" error; schema/semantic
/// violations are collected per-action and the sound actions survive (D1's
/// mixed-array rule). Pure: the context is never mutated; the same input
/// always produces the same result.
/// </summary>
public static class ActionValidator
{
    // ---- Tunables (§13.2 / §13.7 — the one block, per the house rule) ----

    /// <summary>
    /// The dialog text cap (M8 story/dialogue depth — raised from the old
    /// §13.2 "≤40 words" limit so NPC answers can be 3–6 sentences with
    /// personality and point of view; whitespace-split tokenizer — see
    /// <see cref="ValidateDialogAction"/>). The prompt asks for under 120
    /// words; this validator ceiling leaves 40 words of headroom.
    /// </summary>
    private const int MaxDialogWords = 160;

    /// <summary>The quest-description cap — a tunable proxy for §13.2's "1–2 sentences".</summary>
    private const int MaxQuestDescriptionChars = 300;

    /// <summary>The quest-reward gold cap — §13.2 "reward caps", §13.7 step 2 (the bound is 0–2000).</summary>
    private const int MaxRewardGold = 2000;

    /// <summary>The dungeon floor-count bounds, inclusive — §13.2 "floors 1–4".</summary>
    private const int MinFloors = 1;

    /// <summary>The dungeon floor-count bounds, inclusive — §13.2 "floors 1–4".</summary>
    private const int MaxFloors = 4;

    /// <summary>The quest-flag count bounds, inclusive — §13.2 "1–4 flags".</summary>
    private const int MinQuestFlags = 1;

    /// <summary>The quest-flag count bounds, inclusive — §13.2 "1–4 flags".</summary>
    private const int MaxQuestFlags = 4;

    /// <summary>The item-quantity lower bound — §13.2 "qty ≥ 1".</summary>
    private const int MinQty = 1;

    /// <summary>The markdown fence substring dialog text must not contain — §13.2 "no markdown".</summary>
    private const string CodeFence = "```";

    /// <summary>The snake_case flag-name pattern — §13.2 / §13.7 step 2.</summary>
    private static readonly Regex SnakeCasePattern = new("^[a-z][a-z0-9_]*$", RegexOptions.Compiled);

    /// <summary>The "new" dungeon marker inside a QuestSpec — §13.2 "known id or \"new\"".</summary>
    private const string NewDungeonMarker = "new";

    /// <summary>The pseudo-item ids give_item/take_item accept besides the catalog — §13.2.</summary>
    private const string GoldItemId = "gold";

    /// <summary>The pseudo-item id give_item/take_item accept besides the catalog — §13.2.</summary>
    private const string ShardsItemId = "shards";

    /// <summary>
    /// The active quest status — §13.2 "quest must be active" (with every
    /// declared flag fired): complete_quest accepts <c>active</c> + all flags
    /// OR <c>ready_to_turn_in</c> (the M4 T3.1 lifecycle state — see
    /// <see cref="ReadyToTurnInQuestStatus"/>).
    /// </summary>
    private const string ActiveQuestStatus = "active";

    /// <summary>
    /// The M4 lifecycle status that already implies every declared flag
    /// fired: <see cref="QuestOps.EvaluateQuests"/> promotes a visible
    /// <c>active</c> quest whose declared flags are all in <c>World.Flags</c>
    /// to <c>ready_to_turn_in</c> (T3.1's load-time refresh), so before any
    /// dialog runs a turn-in-ready quest is no longer <c>active</c>.
    /// <see cref="QuestOps.TurnIn"/> accepts it beside the §13.2
    /// active-with-all-flags reading; the validator mirrors that precondition
    /// (F1 reconciliation).
    /// </summary>
    private const string ReadyToTurnInQuestStatus = "ready_to_turn_in";

    /// <summary>
    /// Validates a raw LLM reply against the §13.2 field-rules table and the
    /// live state (§13.7 steps 1–4). NEVER throws on model input: a document
    /// that fails to parse yields ONE "parse" error (ActionIndex -1) and an
    /// empty Actions list; schema/semantic violations are per-action — the
    /// sound actions survive in Actions (D1's mixed-array rule) and every
    /// violation lands in Errors. Accepted = zero errors; RepairPrompt is the
    /// §13.7 step-4 wording built from the first error (empty when Accepted).
    /// Pure: ctx is never mutated; the same input always produces the same
    /// result.
    /// </summary>
    /// <param name="rawJsonArray">
    /// The raw reply — a JSON array of §13.2 actions (Thinking already
    /// stripped upstream, §13.1; plain JsonSerializer, default options —
    /// every converter is type-level).
    /// </param>
    /// <param name="ctx">
    /// The live campaign state the semantic checks validate against (D13).
    /// </param>
    /// <returns>
    /// The result — Accepted, the sound actions, the errors and the repair
    /// prompt. An empty action array validates Accepted with zero actions
    /// (the executor's fallback decision, D1, is the caller's).
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="rawJsonArray"/>, <paramref name="ctx"/>,
    /// <c>ctx.World</c> or <c>ctx.Inventory</c> is null — a programmer
    /// error, not model input.
    /// </exception>
    public static ActionResult Validate(string rawJsonArray, ValidationContext ctx)
    {
        ArgumentNullException.ThrowIfNull(rawJsonArray);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(ctx.World);
        ArgumentNullException.ThrowIfNull(ctx.Inventory);

        // §13.7 step 1 — parse. PLAIN JsonSerializer (default options): a
        // malformed document throws mid-array — NotSupportedException for a
        // MISSING "type" discriminator, JsonException for an unknown
        // discriminator value (also bad enum tokens / bad FlagValue tokens /
        // a non-array payload / empty input) — both degrade to ONE
        // document-level "parse" error. A "null" document deserializes to a
        // null array — also a parse error.
        GameAction[] actions;
        try
        {
            actions = JsonSerializer.Deserialize<GameAction[]>(rawJsonArray)
                ?? throw new JsonException("The JSON document is null, not an array of actions.");
        }
        catch (JsonException ex)
        {
            return RejectedDocument(ex.Message);
        }
        catch (NotSupportedException ex)
        {
            return RejectedDocument(ex.Message);
        }

        // §13.7 steps 2–3 — per-action. An action with ZERO errors is sound
        // (D1: the bad actions are dropped, the sound rest executes). Every
        // violation of an action is collected (not just the first), in check
        // order, so the repair prompt sees the whole picture.
        var errors = new List<ActionValidationError>();
        var sound = new List<GameAction>(actions.Length);
        for (int index = 0; index < actions.Length; index++)
        {
            int before = errors.Count;
            ValidateOne(actions[index], index, ctx, errors);
            if (errors.Count == before)
            {
                sound.Add(actions[index]);
            }
        }

        return new ActionResult(errors.Count == 0, sound, errors, BuildRepairPrompt(errors));
    }

    // ---- Dispatch ----

    /// <summary>
    /// Dispatches one action to its per-type checker. A null array element
    /// (the <c>null</c> JSON literal inside an otherwise valid array — the
    /// document parses, the element does not) is a schema violation at the
    /// element's index.
    /// </summary>
    private static void ValidateOne(GameAction? action, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        switch (action)
        {
            case DisplayDialogAction dialog:
                ValidateDialogAction(dialog, index, errors);
                break;
            case SetFlagAction flag:
                ValidateSetFlag(flag, index, errors);
                break;
            case GiveItemAction give:
                ValidateItemTransfer(give.ItemId, give.Qty, isTake: false, index, ctx, errors);
                break;
            case TakeItemAction take:
                ValidateItemTransfer(take.ItemId, take.Qty, isTake: true, index, ctx, errors);
                break;
            case CreateDungeonAction create:
                ValidateCreateDungeon(create, index, errors);
                break;
            case AddQuestAction addQuest:
                ValidateAddQuest(addQuest, index, ctx, errors);
                break;
            case CompleteQuestAction complete:
                ValidateCompleteQuest(complete, index, ctx, errors);
                break;
            default:
                // Unreachable for the seven §13.2 types — the polymorphic
                // hierarchy covers them all; only a null element lands here.
                errors.Add(Schema(index, "action must not be null"));
                break;
        }
    }

    // ---- Per-type checkers (§13.2 field-rules table) ----

    /// <summary>
    /// display_dialog (§13.2): text non-empty, ≤ <see cref="MaxDialogWords"/>
    /// words, no markdown fence. Tokenizer (documented): whitespace-split —
    /// <c>text.Split((char[]?)null, RemoveEmptyEntries)</c>, so every run of
    /// whitespace separates words (the em dash in the A.3 example counts as
    /// one). "No markdown" = the literal <see cref="CodeFence"/> substring
    /// absent (§13.2 "no markdown" — the fence is the §13.7-relevant markdown
    /// artifact). Mood is the optional enum — an unknown token throws
    /// mid-document at parse time, so no runtime check here.
    /// </summary>
    private static void ValidateDialogAction(DisplayDialogAction dialog, int index, List<ActionValidationError> errors)
    {
        string? text = dialog.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add(Schema(index, "dialog text must be non-empty"));
            return;
        }

        int words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (words > MaxDialogWords)
        {
            errors.Add(Schema(index, $"dialog text exceeds {MaxDialogWords} words (got {words})"));
        }

        if (text.Contains(CodeFence, StringComparison.Ordinal))
        {
            errors.Add(Schema(index, "dialog text contains markdown fences"));
        }
    }

    /// <summary>
    /// set_flag (§13.2 / §13.6 — DIALOG mode): flag name snake_case (the
    /// compiled <see cref="SnakeCasePattern"/> — the WIRE-layer rule,
    /// looser than the domain's FlagRegistry name rule by design: the wire
    /// rejects obvious violations, QuestOps enforces the strict rule at
    /// add time), the reserved "castle_variant" name rejected outright
    /// (<see cref="FlagRegistry.ReservedCastleVariant"/> — one source of
    /// truth, the T2.3 dedup; §13.7 step 3 — short-circuits the value
    /// rules: ANY value is rejected), value boolean (the string form
    /// exists only for Chronicler call 1's variant pick — §13.6,
    /// unconditionally rejected here). Quest-bound vs free flags: §13.2 lets
    /// free flags become lore flags — the declared-flag rule is M4's
    /// QuestOps domain (the §13.2 table's flag row is the enforceable
    /// contract here), so any snake_case free flag is accepted.
    /// </summary>
    private static void ValidateSetFlag(SetFlagAction flag, int index, List<ActionValidationError> errors)
    {
        if (string.IsNullOrEmpty(flag.Flag))
        {
            errors.Add(Schema(index, "flag name must be non-empty"));
            return;
        }

        if (!SnakeCasePattern.IsMatch(flag.Flag))
        {
            errors.Add(Schema(index, $"flag '{flag.Flag}' is not snake_case"));
            return;
        }

        // The reserved name — FlagRegistry.ReservedCastleVariant (one
        // source of truth; the T2.3 dedup dropped the private mirror).
        if (flag.Flag == FlagRegistry.ReservedCastleVariant)
        {
            errors.Add(Semantic(index, "castle_variant is Chronicler-mode only"));
            return;
        }

        if (flag.Value is null)
        {
            // A missing "value" key reads as null (STJ default) — the field
            // is required (§13.2 shape, §13.7 step 2).
            errors.Add(Schema(index, "flag value is required"));
            return;
        }

        if (flag.Value.Str is not null)
        {
            errors.Add(Schema(index, "string flag values are Chronicler-mode only"));
            return;
        }

        if (flag.Value.Bool is null)
        {
            // Unreachable from JSON — FlagValueJsonConverter always yields
            // exactly one non-null member; defensive totality.
            errors.Add(Schema(index, "flag value must be true, false or a string"));
            return;
        }
    }

    /// <summary>
    /// give_item/take_item (§13.2): id ∈ ItemCatalog ∪ {"gold", "shards"},
    /// qty ≥ <see cref="MinQty"/>; take_item additionally validated against
    /// the live inventory (qty ≤ owned — see <see cref="OwnedQuantity"/>).
    /// An unknown id short-circuits the ownership check (moot for it).
    /// </summary>
    private static void ValidateItemTransfer(string itemId, int qty, bool isTake, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            errors.Add(Schema(index, "item_id must be non-empty"));
            return;
        }

        if (qty < MinQty)
        {
            errors.Add(Schema(index, $"qty must be at least {MinQty} (got {qty})"));
        }

        bool known = itemId == GoldItemId || itemId == ShardsItemId
            || ItemCatalog.All.Any(item => item.Id == itemId);
        if (!known)
        {
            errors.Add(Semantic(index, $"unknown item '{itemId}'"));
            return;
        }

        if (isTake)
        {
            int owned = OwnedQuantity(itemId, ctx.Inventory);
            if (owned < qty)
            {
                errors.Add(Semantic(index, $"take_item qty {qty} exceeds the {owned} owned"));
            }
        }
    }

    /// <summary>
    /// The quantity of <paramref name="itemId"/> the inventory holds:
    /// "gold" → <see cref="InventoryFile.Gold"/>, "shards" → <see
    /// cref="InventoryFile.AmberShards"/>, catalog items → the summed stack
    /// quantities (0 when the id is absent).
    /// </summary>
    private static int OwnedQuantity(string itemId, InventoryFile inventory) =>
        itemId switch
        {
            GoldItemId => inventory.Gold,
            ShardsItemId => inventory.AmberShards,
            _ => inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty),
        };

    /// <summary>
    /// create_dungeon (§13.2): theme ∈ ThemeCatalog (semantic — ids ARE the
    /// catalog universe, R6), floors ∈ [<see cref="MinFloors"/>..<see
    /// cref="MaxFloors"/>] (schema; the engine assigns id + level, §12.3).
    /// Name is optional — no rule constrains it.
    /// </summary>
    private static void ValidateCreateDungeon(CreateDungeonAction create, int index, List<ActionValidationError> errors)
    {
        if (string.IsNullOrEmpty(create.ThemeId))
        {
            errors.Add(Schema(index, "theme_id must be non-empty"));
            return;
        }

        if (!ThemeCatalog.V1.Any(theme => theme.Id == create.ThemeId))
        {
            errors.Add(Semantic(index, $"unknown theme '{create.ThemeId}'"));
            return;
        }

        if (create.Floors < MinFloors || create.Floors > MaxFloors)
        {
            errors.Add(Schema(index, $"floors must be between {MinFloors} and {MaxFloors} (got {create.Floors})"));
        }
    }

    /// <summary>
    /// add_quest (§13.2 quest row + §13.7 steps 2–3): title non-empty,
    /// description non-empty ≤ <see cref="MaxQuestDescriptionChars"/> chars
    /// (the tunable proxy for "1–2 sentences"), dungeon a known World id or
    /// "new" + new_dungeon (theme ∈ ThemeCatalog, floors in bounds — the
    /// new_dungeon block is present iff dungeon == "new", the iff the record
    /// doc pins), 1–4 flags with unique names (purpose is enum-guaranteed at
    /// parse — an unknown token throws mid-document; NB: a MISSING purpose
    /// key defaults to the enum's first member at STJ level — undetectable
    /// here, the grammar guarantees the key), reward gold ∈ [0..<see
    /// cref="MaxRewardGold"/>] + items ∈ ItemCatalog with qty ≥ 1, boss_id
    /// null or ∈ BossCatalog. All sub-checks are independent (one field's
    /// violation does not mask another's — the repair prompt sees them all).
    /// </summary>
    private static void ValidateAddQuest(AddQuestAction addQuest, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        QuestSpec? quest = addQuest.Quest;
        if (quest is null)
        {
            errors.Add(Schema(index, "add_quest requires a quest spec"));
            return;
        }

        if (string.IsNullOrWhiteSpace(quest.Title))
        {
            errors.Add(Schema(index, "quest title must be non-empty"));
        }

        if (string.IsNullOrWhiteSpace(quest.Description))
        {
            errors.Add(Schema(index, "quest description must be non-empty"));
        }
        else if (quest.Description.Length > MaxQuestDescriptionChars)
        {
            errors.Add(Schema(index, $"quest description exceeds {MaxQuestDescriptionChars} characters (got {quest.Description.Length})"));
        }

        ValidateQuestDungeon(quest, index, ctx, errors);
        ValidateQuestFlags(quest, index, errors);
        ValidateQuestReward(quest, index, errors);

        if (quest.BossId is not null && !BossCatalog.All.Any(boss => boss.Id == quest.BossId))
        {
            errors.Add(Semantic(index, $"unknown boss '{quest.BossId}'"));
        }
    }

    /// <summary>
    /// The QuestSpec dungeon rule (§13.2): a known World dungeon id or "new"
    /// + a new_dungeon carve spec. The block is present IFF dungeon ==
    /// "new": missing when "new" → schema; present when not "new" → schema;
    /// an id outside <c>World.Dungeons</c> → semantic ("unknown dungeon").
    /// The carve spec: theme ∈ ThemeCatalog (semantic), floors in bounds
    /// (schema).
    /// </summary>
    private static void ValidateQuestDungeon(QuestSpec quest, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        string? dungeon = quest.Dungeon;
        if (string.IsNullOrEmpty(dungeon))
        {
            errors.Add(Schema(index, "quest dungeon must be non-empty"));
            return;
        }

        if (dungeon == NewDungeonMarker)
        {
            if (quest.NewDungeon is null)
            {
                errors.Add(Schema(index, "new_dungeon is required when dungeon is 'new'"));
                return;
            }

            NewDungeonSpec carve = quest.NewDungeon;
            if (string.IsNullOrEmpty(carve.ThemeId))
            {
                errors.Add(Schema(index, "new_dungeon theme_id must be non-empty"));
                return;
            }

            if (!ThemeCatalog.V1.Any(theme => theme.Id == carve.ThemeId))
            {
                errors.Add(Semantic(index, $"unknown theme '{carve.ThemeId}'"));
            }

            if (carve.Floors < MinFloors || carve.Floors > MaxFloors)
            {
                errors.Add(Schema(index, $"new_dungeon floors must be between {MinFloors} and {MaxFloors} (got {carve.Floors})"));
            }

            return;
        }

        if (quest.NewDungeon is not null)
        {
            errors.Add(Schema(index, "new_dungeon must be absent when dungeon is not 'new'"));
        }

        if (!ctx.World.Dungeons.Any(entry => entry.Id == dungeon))
        {
            errors.Add(Semantic(index, $"unknown dungeon '{dungeon}'"));
        }
    }

    /// <summary>
    /// The quest flags rule (§13.2 "1–4 flags"): count in bounds (schema)
    /// and unique names (semantic — §13.7 step 3 "quest flags unique"). Flag
    /// names are NOT snake_case-checked here: the §13.2 table carries
    /// snake_case only on set_flag's flag row; the add_quest row's flag rule
    /// is count + uniqueness only.
    /// </summary>
    private static void ValidateQuestFlags(QuestSpec quest, int index, List<ActionValidationError> errors)
    {
        IReadOnlyList<QuestFlagSpec>? flags = quest.Flags;
        if (flags is null)
        {
            errors.Add(Schema(index, "quest flags must be present"));
            return;
        }

        if (flags.Count < MinQuestFlags || flags.Count > MaxQuestFlags)
        {
            errors.Add(Schema(index, $"quest must declare {MinQuestFlags}–{MaxQuestFlags} flags (got {flags.Count})"));
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (QuestFlagSpec flag in flags)
        {
            if (flag is null)
            {
                errors.Add(Schema(index, "quest flag must not be null"));
                continue;
            }

            if (string.IsNullOrEmpty(flag.Name))
            {
                errors.Add(Schema(index, "quest flag name must be non-empty"));
                continue;
            }

            if (!seen.Add(flag.Name))
            {
                errors.Add(Semantic(index, $"duplicate flag name '{flag.Name}'"));
            }
        }
    }

    /// <summary>
    /// The quest reward rule (§13.2): gold ∈ [0..<see cref="MaxRewardGold"/>]
    /// (schema — "reward caps"), items ∈ ItemCatalog (semantic) with qty ≥ 1
    /// (schema). An empty items list is valid (the stub arc itself ships
    /// quests with no reward items). NB: a missing "gold" key defaults to 0
    /// at STJ level (0 is within the bound); the grammar guarantees the key.
    /// </summary>
    private static void ValidateQuestReward(QuestSpec quest, int index, List<ActionValidationError> errors)
    {
        QuestReward? reward = quest.Reward;
        if (reward is null)
        {
            errors.Add(Schema(index, "quest reward must be present"));
            return;
        }

        if (reward.Gold < 0 || reward.Gold > MaxRewardGold)
        {
            errors.Add(Schema(index, $"reward gold must be between 0 and {MaxRewardGold} (got {reward.Gold})"));
        }

        IReadOnlyList<InventoryItem>? items = reward.Items;
        if (items is null)
        {
            errors.Add(Schema(index, "reward items must be present"));
            return;
        }

        foreach (InventoryItem item in items)
        {
            if (item is null)
            {
                errors.Add(Schema(index, "reward item must not be null"));
                continue;
            }

            if (string.IsNullOrEmpty(item.ItemId))
            {
                errors.Add(Schema(index, "reward item_id must be non-empty"));
                continue;
            }

            if (!ItemCatalog.All.Any(catalog => catalog.Id == item.ItemId))
            {
                errors.Add(Semantic(index, $"unknown item '{item.ItemId}'"));
                continue;
            }

            if (item.Qty < MinQty)
            {
                errors.Add(Schema(index, $"reward item qty must be at least {MinQty} (got {item.Qty})"));
            }
        }
    }

    /// <summary>
    /// complete_quest (§13.2 / §13.7 step 3 preconditions; M4 T3.1/F1
    /// reconciliation): quest_id ∈ <c>World.Quests</c> (semantic), the target
    /// is visible, and its status satisfies the <see cref="QuestOps.TurnIn"/>
    /// precondition — status <c>ready_to_turn_in</c> (the M4 lifecycle state
    /// <see cref="QuestOps.EvaluateQuests"/> promotes an active all-flags
    /// quest to at load — T3.1: a quest whose flags all fired is
    /// <c>ready_to_turn_in</c> before any dialog runs, so the §13.2 literal
    /// "active" reading alone would validator-reject the model's
    /// <c>complete_quest</c> while the handler accepts it) OR status
    /// <c>active</c> with all its arc flags ∈ <c>World.Flags</c> (the §13.2
    /// "active with all flags set" reading — the T2.3 consistency note's
    /// premise "mid-dialog a quest with fired flags is still active" no
    /// longer holds after the T3.1 refresh; both statuses are now accepted,
    /// matching <see cref="QuestOps.TurnIn"/>'s actual precondition). Other
    /// statuses (hidden, completed, …) are rejected regardless ("else
    /// rejected", the dialog beside it still executes, D1). Arc == null → the
    /// precondition cannot be verified → REJECTED (documented choice:
    /// §13.2's "else rejected" reading; stub campaigns always ship arc.json,
    /// so the real flow never hits it). A quest id in World but absent from
    /// the arc is rejected too (defensive — world entries echo the arc 1:1).
    /// </summary>
    private static void ValidateCompleteQuest(CompleteQuestAction complete, int index, ValidationContext ctx, List<ActionValidationError> errors)
    {
        if (string.IsNullOrEmpty(complete.QuestId))
        {
            errors.Add(Schema(index, "quest_id must be non-empty"));
            return;
        }

        QuestEntry? entry = ctx.World.Quests.FirstOrDefault(quest => quest.Id == complete.QuestId);
        if (entry is null)
        {
            errors.Add(Semantic(index, $"unknown quest '{complete.QuestId}'"));
            return;
        }

        if (entry.Status != ActiveQuestStatus && entry.Status != ReadyToTurnInQuestStatus)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' is not active or ready to turn in (status '{entry.Status}')"));
            return;
        }

        if (!entry.Visible)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' is not visible (visible=false, status '{entry.Status}')"));
            return;
        }

        if (ctx.Arc is null)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' flags cannot be verified without the story arc"));
            return;
        }

        Quest? arcQuest = ctx.Arc.Quests.FirstOrDefault(quest => quest.Id == complete.QuestId);
        if (arcQuest is null)
        {
            // Defensive — the factory writes world entries echoing the arc.
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' has no story-arc entry"));
            return;
        }

        // ready_to_turn_in is only reachable when every declared flag fired
        // (EvaluateQuests / T3.1) and TurnIn accepts it without re-checking
        // world.Flags — mirror the handler exactly; active still needs the
        // §13.2 all-flags check.
        if (entry.Status == ReadyToTurnInQuestStatus)
        {
            return;
        }

        IReadOnlyList<string> unset = [.. arcQuest.Flags
            .Where(flag => !ctx.World.Flags.Contains(flag.Name))
            .Select(flag => flag.Name)];
        if (unset.Count > 0)
        {
            errors.Add(Semantic(index, $"quest '{complete.QuestId}' has unset flags: {string.Join(", ", unset)}"));
        }
    }

    // ---- Result assembly ----

    /// <summary>
    /// The §13.7 step-4 repair wording: "Your last reply was invalid:
    /// {first error}. Reply with the JSON array only." — empty when the
    /// result is Accepted (no error to report).
    /// </summary>
    private static string BuildRepairPrompt(IReadOnlyList<ActionValidationError> errors) =>
        errors.Count == 0
            ? string.Empty
            : $"Your last reply was invalid: {errors[0].Message}. Reply with the JSON array only.";

    /// <summary>
    /// A document-level parse rejection (§13.7 step 1 / D1): ONE "parse"
    /// error at the documented ActionIndex -1, no sound actions — the
    /// executor's whole-turn fallback path (canned lines, §13.7 step 5).
    /// </summary>
    private static ActionResult RejectedDocument(string detail)
    {
        ActionValidationError error = Parse($"the reply could not be parsed as an action array: {detail}");
        return new ActionResult(false, [], [error], BuildRepairPrompt([error]));
    }

    /// <summary>A "parse" violation (§13.7 step 1) — document-level; the ActionIndex is the documented convention -1.</summary>
    private static ActionValidationError Parse(string message) => new("parse", message, -1);

    /// <summary>A "schema" violation (§13.7 step 2) at <paramref name="actionIndex"/>.</summary>
    private static ActionValidationError Schema(int actionIndex, string message) => new("schema", message, actionIndex);

    /// <summary>A "semantic" violation (§13.7 step 3) at <paramref name="actionIndex"/>.</summary>
    private static ActionValidationError Semantic(int actionIndex, string message) => new("semantic", message, actionIndex);
}
