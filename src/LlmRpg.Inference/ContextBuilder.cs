using System.Text;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Inference;

// ContextBuilder (M3 T2.2, spec §13.4 / §13.5 / §5.2): renders the per-turn
// CONTEXT block the dialogue engine passes alongside the §13.3 system prompt.
// Every conversation turn carries the triggered flags, the active quests, the
// dungeon list + selectable themes, the focused quest's description and the
// last few dialogs between this NPC and the player about that quest (§13.4) —
// built from the LIVE save-state records (§5.2: campaign/party/inventory/
// world/story-arc), so the NPC can only cite what the context passes (D13/R6).
//
// Block order: world → story (M8 story/dialogue depth: chapter progress +
// dialogue stage) → flags → quests → dungeons → themes → quest_focus (when
// applicable) → player → progress (when applicable). The §13.4 example shows
// no <story>/<progress> block — <story> is the campaign's book-progress
// summary and <progress> is the focused dungeon's runtime summary (D13);
// <progress> stays appended LAST after <player>, the one placement choice the
// example leaves open.
//
// PURE + DETERMINISTIC (the InventoryOps / DialogMemory precedent): Build
// never mutates the input records, touches no RNG/clock/IO, and logs NOTHING
// — the caller (T2.7/T3.3) warns via the engine log when EstimateTokens
// exceeds the ~600-token budget (§18's alert). Same input → same string.

/// <summary>
/// The input of one <see cref="ContextBuilder.Build"/> call: the live
/// campaign state (§5.2 save model — the records <c>SaveRepository</c> reads)
/// plus this turn's dialog focus (topic id D7, optional free text, optional
/// focused-quest dialog, optional focused-dungeon runtime state D13).
/// </summary>
/// <param name="Meta">The campaign metadata (<c>campaign.json</c>) — day/time for <c>&lt;world&gt;</c>.</param>
/// <param name="Party">The party roster (<c>party.json</c>) — <c>Active</c> levels feed <c>party_avg_level</c>.</param>
/// <param name="Inventory">The inventory (<c>inventory.json</c>) — gold/shards for <c>&lt;world&gt;</c>.</param>
/// <param name="World">The world state (<c>world.json</c>) — flags, quest entries and the dungeon index.</param>
/// <param name="Arc">The story arc (<c>story/arc.json</c>), or null — quest titles/descriptions/flag names degrade gracefully without it (documented per block).</param>
/// <param name="RecentQuestDialog">The quest-scoped dialog turns (§13.5's second store) for the focused quest — the caller passes the excerpt store's turns; Build renders the LAST <see cref="ContextBuilder.MaxRecentDialog"/> as-is (no QuestId re-filtering).</param>
/// <param name="TopicId">The dialog topic id (D7) — one of "greet", "ask_dungeon_hint", "ask_quest", "request_work", "rumors", "farewell", "free". An unknown id is a PROGRAMMER error (throws), never model input.</param>
/// <param name="FreeText">The player's free text (the §7 "Say something…" row), or null — <c>&lt;player&gt;</c> then renders an empty element (the topic's fixed message is the caller's concern, D7/T2.3+/T3.3).</param>
/// <param name="FocusDungeonId">The focused dungeon's id (the <c>ask_dungeon_hint</c> topic), or null — <c>&lt;progress&gt;</c> falls back to <see cref="DungeonState.DungeonId"/> when this is null.</param>
/// <param name="FocusDungeonState">The focused dungeon's runtime state (<c>dungeons/&lt;id&gt;.state.json</c>, D13), or null — no <c>&lt;progress&gt;</c> block is rendered (the scene guards the missing file).</param>
public sealed record DialogContextInput(
    CampaignMeta Meta,
    PartyFile Party,
    InventoryFile Inventory,
    WorldState World,
    StoryArcFile? Arc,
    IReadOnlyList<DialogTurn> RecentQuestDialog,
    string TopicId,
    string? FreeText,
    string? FocusDungeonId,
    DungeonState? FocusDungeonState);

/// <summary>
/// The §13.4 context-block builder: renders the XML context every dialogue
/// turn passes — <c>&lt;world&gt;</c>, <c>&lt;story&gt;</c> (M8 story/dialogue
/// depth: chapter progress + stage), <c>&lt;flags&gt;</c>, <c>&lt;quests&gt;</c>,
/// <c>&lt;dungeons&gt;</c>, <c>&lt;themes&gt;</c>, <c>&lt;quest_focus&gt;</c>
/// (quest topics only), <c>&lt;player&gt;</c> and <c>&lt;progress&gt;</c>
/// (focused-dungeon runtime state only) — from the live save-state records.
/// </summary>
/// <remarks>
/// <para>
/// <b>Format</b>: LF line endings, two-space indent per nesting level, one
/// element per line (the §13.4 example's wrapped attribute lines are NOT
/// reproduced — the format is deterministic and simple, not prettified).
/// Leaf rows (<c>&lt;world/&gt;</c>, <c>&lt;f/&gt;</c>, <c>&lt;d/&gt;</c>,
/// <c>&lt;t/&gt;</c>, <c>&lt;progress/&gt;</c>) are self-closing; containers
/// (<c>&lt;flags&gt;</c>, <c>&lt;quests&gt;</c>, <c>&lt;dungeons&gt;</c>,
/// <c>&lt;themes&gt;</c>, <c>&lt;quest_focus&gt;</c>,
/// <c>&lt;recent_dialog&gt;</c>, <c>&lt;player&gt;</c>) use start/end pairs —
/// empty <c>&lt;flags&gt;</c>/<c>&lt;quests&gt;</c>/<c>&lt;dungeons&gt;</c>/
/// <c>&lt;themes&gt;</c> still render (the block's presence tells the model
/// "this section exists, it is empty"), while <c>&lt;quest_focus&gt;</c> and
/// its <c>&lt;recent_dialog&gt;</c> are OMITTED when there is nothing to
/// carry (documented per block). <see cref="Build"/> emits a trailing
/// newline after the last block.
/// </para>
/// <para>
/// <b>Truncation</b> (the caps are §13.4's budget lever): <c>&lt;flags&gt;</c>
/// keeps the LAST <see cref="MaxFlags"/> entries — flags append in firing
/// order (set_flag/runner/D12-merge all append), so the list TAIL is the
/// newest; rendering the tail window closest honours §13.4's "newest first"
/// intent (kept rows render in list order — newest-FIRST is not knowable from
/// a plain list). <c>&lt;quests&gt;</c> and <c>&lt;dungeons&gt;</c> keep the
/// FIRST <see cref="MaxQuests"/> / <see cref="MaxDungeons"/> entries (world/
/// index order ≈ story order). <c>&lt;recent_dialog&gt;</c> keeps the LAST
/// <see cref="MaxRecentDialog"/> turns (§13.5's last-5 excerpts), in list
/// order. <c>&lt;themes&gt;</c> is NEVER capped — the full
/// <see cref="ThemeCatalog.V1"/>.
/// </para>
/// <para>
/// <b>Escaping</b>: attribute values AND text content escape <c>&amp; &lt; &gt;
/// "</c> (plus <c>'</c> in attributes) — one helper pair, <c>&amp;</c> always
/// replaced first.
/// </para>
/// <para>
/// <b>Logging</b>: Build logs NOTHING. The caller (T2.7/T3.3) compares
/// <see cref="EstimateTokens"/> against the ~600-token dialog budget and
/// warns via the engine log (§18's alert).
/// </para>
/// </remarks>
public static class ContextBuilder
{
    // ==================================================================
    // §13.4 caps + format tunables — ONE constants block ("the caps above
    // are the lever", §13.4's budget note).
    // ==================================================================

    /// <summary>Max <c>&lt;f&gt;</c> rows in <c>&lt;flags&gt;</c> (§13.4) — the LAST entries survive (firing order: the tail is the newest).</summary>
    public const int MaxFlags = 40;

    /// <summary>Max <c>&lt;q&gt;</c> rows in <c>&lt;quests&gt;</c> (§13.4) — the FIRST entries survive (world/arc order).</summary>
    public const int MaxQuests = 8;

    /// <summary>Max <c>&lt;d&gt;</c> rows in <c>&lt;dungeons&gt;</c> (§13.4) — the FIRST entries survive (index order).</summary>
    public const int MaxDungeons = 12;

    /// <summary>Max <c>&lt;turn&gt;</c> rows in <c>&lt;recent_dialog&gt;</c> (§13.5's last-5 excerpts) — the LAST turns survive.</summary>
    public const int MaxRecentDialog = 5;

    /// <summary>The seven topic ids (D7 — the §7 topic menu + the free-text row).</summary>
    private static readonly string[] TopicIds =
    [
        "greet", "ask_dungeon_hint", "ask_quest", "request_work", "rumors", "farewell", "free",
    ];

    /// <summary>
    /// The quest statuses the D7 focus rule accepts (M4 T4.2 extension —
    /// memory-only, no quest-state coupling): <c>active</c> plus
    /// <c>ready_to_turn_in</c>. <c>QuestOps.EvaluateQuests</c>
    /// promotes the current story quest to <c>ready_to_turn_in</c> once its
    /// flags fire (M4 T1.2/T3.1), and §11.3 step 4's Ruler conversation
    /// happens in exactly that state — the M3 rule ("active" only) would
    /// drop <c>&lt;quest_focus&gt;</c>, <c>&lt;recent_dialog&gt;</c> and
    /// the §13.5 tag for that turn. The two mirrors
    /// (<c>RaonDialogueEngine.FocusedQuestId</c> and
    /// <c>DialogScene.FindFocusQuest</c>) carry the IDENTICAL predicate —
    /// change all three together.
    /// </summary>
    private static readonly string[] FocusStatuses = ["active", "ready_to_turn_in"];

    /// <summary>
    /// The topics that pass <c>&lt;quest_focus&gt;</c> (D12's quest-heavy
    /// set): asking about a quest and requesting work. <c>ask_dungeon_hint</c>
    /// does NOT — its focus is the DUNGEON (<c>&lt;progress&gt;</c>; §7's hint
    /// flow rides <c>&lt;dungeons&gt;</c>/<c>&lt;quests&gt;</c>/pending flags).
    /// </summary>
    private static readonly string[] QuestFocusTopics = ["ask_quest", "request_work"];

    // ==================================================================
    // Public surface.
    // ==================================================================

    /// <summary>
    /// Builds the §13.4 context block for one dialogue turn. PURE and
    /// DETERMINISTIC: the input records are never mutated, no IO/RNG/clock is
    /// touched, nothing is logged, and the same input always produces the
    /// same string. Block order: world → story → flags → quests → dungeons →
    /// themes → quest_focus (quest topics only) → player → progress
    /// (focused-dungeon runtime state only).
    /// </summary>
    /// <param name="input">The turn's context input — see <see cref="DialogContextInput"/>.</param>
    /// <returns>The context block text (ends with a trailing newline).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or one of its required members (Meta/Party/Inventory/World/RecentQuestDialog/TopicId) is null — a programmer error, never model input.</exception>
    /// <exception cref="ArgumentException"><paramref name="input.TopicId"/> is not one of the seven D7 topic ids — a programmer error, named in the message.</exception>
    public static string Build(DialogContextInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Meta);
        ArgumentNullException.ThrowIfNull(input.Party);
        ArgumentNullException.ThrowIfNull(input.Inventory);
        ArgumentNullException.ThrowIfNull(input.World);
        ArgumentNullException.ThrowIfNull(input.RecentQuestDialog);
        if (input.TopicId is null)
        {
            throw new ArgumentNullException(nameof(input.TopicId));
        }

        if (!TopicIds.Contains(input.TopicId, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Unknown topic id \"{input.TopicId}\" — expected one of "
                + $"{string.Join("|", TopicIds)} (D7).",
                nameof(input.TopicId));
        }

        var sb = new StringBuilder();
        AppendWorld(sb, input);
        AppendStory(sb, input);
        AppendFlags(sb, input);
        AppendQuests(sb, input);
        AppendDungeons(sb, input);
        AppendThemes(sb, input);
        if (IsQuestTopic(input.TopicId))
        {
            AppendQuestFocus(sb, input);
        }

        AppendPlayer(sb, input);
        if (input.FocusDungeonState is not null)
        {
            AppendProgress(sb, input, input.FocusDungeonState);
        }

        // M8 story/dialogue depth: the last line is a plain-language reminder
        // right before generation (after the XML) — the small model otherwise
        // mirrors its previous assistant reply or answers with a generic line.
        // The <player> element above carries the exact question/topic.
        sb.Append("Answer the <player> question above in character, in fresh wording, directly addressing that question and topic; do not repeat your previous reply.\n");

        return sb.ToString();
    }

    /// <summary>
    /// The documented token estimate: <c>ceil(chars / 4)</c> — a heuristic
    /// (≈4 characters per token), NOT a real tokenizer count. The caller
    /// (T2.7/T3.3) warns via the engine log when the estimate exceeds the
    /// ~600-token dialog budget (§18's alert). Monotone non-decreasing in the
    /// input length.
    /// </summary>
    /// <param name="context">The context text to estimate.</param>
    /// <returns>The estimated token count.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is null — a programmer error.</exception>
    public static int EstimateTokens(string context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return (context.Length + 3) / 4; // ceil(chars / 4)
    }

    // ==================================================================
    // Block appenders — one per §13.4 block, in example order.
    // ==================================================================

    /// <summary>
    /// <c>&lt;world day time gold shards party_avg_level/&gt;</c> — day/time
    /// from the meta, gold/shards from the inventory, party_avg_level = the
    /// FLOOR mean of <c>Party.Active</c> levels (0 when the roster is empty —
    /// defensive; the starting roster always holds four).
    /// </summary>
    private static void AppendWorld(StringBuilder sb, DialogContextInput input)
    {
        int avgLevel = PartyAverageLevel(input.Party);
        sb.Append("<world day=\"").Append(input.Meta.Day)
            .Append("\" time=\"").Append(EscapeAttr(input.Meta.Time))
            .Append("\" gold=\"").Append(input.Inventory.Gold)
            .Append("\" shards=\"").Append(input.Inventory.AmberShards)
            .Append("\" party_avg_level=\"").Append(avgLevel)
            .Append("\"/>\n");
    }

    /// <summary>
    /// Resolves the campaign's dialogue stage from the arc + world state:
    /// the <c>&lt;story&gt;</c> block's stage attribute and the dialog
    /// prompt's stance clause both come from here. PURE and deterministic.
    /// Story chapters are the arc quests with <c>Kind == "story"</c> in arc
    /// order; a chapter is completed when its world entry's status is
    /// <c>"completed"</c>.
    /// </summary>
    /// <param name="arc">The story arc (null → opening stage).</param>
    /// <param name="world">The live world state (quest entries).</param>
    /// <returns>The resolved <see cref="CampaignStage"/>.</returns>
    public static CampaignStage ResolveStage(StoryArcFile? arc, WorldState world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return AnalyzeStory(arc, world).Stage;
    }

    /// <summary>
    /// Resolves the campaign's dialogue stage from a context input (the
    /// dialog engine's path; equivalent to <see cref="ResolveStage(StoryArcFile?, WorldState)"/>).
    /// </summary>
    /// <param name="input">The turn's context input.</param>
    /// <returns>The resolved <see cref="CampaignStage"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or its World is null.</exception>
    public static CampaignStage ResolveStage(DialogContextInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.World);
        return ResolveStage(input.Arc, input.World);
    }

    /// <summary>The lowercase wire/story-block name of <paramref name="stage"/>.</summary>
    public static string StageName(CampaignStage stage) => stage switch
    {
        CampaignStage.Opening => "opening",
        CampaignStage.Early => "early",
        CampaignStage.Late => "late",
        CampaignStage.Final => "final",
        CampaignStage.Complete => "complete",
        _ => "opening",
    };

    /// <summary>The story-progress slice used by <see cref="AppendStory"/> + <see cref="ResolveStage"/>.</summary>
    private readonly record struct StoryState(
        int Total,
        int Completed,
        int Chapter,
        Quest? Current,
        IReadOnlyList<(int Number, string Title)> Done,
        CampaignStage Stage);

    /// <summary>
    /// Derives the story chapter state from the arc (story-kind quests in
    /// arc order) + the live world entries (status <c>"completed"</c> marks a
    /// finished chapter). A null/empty arc degrades to an opening state with
    /// zero chapters.
    /// </summary>
    private static StoryState AnalyzeStory(StoryArcFile? arc, WorldState world)
    {
        var story = new List<Quest>();
        if (arc?.Quests is { } quests)
        {
            foreach (Quest quest in quests)
            {
                if (quest is not null && quest.Kind == "story")
                {
                    story.Add(quest);
                }
            }
        }

        if (story.Count == 0)
        {
            return new StoryState(0, 0, 0, null, [], CampaignStage.Opening);
        }

        var done = new List<(int Number, string Title)>();
        Quest? current = null;
        int currentChapter = 0;
        for (int i = 0; i < story.Count; i++)
        {
            Quest quest = story[i];
            string? status = FindQuestStatus(world, quest.Id);
            if (status == "completed")
            {
                done.Add((i + 1, quest.Title));
            }
            else if (current is null)
            {
                current = quest;
                currentChapter = i + 1;
            }
        }

        int completed = done.Count;
        int chapter = current is not null ? currentChapter : story.Count;
        CampaignStage stage;
        if (completed >= story.Count)
        {
            stage = CampaignStage.Complete;
        }
        else if (completed == story.Count - 1)
        {
            stage = CampaignStage.Final;
        }
        else if (completed == 0)
        {
            stage = CampaignStage.Opening;
        }
        else
        {
            stage = completed * 2 < story.Count ? CampaignStage.Early : CampaignStage.Late;
        }

        return new StoryState(story.Count, completed, chapter, current, done, stage);
    }

    private static string? FindQuestStatus(WorldState world, string questId)
    {
        foreach (QuestEntry entry in world.Quests)
        {
            if (entry.Id == questId)
            {
                return entry.Status;
            }
        }

        return null;
    }

    /// <summary>
    /// <c>&lt;story chapter="…" chapters="…" completed="…" stage="…"&gt;</c>
    /// — the campaign's book-progress block (M8 story/dialogue depth): the
    /// current chapter number, the total story chapters, how many chapters
    /// the party has completed and the dialogue stage (<c>opening</c> /
    /// <c>early</c> / <c>late</c> / <c>final</c> / <c>complete</c>), plus
    /// one <c>&lt;done&gt;</c> row per completed chapter and a
    /// <c>&lt;current&gt;</c> row for the chapter in play. Lets every NPC
    /// color their answer by the party's actual place in the story.
    /// </summary>
    private static void AppendStory(StringBuilder sb, DialogContextInput input)
    {
        StoryState story = AnalyzeStory(input.Arc, input.World);
        sb.Append("<story chapter=\"").Append(story.Chapter)
            .Append("\" chapters=\"").Append(story.Total)
            .Append("\" completed=\"").Append(story.Completed)
            .Append("\" stage=\"").Append(StageName(story.Stage)).Append('"');
        if (story.Done.Count == 0 && story.Current is null)
        {
            sb.Append(">\n</story>\n");
            return;
        }

        sb.Append('>');
        foreach ((int number, string title) in story.Done)
        {
            sb.Append("\n  <done n=\"").Append(number)
                .Append("\" title=\"").Append(EscapeAttr(title)).Append("\"/>");
        }

        if (story.Current is not null)
        {
            sb.Append("\n  <current n=\"").Append(story.Chapter)
                .Append("\" title=\"").Append(EscapeAttr(story.Current.Title)).Append("\"/>");
        }

        sb.Append("\n</story>\n");
    }

    /// <summary>
    /// The floor mean of the active roster's levels; 0 when empty (the
    /// documented degradation — a fresh campaign always spawns four).
    /// </summary>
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

        return sum / party.Active.Count; // levels are non-negative → integer division IS the floor
    }

    /// <summary>
    /// <c>&lt;flags&gt;</c> — the triggered flags, capped at
    /// <see cref="MaxFlags"/>: the LAST entries survive (flags append in
    /// firing order, so the tail is the newest — closest to §13.4's "newest
    /// first" intent; kept rows render in list order — newest-FIRST is not
    /// knowable from <see cref="WorldState.Flags"/>'s plain list). WorldState
    /// carries no per-flag day, so the §13.4 example's <c>day=</c> attribute
    /// is NOT rendered. Cheap win (documented): a <c>quest=</c> attribute is
    /// added when the name matches an arc quest's declared flag (first match
    /// in arc order); omitted when no quest declares it.
    /// </summary>
    private static void AppendFlags(StringBuilder sb, DialogContextInput input)
    {
        sb.Append("<flags>");
        IReadOnlyList<string> flags = input.World.Flags;
        int first = Math.Max(0, flags.Count - MaxFlags); // the tail window
        for (int i = first; i < flags.Count; i++)
        {
            string name = flags[i];
            sb.Append("\n  <f name=\"").Append(EscapeAttr(name)).Append('"');
            string? questId = FindQuestDeclaringFlag(input.Arc, name);
            if (questId is not null)
            {
                sb.Append(" quest=\"").Append(EscapeAttr(questId)).Append('"');
            }

            sb.Append("/>");
        }

        sb.Append("</flags>\n");
    }

    /// <summary>
    /// The id of the first arc quest whose <see cref="FlagDecl"/> names
    /// <paramref name="flagName"/> (arc order), or null when the arc is null
    /// or no quest declares it.
    /// </summary>
    private static string? FindQuestDeclaringFlag(StoryArcFile? arc, string flagName)
    {
        if (arc is null)
        {
            return null;
        }

        foreach (Quest quest in arc.Quests)
        {
            foreach (FlagDecl decl in quest.Flags)
            {
                if (decl.Name == flagName)
                {
                    return quest.Id;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// <c>&lt;quests&gt;</c> — the <c>active</c> + <c>ready_to_turn_in</c>
    /// entries (the status filter implicitly excludes hidden/completed — D10
    /// pairs them), capped at <see cref="MaxQuests"/>: the FIRST entries
    /// survive (world order ≈ arc/story order). Per row: id/status/dungeon
    /// from the world entry; title + description joined from the arc quest by
    /// id — a null arc or an unmatched id degrades to an empty <c>title=</c>
    /// attribute and a self-closing row (no description text). pending_flags
    /// = the arc quest's flag names NOT in <c>World.Flags</c>, comma-joined;
    /// the attribute is OMITTED when none are pending. The §13.4 example's
    /// row shape is followed minus line-wrapping (see the type remarks).
    /// </summary>
    private static void AppendQuests(StringBuilder sb, DialogContextInput input)
    {
        sb.Append("<quests>");
        int rendered = 0;
        foreach (QuestEntry entry in input.World.Quests)
        {
            if (rendered >= MaxQuests)
            {
                break;
            }

            if (entry.Status != "active" && entry.Status != "ready_to_turn_in")
            {
                continue;
            }

            Quest? arcQuest = FindArcQuest(input.Arc, entry.Id);
            sb.Append("\n  <q id=\"").Append(EscapeAttr(entry.Id))
                .Append("\" title=\"").Append(EscapeAttr(arcQuest?.Title ?? string.Empty))
                .Append("\" status=\"").Append(EscapeAttr(entry.Status))
                .Append("\" dungeon=\"").Append(EscapeAttr(entry.Dungeon)).Append('"');

            string pending = PendingFlags(arcQuest, input.World.Flags);
            if (pending.Length > 0)
            {
                sb.Append(" pending_flags=\"").Append(EscapeAttr(pending)).Append('"');
            }

            string description = arcQuest?.Description ?? string.Empty;
            if (description.Length == 0)
            {
                sb.Append("/>"); // no description to carry — self-closing row
            }
            else
            {
                sb.Append(">\n    ").Append(EscapeText(description)).Append("\n  </q>");
            }

            rendered++;
        }

        sb.Append("\n</quests>\n");
    }

    /// <summary>
    /// The arc quest with <paramref name="questId"/>, or null (null arc /
    /// unmatched id — the documented degradation path).
    /// </summary>
    private static Quest? FindArcQuest(StoryArcFile? arc, string questId)
    {
        if (arc is null)
        {
            return null;
        }

        foreach (Quest quest in arc.Quests)
        {
            if (quest.Id == questId)
            {
                return quest;
            }
        }

        return null;
    }

    /// <summary>
    /// The arc quest's flag names NOT in <paramref name="worldFlags"/>,
    /// comma-joined (declaration order); empty when the quest is null or
    /// every declared flag has fired.
    /// </summary>
    private static string PendingFlags(Quest? arcQuest, IReadOnlyList<string> worldFlags)
    {
        if (arcQuest is null)
        {
            return string.Empty;
        }

        var pending = new List<string>(arcQuest.Flags.Count);
        foreach (FlagDecl decl in arcQuest.Flags)
        {
            if (!worldFlags.Contains(decl.Name))
            {
                pending.Add(decl.Name);
            }
        }

        return string.Join(",", pending);
    }

    /// <summary>
    /// <c>&lt;dungeons&gt;</c> — the campaign dungeon index rows (id/theme/
    /// floors/level/status), capped at <see cref="MaxDungeons"/>: the FIRST
    /// entries survive (index order). The theme attribute carries the index
    /// entry's <c>ThemeId</c> (the context attribute is "theme" per §13.4,
    /// the JSON key is "theme_id"). The §13.4 example's <c>name=</c>
    /// attribute is NOT rendered: neither <see cref="DungeonIndexEntry"/> nor
    /// the arc carries a real display name for an index row — inventing one
    /// is forbidden (the generator's seeded pick lives in the dungeon file,
    /// which the context input does not carry).
    /// </summary>
    private static void AppendDungeons(StringBuilder sb, DialogContextInput input)
    {
        sb.Append("<dungeons>");
        int rendered = 0;
        foreach (DungeonIndexEntry entry in input.World.Dungeons)
        {
            if (rendered >= MaxDungeons)
            {
                break;
            }

            sb.Append("\n  <d id=\"").Append(EscapeAttr(entry.Id))
                .Append("\" theme=\"").Append(EscapeAttr(entry.ThemeId))
                .Append("\" floors=\"").Append(entry.Floors)
                .Append("\" level=\"").Append(entry.Level)
                .Append("\" status=\"").Append(EscapeAttr(entry.Status))
                .Append("\"/>");
            rendered++;
        }

        sb.Append("\n</dungeons>\n");
    }

    /// <summary>
    /// <c>&lt;themes&gt;</c> — the FULL <see cref="ThemeCatalog.V1"/> (never
    /// capped — the selectable-theme list IS the creation grammar's vocabulary
    /// source): id / display name / elemental hook as the blurb. The blurb
    /// maps honestly — the snake_case <see cref="ThemeDef.ElementalHook"/>
    /// token verbatim ("holy_dark"), no invented flavor prose.
    /// </summary>
    private static void AppendThemes(StringBuilder sb, DialogContextInput input)
    {
        sb.Append("<themes>");
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            sb.Append("\n  <t id=\"").Append(EscapeAttr(theme.Id))
                .Append("\" name=\"").Append(EscapeAttr(theme.DisplayName))
                .Append("\" blurb=\"").Append(EscapeAttr(theme.ElementalHook))
                .Append("\"/>");
        }

        sb.Append("\n</themes>\n");
    }

    /// <summary>
    /// <c>&lt;quest_focus&gt;</c> — ONLY for the D12 quest-heavy topics
    /// (<see cref="QuestFocusTopics"/>). The focused quest is the FIRST
    /// VISIBLE quest in world order whose status is in
    /// <see cref="FocusStatuses"/> — <c>active</c> (D7 — the M3 reading) or
    /// <c>ready_to_turn_in</c> (the M4 T4.2 extension, memory-only: the
    /// §11.3 step 4 Ruler turn runs with the story quest
    /// <c>ready_to_turn_in</c>, so the M3 "active" filter alone would drop
    /// the focus block and its <c>&lt;recent_dialog&gt;</c> for that turn).
    /// Content joins from the arc. When none exists the block is OMITTED
    /// entirely (the documented degradation — there is nothing to focus
    /// on). Inside: the focused quest's description (self-closing
    /// <c>&lt;quest&gt;</c> when the arc carries none) +
    /// <c>&lt;recent_dialog&gt;</c> — the LAST
    /// <see cref="MaxRecentDialog"/> entries of the input's quest-scoped
    /// turns, in list order (who = "player" | npc_id per
    /// <see cref="DialogTurn.Who"/>); the element is OMITTED when there are
    /// no turns.
    /// </summary>
    private static void AppendQuestFocus(StringBuilder sb, DialogContextInput input)
    {
        QuestEntry? focus = null;
        foreach (QuestEntry entry in input.World.Quests)
        {
            if (entry.Visible && FocusStatuses.Contains(entry.Status, StringComparer.Ordinal))
            {
                focus = entry;
                break;
            }
        }

        if (focus is null)
        {
            return; // no focusable quest — omit the block (documented)
        }

        Quest? arcQuest = FindArcQuest(input.Arc, focus.Id);
        sb.Append("<quest_focus>\n");
        sb.Append("  <quest id=\"").Append(EscapeAttr(focus.Id)).Append('"');
        string description = arcQuest?.Description ?? string.Empty;
        if (description.Length == 0)
        {
            sb.Append("/>\n");
        }
        else
        {
            sb.Append(">\n    ").Append(EscapeText(description)).Append("\n  </quest>\n");
        }

        int start = Math.Max(0, input.RecentQuestDialog.Count - MaxRecentDialog);
        if (start < input.RecentQuestDialog.Count)
        {
            sb.Append("  <recent_dialog>\n");
            for (int i = start; i < input.RecentQuestDialog.Count; i++)
            {
                DialogTurn turn = input.RecentQuestDialog[i];
                sb.Append("    <turn who=\"").Append(EscapeAttr(turn.Who))
                    .Append("\">").Append(EscapeText(turn.Text)).Append("</turn>\n");
            }

            sb.Append("  </recent_dialog>\n");
        }

        sb.Append("</quest_focus>\n");
    }

    /// <summary>
    /// <c>&lt;player topic="…"&gt;</c> — the topic id attribute + the
    /// player's message: <see cref="DialogContextInput.FreeText"/> when
    /// present, else an EMPTY element (the topic's fixed player message is
    /// the caller's concern — D7's tunable constants, T2.3+/T3.3; Build
    /// renders what the input gives).
    /// </summary>
    private static void AppendPlayer(StringBuilder sb, DialogContextInput input)
    {
        sb.Append("<player topic=\"").Append(EscapeAttr(input.TopicId)).Append("\">");
        if (input.FreeText is not null)
        {
            sb.Append(EscapeText(input.FreeText));
        }

        sb.Append("</player>\n");
    }

    /// <summary>
    /// <c>&lt;progress&gt;</c> — the focused dungeon's runtime summary (D13),
    /// rendered ONLY when <see cref="DialogContextInput.FocusDungeonState"/>
    /// is present (the scene guards the missing state file). Block design
    /// (documented — §13.4's example shows no progress block): a
    /// self-closing element carrying the counts + fired flags as attributes —
    /// <c>dungeon</c> = <see cref="DialogContextInput.FocusDungeonId"/> when
    /// present, else the state's own <see cref="DungeonState.DungeonId"/>,
    /// <c>visited</c>/<c>cleared</c> = the state's visited/cleared counts,
    /// <c>fired</c> = the state's fired flag names comma-joined (attribute
    /// omitted when none fired). Placement: LAST, after <c>&lt;player&gt;</c>.
    /// </summary>
    private static void AppendProgress(StringBuilder sb, DialogContextInput input, DungeonState state)
    {
        string dungeonId = input.FocusDungeonId ?? state.DungeonId;
        sb.Append("<progress dungeon=\"").Append(EscapeAttr(dungeonId))
            .Append("\" visited=\"").Append(state.Visited.Count)
            .Append("\" cleared=\"").Append(state.ClearedCells.Count)
            .Append('"');
        if (state.Flags.Count > 0)
        {
            sb.Append(" fired=\"").Append(EscapeAttr(string.Join(",", state.Flags))).Append('"');
        }

        sb.Append("/>\n");
    }

    // ==================================================================
    // Helpers.
    // ==================================================================

    /// <summary>True when the topic passes <c>&lt;quest_focus&gt;</c> (D12's quest-heavy set).</summary>
    private static bool IsQuestTopic(string topicId) =>
        QuestFocusTopics.Contains(topicId, StringComparer.Ordinal);

    /// <summary>
    /// Escapes XML TEXT content: <c>&amp; &lt; &gt; "</c> (the card's escape
    /// set applies to text content too; the replacement order matters —
    /// <c>&amp;</c> first, or the escapes double-escape).
    /// </summary>
    private static string EscapeText(string value) =>
        value
            .Replace("&", "&amp;")
            .Replace("<", "&lt;")
            .Replace(">", "&gt;")
            .Replace("\"", "&quot;");

    /// <summary>
    /// Escapes an XML ATTRIBUTE value: the text escapes plus <c>"</c> and
    /// <c>'</c> (<c>&amp;quot;</c>/<c>&amp;apos;</c> — attributes are
    /// double-quoted here, so <c>"</c> is the critical one).
    /// </summary>
    private static string EscapeAttr(string value) =>
        EscapeText(value)
            .Replace("\"", "&quot;")
            .Replace("'", "&apos;");
}
