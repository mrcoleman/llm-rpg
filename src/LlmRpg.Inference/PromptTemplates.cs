using LlmRpg.Core.Themes;

namespace LlmRpg.Inference;

// Dialog system prompt plus the shared ActionSchemaBlock, also reused by
// the chronicler/epilogue prompts. Pure and deterministic. Empty Role /
// ToneHint degrade gracefully (no double comma; the voice-driven length
// guidance stays as its own sentence). The rendered prompt ends with "\n"; the block itself
// carries no trailing newline.

/// <summary>§13.3 prompt templates and the shared action-schema block.</summary>
public static class PromptTemplates
{
    /// <summary>The active theme pack's town name, rendered into the opening identity line.</summary>
    public static string TownName => ThemePackRegistry.Current.Town.Name;

    /// <summary>Voice-driven length/point-of-view rule: the persona decides how much to say, with the NPC's own opinion.</summary>
    public const string DialogLengthRule =
        "Answer in character in your own voice and style, giving your own opinion, feelings, and point of view on the topic. Let your persona decide how much to say: a brief character stays brief and a verbose character may wander at length — do not pad or truncate to hit a length target.";

    /// <summary>
    /// Reply reminder appended after the schema block: restate the
    /// voice-driven length guidance last, so length follows the persona
    /// rather than a sentence or word count.
    /// </summary>
    public const string DialogReplyRule =
        "Reply rule: display_dialog text should be in your character's own voice, stating your opinion and point of view on the topic. Let your persona decide its length and style — do not pad or truncate to hit a length target.";

    /// <summary>
    /// Question-routing rule: the <c>&lt;player&gt;</c> element is the actual
    /// question, and each topic id maps to a distinct intent.
    /// </summary>
    public const string DialogQuestionRule =
        "Question rule: the <player topic=\"...\"> element in the context is the player's ACTUAL question — you MUST answer that exact question directly and specifically from your character's point of view. Do NOT repeat, reuse, or continue your previous answer: each turn is a fresh answer to the new question. A different topic asks a different question: greet = greet the party; ask_dungeon_hint = give practical hints and warnings about the focused dungeon; ask_quest = explain what you know about the current quest; request_work = offer work, quests or tasks; rumors = share local rumors and gossip; farewell = say goodbye; free = answer the player's typed question.";

    /// <summary>Stage stance: how the NPC treats the party at this campaign chapter.</summary>
    public static string StageInstruction(CampaignStage stage) => stage switch
    {
        CampaignStage.Opening =>
            "Campaign stage — opening: the party are unknown guild members at the start of the campaign. "
            + "Treat them as unfamiliar newcomers; tell them about the events that have just happened and give your own view of them.",
        CampaignStage.Early =>
            "Campaign stage — early chapters: the party are a guild company still proving itself and learning what has happened. "
            + "Treat them as newcomer guild members and explain the situation from your own perspective.",
        CampaignStage.Late =>
            "Campaign stage — later chapters: the party are guild heroes whose deeds have solved several chapters. "
            + "Recognize their growing reputation and hint at the final conflict still ahead.",
        CampaignStage.Final =>
            "Campaign stage — final chapter: the party are heroes who have helped solve many of the events leading here. "
            + "Point them toward the final conflict and what they must still do to resolve the story.",
        CampaignStage.Complete =>
            "Campaign stage — completed: the party are the company of heroes who resolved the campaign's final conflict. "
            + "Speak of their deeds as the realm's heroes.",
        _ => "Campaign stage — opening: treat the party as unknown guild members learning what has just happened.",
    };

    /// <summary>
    /// §13.3 action-schema block, verbatim except one added Rules sentence
    /// (the new_dungeon IFF rule). Shared with chronicler/epilogue prompts.
    /// No trailing newline.
    /// </summary>
    public static string ActionSchemaBlock { get; } =
        """
        You reply ONLY as a JSON array of actions — no prose, no markdown, no code fences.
        Schema (one line per type):
          display_dialog: {"type":"display_dialog","text":"...","mood":"neutral|warm|grim|urgent|amused|fearful"}
          set_flag: {"type":"set_flag","flag":"snake_case","value":true}
          add_quest: {"type":"add_quest","quest":{"title":"...","description":"...","dungeon":"<id|new>",
                     "new_dungeon":{"theme_id":"...","floors":1},"flags":[{"name":"...","purpose":"chest|door|teleport|monster","detail":"..."}],
                     "reward":{"gold":N,"items":[{"item_id":"...","qty":N}]},"boss_id":"<id|null>"}}
          give_item / take_item: {"type":"give_item","item_id":"...","qty":N}
          create_dungeon: {"type":"create_dungeon","theme_id":"...","floors":1,"name":"..."}
          complete_quest: {"type":"complete_quest","quest_id":"..."}
        Rules: use ONLY ids from the lists below; quests need a description, a dungeon, and 1–4 flags;
        never invent themes, items, or bosses; reward gold is 0–2000 scaled to the level shown.
        A quest's new_dungeon block is required ONLY when its dungeon is "new" — a known dungeon id carries no new_dungeon.
        """;

    /// <summary>Renders the dialog system prompt at the opening stage.</summary>
    public static string DialogSystemPrompt(NpcProfile npc) =>
        DialogSystemPrompt(npc, CampaignStage.Opening);

    /// <summary>
    /// Renders the dialog system prompt: identity + voice clauses, stage
    /// stance, then the shared schema block. Empty Role omits the role
    /// segment; empty ToneHint drops the voice clause but keeps the voice-driven length guidance.
    /// </summary>
    public static string DialogSystemPrompt(NpcProfile npc, CampaignStage stage)
    {
        ArgumentNullException.ThrowIfNull(npc);

        // Identity: omit ", {role}" when empty (no double comma).
        string identity = string.IsNullOrWhiteSpace(npc.Role)
            ? $"You are {npc.Name} in {TownName}. {npc.Persona}"
            : $"You are {npc.Name}, {npc.Role} in {TownName}. {npc.Persona}";

        // Voice: length guidance is not tone-dependent, so keep it when tone is empty.
        string voice = string.IsNullOrWhiteSpace(npc.ToneHint)
            ? DialogLengthRule
            : $"Speak in your voice: {npc.ToneHint}. {DialogLengthRule}";

        string stance = StageInstruction(stage);

        // Reply + question reminders go last, before generation.
        return identity + "\n" + voice + "\n" + stance + "\n\n"
            + ActionSchemaBlock + "\n\n" + DialogReplyRule + "\n" + DialogQuestionRule + "\n";
    }
}
