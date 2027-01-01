using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for ChroniclerPrompts (M6 T1.1, spec §6.1/§6.2/§6.4, §13.8,
// Appendix A.4/A.5/A.7/A.10/A.11; D5, D7, D8, D11, D15): the two system
// prompts are non-empty and carry their protocol keywords (set_flag /
// add_quest / boss_id for chronicler; display_dialog for epilogue) and stay
// within a lean length bound (§13.1's 512-token cap); that the three
// context builders render every passed input (campaign name, premise when
// present, catalog/summary/theme/boss lines, arc length, target level,
// reward band, party names, day), omit the premise line when null and the
// boss pool when non-final; identical inputs yield identical strings; and no
// builder throws on empty lists. Pure string checks — no model, no IO.

/// <summary>
/// Suite for <see cref="ChroniclerPrompts"/> (M6 T1.1): system-prompt
/// protocol keywords, context-template contents, determinism and
/// empty-input tolerance.
/// </summary>
public static class ChroniclerPromptsTests
{
    // ═══ Fixture constants — the ONE block ═══

    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise (a distinct sentinel for omission checks).</summary>
    private const string Premise = "The duke is dead and the roads are dangerous.";

    /// <summary>The fixture arc length (a legal 4–8 value, D5).</summary>
    private const int ArcLength = 6;

    /// <summary>The fixture 0-based quest index (rendered as quest 3).</summary>
    private const int QuestIndex = 2;

    /// <summary>The fixture target level (from StoryLevel(QuestIndex)).</summary>
    private const int TargetLevel = 7;

    /// <summary>The fixture day count for the epilogue.</summary>
    private const int Day = 12;

    /// <summary>The fixture locked castle-variant line.</summary>
    private const string CastleVariantLine = "castle variant: fairy_castle — the Fairy Queen";

    /// <summary>The fixture reward band (D7's shape).</summary>
    private const string RewardBand = "[0..40] gold scaled to level 7; items from the crypt pool";

    /// <summary>The fixture final boss name.</summary>
    private const string FinalBossName = "The Ashen Warden";

    /// <summary>The fixture castle-catalog lines.</summary>
    private static readonly string[] CastleLines =
    [
        "fairy_castle: the Fairy Queen",
        "bone_castle: the Bone King",
    ];

    /// <summary>The fixture prior-quest summaries.</summary>
    private static readonly string[] PriorSummaries =
    [
        "Quest 1: the crypt beneath the chapel",
        "Quest 2: the ember forge",
    ];

    /// <summary>The fixture theme lines.</summary>
    private static readonly string[] ThemeLines =
    [
        "crypt: restless dead",
        "ember: fire and forge",
    ];

    /// <summary>The fixture boss-pool lines (final call only).</summary>
    private static readonly string[] BossPoolLines =
    [
        "crypt_warden: The Ashen Warden",
        "crypt_king: The Bone Tyrant",
    ];

    /// <summary>The fixture party names.</summary>
    private static readonly string[] PartyNames =
    [
        "Aria",
        "Bram",
        "Celia",
    ];

    /// <summary>The fixture quest titles.</summary>
    private static readonly string[] QuestTitles =
    [
        "The Hollow Crypt",
        "Embers Below",
    ];

    /// <summary>Lean length bound for each system prompt (§13.1's 512-token cap including think).</summary>
    private const int MaxSystemPromptChars = 1800;

    /// <summary>Marker for the final-quest boss-pool section.</summary>
    private const string BossPoolMarker = "Boss pool";

    /// <summary>Marker for the premise line.</summary>
    private const string PremiseMarker = "Premise:";

    public static void Run()
    {
        SystemPromptsCarryProtocolKeywords();
        SchemaOverrideStatesCall1Rules();
        Call1ContextRendersInputs();
        QuestContextRendersInputs();
        EpilogueContextRendersInputs();
        BuildersAreDeterministicAndHandleEmptyLists();
    }

    private static void SystemPromptsCarryProtocolKeywords()
    {
        Checks.True(!string.IsNullOrWhiteSpace(ChroniclerPrompts.ChroniclerSystemPrompt),
            "ChroniclerSystemPrompt is non-empty");
        Checks.True(!string.IsNullOrWhiteSpace(ChroniclerPrompts.EpilogueSystemPrompt),
            "EpilogueSystemPrompt is non-empty");

        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("set_flag", StringComparison.Ordinal),
            "ChroniclerSystemPrompt mentions set_flag");
        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("add_quest", StringComparison.Ordinal),
            "ChroniclerSystemPrompt mentions add_quest");
        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("boss_id", StringComparison.Ordinal),
            "ChroniclerSystemPrompt mentions boss_id");
        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("castle_ruler", StringComparison.OrdinalIgnoreCase)
                || ChroniclerPrompts.ChroniclerSystemPrompt.Contains("castle Ruler", StringComparison.Ordinal),
            "ChroniclerSystemPrompt names the castle Ruler");
        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("dg_<theme>_<NN>", StringComparison.Ordinal),
            "ChroniclerSystemPrompt states the dg_<theme>_<NN> dungeon id shape");
        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("FINAL", StringComparison.Ordinal),
            "ChroniclerSystemPrompt restricts boss_id to the final quest");
        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("JSON action array", StringComparison.Ordinal),
            "ChroniclerSystemPrompt asks for exactly one JSON action array");
        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("company of heroes from the guild", StringComparison.Ordinal)
                && ChroniclerPrompts.ChroniclerSystemPrompt.Contains("Ruler's call", StringComparison.Ordinal)
                && ChroniclerPrompts.ChroniclerSystemPrompt.Contains("one chapter", StringComparison.Ordinal),
            "ChroniclerSystemPrompt carries the campaign-book guild-company frame");
        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Contains("2–3 sentences", StringComparison.Ordinal)
                && ChroniclerPrompts.ChroniclerSystemPrompt.Contains("dungeon theme", StringComparison.Ordinal),
            "ChroniclerSystemPrompt asks for chapter-perspective descriptions and theme selection");

        Checks.True(ChroniclerPrompts.EpilogueSystemPrompt.Contains("display_dialog", StringComparison.Ordinal),
            "EpilogueSystemPrompt mentions display_dialog");
        Checks.True(ChroniclerPrompts.EpilogueSystemPrompt.Contains("Ruler", StringComparison.Ordinal),
            "EpilogueSystemPrompt closes in the Ruler's voice");
        Checks.True(ChroniclerPrompts.EpilogueSystemPrompt.Contains("party", StringComparison.OrdinalIgnoreCase),
            "EpilogueSystemPrompt references the party names");
        Checks.True(ChroniclerPrompts.EpilogueSystemPrompt.Contains("day", StringComparison.OrdinalIgnoreCase),
            "EpilogueSystemPrompt references the day count");
        Checks.True(!ChroniclerPrompts.EpilogueSystemPrompt.Contains("few sentences", StringComparison.Ordinal)
                && !ChroniclerPrompts.EpilogueSystemPrompt.Contains("bounded", StringComparison.OrdinalIgnoreCase),
            "EpilogueSystemPrompt has no sentence-count bound");
        Checks.True(ChroniclerPrompts.EpilogueSystemPrompt.Contains("Ruler's voice decide", StringComparison.Ordinal)
                && ChroniclerPrompts.EpilogueSystemPrompt.Contains("do not pad or truncate to hit a length target", StringComparison.Ordinal),
            "EpilogueSystemPrompt lets the Ruler's voice decide length");

        Checks.True(ChroniclerPrompts.ChroniclerSystemPrompt.Length <= MaxSystemPromptChars,
            $"ChroniclerSystemPrompt stays lean (<= {MaxSystemPromptChars} chars)");
        Checks.True(ChroniclerPrompts.EpilogueSystemPrompt.Length <= MaxSystemPromptChars,
            $"EpilogueSystemPrompt stays lean (<= {MaxSystemPromptChars} chars)");
    }

    private static void SchemaOverrideStatesCall1Rules()
    {
        string overrideText = ChroniclerPrompts.ChroniclerSchemaOverride;
        Checks.True(!string.IsNullOrWhiteSpace(overrideText),
            "ChroniclerSchemaOverride is non-empty");
        Checks.True(overrideText.Contains("set_flag", StringComparison.Ordinal)
                && overrideText.Contains("castle_variant", StringComparison.Ordinal),
            "ChroniclerSchemaOverride names the call-1 set_flag castle_variant pick");
        Checks.True(overrideText.Contains("\"value\":\"fairy\"", StringComparison.Ordinal),
            "ChroniclerSchemaOverride shows the quoted string castle_variant value example");
        Checks.True(overrideText.Contains("never true/false", StringComparison.Ordinal),
            "ChroniclerSchemaOverride forbids boolean castle_variant values");
        Checks.True(overrideText.Contains("add_quest", StringComparison.Ordinal),
            "ChroniclerSchemaOverride requires the call-1 add_quest");
        Checks.True(overrideText.Contains("dg_<theme>_<NN>", StringComparison.Ordinal)
                && overrideText.Contains("TWO-digit NN", StringComparison.Ordinal),
            "ChroniclerSchemaOverride states the two-digit dungeon id rule");
        Checks.True(overrideText.Contains("new_dungeon", StringComparison.Ordinal),
            "ChroniclerSchemaOverride states that quests carry theme/floors via new_dungeon");
        Checks.True(overrideText.Contains("passed band", StringComparison.Ordinal)
                && overrideText.Contains("passed item pool", StringComparison.Ordinal),
            "ChroniclerSchemaOverride states the reward band and item pool rules");
        Checks.True(overrideText.Contains("boss_id", StringComparison.Ordinal),
            "ChroniclerSchemaOverride restricts boss_id to the passed boss pool on the final call");
        Checks.True(overrideText.Contains("MUST include the field \"boss_id\"", StringComparison.Ordinal)
                && overrideText.Contains("\"boss_id\":\"skeleton_warlord\"", StringComparison.Ordinal)
                && overrideText.Contains("never omit boss_id", StringComparison.Ordinal),
            "ChroniclerSchemaOverride requires boss_id on the final call with a concrete example");
        Checks.True(overrideText.Contains("ONLY the allowed actions", StringComparison.Ordinal)
                && overrideText.Contains("NEVER emit display_dialog", StringComparison.Ordinal)
                && overrideText.Contains("give_item", StringComparison.Ordinal)
                && overrideText.Contains("take_item", StringComparison.Ordinal)
                && overrideText.Contains("create_dungeon", StringComparison.Ordinal)
                && overrideText.Contains("complete_quest", StringComparison.Ordinal),
            "ChroniclerSchemaOverride allows only the per-call actions and forbids display_dialog and other non-chronicler actions");
    }

    private static void Call1ContextRendersInputs()
    {
        string withPremise = ChroniclerPrompts.Call1Context(CampaignName, Premise, ArcLength,
            CastleLines, ThemeLines, TargetLevel, RewardBand);
        Checks.True(withPremise.Contains(CampaignName, StringComparison.Ordinal),
            "Call1Context contains the campaign name");
        Checks.True(withPremise.Contains(Premise, StringComparison.Ordinal),
            "Call1Context contains the premise when present");
        Checks.True(withPremise.Contains($"arc length: {ArcLength} quests", StringComparison.Ordinal),
            "Call1Context contains the D5 arc length line");
        Checks.True(withPremise.Contains("company of heroes from the guild", StringComparison.Ordinal)
                && withPremise.Contains("Ruler's call", StringComparison.Ordinal)
                && withPremise.Contains("Chapter 1 of", StringComparison.Ordinal),
            "Call1Context carries the campaign-book story frame and opening chapter guidance");
        Checks.True(withPremise.Contains("set_flag", StringComparison.Ordinal),
            "Call1Context carries the reserved set_flag pick");
        Checks.True(withPremise.Contains("castle_variant", StringComparison.Ordinal),
            "Call1Context names the castle_variant flag");
        Checks.True(withPremise.Contains("\"value\":\"fairy\"", StringComparison.Ordinal)
                && withPremise.Contains("JSON string", StringComparison.Ordinal),
            "Call1Context states the string-value castle_variant example");
        Checks.True(withPremise.Contains("emit BOTH actions", StringComparison.Ordinal)
                && withPremise.Contains("set_flag first, then add_quest", StringComparison.Ordinal),
            "Call1Context requires both actions, set_flag first then add_quest");
        Checks.True(withPremise.Contains("dg_<theme>_<NN>", StringComparison.Ordinal)
                && withPremise.Contains("TWO-digit NN", StringComparison.Ordinal),
            "Call1Context states the two-digit dungeon id shape");
        Checks.True(withPremise.Contains("write quest 1", StringComparison.Ordinal),
            "Call1Context asks to write quest 1");
        Checks.True(withPremise.Contains($"Target level: {TargetLevel}", StringComparison.Ordinal),
            "Call1Context contains the target level");
        Checks.True(withPremise.Contains(RewardBand, StringComparison.Ordinal),
            "Call1Context contains the reward band");
        foreach (string line in CastleLines)
        {
            Checks.True(withPremise.Contains(line, StringComparison.Ordinal),
                $"Call1Context contains castle line '{line}'");
        }

        foreach (string line in ThemeLines)
        {
            Checks.True(withPremise.Contains(line, StringComparison.Ordinal),
                $"Call1Context contains theme line '{line}'");
        }

        string withoutPremise = ChroniclerPrompts.Call1Context(CampaignName, null, ArcLength,
            CastleLines, ThemeLines, TargetLevel, RewardBand);
        Checks.True(!withoutPremise.Contains(PremiseMarker, StringComparison.Ordinal),
            "Call1Context omits the premise line when premise is null");
        Checks.True(!withoutPremise.Contains(Premise, StringComparison.Ordinal),
            "Call1Context renders no premise text when premise is null");
        Checks.True(withoutPremise.Contains($"arc length: {ArcLength} quests", StringComparison.Ordinal),
            "Call1Context still renders the arc length without a premise");
    }

    private static void QuestContextRendersInputs()
    {
        string nonFinal = ChroniclerPrompts.QuestContext(CampaignName, Premise, CastleVariantLine,
            QuestIndex, ArcLength, PriorSummaries, TargetLevel, ThemeLines, null, RewardBand);

        Checks.True(nonFinal.Contains(CampaignName, StringComparison.Ordinal),
            "QuestContext contains the campaign name");
        Checks.True(nonFinal.Contains(Premise, StringComparison.Ordinal),
            "QuestContext contains the premise when present");
        Checks.True(nonFinal.Contains(CastleVariantLine, StringComparison.Ordinal),
            "QuestContext contains the locked castle variant line");
        Checks.True(nonFinal.Contains($"quest {QuestIndex + 1} of {ArcLength}", StringComparison.Ordinal),
            "QuestContext renders the 1-based quest number and arc length");
        Checks.True(nonFinal.Contains("middle", StringComparison.OrdinalIgnoreCase)
                && nonFinal.Contains("final conflict", StringComparison.OrdinalIgnoreCase),
            "QuestContext carries the middle-chapter story guidance");
        Checks.True(nonFinal.Contains(TargetLevel.ToString(), StringComparison.Ordinal),
            "QuestContext contains the target level");
        Checks.True(nonFinal.Contains(RewardBand, StringComparison.Ordinal),
            "QuestContext contains the reward band");
        Checks.True(!nonFinal.Contains(BossPoolMarker, StringComparison.Ordinal),
            "QuestContext omits the boss pool when bossPoolLines is null (non-final call)");
        Checks.True(!nonFinal.Contains("FINAL quest", StringComparison.Ordinal)
                && !nonFinal.Contains("MUST include", StringComparison.Ordinal),
            "QuestContext omits the final-quest instruction on non-final calls");
        foreach (string summary in PriorSummaries)
        {
            Checks.True(nonFinal.Contains(summary, StringComparison.Ordinal),
                $"QuestContext contains prior summary '{summary}'");
        }

        foreach (string theme in ThemeLines)
        {
            Checks.True(nonFinal.Contains(theme, StringComparison.Ordinal),
                $"QuestContext contains theme line '{theme}'");
        }

        string final = ChroniclerPrompts.QuestContext(CampaignName, null, CastleVariantLine,
            ArcLength - 1, ArcLength, PriorSummaries, TargetLevel, ThemeLines, BossPoolLines, RewardBand);
        Checks.True(final.Contains(BossPoolMarker, StringComparison.Ordinal),
            "QuestContext renders the boss pool on the final call");
        foreach (string bossLine in BossPoolLines)
        {
            Checks.True(final.Contains(bossLine, StringComparison.Ordinal),
                $"QuestContext contains boss pool line '{bossLine}'");
        }

        Checks.True(final.Contains("MUST include \"boss_id\"", StringComparison.Ordinal)
                && final.Contains("\"boss_id\":\"skeleton_warlord\"", StringComparison.Ordinal)
                && final.Contains("never omit it", StringComparison.Ordinal),
            "QuestContext final call requires boss_id with a concrete example");
        Checks.True(final.Contains("final conflict", StringComparison.OrdinalIgnoreCase)
                && final.Contains("proven heroes", StringComparison.OrdinalIgnoreCase),
            "QuestContext final call carries the proven-heroes final-conflict guidance");

        Checks.True(!final.Contains(PremiseMarker, StringComparison.Ordinal),
            "QuestContext omits the premise line when premise is null");
    }

    private static void EpilogueContextRendersInputs()
    {
        string epilogue = ChroniclerPrompts.EpilogueContext(CampaignName, CastleVariantLine,
            PartyNames, Day, FinalBossName, QuestTitles);

        Checks.True(epilogue.Contains(CampaignName, StringComparison.Ordinal),
            "EpilogueContext contains the campaign name");
        Checks.True(epilogue.Contains(CastleVariantLine, StringComparison.Ordinal),
            "EpilogueContext contains the locked castle variant line");
        Checks.True(epilogue.Contains($"Day: {Day}", StringComparison.Ordinal),
            "EpilogueContext contains the day count");
        Checks.True(epilogue.Contains(FinalBossName, StringComparison.Ordinal),
            "EpilogueContext contains the final boss name");
        foreach (string name in PartyNames)
        {
            Checks.True(epilogue.Contains(name, StringComparison.Ordinal),
                $"EpilogueContext contains party name '{name}'");
        }

        foreach (string title in QuestTitles)
        {
            Checks.True(epilogue.Contains(title, StringComparison.Ordinal),
                $"EpilogueContext contains quest title '{title}'");
        }
    }

    private static void BuildersAreDeterministicAndHandleEmptyLists()
    {
        string call1a = ChroniclerPrompts.Call1Context(CampaignName, Premise, ArcLength,
            CastleLines, ThemeLines, TargetLevel, RewardBand);
        string call1b = ChroniclerPrompts.Call1Context(CampaignName, Premise, ArcLength,
            CastleLines, ThemeLines, TargetLevel, RewardBand);
        Checks.Equal(call1a, call1b, "Call1Context is deterministic for identical inputs");

        string questa = ChroniclerPrompts.QuestContext(CampaignName, Premise, CastleVariantLine,
            QuestIndex, ArcLength, PriorSummaries, TargetLevel, ThemeLines, BossPoolLines, RewardBand);
        string questb = ChroniclerPrompts.QuestContext(CampaignName, Premise, CastleVariantLine,
            QuestIndex, ArcLength, PriorSummaries, TargetLevel, ThemeLines, BossPoolLines, RewardBand);
        Checks.Equal(questa, questb, "QuestContext is deterministic for identical inputs");

        string epiloguea = ChroniclerPrompts.EpilogueContext(CampaignName, CastleVariantLine,
            PartyNames, Day, FinalBossName, QuestTitles);
        string epilogueb = ChroniclerPrompts.EpilogueContext(CampaignName, CastleVariantLine,
            PartyNames, Day, FinalBossName, QuestTitles);
        Checks.Equal(epiloguea, epilogueb, "EpilogueContext is deterministic for identical inputs");

        string[] empty = [];
        string emptyCall1 = ChroniclerPrompts.Call1Context(CampaignName, null, ArcLength,
            empty, empty, TargetLevel, RewardBand);
        Checks.NotNull(emptyCall1, "Call1Context does not throw on empty castle/theme lines");
        Checks.True(emptyCall1.Contains($"arc length: {ArcLength} quests", StringComparison.Ordinal),
            "Call1Context still renders the arc length with an empty catalog");

        string emptyQuest = ChroniclerPrompts.QuestContext(CampaignName, null, CastleVariantLine,
            QuestIndex, ArcLength, empty, TargetLevel, empty, null, RewardBand);
        Checks.NotNull(emptyQuest, "QuestContext does not throw on empty prior/theme lists");
        Checks.True(emptyQuest.Contains(CastleVariantLine, StringComparison.Ordinal),
            "QuestContext still renders the locked variant with empty lists");

        string emptyFinal = ChroniclerPrompts.QuestContext(CampaignName, null, CastleVariantLine,
            ArcLength - 1, ArcLength, empty, TargetLevel, empty, empty, RewardBand);
        Checks.NotNull(emptyFinal, "QuestContext does not throw on an empty boss pool list");

        string emptyEpilogue = ChroniclerPrompts.EpilogueContext(CampaignName, CastleVariantLine,
            empty, Day, FinalBossName, empty);
        Checks.NotNull(emptyEpilogue, "EpilogueContext does not throw on empty party/title lists");
        Checks.True(emptyEpilogue.Contains($"Day: {Day}", StringComparison.Ordinal),
            "EpilogueContext still renders the day with empty lists");
    }
}
