using LlmRpg.Core.Dungeons;

namespace LlmRpg.Inference;

/// <summary>
/// A GBNF grammar: the grammar text plus the name of the rule generation
/// starts from. Mirrors the LLamaSharp <c>LLama.Sampling.Grammar</c>
/// record shape (<c>record Grammar(string Gbnf, string Root)</c>) so the
/// backend wiring (T2.5) can map it straight onto the sampler's grammar
/// handle with no adaptation.
/// </summary>
/// <param name="Gbnf">The full grammar text (all rules).</param>
/// <param name="Root">The root rule name generation starts from.</param>
public sealed record GrammarSpec(string Gbnf, string Root);

/// <summary>
/// The action grammar (GBNF) that constrains Raon-1 nano's replies to the
/// §13.2 action protocol — the canonical copy of the §13.6 grammar sketch.
/// </summary>
/// <remarks>
/// <para>
/// <b>Think-aware root</b> (§13.1 + §13.6): thinking is always on, so the
/// generation prompt ends with <c>&lt;think&gt;\n</c> (RaonChatTransform's
/// generation tail) and generation starts <c>inside</c> the thinking block.
/// The root is <c>root ::= ws think? ws action-array ws</c>: an optional
/// think block (reasoning text, then the literal <c>&lt;/think&gt;</c>), then
/// the JSON action array. The optional <c>think?</c> keeps the grammar
/// deadlock-free if a backend ever suppresses the block.
/// </para>
/// <para>
/// <b>Think-budget slot chain (M8 D-M8-1 — the in-process think cap)</b>:
/// the think body is a right-linear chain of <see cref="ThinkBudgetChars"/>
/// slots (<c>tc0</c>..tc<see cref="ThinkBudgetChars"/>): every slot but the
/// last optionally consumes ONE <c>not-lt</c> char and continues to the next
/// slot; the last slot is the mandatory <see cref="ThinkBudgetMessage"/>
/// transition signal. Consequences (validated model-gated, M8 R8.4):
/// <list type="bullet">
/// <item>An EARLY close (any slot exits) needs no message — the model's
/// trained close path (tiny-reasoning turns stay clean).</item>
/// <item>A think body that RUNS THE BUDGET is forced at the boundary: every
/// think continuation is masked, so the model must emit the budget message,
/// then <c>&lt;/think&gt;</c>, then the action array — the same transition
/// signal the sidecar's <c>--reasoning-budget</c> injects (one shared
/// constant), in-grammar, for BOTH backends without a native hook.</item>
/// <item>No <c>&lt;</c> can appear in the think body (the chain's char class
/// excludes it), so a premature <c>&lt;/think&gt;</c> is impossible — the
/// <see cref="ThinkStripper"/>'s first-occurrence split stays exact. The old
/// 8-state KMP DFA (tb0..tb7, "any text except an early <c>&lt;/think&gt;</c>")
/// is REPLACED by this bounded chain: the model's reasoning on the action
/// protocol never contains <c>&lt;</c> (M8 R8.1 probe: 0 occurrences in
/// ~7.7K chars of captured reasoning), and the narrowed class is strictly
/// safer for the stripper.</item>
/// </list>
/// Without the cap the model burns the ENTIRE output cap on degenerate
/// reasoning loops (<c>&lt;/think&gt;</c> never closes → the stripper emits
/// nothing → the per-turn canned fallback — the M8 owner finding); the cap
/// bounds thinking at ~<see cref="ThinkBudgetChars"/> chars (≈ the proven
/// sidecar 64-token budget at the observed ~4.3 chars/token) and leaves the
/// answer the remaining cap headroom.
/// </para>
/// <para>
/// <b>Character-class encoding</b>: GBNF has no negated classes
/// (<c>[^...]</c>) and no lookahead, so "any char except X" is encoded as
/// positive ranges around X's code point (the <c>not-lt*</c> rules). Caveats,
/// validated model-gated in the golden harness (T2.8): (1) the ranges cover
/// U+0000..U+FFFF — the fork's grammar parser + Raon tokenizer interaction
/// for multi-byte / non-BMP reasoning text is unproven until then (non-BMP
/// is a documented coverage caveat, NOT a blocker); (2) a character range is
/// matched per decoded token, so a multi-token character split across token
/// boundaries is not guaranteed to match the class. If the DFA proves
/// fragile against the fork's parser, llama.cpp's lazy-grammar trigger mode
/// (grammar engages after a trigger token; LLamaSharp's
/// <c>SafeLLamaSamplerHandle.AddLazyGrammar</c> exists but is not wired into
/// the pipeline) is the documented fallback (D2).
/// </para>
/// <para>
/// <b>String / ws / number encodings</b>: <c>string</c> is ONE reusable rule
/// matching any valid JSON string — BMP text plus the JSON escape set
/// (<c>\" \\ \b \f \n \r \t \uXXXX</c>); raw control characters are excluded
/// (invalid in JSON strings). <c>ws</c> is the JSON whitespace set (space,
/// tab, newline, CR). <c>number</c> is a simple digit run (qty/floors/gold —
/// integers ≥ 0 in practice). Content rules (word count, fences, snake_case)
/// and semantic bounds are the validator's job (§13.7), not the grammar's.
/// </para>
/// <para>
/// <b>Scope</b>: the grammar guarantees <c>syntactic</c> validity of the
/// §13.2 schema; ids (themes, quests, dungeons, bosses) are <c>semantic</c>
/// and validated by <c>ActionValidator</c> (§13.7) since the grammar cannot
/// know campaign state. Enums are enumerated where practical (§13.6): moods
/// (6), flag purposes (4) and — M8 R8.4 — the item catalog (29 ids, a CLOSED
/// static set: <see cref="ItemCatalog.All"/>) are pinned to their QUOTED JSON
/// wire form (the wire values are JSON strings); <c>set_flag</c>'s value
/// accepts <c>true</c>/<c>false</c> as bare tokens (the wire form) plus the
/// string form (Chronicler call 1's reserved <c>castle_variant</c> pick,
/// §6.2). The item enum closes the R8.4 corpus's <c>unknown item</c> gate
/// burn: the dialog context carries NO item list (§13.4 renders
/// dungeons/themes/quests only), so the model had no item vocabulary and
/// copied the schema's <c>"..."</c> placeholder verbatim — the enum forces
/// a catalog id at generation time (quest reward items: catalog ids only,
/// matching the validator; give/take_item: catalog ids PLUS the
/// <c>gold</c>/<c>shards</c> transfer pseudo-ids the validator accepts
/// there). Themes/quests/dungeons/bosses stay semantic: their valid sets
/// are campaign state (or context-listed), not a closed catalog the grammar
/// could enumerate.
/// </para>
/// </remarks>
public static class ActionGrammar
{
    /// <summary>The root rule name (§13.6: <c>root ::= ws think? ws action-array ws</c>).</summary>
    public const string Root = "root";

    // ==================================================================
    // GBNF fragments + enum lists — ONE constants block (§13.6).
    // ==================================================================

    /// <summary>The think-block close token the grammar engages on (§13.1),
    /// as a GBNF string literal (the chars between the quotes are literal —
    /// no GBNF escaping needed inside).</summary>
    private const string ThinkClose = "\"</think>\"";

    /// <summary>The GBNF escape for a literal double quote, as it appears
    /// inside assembled string literals (<c>\"</c> — two chars). Quoted JSON
    /// wire tokens (field names, enum values) embed this to match the wire's
    /// surrounding quotes.</summary>
    private const string EscQuote = "\\\"";

    // ---- think budget (M8 D-M8-1 — the in-process think cap) ----

    /// <summary>
    /// The think-body budget in CHARS (M8 D-M8-1): the slot chain's free-text
    /// capacity — a think body of ≤ <see cref="ThinkBudgetChars"/> - 1 chars
    /// closes directly (the model's trained path); the budget-th char forces
    /// the <see cref="ThinkBudgetMessage"/> slot. ≈ the proven sidecar
    /// 64-token reasoning budget at the observed ~4.3 chars/token (M8 R8.1
    /// probe). Pinned by the golden harness's grammar-structure section.
    /// </summary>
    public const int ThinkBudgetChars = 255;

    /// <summary>
    /// The reasoning-budget TRANSITION SIGNAL (M8 D-M8-1): emitted into the
    /// think block when the budget runs out, so the model cleanly closes
    /// think → writes the answer instead of stalling mid-reasoning. ONE
    /// shared constant: the grammar's budget slot (both backends) and the
    /// sidecar's <c>--reasoning-budget-message</c> launch flag
    /// (<see cref="SidecarRaonBackend"/>) carry the identical text.
    /// </summary>
    public const string ThinkBudgetMessage =
        "Reasoning budget reached — stop thinking and write the answer now.";

    // ---- think-budget slot-chain character class ----
    // Positive ranges around the excluded code point (GBNF has no negated
    // classes / no lookahead). Raw string literals keep the \uXXXX escapes
    // literal (C# does not process them). The class excludes '<' (0x3C) —
    // the think body can never start a control/close token (M8 D-M8-1).
    private const string NotLt = """[\u0000-\u003b]|[\u003d-\uffff]""";

    // ---- shared leaf rules ----

    /// <summary>JSON whitespace set (§13.2): space, tab, newline, carriage
    /// return. The <c>\t</c> <c>\n</c> <c>\r</c> are GBNF escapes inside the
    /// class (raw string keeps them literal).</summary>
    private const string Whitespace = """[ \t\n\r]""";

    /// <summary>A JSON number as used by §13.2 (qty/floors/gold — integers
    /// ≥ 0 in practice). Kept simple; semantic bounds are the validator's
    /// job (§13.7).</summary>
    private const string Number = "[0-9]+";

    /// <summary>JSON string content (string-char): BMP text excluding the
    /// chars JSON requires escaped (<c>"</c> 0x22, <c>\</c> 0x5C, and raw
    /// control chars &lt; 0x20), plus the JSON escape set. Raw string keeps
    /// the \uXXXX escapes literal. ONE reusable rule.</summary>
    private const string StringChar =
        """[\u0020-\u0021]|[\u0023-\u005b]|[\u005d-\uffff]|"\\" ["\\/bfnrt"]|"\\" "u" [0-9a-fA-F] [0-9a-fA-F] [0-9a-fA-F] [0-9a-fA-F]""";

    // ---- enum wire values (§13.2; QUOTED JSON wire form) ----
    // Bare member names; BuildGbnf wraps each in its quoted GBNF literal.
    // Upgraded to Core-enum reflection once T2.2 wires the Inference→Core
    // reference (the harness section pins the literal list meanwhile).

    /// <summary>Mood enum wire values (§13.2; <c>ActionMood</c>, lowercase).</summary>
    private static readonly string[] MoodValues =
    [
        "neutral", "warm", "grim", "urgent", "amused", "fearful",
    ];

    /// <summary>Flag-purpose enum wire values (§13.2; <c>FlagPurpose</c>, lowercase).</summary>
    private static readonly string[] PurposeValues =
    [
        "chest", "door", "teleport", "monster", "poi",
    ];

    /// <summary>The seven action wire types (§13.2). give_item/take_item share
    /// one schema line but are distinct discriminators.</summary>
    private static readonly string[] ActionTypeValues =
    [
        "display_dialog", "set_flag", "give_item", "take_item",
        "create_dungeon", "add_quest", "complete_quest",
    ];

    /// <summary>
    /// The item catalog ids (M8 R8.4 — the request_work residual): the CLOSED
    /// static <see cref="ItemCatalog.All"/> set, reflected at grammar build
    /// (the golden harness pins the rule against the same reflection — a
    /// catalog change fails the grammar-structure section). Give/take_item
    /// accept these PLUS the two transfer pseudo-ids (<c>gold</c>/<c>shards</c>
    /// — <c>ActionValidator</c>'s GoldItemId/ShardsItemId) via the
    /// <c>transfer-item-id</c> rule; quest reward items accept the catalog
    /// ids ONLY (the validator rejects gold/shards in rewards).
    /// </summary>
    private static readonly string[] ItemIdValues =
        ItemCatalog.All.Select(item => item.Id).ToArray();

    // ==================================================================
    // Rule assembly — each rule is a fragment above composed into the full
    // grammar text (rule order mirrors docs/plans/m3.md §13.6).
    // ==================================================================

    private static string BuildGbnf(bool thinkAware = true)
    {
        // GBNF string literal for a bare token/char (no internal escaping):
        // Lit("<") -> "<".
        static string Lit(string token) => "\"" + token + "\"";

        // GBNF string literal matching a QUOTED JSON wire token: the wire form
        // includes the surrounding double quotes, so the literal embeds the
        // GBNF quote escape. Quoted("type") -> matches "type".
        static string Quoted(string wire) => "\"" + EscQuote + wire + EscQuote + "\"";

        // A JSON object field: "name" ws ":" ws <value>.
        static string Field(string name, string value) => Quoted(name) + " ws " + Lit(":") + " ws " + value;

        // A comma separator between object/array elements: ws "," ws.
        static string Comma() => " ws " + Lit(",") + " ws ";

        // Alternation of quoted wire values: "a" | "b" | ...
        static string Alt(params string[] values) => string.Join(" | ", values.Select(Quoted));

        var rules = new List<string>();

        if (thinkAware)
        {
            rules.AddRange(
            [
                // ---- think-aware root (§13.6 verbatim) ----
                "root ::= ws think? ws action-array ws",
                "think ::= think-body " + ThinkClose + " ws",
                "think-body ::= tc0",

                // ---- think budget (M8 D-M8-1 — the in-process think cap) ----
                // The transition signal (shared with the sidecar's
                // --reasoning-budget-message) + the slot chain generated below:
                // tc0..tc(N-1) each optionally consume one not-lt char and
                // continue; tc(N) is the MANDATORY message slot — a think body
                // that runs the budget is forced through it before </think>.
                "think-budget-message ::= " + Lit(ThinkBudgetMessage),
                "not-lt ::= " + NotLt,
            ]);
        }
        else
        {
            // No-think grammar (e.g. Gemma 4 with thinking disabled): the
            // reply is only the JSON action array — no think block.
            rules.Add("root ::= ws action-array ws");
        }

        rules.AddRange(
        [
            // ---- §13.2 action schema (structure verbatim; ids are semantic, §13.6) ----
            "action-array ::= " + Lit("[") + " ws (action (" + Lit(",") + " ws action)*)? ws " + Lit("]"),

            // The action rule dispatches to the seven per-type rules. Per-type
            // rule names are kebab-case (action-display-dialog); the wire
            // discriminators in ActionTypeValues are snake_case
            // (display_dialog), so the rule name swaps the underscores.
            "action ::= " + string.Join(" | ", ActionTypeValues.Select(t => "action-" + t.Replace('_', '-'))),

            "action-display-dialog ::= " + Lit("{") + " ws " + Field("type", Quoted("display_dialog")) + Comma()
                + Field("text", "string")
                + " ws (" + Lit(",") + " ws " + Field("mood", "mood") + " ws)?"
                + " ws " + Lit("}"),

            "action-set-flag ::= " + Lit("{") + " ws " + Field("type", Quoted("set_flag")) + Comma()
                + Field("flag", "string") + Comma()
                + Field("value", "flag-value")
                + " ws " + Lit("}"),

            // set_flag value = true | false | "..." (§13.6 — the string form
            // exists only for Chronicler call 1's reserved castle_variant pick).
            "flag-value ::= " + Lit("true") + " | " + Lit("false") + " | string",

            // item_id rides the transfer-item-id enum (M8 R8.4 — catalog ids
            // + the gold/shards transfer pseudo-ids the validator accepts for
            // give/take; NOT quest reward items, which take item-id only).
            "action-give-item ::= " + Lit("{") + " ws " + Field("type", Quoted("give_item")) + Comma()
                + Field("item_id", "transfer-item-id") + Comma()
                + Field("qty", "number")
                + " ws " + Lit("}"),

            "action-take-item ::= " + Lit("{") + " ws " + Field("type", Quoted("take_item")) + Comma()
                + Field("item_id", "transfer-item-id") + Comma()
                + Field("qty", "number")
                + " ws " + Lit("}"),

            // name is optional (CreateDungeonAction.Name is nullable; the
            // validator constrains nothing — §13.2 table).
            "action-create-dungeon ::= " + Lit("{") + " ws " + Field("type", Quoted("create_dungeon")) + Comma()
                + Field("theme_id", "string") + Comma()
                + Field("floors", "number")
                + " ws (" + Lit(",") + " ws " + Field("name", "string") + " ws)?"
                + " ws " + Lit("}"),

            "action-add-quest ::= " + Lit("{") + " ws " + Field("type", Quoted("add_quest")) + Comma()
                + Field("quest", "quest")
                + " ws " + Lit("}"),

            // Quest field order follows the §13.2 schema line. new_dungeon and
            // boss_id are optional in the grammar; their conditions (new_dungeon
            // iff dungeon == "new"; boss_id nullable) are the semantic layer's
            // job (§13.7).
            "quest ::= " + Lit("{") + " ws " + Field("title", "string") + Comma()
                + Field("description", "string") + Comma()
                + Field("dungeon", "string")
                + " ws (" + Lit(",") + " ws " + Field("new_dungeon", "new-dungeon") + " ws)?"
                // No leading ws before this comma: the optional block's trailing
                // ws (when present) or the ws before the block (when absent)
                // already covers it — matches the §13.6 canonical atom sequence.
                + " " + Lit(",") + " ws " + Field("flags", "flags") + Comma()
                + Field("reward", "reward")
                + " ws (" + Lit(",") + " ws " + Field("boss_id", "boss-value") + " ws)?"
                + " ws " + Lit("}"),

            "new-dungeon ::= " + Lit("{") + " ws " + Field("theme_id", "string") + Comma()
                + Field("floors", "number")
                + " ws " + Lit("}"),

            "flags ::= " + Lit("[") + " ws (quest-flag (" + Lit(",") + " ws quest-flag)*)? ws " + Lit("]"),

            "quest-flag ::= " + Lit("{") + " ws " + Field("name", "string") + Comma()
                + Field("purpose", "purpose") + Comma()
                + Field("detail", "string")
                + " ws " + Lit("}"),

            "reward ::= " + Lit("{") + " ws " + Field("gold", "number") + Comma()
                + Field("items", "items")
                + " ws " + Lit("}"),

            "items ::= " + Lit("[") + " ws (item (" + Lit(",") + " ws item)*)? ws " + Lit("]"),

            // Reward item ids ride the item-id enum (M8 R8.4 — catalog ids
            // ONLY; the validator rejects gold/shards in quest rewards).
            "item ::= " + Lit("{") + " ws " + Field("item_id", "item-id") + Comma()
                + Field("qty", "number")
                + " ws " + Lit("}"),

            "boss-value ::= string | " + Lit("null"),

            "action-complete-quest ::= " + Lit("{") + " ws " + Field("type", Quoted("complete_quest")) + Comma()
                + Field("quest_id", "string")
                + " ws " + Lit("}"),

            // ---- enumerated values (§13.6 — enums where practical; campaign-
            // state ids are semantic). Matched as full JSON string tokens
            // (quoted wire form). ----
            "mood ::= " + Alt(MoodValues),
            "purpose ::= " + Alt(PurposeValues),

            // ---- item-id enums (M8 R8.4 — the request_work residual) ----
            // The item catalog is a CLOSED static set (ItemCatalog.All), so
            // the grammar enumerates it: the model can no longer emit an
            // unknown item id. The R8.4 corpus burned the §20 gate on
            // "unknown item '...'" — the dialog context carries no item list
            // (§13.4) and the schema's "..." placeholder was copied verbatim.
            // transfer-item-id adds the two transfer pseudo-ids the validator
            // accepts for give/take_item (ActionValidator GoldItemId/
            // ShardsItemId); quest reward items take item-id ONLY.
            "item-id ::= " + Alt(ItemIdValues),
            "transfer-item-id ::= item-id | " + Lit("gold") + " | " + Lit("shards"),

            // ---- shared leaf rules ----

            // A JSON string: any valid payload — ONE reusable rule.
            "string ::= " + Lit("\\\"") + " string-char* " + Lit("\\\""),

            "string-char ::= " + StringChar,

            "number ::= " + Number,

            // JSON whitespace set (§13.2): space, tab, newline, carriage return.
            "ws ::= " + Whitespace + "*",
        ]);

        if (thinkAware)
        {
            // The think-budget slot chain (M8 D-M8-1): tc0..tc(N-1) each
            // optionally consume one not-lt char and continue to the next slot;
            // tc(N) is the mandatory message slot (the rules list order is
            // irrelevant to GBNF — the chain rides at the end).
            for (int k = 0; k < ThinkBudgetChars; k++)
            {
                rules.Add($"tc{k} ::= (not-lt tc{k + 1})?");
            }
            rules.Add($"tc{ThinkBudgetChars} ::= think-budget-message");
        }

        return string.Join("\n", rules);
    }

    /// <summary>
    /// The dialog action grammar (§13.6): think-aware root + the §13.2 action
    /// schema. One global grammar — the server is game-dedicated, so every
    /// mode emits the same action array (D2).
    /// </summary>
    public static GrammarSpec DialogArray { get; } = new(BuildGbnf(thinkAware: true), Root);

    /// <summary>
    /// No-think variant of the dialog action grammar: the reply is only the
    /// JSON action array (used for models run with thinking disabled, e.g.
    /// Gemma 4 via mainline llama.cpp).
    /// </summary>
    public static GrammarSpec DialogArrayNoThink { get; } = new(BuildGbnf(thinkAware: false), Root);

    /// <summary>
    /// Generic JSON-object grammar for the campaign-script generation phases:
    /// think-aware root followed by any JSON object. Same think-budget chain
    /// as <see cref="DialogArray"/> so reasoning stays bounded and closes.
    /// </summary>
    public static GrammarSpec JsonObject { get; } = new(BuildJsonObjectGbnf(thinkAware: true), "root");

    /// <summary>No-think variant of <see cref="JsonObject"/>.</summary>
    public static GrammarSpec JsonObjectNoThink { get; } = new(BuildJsonObjectGbnf(thinkAware: false), "root");

    private static string BuildJsonObjectGbnf(bool thinkAware)
    {
        static string Lit(string token) => "\"" + token + "\"";

        var rules = new List<string>();
        if (thinkAware)
        {
            rules.AddRange(
            [
                "root ::= ws think? ws json-object ws",
                "think ::= think-body " + ThinkClose + " ws",
                "think-body ::= tc0",
                "think-budget-message ::= " + Lit(ThinkBudgetMessage),
                "not-lt ::= " + NotLt,
            ]);
        }
        else
        {
            rules.Add("root ::= ws json-object ws");
        }

        rules.AddRange(
        [
            "json-object ::= " + Lit("{") + " ws (json-member (" + Lit(",") + " ws json-member)*)? ws " + Lit("}"),
            "json-member ::= string ws " + Lit(":") + " ws json-value",
            "json-array ::= " + Lit("[") + " ws (json-value (" + Lit(",") + " ws json-value)*)? ws " + Lit("]"),
            "json-value ::= json-object | json-array | string | number | " + Lit("true") + " | " + Lit("false") + " | " + Lit("null"),
            "string ::= " + Lit("\\\"") + " string-char* " + Lit("\\\""),
            "string-char ::= " + StringChar,
            "number ::= " + Number + " (" + Lit(".") + " " + Number + ")?",
            "ws ::= " + Whitespace + "*",
        ]);

        if (thinkAware)
        {
            for (int k = 0; k < ThinkBudgetChars; k++)
            {
                rules.Add($"tc{k} ::= (not-lt tc{k + 1})?");
            }
            rules.Add($"tc{ThinkBudgetChars} ::= think-budget-message");
        }
        return string.Join("\n", rules);
    }
}