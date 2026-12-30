using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Actions;

// QuestActionHandler (M4 T2.3, spec D10/D3/D4/D6/D9 — §13.2's quest rows /
// §11.3 / §12.6): the three quest-action transforms swapped onto M3's
// executor rejected-action seam (m3.md D1 — the seam is ActionExecutor's
// switch; the "… arrives in M4" rejects were M3's landing point). The
// handler composes the SHIPPED ops only — QuestOps (the D3 id assignment,
// the AddQuest validation + D1 birth states, the TurnIn loop), QuestDungeons
// (the D6 carve + bind), FlagRegistry's rules (consumed inside QuestOps) —
// re-implementing nothing (D10). give_item/take_item/set_flag stay
// M3-shipped (the executor's own handlers — never rebuilt here).
//
// PURE transforms (D10): NO file IO — the executor runs on a worker thread
// while TownState holds in-memory copies; a handler writing world.json
// directly would be clobbered by the next Autosave (staleness race). The
// outcome carries the new records + the dungeon files to write
// (DungeonWrites — the repo-relative path + the file) + summary lines
// (Results); the CALLER's application layer (T4.1 — DialogScene's worker
// task per m3.md D11) persists them via SaveRepository (WriteDungeon /
// WriteArc / WriteWorld) + Autosave. Inputs are never mutated; determinism
// is structural (every draw rides the D6 streams — QuestDungeons).
//
// ADD_QUEST (D5/D3/D6 — §13.2's quest row): the wire QuestSpec carries NO
// id/kind/giver (the §13.2 quest object is title/description/dungeon/flags/
// reward/boss_id — the engine owns the lifecycle), so the handler builds
// the Quest: engine-assigned id (QuestOps.AssignQuestId — D3), KIND "side"
// (D5's default reading — the LLM add_quest path is M3 dialog from town
// NPCs, §11.3 step 5's side quests; the story arc rides StubArcGenerator /
// M6's Chronicler + TurnIn's D1 successor unlock), GIVER the pinned
// DefaultSideQuestGiver tunable (§7's Tavern row — "Barkeep ... (side
// quests, rumors)": the town's side-quest giver; a later card may wire the
// conversation NPC into the context), Floors from new_dungeon (inline) or
// the target dungeon's index row (existing — the CampaignFactory precedent:
// "Floors follow the target dungeon"). The dungeon resolves FIRST (the
// AddQuest ordering contract — QuestOps's file header): "new" →
// QuestDungeons.CreateForQuest (the bare theme id rides the probe's
// Dungeon) + the index entry appends BEFORE QuestOps.AddQuest; an existing
// id → QuestDungeons.BindExisting onto the caller-supplied file (Dungeon-
// Files — the application layer reads it; D10) + the bound file into
// DungeonWrites. Birth state: D1 (side → visible+hidden — "posted" on the
// giver's board; the probe's Status/Visible inputs are overwritten by
// AddQuest — the engine owns the lifecycle, the CampaignFactory precedent).
//
// CREATE_DUNGEON (D6 — §13.2's create_dungeon row): the standalone carve
// (QuestDungeons.CreateStandalone — the same id scheme + carve stream +
// level clamp, NO flag bind; the engine assigns id + level, §13.2). The §20
// gate does not depend on it (m3.md D1 names it as arriving in M4).
//
// COMPLETE_QUEST (QuestOps.TurnIn — §11.3 step 4): the §13.2 precondition
// (visible + ready_to_turn_in OR active with every declared flag fired —
// the T1.3 reading that keeps the M3 validator and this handler in step);
// the reward grants via ApplyRewards; a story turn-in unlocks the next
// story quest visible+active (D1 auto-offer).
//
// Invalid quest actions THROW with a named reason (the unknown-dungeon /
// missing-file / missing-carve-spec guards below) — M3's executor drops
// the individual action and keeps the sound rest (its D1 mixed-array rule;
// §13.7). The contextless case (no QuestActionContext riding Execute)
// never reaches the handler — the executor rejects it first with its named
// defensive reason.

/// <summary>
/// The quest-path inputs <see cref="QuestActionHandler.ExecuteQuestAction"/>
/// transforms over (M4 T2.3, D10 — the §5 sketch's shape plus ONE defaulted
/// trailing param): the campaign seed (the D6 stream source), the party
/// average level (the §6.3 dungeon-level source), the live records
/// (arc/world/inv — the handler's transform inputs, never mutated) and
/// <see cref="DungeonFiles"/> — the existing-dungeon bind targets keyed by
/// their <see cref="DungeonFile.Id"/> (the application layer reads the
/// files and supplies them — D10: the handler does no file IO; null/absent
/// → the existing-bind path throws its named reason).
/// </summary>
/// <remarks>
/// The executor contract (M4 T2.3): the context's <see cref="World"/> /
/// <see cref="Inv"/> should be the SAME records as
/// <c>ActionExecutor.Execute</c>'s <c>world</c>/<c>inventory</c> params —
/// the caller wires both from ONE snapshot (T4.1's DialogScene pattern).
/// The executor feeds its WORKING state (the evolved arc, the flags-synced
/// world, the composed inventory) into the handler per quest action
/// regardless of the context's initial values.
/// </remarks>
/// <param name="CampaignSeed">The campaign seed the D6 seed streams derive from.</param>
/// <param name="PartyAvgLevel">The party average level the dungeon levels resolve from (§6.3 — clamped by QuestDungeons).</param>
/// <param name="Arc">The live story arc (the id + flag + NN universe).</param>
/// <param name="World">The live world state (the quest rows + the dungeon index + the fired flags).</param>
/// <param name="Inv">The party inventory (the turn-in reward lands in it).</param>
/// <param name="DungeonFiles">
/// The existing-dungeon bind targets (matched by <see cref="DungeonFile.Id"/>); null when the turn
/// carries none — the existing-bind path throws its named reason without them.
/// </param>
public sealed record QuestActionContext(
    long CampaignSeed,
    int PartyAvgLevel,
    StoryArcFile Arc,
    WorldState World,
    InventoryFile Inv,
    IReadOnlyList<DungeonFile>? DungeonFiles = null);

/// <summary>
/// The outcome of <see cref="QuestActionHandler.ExecuteQuestAction"/> (M4
/// T2.3, D10 — the §5 sketch's shape): the NEW records (null components
/// pass the caller's input through unchanged — add_quest returns Arc +
/// World, create_dungeon World, complete_quest World + Inv), the dungeon
/// files to write (<see cref="DungeonWrites"/> — the repo-relative path
/// under the campaign dir + the file; the application layer persists via
/// <c>SaveRepository.WriteDungeon</c> — D10), and the summary lines
/// (<see cref="Results"/> — caller-facing, one per outcome). PURE: nothing
/// is written anywhere; the inputs are never mutated.
/// </summary>
/// <param name="Arc">The NEW arc (add_quest appends the quest — D5); null when the action leaves the arc unchanged.</param>
/// <param name="World">The NEW world (the quest echo / the dungeon index append / the turn-in statuses); null when unchanged.</param>
/// <param name="Inv">The NEW inventory (the turn-in reward — ApplyRewards); null when unchanged.</param>
/// <param name="DungeonWrites">The files to persist: the repo-relative path (dungeons/&lt;id&gt;.json — the campaign root + id are the application layer's) + the file. Empty when the action writes no dungeon.</param>
/// <param name="Results">The summary lines (one per outcome — the caller's toast/log surface).</param>
public record QuestActionResult(
    StoryArcFile? Arc,
    WorldState? World,
    InventoryFile? Inv,
    IReadOnlyList<(string Path, DungeonFile File)> DungeonWrites,
    IReadOnlyList<string> Results);

/// <summary>
/// The §13.2 quest-action transforms (M4 T2.3, D10): add_quest (inline
/// creation + existing bind → <see cref="QuestOps.AddQuest"/>),
/// create_dungeon (the standalone carve) and complete_quest
/// (<see cref="QuestOps.TurnIn"/>), composed from the SHIPPED ops only.
/// PURE: no file IO, inputs never mutated, deterministic (the D6 streams).
/// </summary>
public static class QuestActionHandler
{
    // ---- Tunables (D5/D9 — the one block, per the house rule) ----

    /// <summary>
    /// The quest kind add_quest creates — "side" (D5's default reading:
    /// the LLM add_quest path is M3 dialog from town NPCs — §11.3 step 5's
    /// side quests; the story arc rides StubArcGenerator / M6's Chronicler
    /// + TurnIn's D1 successor unlock). Birth state: D1 (side →
    /// visible+hidden — "posted").
    /// </summary>
    private const string SideQuestKind = "side";

    /// <summary>
    /// The default giver of add_quest-created side quests — "barkeep":
    /// §7's Tavern row names the barkeep as the town's side-quest giver
    /// ("Barkeep ... (side quests, rumors)"; D9's def (a) rides him). The
    /// wire QuestSpec carries NO giver (the §13.2 quest object is
    /// title/description/dungeon/flags/reward/boss_id), so the handler
    /// pins the town's side-quest giver; a later card may wire the
    /// conversation NPC into the quest context. Roster-valid (assets/
    /// npcs.json — the AddQuest side-giver rule: non-empty snake_case).
    /// </summary>
    private const string DefaultSideQuestGiver = "barkeep";

    /// <summary>
    /// The "new" dungeon marker inside a QuestSpec — §13.2 "known id or
    /// \"new\"" (mirrors ActionValidator's private NewDungeonMarker — the
    /// protocol sentinel the validator enforces at the wire layer; the
    /// handler re-checks it because the executor does not re-validate).
    /// </summary>
    private const string NewDungeonMarker = "new";

    /// <summary>
    /// Executes ONE quest action over <paramref name="ctx"/> — the dispatch
    /// the M3 executor's seam calls (M4 T2.3): add_quest / create_dungeon /
    /// complete_quest → the per-type handlers below. Any other action type
    /// throws with a named reason (the handler's contract ends at the three
    /// quest types — the executor routes only those).
    /// </summary>
    /// <param name="ctx">The quest-path inputs (never mutated).</param>
    /// <param name="action">The quest action to execute (one of the three §13.2 types).</param>
    /// <returns>
    /// The <see cref="QuestActionResult"/> — the new records (null
    /// components pass through), the dungeon writes and the summary lines.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="ctx"/> or <paramref name="action"/> is null.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="action"/> is not one of the three §13.2 quest types
    /// (the named reason quotes the actual type).
    /// </exception>
    /// <remarks>
    /// The per-type guards (the unknown-dungeon / missing-file /
    /// missing-carve-spec throws) propagate their named reasons — the
    /// executor's per-action isolation turns them into RejectedActions and
    /// keeps the sound rest executing (m3.md D1's mixed-array rule).
    /// </remarks>
    public static QuestActionResult ExecuteQuestAction(QuestActionContext ctx, GameAction action)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(action);

        return action switch
        {
            AddQuestAction addQuest => HandleAddQuest(ctx, addQuest),
            CreateDungeonAction createDungeon => HandleCreateDungeon(ctx, createDungeon),
            CompleteQuestAction completeQuest => HandleCompleteQuest(ctx, completeQuest),
            _ => throw new ArgumentException(
                $"The quest handler executes the three §13.2 quest types only "
                + $"(add_quest / create_dungeon / complete_quest), got \"{action.GetType().Name}\".",
                nameof(action)),
        };
    }

    /// <summary>
    /// add_quest (§13.2's quest row — D5/D3/D6): build the side quest (the
    /// engine-assigned id + the pinned kind/giver — file header), resolve
    /// the dungeon FIRST (the AddQuest ordering contract), then validate +
    /// append. Inline ("new"): <see cref="QuestDungeons.CreateForQuest"/>
    /// (the bare theme id rides the probe's Dungeon) + the index entry
    /// appends BEFORE <see cref="QuestOps.AddQuest"/> + the bound file into
    /// DungeonWrites. Existing id: the target must be in the world index
    /// (named throw otherwise) and the caller must carry its file
    /// (DungeonFiles — named throw otherwise); <see
    /// cref="QuestDungeons.BindExisting"/> binds the flags onto it and the
    /// bound file joins DungeonWrites (the index is unchanged — the dungeon
    /// is already indexed).
    /// </summary>
    private static QuestActionResult HandleAddQuest(QuestActionContext ctx, AddQuestAction action)
    {
        // D3 — the engine assigns the id from the title (the §13.2 quest
        // object carries no id; the collision suffix keeps it unique).
        string questId = QuestOps.AssignQuestId(ctx.Arc, action.Quest.Title);

        // The flag declarations (the wire shape mirrors the persisted one —
        // QuestFlagSpec → FlagDecl; the D4 rules are consumed inside
        // AddQuest, never re-implemented here).
        IReadOnlyList<FlagDecl> flags =
            [.. action.Quest.Flags.Select(f => new FlagDecl(f.Name, f.Purpose, f.Detail))];

        string dungeonId;
        WorldState world = ctx.World;
        var dungeonWrites = new List<(string Path, DungeonFile File)>();
        string resolution;
        Quest probe;

        if (action.Quest.Dungeon == NewDungeonMarker)
        {
            // The inline path (§13.2's new_dungeon block — the validator
            // enforces the iff at the wire layer; a hand-built array can
            // still omit it — the named throw keeps the rejection honest).
            NewDungeonSpec carve = action.Quest.NewDungeon
                ?? throw new InvalidOperationException(
                    "add_quest dungeon \"new\" requires a new_dungeon carve spec (§13.2 — "
                    + "the validator enforces the iff at the protocol layer; a hand-built array can omit it).");

            // The inline probe: the bare theme id rides Dungeon (the
            // QuestDungeons theme-source contract); the birth-state fields
            // are overwritten by AddQuest (D1 — the CampaignFactory
            // precedent: the probe carries the placeholder, the engine the
            // lifecycle).
            probe = new Quest(
                Id: questId,
                Title: action.Quest.Title,
                Description: action.Quest.Description,
                Kind: SideQuestKind,
                Giver: DefaultSideQuestGiver,
                Dungeon: carve.ThemeId,
                Flags: flags,
                Reward: action.Quest.Reward,
                BossId: action.Quest.BossId,
                Status: "hidden",
                Visible: true,
                Floors: carve.Floors);

            QuestDungeonResult created = QuestDungeons.CreateForQuest(
                probe, ctx.PartyAvgLevel, ctx.CampaignSeed, ctx.World, ctx.Arc);

            // The index entry appends BEFORE AddQuest (the ordering
            // contract — the known-dungeon check reads the index); the
            // bound file rides DungeonWrites for the application layer.
            world = ctx.World with
            {
                Dungeons = [.. ctx.World.Dungeons, created.NewIndexEntry!],
            };
            dungeonId = created.DungeonId;
            dungeonWrites.Add((DungeonWritePath(created.DungeonId), created.Bound));
            resolution = "carved and bound";
        }
        else
        {
            // The existing-id path (§13.2's known-id case): the ordering
            // contract — the target must be in the world index (the
            // AddQuest known-dungeon check's wording mirrored here, since
            // the handler reads the index row for the floors FIRST).
            DungeonIndexEntry? target = ctx.World.Dungeons.FirstOrDefault(d => d.Id == action.Quest.Dungeon);
            if (target is null)
            {
                throw new ArgumentException(
                    $"Unknown dungeon id \"{action.Quest.Dungeon}\" — not in the world index; resolve the dungeon FIRST "
                    + "(inline: dungeon = \"new\" + a new_dungeon block — the add_quest ordering contract).",
                    "quest.Dungeon");
            }

            // The bind target file (D10 — the handler reads no files: the
            // application layer supplies it via the context's DungeonFiles).
            DungeonFile targetFile = ctx.DungeonFiles?.FirstOrDefault(f => f.Id == action.Quest.Dungeon)
                ?? throw new InvalidOperationException(
                    $"Cannot bind quest flags onto dungeon \"{action.Quest.Dungeon}\" — the quest context carries no file for it "
                    + "(QuestActionContext.DungeonFiles — the application layer reads the file and supplies it; D10).");

            // Floors follow the target dungeon (the CampaignFactory
            // precedent — the quest covers that dungeon).
            probe = new Quest(
                Id: questId,
                Title: action.Quest.Title,
                Description: action.Quest.Description,
                Kind: SideQuestKind,
                Giver: DefaultSideQuestGiver,
                Dungeon: action.Quest.Dungeon,
                Flags: flags,
                Reward: action.Quest.Reward,
                BossId: action.Quest.BossId,
                Status: "hidden",
                Visible: true,
                Floors: target.Floors);

            DungeonFile bound = QuestDungeons.BindExisting(
                targetFile, probe, ctx.CampaignSeed, ctx.World.Dungeons.Count);

            // The index is unchanged (the dungeon is already indexed); the
            // BOUND file replaces it on disk via DungeonWrites.
            dungeonId = action.Quest.Dungeon;
            dungeonWrites.Add((DungeonWritePath(dungeonId), bound));
            resolution = "flags bound onto";
        }

        // The final quest record (Dungeon = the resolved id — the inline
        // probe carried the bare theme) → validation + append (D5: the full
        // record to the arc, the echo to the world; D1 birth state: side →
        // visible+hidden — the engine owns the lifecycle).
        Quest quest = probe with { Dungeon = dungeonId };
        (StoryArcFile newArc, WorldState newWorld) = QuestOps.AddQuest(ctx.Arc, world, quest);

        return new QuestActionResult(
            newArc,
            newWorld,
            null,
            dungeonWrites,
            [$"Quest '{action.Quest.Title}' added ({questId}) — dungeon '{dungeonId}' {resolution}."]);
    }

    /// <summary>
    /// create_dungeon (§13.2's standalone row — D6): <see
    /// cref="QuestDungeons.CreateStandalone"/> carves the questless dungeon
    /// (the engine assigns id + level; NO flag bind), the index entry
    /// appends to the working world and the carved file rides DungeonWrites.
    /// The §20 gate does not depend on it (m3.md D1).
    /// </summary>
    private static QuestActionResult HandleCreateDungeon(QuestActionContext ctx, CreateDungeonAction action)
    {
        QuestDungeonResult carved = QuestDungeons.CreateStandalone(
            action.ThemeId, action.Floors, action.Name, ctx.PartyAvgLevel,
            ctx.CampaignSeed, ctx.World, ctx.Arc);

        WorldState world = ctx.World with
        {
            Dungeons = [.. ctx.World.Dungeons, carved.NewIndexEntry!],
        };

        return new QuestActionResult(
            null,
            world,
            null,
            [(DungeonWritePath(carved.DungeonId), carved.Bound)],
            [$"Dungeon '{carved.DungeonId}' carved — {carved.Bound.Floors.Count} floors at level {carved.Bound.Level}."]);
    }

    /// <summary>
    /// complete_quest (§11.3 step 4 — D1/D5/D7): <see
    /// cref="QuestOps.TurnIn"/> — the §13.2 precondition (visible +
    /// ready_to_turn_in OR active with every declared flag fired — the T1.3
    /// reading that keeps the M3 validator and this handler in step), the
    /// reward grant via ApplyRewards and the D1 story-successor unlock
    /// (visible+active). The precondition throws ride the executor's
    /// per-action isolation (named reasons).
    /// </summary>
    private static QuestActionResult HandleCompleteQuest(QuestActionContext ctx, CompleteQuestAction action)
    {
        (WorldState world, InventoryFile inv) = QuestOps.TurnIn(
            ctx.Arc, ctx.World, ctx.Inv, action.QuestId);

        return new QuestActionResult(
            null,
            world,
            inv,
            [],
            [$"Quest '{action.QuestId}' completed — reward granted."]);
    }

    /// <summary>
    /// The repo-relative write path of a dungeon file — <c>dungeons/
    /// &lt;id&gt;.json</c> (the SaveRepository's campaign-dir layout, minus
    /// the campaign root + id: the application layer (T4.1) combines them
    /// with the campaign id when it calls <c>WriteDungeon</c>; the file's
    /// <see cref="DungeonFile.Id"/> IS the repository key).
    /// </summary>
    private static string DungeonWritePath(string dungeonId) => $"dungeons/{dungeonId}.json";
}
