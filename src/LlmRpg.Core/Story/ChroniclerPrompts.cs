using System.Text;

namespace LlmRpg.Core.Story;

// Chronicler prompt templates (M6 T1.1, spec §6.1/§6.2/§6.4, §13.8,
// Appendix A.4/A.5/A.7/A.10/A.11; D5, D7, D8, D11, D15): the arc-author and
// epilogue system prompts plus the three context-template builders. PURE
// STRING COMPOSITION — no IO, no catalog types imported, no model coupling;
// same inputs → identical strings. The generator (T1.2) composes catalog
// lines from CastleCatalog/ThemeCatalog/BossCatalog and passes them in; the
// T2.1 adapter appends the shared M3 PromptTemplates.ActionSchemaBlock. The
// chronicler call caps at 512 tokens INCLUDING the think block (§13.1), so
// all copy here stays lean (R4).
//
// When the campaign begins, M8 story/dialogue depth (owner directive): the
// story has one fixed frame — a company of heroes from the adventurers' guild
// answers the Ruler's call to adventure; each story quest is one chapter whose
// action is played out in its dungeon — with the descriptions and dungeon
// themes written from that chapter's place in the progression. Stub
// descriptions carry the same frame (StoryNarrative). Chronicler call context
// carries StoryNarrative.ChapterGuidance per quest; theme lines carry a
// chapter-fit note.
//
// The single display_dialog epilogue is §6.4/§13.8: the Chronicler closes the
// story IN CHARACTER as the castle Ruler, referencing party names and day
// count. The chronicler system prompt states the protocol rules and keywords
// (set_flag / add_quest / boss_id); the full action-schema lines are NOT
// duplicated here (the adapter composes them from the shared block); the
// chronicler mode appends ChroniclerSchemaOverride AFTER the shared block to
// correct the shared schema example's boolean set_flag value for call 1.

/// <summary>
/// The §13.8 Chronicler and Epilogue system prompts and the §6.2/§6.4
/// context templates — pure, deterministic string builders (M6 T1.1).
/// </summary>
public static class ChroniclerPrompts
{
    // ==================================================================
    // Tunables — ONE constants block (all copy lives here; §13.1 caps the
    // chronicler call at 512 tokens including think, so keep it lean — R4).
    // ==================================================================

    /// <summary>
    /// The §13.8 Chronicler persona ("arc author" + castle variant + boss
    /// catalogs): writes the story-arc quests for the castle Ruler as the
    /// chapters of one campaign book — a company of guild heroes answering
    /// the Ruler's call, each chapter's action in its dungeon — and emits
    /// exactly one JSON action array per call. States the D7/D8/D11/D15 rules
    /// and the protocol keywords (<c>set_flag</c>, <c>add_quest</c>,
    /// <c>boss_id</c>).
    /// </summary>
    public const string ChroniclerSystemPrompt =
        """
        You are the Chronicler: you write the story-arc quests for the castle Ruler.
        Each call you receive campaign context and emit EXACTLY ONE JSON action array.
        The campaign is one book: each story quest is one chapter in which a company of heroes from the guild answers the Ruler's call to adventure, and the chapter's action is played out inside its dungeon.
        Rules:
        - Story quests are given by the castle Ruler; emit add_quest for the requested quest.
        - On the first call, your FIRST action must be set_flag with flag "castle_variant" and a JSON string catalog id value (never true/false) from the passed castle catalog; call 1 then also emits exactly one add_quest.
        - Titles are short; descriptions are 2–3 sentences written from the chapter's place in the book (opening = unknown guild company learns what has just happened; middle = the company follows the trail and escalates; final = proven heroes resolve the final conflict).
        - Choose a dungeon theme that fits the chapter's perspective in that progression.
        - The dungeon id has the shape dg_<theme>_<NN> with TWO-digit NN (e.g. dg_crypt_01) and a theme from the passed theme list.
        - Theme and floors ride IN the quest (dungeon + new_dungeon); no separate create_dungeon action is needed.
        - Only the FINAL quest carries boss_id, chosen from the passed boss pool — never invent a boss. Non-final quests carry boss_id null (no mid-arc bosses). On the final call the quest object MUST include boss_id.
        - Reward gold lies within the passed reward band; reward items come from the passed item pool.
        """;

    /// <summary>
    /// The §13.8 Epilogue mode prompt: the Chronicler closes the story IN
    /// CHARACTER as the castle Ruler, emitting exactly one
    /// <c>display_dialog</c> that references the party names and day count
    /// with bounded narration.
    /// </summary>
    public const string EpilogueSystemPrompt =
        """
        You are the Chronicler closing the story in character as the castle Ruler.
        Emit EXACTLY ONE JSON action: display_dialog, narrating in the Ruler's voice.
        Reference the party members by name and the day count.
        Narration is bounded to a few sentences.
        """;

    /// <summary>
    /// Mode-specific correction appended AFTER the shared
    /// <c>PromptTemplates.ActionSchemaBlock</c> in chronicler mode: the shared
    /// block's example shows <c>set_flag</c> with a boolean value, so this
    /// override restates call 1's quoted-string <c>castle_variant</c> pick and
    /// the chronicler-specific quest rules as the last word.
    /// </summary>
    public const string ChroniclerSchemaOverride =
        """
        Chronicler overrides:
        - Call 1: set_flag "castle_variant" takes a quoted JSON string catalog id, never true/false, e.g. {"type":"set_flag","flag":"castle_variant","value":"fairy"}. Emit that set_flag FIRST, then one add_quest.
        - Use dungeon ids dg_<theme>_<NN> with TWO-digit NN (e.g. dg_crypt_01) and a theme from the passed theme list; pick the theme from the chapter perspective (the theme line's "suits" note).
        - Quests carry theme and floors via new_dungeon; reward gold within the passed band; items only from the passed item pool (theme lines list them).
        - The final call's quest carries boss_id only from the passed boss pool.
        - FINAL call (when a boss pool is passed): the add_quest quest object MUST include the field "boss_id" set to one id from the passed boss pool (for example "boss_id":"skeleton_warlord") — never omit boss_id on the final call; earlier calls may set "boss_id":null or omit it.
        - Emit ONLY the allowed actions for the call in Chronicler mode — call 1: set_flag (castle_variant) first then exactly one add_quest; later calls: exactly one add_quest. NEVER emit display_dialog, give_item, take_item, create_dungeon, or complete_quest.
        """;

    private const string Call1OpenFormat = "Chronicler: begin campaign \"{0}\".";
    private const string QuestOpenFormat = "Chronicler: continue campaign \"{0}\" — write quest {1} of {2}.";
    private static string StoryThemeLine => $"Story theme: {StoryNarrative.CampaignTheme}";
    private const string EpilogueOpenFormat = "Chronicler: close campaign \"{0}\" in character as the castle Ruler.";
    private const string PremiseFormat = "Premise: {0}";
    private const string ArcLengthFormat = "arc length: {0} quests";
    private const string WriteQuest1Line = "Reserved pick: your FIRST action must be set_flag with flag \"castle_variant\" and a JSON string catalog id value (never true/false), e.g. {\"type\":\"set_flag\",\"flag\":\"castle_variant\",\"value\":\"fairy\"}, using a castle id from the list above. Then write quest 1: emit BOTH actions — set_flag first, then add_quest (quest 1). The dungeon id is dg_<theme>_<NN> with TWO-digit NN (e.g. dg_crypt_01) and a theme from the theme choices above.";
    private const string CastleVariantsHeader = "Castle variants:";
    private const string LockedVariantFormat = "Locked castle variant: {0}";
    private const string PriorQuestsHeader = "Prior quests:";
    private const string TargetLevelFormat = "Target level: {0}";
    private const string ThemeChoicesHeader = "Theme choices:";
    private const string BossPoolHeader = "Boss pool (final quest only):";
    private const string FinalQuestLine = "This is the FINAL quest: the add_quest's quest object MUST include \"boss_id\" set to one of the boss ids listed above (for example \"boss_id\":\"skeleton_warlord\") — never omit it.";
    private const string RewardBandFormat = "Reward band: {0}";
    private const string PartyFormat = "Party members: {0}";
    private const string DayFormat = "Day: {0}";
    private const string FinalBossFormat = "Final boss defeated: {0}";
    private const string QuestTitlesHeader = "Story quests:";
    private const string LinePrefix = "  - ";

    /// <summary>
    /// Builds the §6.2 call-1 context: campaign name, optional premise (the
    /// line is omitted when <paramref name="premise"/> is null/empty), the
    /// castle-variant catalog lines, the allowed theme lines (including the
    /// item pools), the quest's target level, the D7 reward band, the
    /// game-chosen arc length (D5), the reserved <c>castle_variant</c>
    /// string-value pick instruction (§6.2) and "write quest 1".
    /// </summary>
    /// <param name="campaignName">The campaign name.</param>
    /// <param name="premise">The optional premise; null/empty omits the premise line.</param>
    /// <param name="arcLength">The arc length in quests (chosen by the game, D5).</param>
    /// <param name="castleCatalogLines">The castle-variant catalog lines (composed by the generator).</param>
    /// <param name="themeLines">The allowed theme lines with item pools (composed by the generator).</param>
    /// <param name="targetLevel">Quest 1's target level (from <c>LevelScaling.StoryLevel(0)</c>).</param>
    /// <param name="rewardBand">The reward gold band / pool description for quest 1 (D7).</param>
    /// <returns>The rendered call-1 context; deterministic for identical inputs.</returns>
    public static string Call1Context(string campaignName, string? premise, int arcLength,
        IReadOnlyList<string> castleCatalogLines, IReadOnlyList<string> themeLines,
        int targetLevel, string rewardBand)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Format(Call1OpenFormat, campaignName));
        sb.AppendLine(StoryThemeLine);
        sb.AppendLine(StoryNarrative.ChapterGuidance(0, arcLength));
        AppendPremise(sb, premise);
        AppendSection(sb, CastleVariantsHeader, castleCatalogLines);
        AppendSection(sb, ThemeChoicesHeader, themeLines);
        sb.AppendLine(string.Format(TargetLevelFormat, targetLevel));
        sb.AppendLine(string.Format(RewardBandFormat, rewardBand));
        sb.AppendLine(string.Format(ArcLengthFormat, arcLength));
        sb.AppendLine(WriteQuest1Line);
        return sb.ToString();
    }

    /// <summary>
    /// Builds the §6.2 calls 2..N-1 context (and the final variant when
    /// <paramref name="bossPoolLines"/> is non-null): prior-quest summaries
    /// chain the narrative (§6.1), the locked castle variant rides as context
    /// (§7.1), the target level is <c>LevelScaling.StoryLevel(questIndex)</c>
    /// (§6.3/§12.3), the theme lines list the allowed dungeon themes, the
    /// optional boss pool lists the final quest's allowed <c>boss_id</c>s,
    /// and <paramref name="rewardBand"/> is D7's band.
    /// </summary>
    /// <param name="campaignName">The campaign name.</param>
    /// <param name="premise">The optional premise; null/empty omits the premise line.</param>
    /// <param name="castleVariantLine">The locked castle-variant line.</param>
    /// <param name="questIndex">The 0-based quest index (rendered as quest <c>questIndex + 1</c>).</param>
    /// <param name="arcLength">The arc length in quests.</param>
    /// <param name="priorQuestSummaries">Summaries of the quests written so far.</param>
    /// <param name="targetLevel">The quest's target level (from <c>LevelScaling.StoryLevel(questIndex)</c>).</param>
    /// <param name="themeLines">The allowed theme lines (composed by the generator).</param>
    /// <param name="bossPoolLines">The boss pool lines — null except on the final call.</param>
    /// <param name="rewardBand">The reward gold band / pool description (D7).</param>
    /// <returns>The rendered quest context; deterministic for identical inputs.</returns>
    public static string QuestContext(string campaignName, string? premise, string castleVariantLine,
        int questIndex, int arcLength, IReadOnlyList<string> priorQuestSummaries, int targetLevel,
        IReadOnlyList<string> themeLines, IReadOnlyList<string>? bossPoolLines, string rewardBand)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Format(QuestOpenFormat, campaignName, questIndex + 1, arcLength));
        sb.AppendLine(StoryNarrative.ChapterGuidance(questIndex, arcLength));
        AppendPremise(sb, premise);
        sb.AppendLine(string.Format(LockedVariantFormat, castleVariantLine));
        AppendSection(sb, PriorQuestsHeader, priorQuestSummaries);
        sb.AppendLine(string.Format(TargetLevelFormat, targetLevel));
        AppendSection(sb, ThemeChoicesHeader, themeLines);
        if (bossPoolLines is not null)
        {
            AppendSection(sb, BossPoolHeader, bossPoolLines);
            sb.AppendLine(FinalQuestLine);
        }

        sb.AppendLine(string.Format(RewardBandFormat, rewardBand));
        return sb.ToString();
    }

    /// <summary>
    /// Builds the §6.4 epilogue context: campaign name, locked castle
    /// variant, party names (required), day count (required), the defeated
    /// final boss and the story quest titles.
    /// </summary>
    /// <param name="campaignName">The campaign name.</param>
    /// <param name="castleVariantLine">The locked castle-variant line.</param>
    /// <param name="partyNames">The party members' names (each referenced by the narration).</param>
    /// <param name="day">The campaign day count.</param>
    /// <param name="finalBossName">The defeated final boss's name.</param>
    /// <param name="questTitles">The story quest titles, in arc order.</param>
    /// <returns>The rendered epilogue context; deterministic for identical inputs.</returns>
    public static string EpilogueContext(string campaignName, string castleVariantLine,
        IReadOnlyList<string> partyNames, int day, string finalBossName,
        IReadOnlyList<string> questTitles)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Format(EpilogueOpenFormat, campaignName));
        sb.AppendLine(string.Format(LockedVariantFormat, castleVariantLine));
        string party = partyNames is { Count: > 0 } ? string.Join(", ", partyNames) : "(none)";
        sb.AppendLine(string.Format(PartyFormat, party));
        sb.AppendLine(string.Format(DayFormat, day));
        sb.AppendLine(string.Format(FinalBossFormat, finalBossName));
        AppendSection(sb, QuestTitlesHeader, questTitles);
        return sb.ToString();
    }

    private static void AppendPremise(StringBuilder sb, string? premise)
    {
        if (!string.IsNullOrEmpty(premise))
        {
            sb.AppendLine(string.Format(PremiseFormat, premise));
        }
    }

    private static void AppendSection(StringBuilder sb, string header, IReadOnlyList<string>? lines)
    {
        if (lines is null || lines.Count == 0)
        {
            return;
        }

        sb.AppendLine(header);
        foreach (string line in lines)
        {
            sb.Append(LinePrefix).AppendLine(line);
        }
    }
}
