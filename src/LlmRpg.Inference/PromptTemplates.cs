using LlmRpg.Core.Themes;

namespace LlmRpg.Inference;

// PromptTemplates (M3 T2.3 + M8 story/dialogue depth, spec §13.3 / §7):
// the dialog system prompt + the SHARED action-schema block (D8 — the
// chronicler/epilogue prompts reuse the same action protocol: the reply-
// format rule, the schema lines and the closing Rules lines travel together).
//
// M8 story/dialogue depth (owner directive): the conversation must be longer
// than one simple line and must voice the NPC's personality and point of view.
// The former "At most two sentences, under 40 words." length cap is replaced
// by DialogLengthRule (4–6 full sentences / 55–110 words, own opinion + point
// of view), a stage-stance clause conditions HOW the NPC treats the party from
// the campaign's current chapter (CampaignStage), and DialogReplyRule is the
// last instruction after the shared schema block so the small model does not
// drift back to one-line answers.
//
// Clause split (documented): the PROFILE-dependent clauses are the
// "You are {name}, {role} in {town}. {persona}" line, the "Speak in your
// voice: {tone_hint}. {length rule}" line and the per-stage stance line;
// EVERYTHING from "You reply ONLY as a JSON array of actions…" through the
// closing Rules lines is the shared <see cref="ActionSchemaBlock"/> — a
// verbatim substring of the §13.3 skeleton PLUS the M8 R8.4 new_dungeon IFF
// Rules sentence. The schema lines stay verbatim §13.3.
//
// Degradation (D5): Role null/empty → the first line renders "You are
// {name} in {TownName}. {persona}" (no ", {role}" segment, no double comma);
// ToneHint null/empty → the "Speak in your voice: {tone_hint}." clause is
// dropped but <see cref="DialogLengthRule"/> STAYS as its own sentence.
//
// PURE + DETERMINISTIC (the ContextBuilder precedent): DialogSystemPrompt is
// a pure string function (same profile + stage → same string), touches no
// RNG/clock/IO and logs NOTHING. Trailing newline: the rendered prompt ends
// with "\n" after DialogReplyRule (safe for prompt concatenation); the
// ActionSchemaBlock itself carries no trailing newline.

/// <summary>
/// The §13.3 prompt templates: the town name tunable (§7), the shared
/// action-schema block (§13.3's schema lines — D8: M6 reuses them), the
/// longer-dialogue rule, the campaign-stage stance clause and the dialog
/// system prompt renderer.
/// </summary>
public static class PromptTemplates
{
    // ==================================================================
    // Tunables — ONE constants block. TownName (§7) is THE setting tunable;
    // DialogLengthRule + StageInstruction are the M8 dialogue-depth copy.
    // ==================================================================

    /// <summary>The active theme pack's town name — rendered into the opening identity line.</summary>
    public static string TownName => ThemePackRegistry.Current.Town.Name;

    /// <summary>
    /// M8 dialogue-depth length/point-of-view rule (replaces the old
    /// two-sentence / 40-word limit): the NPC answers at length, in
    /// character, with their own opinion and point of view on the topic.
    /// </summary>
    public const string DialogLengthRule =
        "Answer in character at length: write 4 to 6 full sentences (55 to 110 words), giving your own opinion, feelings, and point of view on the topic — never answer with a single line or only a word or two.";

    /// <summary>
    /// The dialogue-only reply reminder appended AFTER the shared schema block
    /// (the last instruction the model reads before generating): the small
    /// model otherwise drifts back to one-line replies despite the length
    /// rule, so the reminder restates the sentence/word floor and the
    /// point-of-view requirement right before generation.
    /// </summary>
    public const string DialogReplyRule =
        "Reply rule: display_dialog text MUST be 4 to 6 full sentences (55 to 110 words) in your character's own voice, stating your opinion and point of view on the topic — do not give a one-line reply.";

    /// <summary>
    /// The dialogue-only question-routing rule appended after
    /// <see cref="DialogReplyRule"/> (the final instructions the model reads):
    /// the actual player question travels in the context's <c>&lt;player&gt;</c>
    /// element, and each topic row asks something different. The small model
    /// otherwise answers with one generic line drawn from the shared context;
    /// this rule tells it that the <c>&lt;player&gt;</c> text IS the question
    /// and maps each topic id to its intent.
    /// </summary>
    public const string DialogQuestionRule =
        "Question rule: the <player topic=\"...\"> element in the context is the player's ACTUAL question — you MUST answer that exact question directly and specifically from your character's point of view. Do NOT repeat, reuse, or continue your previous answer: each turn is a fresh answer to the new question. A different topic asks a different question: greet = greet the party; ask_dungeon_hint = give practical hints and warnings about the focused dungeon; ask_quest = explain what you know about the current quest; request_work = offer work, quests or tasks; rumors = share local rumors and gossip; farewell = say goodbye; free = answer the player's typed question.";

    /// <summary>
    /// The stage-specific stance instruction rendered into the dialog system
    /// prompt: HOW the NPC treats the party depends on the campaign's current
    /// chapter (opening/early = unknown guild members; late/final = proven
    /// heroes being pointed toward the final conflict).
    /// </summary>
    /// <param name="stage">The current campaign stage (from ContextBuilder.ResolveStage).</param>
    /// <returns>The stance sentence for the prompt (deterministic).</returns>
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
    /// The §13.3 action-schema block — VERBATIM §13.3 skeleton (line
    /// structure kept — the wrapped add_quest continuation lines and the
    /// en/em-dash characters included) PLUS one M8 Rules sentence (R8.4,
    /// recorded deviation): the new_dungeon IFF rule the §13.2 wire schema
    /// defines but the skeleton never states. The block holds the
    /// JSON-array-only reply-format rule, the one-line-per-type schema (all
    /// seven §13.2 wire types — give_item/take_item share one line) and the
    /// closing Rules lines. SHARED (D8): M6's chronicler/epilogue prompts
    /// reuse the same block (chronicler mode appends its own override AFTER
    /// the block — the last word for the chronicler's quest rules). No
    /// trailing newline — a caller concatenating the block appends the
    /// documented trailing "\n" (see <see cref="DialogSystemPrompt(NpcProfile)"/>).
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

    /// <summary>
    /// Renders the §13.3 dialog system prompt for <paramref name="npc"/> at
    /// the opening campaign stage (the single-argument compatibility
    /// overload; the dialog engine passes the live stage through
    /// <see cref="DialogSystemPrompt(NpcProfile, CampaignStage)"/>).
    /// </summary>
    /// <param name="npc">The NPC profile — name/persona required; role/tone degrade gracefully.</param>
    /// <returns>The rendered prompt (ends with a trailing newline after the Rules lines).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="npc"/> is null — a programmer error, never model input.</exception>
    public static string DialogSystemPrompt(NpcProfile npc) =>
        DialogSystemPrompt(npc, CampaignStage.Opening);

    /// <summary>
    /// Renders the §13.3 dialog system prompt for <paramref name="npc"/> at
    /// <paramref name="stage"/>: the two profile clauses (identity + voice
    /// with the longer-dialogue rule), the stage-stance clause, a blank line,
    /// then the shared <see cref="ActionSchemaBlock"/>. Pure and
    /// deterministic — the same profile + stage always renders the same
    /// string. Degradations (D5): a null/empty <see cref="NpcProfile.Role"/>
    /// omits the ", {role}" segment of the identity line (no double comma); a
    /// null/empty <see cref="NpcProfile.ToneHint"/> drops the "Speak in your
    /// voice: …" clause but keeps the length rule as its own sentence.
    /// </summary>
    /// <param name="npc">The NPC profile — name/persona required; role/tone degrade gracefully.</param>
    /// <param name="stage">The campaign stage conditioning how the NPC treats the party.</param>
    /// <returns>The rendered prompt (ends with a trailing newline after the Rules lines).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="npc"/> is null — a programmer error, never model input.</exception>
    public static string DialogSystemPrompt(NpcProfile npc, CampaignStage stage)
    {
        ArgumentNullException.ThrowIfNull(npc);

        // Clause 1 — identity: "You are {name}, {role} in {town}. {persona}"
        // (D5: null/empty role omits the ", {role}" segment — no double comma).
        string identity = string.IsNullOrWhiteSpace(npc.Role)
            ? $"You are {npc.Name} in {TownName}. {npc.Persona}"
            : $"You are {npc.Name}, {npc.Role} in {TownName}. {npc.Persona}";

        // Clause 2 — voice: the tone clause + the longer-dialogue/point-of-view
        // rule. The length rule is NOT tone-dependent, so a null/empty tone
        // keeps it as its own sentence (D5).
        string voice = string.IsNullOrWhiteSpace(npc.ToneHint)
            ? DialogLengthRule
            : $"Speak in your voice: {npc.ToneHint}. {DialogLengthRule}";

        // Clause 3 — campaign-stage stance (opening/early/late/final/complete).
        string stance = StageInstruction(stage);

        // Three clauses, blank line, shared block, then the dialogue-only
        // reply + question-routing reminders as the LAST instructions before
        // generation — trailing "\n" after them (documented convention: safe
        // for prompt concatenation).
        return identity + "\n" + voice + "\n" + stance + "\n\n"
            + ActionSchemaBlock + "\n\n" + DialogReplyRule + "\n" + DialogQuestionRule + "\n";
    }
}
