using LlmRpg.Core.Models;

namespace LlmRpg.Core.Actions;

// ActionExecutor (M3 T1.3 + M4 T2.3 seam swap, spec §13.2 "executed in
// order" / §13.7's per-action rule / §17 threading — D1's M3 scope + D10's
// pure quest transforms): the executor every validated reply passes
// through before the state changes land. Design notes:
//
//   - ORDER + ISOLATION (§13.2): the array executes IN ORDER; a bad action
//     does not cancel the ones beside it ("a bad take_item doesn't cancel
//     the display_dialog beside it"). Every input action lands in EXACTLY
//     ONE of Applied / Rejected, each list keeping the input order — so
//     Applied.Count + Rejected.Count == actions.Count always.
//   - PURITY: the inputs are never mutated. WorldState.Flags is copied up
//     front (the ONE list a handler writes — copy-on-write). The quest
//     path (M4 T2.3) evolves Quests/Dungeons through QuestActionHandler's
//     PURE transforms — the working world/arc/inventory thread through
//     the quest actions (the inputs still survive untouched; the outcome
//     carries the evolved records). The inventory advances by composing
//     InventoryOps — every op composes into a fresh file, so the outcome's
//     inventory is a NEW instance per give/take; with no inventory action
//     the input INSTANCE passes through (records are immutable, nothing
//     mutates it — purity holds by construction).
//   - REJECTION CHANNELS: the expected rejections (the context-less quest
//     bound, the defensive ownership bound) are produced directly;
//     anything a handler or the caller's dialog callback THROWS is caught
//     per-action and summarized into a RejectedAction (the isolation rule
//     — caller code must not abort the loop). A quest action that throws
//     (an invalid spec, an unmet turn-in precondition) rides this path —
//     its named reason lands in the RejectedAction, the sound rest keeps
//     executing (m3.md D1's mixed-array rule).
//   - SCOPE (M3 D1 + M4 T2.3): display_dialog (callback), set_flag,
//     give_item and take_item are the M3-shipped handlers. add_quest /
//     create_dungeon / complete_quest execute through QuestActionHandler
//     (the pure quest transforms — D10) WHEN the quest context rides the
//     call; a quest action with NO QuestActionContext is rejected with the
//     named context-less reason (the caller must wire one — T4.1's
//     DialogScene worker task does). The M3 seam (the switch in Execute)
//     keeps its shape: the quest cases call the handler where M3 rejected
//     with the milestone wording.
//
// Detail / Reason string formats (pinned — ActionExecutorTests asserts
// them verbatim):
//
//   AppliedAction.Detail:
//     display_dialog  "dialog delivered"
//     set_flag        "flag '{name}' set" | "flag '{name}' already set"
//     give_item       "gold +{qty}" | "shards +{qty}" | "item '{id}' ×{qty} added"
//     take_item       "gold -{qty}" | "shards -{qty}" | "item '{id}' ×{qty} taken"
//     quest types     the handler's summary line (QuestActionResult.Results
//                     — ONE line per outcome, carrying the engine-assigned
//                     ids; QuestActionHandler produces it, the executor
//                     passes it through):
//                       add_quest       "Quest '{title}' added ({questId}) — dungeon '{dungeonId}' carved and bound."
//                                       | "Quest '{title}' added ({questId}) — dungeon '{dungeonId}' flags bound onto."
//                       create_dungeon  "Dungeon '{dungeonId}' carved — {floors} floors at level {level}."
//                       complete_quest  "Quest '{questId}' completed — reward granted."
//
//   RejectedAction.Reason:
//     context-less    "{type} requires quest context"  (type = the §13.2
//                     wire name: add_quest / create_dungeon /
//                     complete_quest — Execute carries no
//                     QuestActionContext; the caller must wire one)
//     ownership bound "take_item qty {qty} exceeds the {owned} owned"
//                     (mirrors ActionValidator's semantic message)
//     handler failure "{ExceptionTypeName}: {message}"  (a thrown callback,
//                     a defensive bound violation, an InventoryOps guard,
//                     an invalid quest spec, an unmet turn-in precondition)

/// <summary>
/// One action the executor applied (§13.2). <see cref="Action"/> is the
/// input action (reference-identical — the lists keep the input order),
/// <see cref="Detail"/> the short human-readable outcome line in the
/// documented per-type format (e.g. "flag 'x' set", "gold +10", "item
/// 'potion_minor_heal' ×2 added", "dialog delivered" — see the file header
/// for the full table). A repeated <c>set_flag</c> is Applied with
/// "flag '{name}' already set" (idempotent — no duplicate append).
/// </summary>
public sealed record AppliedAction(GameAction Action, string Detail);

/// <summary>
/// One action the executor rejected (§13.2 per-action rule — the rest of
/// the array keeps executing). <see cref="Action"/> is the input action
/// (reference-identical, input order kept), <see cref="Reason"/> the
/// rejection wording in the documented format: the context-less quest
/// bound ("{type} requires quest context" — M4 T2.3), the defensive
/// ownership bound ("take_item qty {qty} exceeds the {owned} owned"), or
/// a summarized exception ("{ExceptionTypeName}: {message}") when a
/// handler or the caller's dialog callback threw.
/// </summary>
public sealed record RejectedAction(GameAction Action, string Reason);

/// <summary>
/// The outcome of <see cref="ActionExecutor.Execute"/> (§13.2): the NEW
/// <see cref="WorldState"/> and <see cref="InventoryFile"/> after every
/// applied action (the inputs are never mutated — see the file header),
/// plus <see cref="Applied"/> and <see cref="Rejected"/> — every input
/// action lands in exactly one list, each keeping the input order
/// (<c>Applied.Count + Rejected.Count == actions.Count</c> always).
/// The M4 T2.3 trailing fields carry the quest path's outputs:
/// <see cref="Arc"/> (the evolved arc — null when unchanged) and
/// <see cref="DungeonWrites"/> (the accumulated files to persist — D10).
/// Both default so the M3 construct/compare shapes stay source-compatible.
/// </summary>
/// <param name="World">The NEW world — the working world after every applied action (the quest path's evolved Quests/Dungeons when it ran; Flags copied up front).</param>
/// <param name="Inventory">The NEW inventory — the last composed instance (the input instance when no op composed).</param>
/// <param name="Applied">The applied actions, in input order.</param>
/// <param name="Rejected">The rejected actions, in input order.</param>
/// <param name="Arc">The evolved story arc (add_quest appends — D5); null when the arc is unchanged (no quest action evolved it — the caller's input arc stands).</param>
/// <param name="DungeonWrites">The dungeon files to persist: the repo-relative path (<c>dungeons/&lt;id&gt;.json</c> — the application layer combines it with the campaign root; D10) + the file. Empty when the quest path wrote no dungeon.</param>
public sealed record ExecutionOutcome(
    WorldState World,
    InventoryFile Inventory,
    IReadOnlyList<AppliedAction> Applied,
    IReadOnlyList<RejectedAction> Rejected,
    StoryArcFile? Arc = null,
    IReadOnlyList<(string Path, DungeonFile File)>? DungeonWrites = null);

/// <summary>
/// The §13.2 action executor (M3 T1.3 + M4 T2.3 seam swap) — executes a
/// (validated) action array IN ORDER with per-action isolation: a bad
/// action does not cancel the ones beside it (§13.7's rule — "a bad
/// take_item doesn't cancel the display_dialog beside it"). M3 handlers
/// (D1): <c>display_dialog</c> (the callback hook, invoked in array
/// order), <c>set_flag</c> (append to <c>World.Flags</c> when absent —
/// idempotent when present), <c>give_item</c> (gold/shards add or catalog
/// stack add, composing <see cref="InventoryOps"/>) and <c>take_item</c>
/// (defensive ownership re-check, then remove, composing <see
/// cref="InventoryOps"/>). The quest types (M4 T2.3): <c>add_quest</c> /
/// <c>create_dungeon</c> / <c>complete_quest</c> execute through
/// <see cref="QuestActionHandler"/> (the pure quest transforms — D10)
/// when <paramref name="questContext"/> rides the call; without it they
/// are rejected with the named context-less reason (the caller must wire
/// one — T4.1's DialogScene worker task does).
///
/// THREADING (§13.2 / §17): the CALLER runs this on a worker task — the
/// executor itself is synchronous and deterministic (the quest path's
/// draws ride the D6 seed streams — same input → same output; no clock,
/// no I/O); the UI consumes the completed outcome via buffered events
/// (the scaffold pattern). Never call it on the render thread.
///
/// Purity: <paramref name="world"/> and <paramref name="inventory"/> are
/// never mutated (nested lists included — the inputs survive the call
/// byte-identical); the outcome carries NEW instances (see the file header
/// for the copy-on-write / composition rules) + the quest path's evolved
/// records (<see cref="ExecutionOutcome.Arc"/> /
/// <see cref="ExecutionOutcome.DungeonWrites"/>). An empty input array
/// yields unchanged copies out with empty Applied/Rejected lists.
/// </summary>
public static class ActionExecutor
{
    // ---- Tunables (§13.2 / D1 — the one block, per the house rule) ----

    /// <summary>The gold pseudo-id give_item/take_item accept besides the catalog — §13.2.</summary>
    private const string GoldItemId = "gold";

    /// <summary>The amber-shards pseudo-id give_item/take_item accept besides the catalog — §13.2.</summary>
    private const string ShardsItemId = "shards";

    /// <summary>The item-quantity lower bound — §13.2 "qty ≥ 1" (defensive re-check; a validated array can never carry qty ≤ 0).</summary>
    private const int MinQty = 1;

    /// <summary>
    /// Executes the action array IN ORDER (§13.2) and returns the outcome —
    /// the NEW world/inventory plus the Applied/Rejected lists (every input
    /// action lands in exactly one, each list keeping the input order).
    /// Per-action isolation (§13.7): a handler or the caller's dialog
    /// callback that throws becomes ONE RejectedAction with the exception
    /// summarized in its Reason — the rest of the array keeps executing.
    /// The expected rejections (the context-less quest bound, the
    /// defensive ownership bound) are produced directly. Pure: the inputs
    /// are never mutated; the same input always produces the same result.
    ///
    /// Quest context (M4 T2.3): when <paramref name="questContext"/> rides
    /// the call, the three quest types execute through
    /// <see cref="QuestActionHandler"/> — the executor feeds the handler
    /// its WORKING state (the evolved arc, the flag-synced world, the
    /// composed inventory) per quest action, threads the handler's outputs
    /// back into the working state, and carries the evolved arc + the
    /// accumulated dungeon writes in the outcome (<see
    /// cref="ExecutionOutcome.Arc"/> / <see
    /// cref="ExecutionOutcome.DungeonWrites"/> — D10: the handler writes
    /// NO files; the application layer persists them). A quest action
    /// with NO context is rejected with the named context-less reason.
    ///
    /// THREADING (§13.2 / §17): the CALLER runs this on a worker task —
    /// the executor itself is synchronous and deterministic.
    /// </summary>
    /// <param name="actions">
    /// The sound actions to execute — exactly <c>ActionResult.Actions</c>
    /// from the validator (the executor does NOT re-validate schema or
    /// semantics; it only re-checks the defensive bounds documented below).
    /// May be empty (unchanged copies out, empty lists); must not be null,
    /// and its elements must not be null (a null element is a defensive
    /// rejection, not a crash).
    /// </param>
    /// <param name="world">The live world state — never mutated; the outcome carries a NEW <see cref="WorldState"/> (Flags copied; the quest path evolves Quests/Dungeons through the handler — M4 T2.3).</param>
    /// <param name="inventory">The party inventory — never mutated; the outcome's inventory is a NEW instance per composed give/take or turn-in reward (the input instance passes through when no op composed).</param>
    /// <param name="onDisplayDialog">
    /// The dialog delivery hook (§13.2 — the typewriter sink), invoked in
    /// array order for every <c>display_dialog</c>. A throw inside the
    /// callback is isolated like any handler failure. Null means no sink:
    /// the line is then an Applied no-op (the executor's contract ends at
    /// the callback boundary; the engine always supplies one).
    /// </param>
    /// <param name="questContext">
    /// The quest-path inputs (M4 T2.3 — campaign seed, party average
    /// level, arc/world/inv snapshot, existing-dungeon bind files) for
    /// <see cref="QuestActionHandler"/>. Null (the default) means the quest
    /// types are rejected with the named context-less reason; the M3
    /// handlers (display_dialog/set_flag/give_item/take_item) never read
    /// it. The context's <c>World</c>/<c>Inv</c> should be the SAME
    /// records as <paramref name="world"/>/<paramref name="inventory"/> —
    /// the executor overrides them per quest action with its WORKING state
    /// anyway (the seed / level / bind-file inputs ride through).
    /// </param>
    /// <returns>The outcome — the new state plus the ordered Applied/Rejected lists.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="actions"/>, <paramref name="world"/> or
    /// <paramref name="inventory"/> is null — a programmer error, not model
    /// input (the validator's null guards precedent).
    /// </exception>
    public static ExecutionOutcome Execute(IReadOnlyList<GameAction> actions,
        WorldState world, InventoryFile inventory,
        Action<DisplayDialogAction>? onDisplayDialog = null,
        QuestActionContext? questContext = null)
    {
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(inventory);

        var applied = new List<AppliedAction>(actions.Count);
        var rejected = new List<RejectedAction>();

        // Working state — the executor-owned copies the handlers advance:
        // Flags is copied up front (the ONE list a handler writes) and
        // the inventory composes through InventoryOps (every op returns a
        // fresh file; the input survives untouched). The quest path (M4
        // T2.3) threads the working WORLD + ARC through the quest
        // actions — the handler's pure transforms evolve them; contextless
        // runs keep the M3 pass-through shape (workingWorld stays the
        // input instance, workingArc stays null, dungeonWrites stays
        // empty — the outcome's Arc/DungeonWrites carry their defaults).
        List<string> flags = new(world.Flags);
        InventoryFile current = inventory;
        WorldState workingWorld = world;
        StoryArcFile? workingArc = null;
        var dungeonWrites = new List<(string Path, DungeonFile File)>();

        foreach (GameAction action in actions)
        {
            // Per-action isolation (§13.2 / §13.7): anything THROWN — a
            // caller callback bug, a defensive bound violation, an
            // InventoryOps guard on a hand-built array, a quest handler's
            // named-reason guard — becomes ONE RejectedAction; the rest of
            // the array keeps executing. The expected rejections
            // (context-less quest bound, ownership bound) never take this
            // path — they are produced directly.
            try
            {
                switch (action)
                {
                    case DisplayDialogAction dialog:
                        // §13.2: the ONLY action whose text streams into the
                        // typewriter — the callback IS the delivery boundary
                        // (the caller buffers it for the render thread).
                        onDisplayDialog?.Invoke(dialog);
                        applied.Add(new AppliedAction(action, "dialog delivered"));
                        break;

                    case SetFlagAction flag:
                        applied.Add(new AppliedAction(action, ApplySetFlag(flag, flags)));
                        break;

                    case GiveItemAction give:
                        RequirePositiveQty(give.Qty, "give_item");
                        current = give.ItemId switch
                        {
                            GoldItemId => InventoryOps.AddGold(current, give.Qty),
                            ShardsItemId => InventoryOps.AddShards(current, give.Qty),
                            _ => InventoryOps.AddItems(current, [new InventoryItem(give.ItemId, give.Qty)]),
                        };
                        applied.Add(new AppliedAction(action, DescribeItemTransfer(give.ItemId, give.Qty, isTake: false)));
                        break;

                    case TakeItemAction take:
                        RequirePositiveQty(take.Qty, "take_item");
                        int owned = OwnedQuantity(take.ItemId, current);
                        if (owned < take.Qty)
                        {
                            // The defensive ownership re-check — mirrors
                            // ActionValidator.OwnedQuantity (§13.7 step 3's
                            // bound re-checked here so a hand-built array
                            // cannot slip past). An unknown catalog id owns
                            // 0, so it lands here too.
                            rejected.Add(new RejectedAction(action,
                                $"take_item qty {take.Qty} exceeds the {owned} owned"));
                            break;
                        }

                        current = take.ItemId switch
                        {
                            GoldItemId => InventoryOps.SpendGold(current, take.Qty),
                            ShardsItemId => InventoryOps.SpendShards(current, take.Qty),
                            _ => InventoryOps.RemoveItem(current, take.ItemId, take.Qty),
                        };
                        applied.Add(new AppliedAction(action, DescribeItemTransfer(take.ItemId, take.Qty, isTake: true)));
                        break;

                    case AddQuestAction:
                    case CreateDungeonAction:
                    case CompleteQuestAction:
                        // M4 T2.3 — the seam swap: the three quest/dungeon
                        // types execute through QuestActionHandler (the
                        // pure transforms — D10) when the quest context
                        // rides the call. Contextless → the named
                        // defensive rejection (produced directly, like the
                        // ownership bound — a caller-wiring contract, not
                        // a handler failure). A throw inside the handler
                        // (an invalid spec, an unmet turn-in precondition)
                        // rides the isolation catch below — the sound rest
                        // of the array keeps executing (m3.md D1).
                        if (questContext is null)
                        {
                            rejected.Add(new RejectedAction(action,
                                $"{WireTypeName(action)} requires quest context"));
                            break;
                        }

                        // Feed the handler the WORKING state (the handler's
                        // contract — the evolved arc, the flag-synced world
                        // and the composed inventory supersede the
                        // context's caller snapshot per quest action; the
                        // seed / party-level / bind-file inputs ride
                        // through unchanged).
                        QuestActionContext working = questContext with
                        {
                            Arc = workingArc ?? questContext.Arc,
                            World = workingWorld with { Flags = flags },
                            Inv = current,
                        };

                        QuestActionResult questResult = QuestActionHandler.ExecuteQuestAction(working, action);

                        // Thread the outputs back: the evolved records
                        // replace the working state (null components pass
                        // the working state through — the handler's
                        // contract), the dungeon files accumulate for the
                        // application layer (D10), and the handler's
                        // summary line is the Applied Detail (the pinned
                        // quest format — the file header).
                        if (questResult.Arc is not null)
                        {
                            workingArc = questResult.Arc;
                        }

                        if (questResult.World is not null)
                        {
                            workingWorld = questResult.World;
                        }

                        if (questResult.Inv is not null)
                        {
                            current = questResult.Inv;
                        }

                        dungeonWrites.AddRange(questResult.DungeonWrites);
                        applied.Add(new AppliedAction(action, questResult.Results[0]));
                        break;

                    default:
                        // Unreachable from a validated array (the validator
                        // drops null elements — a null element is a schema
                        // violation, ActionValidatorTests pins it);
                        // defensive: a null element is a rejection, not a
                        // crash — the every-action-lands-in-one-list
                        // invariant holds.
                        rejected.Add(new RejectedAction(action!, "action must not be null"));
                        break;
                }
            }
            catch (Exception ex)
            {
                // The isolation rule in one line: the failure is THIS
                // action's, and the loop moves on (§13.2 — "a bad
                // take_item doesn't cancel the display_dialog beside it").
                rejected.Add(new RejectedAction(action, $"{ex.GetType().Name}: {ex.Message}"));
            }
        }

        // The outcome — the NEW world (the working world with the Flags
        // copy up front: the quest path's evolved Quests/Dungeons when it
        // ran, the input's rows when it didn't) and the last composed
        // inventory (the input instance when no op composed — immutable,
        // never mutated; purity holds by construction). The quest path's
        // evolved arc (null = unchanged) + the accumulated DungeonWrites
        // ride along (M4 T2.3 — D10: the application layer persists them).
        return new ExecutionOutcome(
            workingWorld with { Flags = flags },
            current,
            applied,
            rejected,
            workingArc,
            dungeonWrites);
    }

    // ---- M3 handlers (D1) ----

    /// <summary>
    /// set_flag (§13.2): appends the flag name to the working <see
    /// cref="Flags"/> copy when absent; idempotent when present — no
    /// duplicate append, and the Detail says so ("already set"). The VALUE
    /// is not persisted: M3's world model stores flag NAMES only (§5.2
    /// world.json — <see cref="WorldState.Flags"/> is an IReadOnlyList of
    /// strings), so the boolean form records the name regardless; the
    /// string form is Chronicler-only (§13.6 — the validator rejects it in
    /// dialog mode, so it never reaches this executor). Flag names arrive
    /// pre-validated (snake_case, non-reserved) — the executor does not
    /// re-check naming. A null <see cref="FlagValue"/> (both members null —
    /// impossible from the wire; <see cref="FlagValueJsonConverter"/>
    /// always yields exactly one non-null member) is a defensive throw —
    /// the isolation rule turns it into a RejectedAction.
    /// </summary>
    /// <param name="action">The set_flag action.</param>
    /// <param name="flags">The executor-owned working Flags copy (mutated only on append).</param>
    /// <returns>The Detail line — "flag '{name}' set" or "flag '{name}' already set".</returns>
    private static string ApplySetFlag(SetFlagAction action, List<string> flags)
    {
        if (action.Value is null)
        {
            throw new ArgumentNullException(nameof(SetFlagAction.Value),
                "A FlagValue requires exactly one non-null member (Bool or Str), got neither.");
        }

        if (flags.Contains(action.Flag))
        {
            return $"flag '{action.Flag}' already set";
        }

        flags.Add(action.Flag);
        return $"flag '{action.Flag}' set";
    }

    /// <summary>
    /// The quantity the inventory holds of <paramref name="itemId"/> — the
    /// defensive ownership re-check's bound, mirroring
    /// <c>ActionValidator.OwnedQuantity</c>: "gold" → <see
    /// cref="InventoryFile.Gold"/>, "shards" → <see
    /// cref="InventoryFile.AmberShards"/>, catalog item → the summed stack
    /// quantities (0 when the id is absent — an unknown catalog id owns 0).
    /// </summary>
    private static int OwnedQuantity(string itemId, InventoryFile inventory) =>
        itemId switch
        {
            GoldItemId => inventory.Gold,
            ShardsItemId => inventory.AmberShards,
            _ => inventory.Items.Where(item => item.ItemId == itemId).Sum(item => item.Qty),
        };

    /// <summary>
    /// The defensive qty bound (§13.2 "qty ≥ 1" — a validated array can
    /// never carry qty ≤ 0, a hand-built one can). The violation throws
    /// <see cref="ArgumentOutOfRangeException"/> — the per-action isolation
    /// turns it into a RejectedAction (the card sanctions the throw path:
    /// "defensive bounds are welcome (a throw → RejectedAction per the
    /// isolation rule)"). Mirrors InventoryOps's own ≤ 0 guards, but fires
    /// here too for the currencies, whose ops treat 0 as a silent no-op.
    /// </summary>
    private static void RequirePositiveQty(int qty, string actionType)
    {
        if (qty < MinQty)
        {
            throw new ArgumentOutOfRangeException("qty", qty,
                $"{actionType} qty must be at least {MinQty}, got {qty}.");
        }
    }

    /// <summary>
    /// The Detail line of a give/take (§13.2 pseudo-id vs catalog item):
    /// "gold +{qty}" / "shards +{qty}" / "item '{id}' ×{qty} added" for a
    /// give; the mirrored minus / "taken" forms for a take.
    /// </summary>
    private static string DescribeItemTransfer(string itemId, int qty, bool isTake) =>
        itemId switch
        {
            GoldItemId => isTake ? $"gold -{qty}" : $"gold +{qty}",
            ShardsItemId => isTake ? $"shards -{qty}" : $"shards +{qty}",
            _ => isTake ? $"item '{itemId}' ×{qty} taken" : $"item '{itemId}' ×{qty} added",
        };

    /// <summary>
    /// The §13.2 wire type name (the "type" discriminator value) — the
    /// context-less rejection reason names it (add_quest / create_dungeon
    /// / complete_quest; M4 T2.3). The switch covers exactly the three
    /// quest types the quest case matches; the fallback is unreachable
    /// from that call site (defensive — a future caller gets the record's
    /// type name).
    /// </summary>
    private static string WireTypeName(GameAction action) => action switch
    {
        AddQuestAction => "add_quest",
        CreateDungeonAction => "create_dungeon",
        CompleteQuestAction => "complete_quest",
        _ => action.GetType().Name,
    };
}
