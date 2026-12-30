using System.Text;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

// Quest domain ops (M4 T1.2/T1.3, spec D1/D2/D3/D4/D7 — §11.1/§12.5/§6.1/
// §11.3/§13.2): quest-id assignment, add_quest validation + append with D1
// birth states, accept, flag evaluation, turn-in (reward grant + story-
// successor unlock), set_flag (declared/lore/reserved), visibility + the
// M9 travelable query (D-M9-1 — unlock progression).
//
// PURE (the M1 InventoryOps pattern): inputs are never mutated; every op
// returns NEW records. NO file IO (D10 — persistence is the application
// layer's job; T4.1 applies the returned records and writes them). No RNG
// anywhere — determinism is structural, asserted by the suite, never assumed.
//
// Ordering contract (AddQuest): the caller resolves the dungeon FIRST —
// existing id, or inline (QuestDungeons.CreateForQuest + index append,
// T1.4) — so quest.Dungeon is a KNOWN id in world.Dungeons here (§5 sketch).
//
// Birth states (D1): story quests are born visible+active (quest 1 — §6.1;
// the Ruler auto-offers, so there is NO accept step — AcceptQuest throws on
// the story state); side quests are born visible+hidden = "posted" on the
// giver's board (accept → active). The caller's Status/Visible inputs are
// ignored — the engine owns the lifecycle.
//
// AcceptQuest kind inference (D5 reconciliation): QuestEntry (world.json's
// echo — the LIVE state, D5) carries NO Kind, and the §5 signature is
// world-only. The side-vs-story check resolves through the D1 state
// invariant instead: story quests NEVER occupy visible+hidden (quest 1 is
// born active, successors unlock active), so a visible+hidden entry is
// necessarily a posted side quest, and a visible+active entry at accept
// time is the story auto-offer state (or an already-accepted side quest —
// both rejected; the message leads with the D1-documented story rule).
// Recorded for the phase-1 handoff.
//
// M9 travelable refinement (D-M9-1 — owner playtest feedback: "all but one
// dungeon should be hidden … unlock as the game progresses"; supersedes
// D2's posted-never-locks clause): travelable = index status "accessible"
// AND NO referencing quest entry !Visible (the story gate — unchanged;
// §12.5 "story dungeons appear only when their quest is visible") AND NO
// referencing quest entry POSTED (visible + "hidden" — the D1 posted-side
// state) UNLESS some other quest referencing the same dungeon is already
// UNLOCKED (visible + status != "hidden" — per the D1 invariant that is a
// story quest or an accepted side quest). The escape keeps a posted side
// quest bound onto an already-unlocked dungeon (the barkeep def binds
// quest 1's dungeon) from locking it — without it a fresh campaign would
// show ZERO travelable dungeons. Consequences: a fresh campaign shows
// exactly quest 1's dungeon; accepting a posted side quest at the request
// board (AcceptQuest hidden → active) unlocks its inline dungeon; the
// story turn-in unlocks the successor's dungeon (visible+active); a
// completed/ready quest keeps its dungeon re-enterable (§12.5 resume). The
// shipped consumers (WalkCommand.SelectTravelableDungeon +
// LabyrinthScene.BuildTravelableList + DungeonWalkScene.BuildTravelableList)
// all read this helper — one rule, one source. Owner-approved deviation
// (plan rule 8 / m7 rule 10): D2's "a posted side quest never locks its
// dungeon" is SUPERSEDED for the inline side dungeons.
//
// Turn-in (T1.3 — D1/D5/D7, §11.3 step 4 + §13.2): the precondition reads
// the WORLD entry (the live state, D5) — Visible AND (status
// "ready_to_turn_in" OR status "active" with EVERY declared flag fired —
// §13.2's complete_quest row: "quest must be active with all flags set";
// BOTH readings are accepted, documented per the T1.3 card: EvaluateQuests
// lands the promotion outside dialog, mid-dialog a fired quest is still
// active, and the active+all-flags acceptance keeps the M3 validator and
// the T2.3 handler in step). Flag names come from the ARC (D5); the
// successor lookup is an arc-order filter on Kind == "story" (Quest
// carries NO chain-link field — D5; appended side quests never break the
// story chain): the next story quest unlocks visible+active (D1
// auto-offer). Side turn-ins and the final story quest unlock NOTHING.
// The reward grants via InventoryOps.ApplyRewards (D7 — shards are NOT a
// §11.1 reward field; AddQuest validated membership/non-negative at add
// time, ApplyRewards re-guards at grant time — all-or-nothing).
//
// SetFlag (T1.3 — D4, §13.2's set_flag row): snake_case + not reserved
// (FlagRegistry rules, consumed); a DECLARED name fires the quest flag
// legitimately (§11.2's door row — "or set the flag in dialog"), an
// undeclared valid name becomes a LORE flag (§11.2 free-form — dialog
// context only, never geometry). The fired-set union is IDEMPOTENT (the
// D12 merge pattern — the same name fired twice lands once).
//
// Null stance (the FlagRegistry precedent): a null non-nullable string
// cannot reach these ops from deserialized records (STJ fails on the
// non-nullable string first); hand-built fixtures are the caller's
// responsibility.

/// <summary>
/// The quest-domain lifecycle operations (M4 T1.2/T1.3): the D3
/// engine-assigned id scheme, <c>add_quest</c> validation + append with D1
/// birth states, side-quest accept, flag-driven promotion to
/// <c>ready_to_turn_in</c>, the turn-in loop (§11.3 step 4 — reward grant
/// + story-successor unlock), <c>set_flag</c> (declared/lore/reserved),
/// the journal visibility filter and the M9 travelable rule (D-M9-1 —
/// unlock progression). PURE:
/// inputs are never mutated; every op returns NEW records. NO file IO (D10
/// — persistence is the application layer's job).
/// </summary>
public static class QuestOps
{
    /// <summary>
    /// The castle Ruler's npc id — the giver of EVERY story quest (§6.1/§7.1:
    /// "all story quests are given by one specific NPC in the castle — the
    /// castle's Ruler"). Matches M3's roster id (m3.md D6 — the ids are
    /// pinned by <c>assets/npcs.json</c>; <c>castle_ruler</c> verified there)
    /// and D9's catalog givers.
    /// </summary>
    public const string RulerGiverId = "castle_ruler";

    /// <summary>
    /// The dungeon-id shape that carries the theme id (Quest has no ThemeId —
    /// CampaignFactory's contract): <c>dg_&lt;theme&gt;_&lt;NN&gt;</c> —
    /// "dg_crypt_01" → "crypt".
    /// </summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_(\w+)_\d{2}$", RegexOptions.Compiled);

    /// <summary>
    /// Assigns the engine-owned quest id (D3): <c>q_{slug(title)}</c> +
    /// <c>_2</c>/<c>_3</c>… collision suffix against the existing arc ids —
    /// the <see cref="StubArcGenerator"/> precedent keeps one id vocabulary
    /// (the §13.2 quest object carries NO id — the engine owns it; catalog
    /// defs use stable pinned ids).
    /// </summary>
    /// <param name="arc">The campaign's story arc (the id universe).</param>
    /// <param name="title">The quest title to slug.</param>
    /// <returns>The first free id: <c>q_{slug}</c>, or <c>q_{slug}_{N}</c>
    /// (N ≥ 2) on collision — deterministic (lowest free suffix).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arc"/> or
    /// <paramref name="title"/> is null.</exception>
    public static string AssignQuestId(StoryArcFile arc, string title)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(title);

        var taken = new HashSet<string>(arc.Quests.Select(q => q.Id), StringComparer.Ordinal);

        string baseId = $"q_{Slug(title)}";
        string candidate = baseId;
        int suffix = 2;
        while (!taken.Add(candidate))
        {
            candidate = $"{baseId}_{suffix++}";
        }

        return candidate;
    }

    /// <summary>
    /// Validates the quest and appends it: the full <see cref="Quest"/>
    /// record to <c>arc.Quests</c> and the <see cref="QuestEntry"/> echo to
    /// <c>world.Quests</c> (D5 — the echo is the LIVE state; arc.json
    /// content is append-only). Birth state per D1 — story: visible+active
    /// (the Ruler auto-offers); side: visible+hidden ("posted" on the
    /// giver's board). The caller's <c>Status</c>/<c>Visible</c> are
    /// OVERWRITTEN by the birth state — the engine owns the lifecycle.
    /// </summary>
    /// <remarks>
    /// Validation order (the T1.2 card's field list, each throw naming the
    /// field): kind → giver → description → floors → flag count → flag-name
    /// validity → reserved → campaign-wide collision → dungeon shape →
    /// theme → reward items → reward gold → id uniqueness → known dungeon.
    /// The known-dungeon check comes LAST so a malformed id reports its
    /// SHAPE (not merely "unknown") — a known-first order would collapse the
    /// bad-shape case into the unknown-dungeon throw. The caller resolves
    /// the dungeon FIRST (ordering contract — file header), so the final
    /// check only fires on a caller-ordering bug.
    /// </remarks>
    /// <param name="arc">The campaign's story arc (the id + flag universe).</param>
    /// <param name="world">The campaign world state (the dungeon index + the echo target).</param>
    /// <param name="quest">The quest to validate and append (id already assigned via <see cref="AssignQuestId"/>).</param>
    /// <returns>The NEW (arc, world) pair with the quest appended.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arc"/>, <paramref name="world"/> or <paramref name="quest"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// A field is invalid — the throw names it (<c>quest.Kind</c> /
    /// <c>quest.Giver</c> / <c>quest.Description</c> / <c>quest.Floors</c> /
    /// <c>quest.Flags</c> / <c>quest.Dungeon</c> / <c>quest.Reward.Items</c> /
    /// <c>quest.Reward.Gold</c> / <c>quest.Id</c>), the CampaignFactory
    /// precedent.
    /// </exception>
    public static (StoryArcFile Arc, WorldState World) AddQuest(StoryArcFile arc, WorldState world, Quest quest)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(quest);

        ValidateQuest(quest, arc, world);

        bool isStory = quest.Kind == "story";
        Quest born = quest with
        {
            Status = isStory ? "active" : "hidden", // D1 birth state
            Visible = true,
        };
        QuestEntry echo = new(born.Id, born.Status, born.Visible, born.Dungeon);

        StoryArcFile newArc = arc with { Quests = [.. arc.Quests, born] };
        WorldState newWorld = world with { Quests = [.. world.Quests, echo] };
        return (newArc, newWorld);
    }

    /// <summary>
    /// Accepts a POSTED side quest: visible + hidden → active (D1 — "posted
    /// on the giver's board"; the tavern request board is the universal
    /// accept point, T3.5). Story quests never need an accept step — the
    /// Ruler auto-offers (§6.1) — so the story state throws.
    /// </summary>
    /// <remarks>
    /// Kind inference (D5 reconciliation — file header): <see cref="QuestEntry"/>
    /// carries no Kind, so the world-only rule resolves through the D1 state
    /// invariant — story quests never occupy visible+hidden, so a
    /// visible+hidden entry is necessarily a posted side quest (accept it);
    /// a visible+active entry is the story auto-offer state (or an
    /// already-accepted side quest — both rejected, message names the id).
    /// </remarks>
    /// <param name="world">The campaign world state (the LIVE quest rows).</param>
    /// <param name="questId">The quest id to accept.</param>
    /// <returns>The NEW world with the quest's status flipped to <c>active</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> or <paramref name="questId"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">Unknown <paramref name="questId"/> (the catalog idiom — the message names the id).</exception>
    /// <exception cref="InvalidOperationException">
    /// The quest cannot be accepted — the message names the id (+ state):
    /// the story auto-offer state ("story quests are auto-offered", D1) or
    /// any other non-posted state.
    /// </exception>
    public static WorldState AcceptQuest(WorldState world, string questId)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(questId);

        QuestEntry entry = world.Quests.FirstOrDefault(q => q.Id == questId)
            ?? throw new KeyNotFoundException(
                $"Unknown quest id \"{questId}\" — world.json holds no entry for it.");

        // D1 state invariant: visible+hidden is exclusively the posted
        // side-quest state (story quests are born/unlock visible+active).
        if (entry.Visible && entry.Status == "hidden")
        {
            var accepted = new List<QuestEntry>(world.Quests.Count);
            foreach (QuestEntry row in world.Quests)
            {
                accepted.Add(row.Id == questId ? row with { Status = "active" } : row);
            }

            return world with { Quests = accepted };
        }

        if (entry.Visible && entry.Status == "active")
        {
            throw new InvalidOperationException(
                $"Quest \"{questId}\" cannot be accepted — story quests are auto-offered (D1); "
                + $"the quest is already active and AcceptQuest only accepts posted (visible+hidden) side quests.");
        }

        throw new InvalidOperationException(
            $"Quest \"{questId}\" cannot be accepted — visible={entry.Visible}, status \"{entry.Status}\"; "
            + "only a posted (visible+hidden) side quest can be accepted (D1).");
    }

    /// <summary>
    /// Promotes fully-fired quests: per world entry — visible + status ∈
    /// {hidden, active} + EVERY flag the arc quest declares ∈
    /// <c>world.Flags</c> → <c>ready_to_turn_in</c>; everything else
    /// unchanged. Flag names come from the ARC (D5 — world entries are
    /// summaries); an entry with no arc counterpart is left unchanged (no
    /// content to evaluate against). A posted (visible+hidden) side quest
    /// promotes once its flags fire (D1 — the verify case).
    /// </summary>
    /// <param name="arc">The campaign's story arc (the declared flag names per quest).</param>
    /// <param name="world">The campaign world state (the fired flags + the rows to evaluate).</param>
    /// <returns>The NEW world with promoted statuses.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arc"/> or <paramref name="world"/> is null.</exception>
    public static WorldState EvaluateQuests(StoryArcFile arc, WorldState world)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(world);

        var questsById = new Dictionary<string, Quest>(StringComparer.Ordinal);
        foreach (Quest quest in arc.Quests)
        {
            questsById[quest.Id] = quest; // ids are unique by invariant (D3 — AddQuest validates)
        }

        var evaluated = new List<QuestEntry>(world.Quests.Count);
        foreach (QuestEntry entry in world.Quests)
        {
            bool promotes = entry.Visible
                && (entry.Status == "hidden" || entry.Status == "active")
                && questsById.TryGetValue(entry.Id, out Quest? quest)
                && quest is not null
                && quest.Flags.All(flag => world.Flags.Contains(flag.Name));

            evaluated.Add(promotes ? entry with { Status = "ready_to_turn_in" } : entry);
        }

        return world with { Quests = evaluated };
    }

    /// <summary>
    /// Turns in a quest — the §11.3 step 4 completion &amp; reward loop: the
    /// quest completes, its reward lands in the inventory via
    /// <see cref="InventoryOps.ApplyRewards"/>, and a STORY turn-in unlocks
    /// the next story quest visible+active (D1 auto-offer — "the Ruler
    /// offers it", §6.1). Side turn-ins unlock nothing; the final story
    /// quest has no successor.
    /// </summary>
    /// <remarks>
    /// Precondition (the T1.3 card's §13.2 reading — BOTH accepted,
    /// documented): the world entry is <c>Visible</c> AND its status is
    /// <c>ready_to_turn_in</c> OR <c>active</c> with EVERY declared flag
    /// fired (§13.2's complete_quest row: "quest must be active with all
    /// flags set"). <see cref="EvaluateQuests"/> normally lands the
    /// promotion outside dialog (D11); mid-dialog a fired quest is still
    /// <c>active</c>, so the active+all-flags acceptance keeps the M3
    /// validator and the T2.3 handler in step. Status/visibility read from
    /// the WORLD entry (the live state, D5); <c>Kind</c>, flags and reward
    /// from the arc quest (<see cref="QuestEntry"/> carries no Kind/content
    /// — D5).
    ///
    /// Successor lookup (D1/D5 — <see cref="Quest"/> carries NO chain-link
    /// field): the next <c>Kind == "story"</c> quest AFTER the completed
    /// one in arc order — the story-only filter means appended side quests
    /// never break the story chain. A side turn-in and the final story
    /// quest unlock NOTHING.
    ///
    /// Reward (D7): shards are NOT a §11.1 reward field (0);
    /// <see cref="QuestOps.AddQuest"/> validated membership/non-negative at
    /// add time and <see cref="InventoryOps.ApplyRewards"/> re-guards at
    /// grant time (gold ≥ 0, item ids ∈ ItemCatalog, qty ≥ 1 —
    /// all-or-nothing: a rejected reward leaves every input untouched).
    /// Numeric caps stay with M7's balance pass.
    /// </remarks>
    /// <param name="arc">The campaign's story arc (Kind + declared flags + reward per quest).</param>
    /// <param name="world">The campaign world state (the live quest rows + the fired flags).</param>
    /// <param name="inv">The party inventory the reward lands in.</param>
    /// <param name="questId">The quest id to turn in.</param>
    /// <returns>The NEW (world, inv) pair: the quest <c>completed</c> (+ the story successor unlocked <c>visible+active</c> when one exists), the reward applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arc"/>, <paramref name="world"/>, <paramref name="inv"/> or <paramref name="questId"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">Unknown <paramref name="questId"/> (the catalog idiom — the message names the id).</exception>
    /// <exception cref="InvalidOperationException">
    /// The quest cannot be turned in — the message names the id (+ state):
    /// hidden/invisible, <c>active</c> without all flags fired, already
    /// <c>completed</c>, or a world entry with no arc content (the arc and
    /// world out of sync — D5).
    /// </exception>
    public static (WorldState World, InventoryFile Inv) TurnIn(StoryArcFile arc, WorldState world, InventoryFile inv, string questId)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(inv);
        ArgumentNullException.ThrowIfNull(questId);

        QuestEntry entry = world.Quests.FirstOrDefault(q => q.Id == questId)
            ?? throw new KeyNotFoundException(
                $"Unknown quest id \"{questId}\" — world.json holds no entry for it.");

        Quest quest = arc.Quests.FirstOrDefault(q => q.Id == questId)
            ?? throw new InvalidOperationException(
                $"Quest \"{questId}\" has a world entry but no arc content — the arc and world are out of sync "
                + "(D5: every echo appends alongside its quest).");

        if (!entry.Visible || entry.Status == "hidden")
        {
            throw new InvalidOperationException(
                $"Quest \"{questId}\" cannot be turned in — visible={entry.Visible}, status \"{entry.Status}\"; "
                + "only a visible ready_to_turn_in quest (or an active quest with ALL flags fired — §13.2) can be turned in.");
        }

        if (entry.Status == "completed")
        {
            throw new InvalidOperationException(
                $"Quest \"{questId}\" is already completed — turning it in again would double-grant the reward.");
        }

        // The §13.2 reading: ready_to_turn_in, OR active with every
        // declared flag fired (flag names come from the arc — D5).
        if (entry.Status != "ready_to_turn_in"
            && !(entry.Status == "active" && quest.Flags.All(f => world.Flags.Contains(f.Name))))
        {
            IReadOnlyList<string> missing = [.. quest.Flags.Where(f => !world.Flags.Contains(f.Name)).Select(f => f.Name)];
            string missingDetail = missing.Count > 0
                ? $" (missing: {string.Join(", ", missing.Select(m => $"\"{m}\""))})"
                : string.Empty;
            throw new InvalidOperationException(
                $"Quest \"{questId}\" cannot be turned in — status \"{entry.Status}\" with flags NOT all fired"
                + missingDetail
                + "; turn-in requires ready_to_turn_in or active with every declared flag in world.Flags (§13.2).");
        }

        // Story successor (D1 auto-offer): the next Kind == "story" quest
        // AFTER the completed one in arc order (story-only filter — D5).
        Quest? successor = FindStorySuccessor(arc, quest);
        if (successor is not null && !world.Quests.Any(q => q.Id == successor.Id))
        {
            throw new InvalidOperationException(
                $"Story successor \"{successor.Id}\" has no world entry — the arc and world are out of sync (D5).");
        }

        // Reward grant — ApplyRewards validates BEFORE building (gold ≥ 0,
        // item ids ∈ ItemCatalog, qty ≥ 1), so a corrupt reward throws with
        // every input untouched (all-or-nothing — D7).
        InventoryFile rewarded = InventoryOps.ApplyRewards(inv, quest.Reward.Gold, 0, quest.Reward.Items);

        var quests = new List<QuestEntry>(world.Quests.Count);
        foreach (QuestEntry row in world.Quests)
        {
            if (row.Id == questId)
            {
                // Completed stays visible — the journal DIMS completed rows
                // (D1/§16), it does not hide them.
                quests.Add(row with { Status = "completed" });
            }
            else if (successor is not null && row.Id == successor.Id)
            {
                // D1 auto-offer: the successor unlocks visible+active in ONE
                // beat (§11.3 step 4 — "next quest offered, journal updated").
                quests.Add(row with { Visible = true, Status = "active" });
            }
            else
            {
                quests.Add(row);
            }
        }

        return (world with { Quests = quests }, rewarded);
    }

    /// <summary>
    /// Fires a flag (D4/§13.2's set_flag row): the name must satisfy the
    /// snake_case rule (<see cref="FlagRegistry.IsValidName"/>) and must
    /// NOT be the reserved <c>castle_variant</c> (§6.2 — Chronicler mode
    /// only; D4 rejects it everywhere outside Chronicler mode — the
    /// dialog-mode wire rejection ships in M3's ActionValidator, this is
    /// the domain rule). A DECLARED quest-flag name fires the quest flag
    /// legitimately (§11.2's door row — "or set the flag in dialog"); an
    /// undeclared valid name becomes a LORE flag (§11.2 free-form —
    /// "heard the crypt rumor", feeds dialog context only, never geometry).
    /// The fired-set union is IDEMPOTENT — the D12 merge pattern: the same
    /// name fired twice lands ONCE.
    /// </summary>
    /// <param name="world">The campaign world state (the fired flags).</param>
    /// <param name="name">The flag name to fire.</param>
    /// <returns>The NEW world with the name in the fired set (a new record even when the name already fired — the M1 no-op precedent).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> or <paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The name violates the snake_case rule or is the reserved
    /// <c>castle_variant</c> — the throw names the offender.
    /// </exception>
    public static WorldState SetFlag(WorldState world, string name)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(name);

        if (!FlagRegistry.IsValidName(name))
        {
            throw new ArgumentException(
                $"Flag name \"{name}\" violates the snake_case rule (D4/§13.7: ^[a-z0-9]+(_[a-z0-9]+)*$).",
                nameof(name));
        }

        if (FlagRegistry.IsReserved(name))
        {
            throw new ArgumentException(
                $"Flag name \"{name}\" is reserved (§6.2 — Chronicler mode only; D4 rejects it everywhere else).",
                nameof(name));
        }

        // Union, idempotent (the D12 merge pattern): an already-fired name
        // lands once. A NEW record either way — the M1 no-op precedent.
        var flags = new List<string>(world.Flags);
        if (!flags.Contains(name))
        {
            flags.Add(name);
        }

        return world with { Flags = flags };
    }

    /// <summary>
    /// The successor lookup (D1/D5 — <see cref="Quest"/> carries NO
    /// chain-link field): the first <c>Kind == "story"</c> quest AFTER
    /// <paramref name="completed"/> in arc order. Returns null when the
    /// completed quest is not a story quest (a side turn-in unlocks
    /// nothing — the request board is not the story chain) or no story
    /// quest follows (the final quest).
    /// </summary>
    private static Quest? FindStorySuccessor(StoryArcFile arc, Quest completed)
    {
        if (completed.Kind != "story")
        {
            return null;
        }

        bool pastCompleted = false;
        foreach (Quest candidate in arc.Quests)
        {
            if (pastCompleted)
            {
                if (candidate.Kind == "story")
                {
                    return candidate;
                }
            }
            else if (candidate.Id == completed.Id)
            {
                pastCompleted = true;
            }
        }

        return null;
    }

    /// <summary>
    /// The journal base filter (D1 — §16 "visible quests only"): the
    /// <see cref="QuestEntry"/> rows with <c>Visible</c>, in world order.
    /// </summary>
    /// <param name="world">The campaign world state.</param>
    /// <returns>A NEW list of the visible rows (empty when none are visible).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
    public static IReadOnlyList<QuestEntry> VisibleQuests(WorldState world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return [.. world.Quests.Where(q => q.Visible)];
    }

    /// <summary>
    /// The M9 travelable rule (D-M9-1 — supersedes D2's posted-never-locks
    /// clause for inline side dungeons): the dungeon index entry exists with
    /// status <c>"accessible"</c>, AND NO quest entry referencing it is
    /// <c>!Visible</c> (the story gate — unchanged; §12.5 "story dungeons
    /// appear only when their quest is visible"; per the D1 invariant a
    /// !Visible reference is a hidden story quest), AND NO quest entry
    /// referencing it is POSTED (visible + <c>"hidden"</c> — the D1
    /// posted-side state) UNLESS some other quest referencing the same
    /// dungeon is already UNLOCKED (visible + status != <c>"hidden"</c> —
    /// per the D1 invariant that is a story quest or an accepted side
    /// quest). The escape keeps a posted side quest bound onto an
    /// already-unlocked dungeon (the barkeep def binds quest 1's dungeon)
    /// from locking it — without it a fresh campaign would show ZERO
    /// travelable dungeons. Accepting the posted quest (AcceptQuest
    /// hidden → active) or the story turn-in (the successor unlocks
    /// visible+active) therefore unlocks the dungeon; a completed or
    /// <c>ready_to_turn_in</c> quest keeps its dungeon re-enterable
    /// (§12.5 resume). An id absent from the index is NOT travelable (a
    /// query, not a validation — false, not a throw).
    /// </summary>
    /// <param name="world">The campaign world state.</param>
    /// <param name="dungeonId">The dungeon id to query.</param>
    /// <returns>true when the dungeon is travelable under the M9 rule.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> or <paramref name="dungeonId"/> is null.</exception>
    public static bool IsTravelable(WorldState world, string dungeonId)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(dungeonId);

        DungeonIndexEntry? indexEntry = world.Dungeons.FirstOrDefault(d => d.Id == dungeonId);
        if (indexEntry is null || indexEntry.Status != "accessible")
        {
            return false;
        }

        // The story gate + the posted-side lock (M9 / D-M9-1): a !Visible
        // reference locks unconditionally (the story gate — unchanged); a
        // POSTED (visible + "hidden") reference locks until accepted UNLESS
        // some other reference is already unlocked (visible + status !=
        // "hidden" — per the D1 invariant a story quest or an accepted side
        // quest; the barkeep escape — a posted def bound onto quest 1's
        // dungeon must not lock the story dungeon).
        bool postedLock = false;
        bool unlockedReference = false;
        foreach (QuestEntry quest in world.Quests)
        {
            if (quest.Dungeon != dungeonId)
            {
                continue;
            }

            if (!quest.Visible)
            {
                return false; // the story gate (unchanged)
            }

            if (quest.Status == "hidden")
            {
                postedLock = true; // posted side quest — pending accept
            }
            else
            {
                unlockedReference = true; // story or accepted side — the escape
            }
        }

        return !postedLock || unlockedReference;
    }

    /// <summary>
    /// The T1.2 card's full validation set — EACH failure throws naming the
    /// field (the CampaignFactory <c>ArgumentException(message, paramName)</c>
    /// precedent; ranges throw <see cref="ArgumentOutOfRangeException"/>,
    /// same catch base). Flag rules are CONSUMED from <see cref="FlagRegistry"/>
    /// (D4), never re-implemented.
    /// </summary>
    private static void ValidateQuest(Quest quest, StoryArcFile arc, WorldState world)
    {
        // Kind (§11.1): "story" or "side".
        if (quest.Kind != "story" && quest.Kind != "side")
        {
            throw new ArgumentException(
                $"Quest kind \"{quest.Kind}\" is invalid — the kind must be \"story\" or \"side\" (§11.1).",
                "quest.Kind");
        }

        // Giver (§6.1/§7.1): story → the castle Ruler only (RulerGiverId —
        // M3 roster id, m3.md D6); side → a non-empty snake_case npc id
        // (the FlagRegistry name rule — one source of truth; every M3
        // roster id in assets/npcs.json satisfies it).
        if (quest.Kind == "story")
        {
            if (quest.Giver != RulerGiverId)
            {
                throw new ArgumentException(
                    $"Story quests are given by the castle Ruler only (§6.1/§7.1) — quest.Giver must be \"{RulerGiverId}\", got \"{quest.Giver}\".",
                    "quest.Giver");
            }
        }
        else if (quest.Giver.Length == 0 || !FlagRegistry.IsValidName(quest.Giver))
        {
            throw new ArgumentException(
                $"Side quest giver \"{quest.Giver}\" is invalid — it must be a non-empty snake_case npc id (the M3 roster, assets/npcs.json).",
                "quest.Giver");
        }

        // Description (§11.1): REQUIRED, non-empty (1–2 sentences).
        if (quest.Description.Length == 0)
        {
            throw new ArgumentException(
                "Quest description must not be empty (§11.1 — description is REQUIRED, 1–2 sentences).",
                "quest.Description");
        }

        // Floors (§13.2): 1–4.
        if (quest.Floors is < 1 or > 4)
        {
            throw new ArgumentOutOfRangeException(
                "quest.Floors",
                $"Quest floors must be 1–4 (§13.2), got {quest.Floors}.");
        }

        // Flags count (§11.1/A.6): 1–4.
        if (quest.Flags.Count is < 1 or > 4)
        {
            throw new ArgumentException(
                $"A quest declares 1–4 flags (§11.1/A.6), got {quest.Flags.Count}.",
                "quest.Flags");
        }

        // Flag names (D4 — FlagRegistry rules, consumed): snake_case, then
        // not reserved (castle_variant — §6.2 Chronicler mode only).
        foreach (FlagDecl flag in quest.Flags)
        {
            if (!FlagRegistry.IsValidName(flag.Name))
            {
                throw new ArgumentException(
                    $"Flag name \"{flag.Name}\" violates the snake_case rule (D4/§13.7: ^[a-z0-9]+(_[a-z0-9]+)*$).",
                    "quest.Flags");
            }

            if (FlagRegistry.IsReserved(flag.Name))
            {
                throw new ArgumentException(
                    $"Flag name \"{flag.Name}\" is reserved (§6.2 — Chronicler mode only; D4).",
                    "quest.Flags");
            }
        }

        // Campaign-wide uniqueness (D4 — FlagRegistry.DuplicateNames:
        // collision with a declared name OR a repeat within the quest —
        // one firing must never tick two checklists).
        IReadOnlyList<string> duplicates = FlagRegistry.DuplicateNames(arc, [.. quest.Flags.Select(f => f.Name)]);
        if (duplicates.Count > 0)
        {
            throw new ArgumentException(
                $"Flag name(s) {string.Join(", ", duplicates.Select(d => $"\"{d}\""))} collide campaign-wide — "
                + "repeated within the quest or already declared by another quest (D4: one firing must never tick two checklists).",
                "quest.Flags");
        }

        // Dungeon id shape (CampaignFactory's contract — the theme lives in
        // the id prefix): ^dg_(\w+)_\d{2}$.
        Match dungeonMatch = DungeonIdPattern.Match(quest.Dungeon);
        if (!dungeonMatch.Success)
        {
            throw new ArgumentException(
                $"The quest dungeon id \"{quest.Dungeon}\" does not match the dg_<theme>_<NN> shape "
                + "(^dg_(\\w+)_\\d{2}$) — the theme lives in the dungeon-id prefix (CampaignFactory's contract).",
                "quest.Dungeon");
        }

        // Theme (§15.7): parsed from the id, must be a ThemeCatalog theme.
        string themeId = dungeonMatch.Groups[1].Value;
        if (!ThemeCatalog.V1.Any(t => t.Id == themeId))
        {
            throw new ArgumentException(
                $"Unknown theme \"{themeId}\" in dungeon id \"{quest.Dungeon}\" (§15.7 — themes come from ThemeCatalog).",
                "quest.Dungeon");
        }

        // Reward items (§15.2 / D7): every id must be in ItemCatalog — M4
        // validates membership only (caps are M7's balance pass).
        foreach (InventoryItem item in quest.Reward.Items)
        {
            if (!ItemCatalog.All.Any(i => i.Id == item.ItemId))
            {
                throw new ArgumentException(
                    $"Reward item \"{item.ItemId}\" is not in the item catalog (§15.2 — D7: M4 validates membership only).",
                    "quest.Reward.Items");
            }
        }

        // Reward gold (D7): non-negative (caps stay with M7).
        if (quest.Reward.Gold < 0)
        {
            throw new ArgumentOutOfRangeException(
                "quest.Reward.Gold",
                $"Quest reward gold must be non-negative (§11.1; D7 — M4 validates non-negative only), got {quest.Reward.Gold}.");
        }

        // Id uniqueness (D3): engine-assigned ids are unique in the arc.
        if (arc.Quests.Any(q => q.Id == quest.Id))
        {
            throw new ArgumentException(
                $"Quest id \"{quest.Id}\" already exists in the arc (D3 — ids are engine-assigned via AssignQuestId and unique).",
                "quest.Id");
        }

        // Known dungeon (the ordering contract): the caller resolved the
        // dungeon FIRST, so quest.Dungeon must be in the world index here.
        if (!world.Dungeons.Any(d => d.Id == quest.Dungeon))
        {
            throw new ArgumentException(
                $"Unknown dungeon id \"{quest.Dungeon}\" — not in the world index; resolve the dungeon FIRST "
                + "(inline: QuestDungeons.CreateForQuest + index append — the AddQuest ordering contract).",
                "quest.Dungeon");
        }
    }

    /// <summary>
    /// Title → slug — the SAME rules as <see cref="StubArcGenerator"/>'s
    /// Slug (D3: lowercase, non-alphanumerics → '_', runs collapse, leading
    /// and trailing '_' trimmed; "Winter's Maw" → "winter_s_maw"). The stub's
    /// method is private, so the rule is mirrored here — one documented id
    /// vocabulary.
    /// </summary>
    private static string Slug(string title)
    {
        var slug = new StringBuilder(title.Length + 4);
        foreach (char c in title.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '_')
            {
                slug.Append('_');
            }
        }

        while (slug.Length > 0 && slug[^1] == '_')
        {
            slug.Length--;
        }

        return slug.ToString();
    }
}