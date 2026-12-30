using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Poc1.Chronicler;

// T6.2 — Chronicler action-array parser + validator subset (POC 1 Phase 6,
// spec Appendix A.7 §6.2). Parses ONE Chronicler reply at a time (T6.3
// drives the iterative calls and combines the results): extracts the JSON
// action array defensively (strip ``` fences and leading/trailing prose —
// first '[' to last ']'; map §4 — ThinkStripper upstream already guarantees
// no think-token leak, the markers are stripped here defensively anyway),
// deserializes the Chronicler subset of the reply contract pinned by
// ChroniclerPrompt.cs (set_flag / add_quest / create_dungeon — the wire
// records below match the prompt's field names EXACTLY), validates the
// card's subset rules, and returns EITHER the ordered typed action list OR
// a validation-error message for the one repair retry (the caller falls
// back to StubArcGenerator if the retry also fails).
//
// CONTRACT (orchestrator clarification 1): the wire shapes mirror the
// prompt verbatim — set_flag carries a POLYMORPHIC value (the reserved
// castle_variant flag: a STRING castle catalog id; every other flag:
// true), add_quest embeds the quest object (the new_dungeon block is
// required iff dungeon == "new"; boss_id is null for every quest except
// the final one), create_dungeon declares a dungeon outside any quest.
// Unknown extra JSON fields are tolerated (System.Text.Json default).
//
// VALIDATION SET (orchestrator clarification 3 — exactly the card's list):
// castle_variant present as the FIRST action with a value in
// CastleCatalog.All; quest title/description non-empty; new_dungeon.theme_id
// in ThemeCatalog.V1 and floors 1-4 (add_quest AND create_dungeon); 1-4
// flags per quest, each with a valid purpose (chest/door/teleport/monster —
// Core's FlagPurpose enum) and a non-empty name; reward gold >= 0; a
// declared boss_id must come from the quest theme's BossCatalog.ForTheme
// pool ("align final theme to boss" — the boss is checked against the pool
// of the theme the quest names).
//
// STRUCTURAL EXTRAS (documented deviations — fields the wire contract pins
// whose absence would make the typed action unusable; no semantic checks
// beyond the card's list were added):
// - a set_flag needs a flag name and a value present; castle_variant is
//   rejected at any position other than the first (it is the reserved
//   opening flag, §6.2);
// - create_dungeon needs a non-empty name;
// - add_quest needs its quest and reward blocks present (reward gold >= 0
//   implies the block; a missing gold is an error, not a silent 0);
// - the boss pool check applies when the quest's theme is known to the
//   parser (a new_dungeon block): an existing-dungeon reference hides its
//   theme from the parser, so its boss_id passes through unchecked.
//
// NEVER THROWS (card: "garbage input -> fallback signal, never an
// exception"): every failure path — no brackets, malformed JSON, unknown
// action type, any rule violation — returns an error result; the whole
// body is wrapped so even an unexpected exception degrades to the same
// error signal.

/// <summary>
/// The outcome of parsing ONE Chronicler reply: EITHER the ordered typed
/// action list (castle variant + quests + standalone dungeons, in reply
/// order) OR a validation-error message for the one repair retry. On
/// success <see cref="Actions"/> holds the typed actions and
/// <see cref="ValidationMessage"/> is null; on failure the list is empty
/// and the message describes the first rule violation found (the caller —
/// T6.3 — feeds it back for one repair retry, then falls back to
/// StubArcGenerator).
/// </summary>
internal sealed record ChroniclerParseResult(
    bool IsSuccess,
    IReadOnlyList<ChroniclerAction> Actions,
    string? ValidationMessage)
{
    /// <summary>A successful parse: the ordered typed action list.</summary>
    internal static ChroniclerParseResult Ok(IReadOnlyList<ChroniclerAction> actions) =>
        new(true, actions, null);

    /// <summary>A failure: the validation-error message (never throws).</summary>
    internal static ChroniclerParseResult Invalid(string validationMessage) =>
        new(false, [], validationMessage);
}

/// <summary>
/// One parsed Chronicler action — the closed Chronicler subset
/// (<see cref="ChroniclerSetFlagAction"/>, <see cref="ChroniclerAddQuestAction"/>,
/// <see cref="ChroniclerCreateDungeonAction"/>), in reply order.
/// </summary>
internal abstract record ChroniclerAction;

/// <summary>
/// A set_flag action. The reserved <c>castle_variant</c> flag carries a
/// STRING value (a castle catalog id — always the first action of the arc);
/// every other flag's value is <c>true</c>. The value stays polymorphic
/// (<see cref="JsonElement"/>) so T6.3 can read either shape; the parser
/// validates the castle_variant value but adds no check on the other flags'
/// values (the card's validation list does not include one).
/// </summary>
internal sealed record ChroniclerSetFlagAction(string Flag, JsonElement Value) : ChroniclerAction;

/// <summary>An add_quest action — one quest of the arc.</summary>
internal sealed record ChroniclerAddQuestAction(ChroniclerQuest Quest) : ChroniclerAction;

/// <summary>A create_dungeon action — a dungeon declared outside any quest.</summary>
internal sealed record ChroniclerCreateDungeonAction(string ThemeId, int Floors, string Name) : ChroniclerAction;

/// <summary>
/// One quest authored by the Chronicler (the A.6 content fields — T6.3
/// fills id/giver/kind/status/visible when it composes the campaign).
/// <see cref="Dungeon"/> is "new" or an existing dungeon id;
/// <see cref="NewDungeon"/> is present iff <see cref="Dungeon"/> is "new".
/// </summary>
internal sealed record ChroniclerQuest(
    string Title,
    string Description,
    string Dungeon,
    ChroniclerNewDungeon? NewDungeon,
    IReadOnlyList<ChroniclerQuestFlag> Flags,
    ChroniclerReward Reward,
    string? BossId);

/// <summary>The inline dungeon block of a quest whose dungeon is "new".</summary>
internal sealed record ChroniclerNewDungeon(string ThemeId, int Floors);

/// <summary>
/// One flag declaration of a quest (1-4 per quest). <see cref="Purpose"/>
/// reuses Core's <see cref="FlagPurpose"/> enum (chest/door/teleport/
/// monster), <see cref="Detail"/> passes through as authored (nullable —
/// the card adds no check on it).
/// </summary>
internal sealed record ChroniclerQuestFlag(string Name, FlagPurpose Purpose, string? Detail);

/// <summary>One quest reward (gold >= 0 validated; items pass through —
/// item-pool membership is NOT on the card's list).</summary>
internal sealed record ChroniclerReward(int Gold, IReadOnlyList<ChroniclerRewardItem> Items);

/// <summary>One reward item stack (item_id + qty).</summary>
internal sealed record ChroniclerRewardItem(string ItemId, int Qty);

/// <summary>
/// The Chronicler action-array parser + validator subset (T6.2). Static and
/// pure: <see cref="Parse"/> takes ONE reply's text and returns the typed
/// action list or a validation-error message — never an exception.
/// </summary>
internal static class ChroniclerArcParser
{
    /// <summary>
    /// The reserved castle-variant flag name (§6.2: call 1 picks the castle
    /// variant through it; the value is a <see cref="CastleCatalog"/> id).
    /// </summary>
    internal const string CastleVariantFlag = "castle_variant";

    /// <summary>
    /// Parses one Chronicler reply: defensive extraction of the JSON action
    /// array (fences + prose stripped), deserialization of the subset wire
    /// records, validation of the card's rule set, then the typed action
    /// list — or the first validation error found, for the repair retry.
    /// Never throws: every failure degrades to
    /// <see cref="ChroniclerParseResult.Invalid"/>.
    /// </summary>
    internal static ChroniclerParseResult Parse(string replyText)
    {
        try
        {
            return ParseCore(replyText);
        }
        catch (Exception ex)
        {
            // Contract: never throw on garbage input — even an unexpected
            // exception degrades to the error signal (the caller retries
            // once, then falls back to StubArcGenerator).
            return ChroniclerParseResult.Invalid(
                $"chronicler reply could not be parsed: {ex.Message}");
        }
    }

    private static ChroniclerParseResult ParseCore(string replyText)
    {
        string? json = ExtractArrayJson(replyText);
        if (json is null)
        {
            return ChroniclerParseResult.Invalid(
                "reply contains no JSON action array (expected a [...] array of actions).");
        }

        ChroniclerWireAction[]? actions;
        try
        {
            actions = JsonSerializer.Deserialize<ChroniclerWireAction[]>(json);
        }
        catch (JsonException ex)
        {
            return ChroniclerParseResult.Invalid(
                $"reply is not a valid Chronicler action array: {ex.Message}");
        }

        if (actions is null || actions.Length == 0)
        {
            return ChroniclerParseResult.Invalid(
                $"reply contains an empty action array — the arc must start with the reserved set_flag '{CastleVariantFlag}'.");
        }

        // §6.2 / clarification 3: the FIRST action is the reserved
        // castle_variant set_flag (call 1 picks the castle variant).
        if (actions[0] is null
                || actions[0].Type != "set_flag"
                || actions[0].Flag != CastleVariantFlag)
        {
            string got = actions[0] is null || actions[0].Type is null ? "null" : $"'{actions[0].Type}'";
            return ChroniclerParseResult.Invalid(
                $"the arc must start with the reserved set_flag '{CastleVariantFlag}' "
                + $"(§6.2: call 1 picks the castle variant) — action 1 is {got}.");
        }

        return ConvertAll(actions);
    }

    /// <summary>
    /// Converts every wire action to its typed form, validating as it goes —
    /// the FIRST rule violation ends the parse with its message (one repair
    /// retry gets one clear error).
    /// </summary>
    private static ChroniclerParseResult ConvertAll(ChroniclerWireAction[] actions)
    {
        var typed = new List<ChroniclerAction>(actions.Length);
        for (int i = 0; i < actions.Length; i++)
        {
            (ChroniclerAction? action, string? error) = ConvertAction(actions[i], i + 1);
            if (error is not null)
            {
                return ChroniclerParseResult.Invalid(error);
            }

            typed.Add(action!);
        }

        return ChroniclerParseResult.Ok(typed);
    }

    /// <summary>
    /// Converts one wire action; returns the typed action and null, or null
    /// and the validation-error message. <paramref name="number"/> is the
    /// 1-based position in the reply (for the error messages).
    /// </summary>
    private static (ChroniclerAction? Action, string? Error) ConvertAction(ChroniclerWireAction wire, int number)
    {
        if (wire is null)
        {
            return (null, $"action {number} is not a JSON object.");
        }

        return wire.Type switch
        {
            "set_flag" => ConvertSetFlag(wire, number),
            "add_quest" => ConvertAddQuest(wire, number),
            "create_dungeon" => ConvertCreateDungeon(wire, number),
            null => (null,
                $"action {number}: the action is missing a 'type' field — the Chronicler "
                + "subset is closed (set_flag, add_quest, create_dungeon)."),
            _ => (null,
                $"action {number}: unknown action type '{wire.Type}' — the Chronicler "
                + "subset is closed (set_flag, add_quest, create_dungeon)."),
        };
    }

    private static (ChroniclerAction? Action, string? Error) ConvertSetFlag(ChroniclerWireAction wire, int number)
    {
        string flag = wire.Flag?.Trim() ?? "";
        if (flag.Length == 0)
        {
            return (null, $"action {number}: set_flag is missing a flag name.");
        }

        if (wire.Value.ValueKind is JsonValueKind.Undefined)
        {
            return (null, $"action {number}: set_flag '{flag}' is missing a value.");
        }

        if (flag == CastleVariantFlag)
        {
            if (number != 1)
            {
                return (null,
                    $"'{CastleVariantFlag}' is reserved for the FIRST action of the arc "
                    + $"(§6.2) — it must not appear again (seen at action {number}).");
            }

            if (wire.Value.ValueKind != JsonValueKind.String)
            {
                return (null,
                    $"the '{CastleVariantFlag}' value must be a castle variant id string "
                    + $"(got {wire.Value.ValueKind}).");
            }

            string variantId = wire.Value.GetString()!;
            if (!CastleCatalog.All.Any(v => v.Id == variantId))
            {
                return (null,
                    $"unknown castle variant id '{variantId}' — the first action's value "
                    + $"must be one of: {string.Join(", ", CastleCatalog.All.Select(v => v.Id))}.");
            }
        }

        // Non-castle flags pass through: the value stays polymorphic
        // (JsonElement) — clarification 1: only castle_variant carries a
        // string id, every other flag's value is true, but the card's
        // validation list adds no check on it (T6.3 reads the element).
        return (new ChroniclerSetFlagAction(flag, wire.Value), null);
    }

    private static (ChroniclerAction? Action, string? Error) ConvertAddQuest(ChroniclerWireAction wire, int number)
    {
        if (wire.Quest is null)
        {
            return (null, $"action {number}: add_quest is missing the quest object.");
        }

        ChroniclerWireQuest quest = wire.Quest;
        string title = quest.Title?.Trim() ?? "";
        string description = quest.Description?.Trim() ?? "";
        string dungeon = quest.Dungeon?.Trim() ?? "";

        if (title.Length == 0)
        {
            return (null, $"action {number} (add_quest): title must be non-empty.");
        }

        if (description.Length == 0)
        {
            return (null, $"action {number} (add_quest \"{title}\"): description must be non-empty.");
        }

        if (dungeon.Length == 0)
        {
            return (null, $"action {number} (add_quest \"{title}\"): dungeon must be \"new\" or an existing dungeon id.");
        }

        // new_dungeon block: required iff dungeon == "new" (clarification 3).
        ChroniclerNewDungeon? newDungeon = null;
        if (dungeon == "new")
        {
            if (quest.NewDungeon is null)
            {
                return (null,
                    $"action {number} (add_quest \"{title}\"): the new_dungeon block is required when dungeon is \"new\".");
            }

            string? themeId = quest.NewDungeon.ThemeId?.Trim();
            if (themeId is null || !ThemeCatalog.V1.Any(t => t.Id == themeId))
            {
                return (null,
                    $"action {number} (add_quest \"{title}\"): unknown theme id '{themeId}' "
                    + $"— v1 themes: {string.Join(", ", ThemeCatalog.V1.Select(t => t.Id))}.");
            }

            int? floors = quest.NewDungeon.Floors;
            if (floors is null || floors < 1 || floors > 4)
            {
                return (null,
                    $"action {number} (add_quest \"{title}\"): floors must be 1-4 "
                    + $"(got {(floors?.ToString() ?? "missing")}).");
            }

            newDungeon = new ChroniclerNewDungeon(themeId, floors.Value);
        }

        // Flags: 1-4 per quest, each with a non-empty name + a valid purpose
        // (the card's list; Core's FlagPurpose enum).
        if (quest.Flags is null || quest.Flags.Count == 0)
        {
            return (null,
                $"action {number} (add_quest \"{title}\"): every quest declares 1-4 flags — got none.");
        }

        if (quest.Flags.Count > 4)
        {
            return (null,
                $"action {number} (add_quest \"{title}\"): every quest declares 1-4 flags — got {quest.Flags.Count}.");
        }

        var flags = new List<ChroniclerQuestFlag>(quest.Flags.Count);
        foreach (ChroniclerWireFlag flag in quest.Flags)
        {
            string name = flag?.Name?.Trim() ?? "";
            if (flag is null || name.Length == 0)
            {
                return (null,
                    $"action {number} (add_quest \"{title}\"): every flag needs a non-empty name.");
            }

            FlagPurpose? purpose = ParsePurpose(flag.Purpose);
            if (purpose is null)
            {
                return (null,
                    $"action {number} (add_quest \"{title}\"): flag '{name}' has an unknown purpose "
                    + $"'{flag.Purpose}' — one of: chest, door, teleport, monster.");
            }

            flags.Add(new ChroniclerQuestFlag(name, purpose.Value, flag.Detail));
        }

        // Reward: the block is pinned by the wire contract; gold >= 0.
        if (quest.Reward is null)
        {
            return (null,
                $"action {number} (add_quest \"{title}\"): the reward block is required (gold >= 0).");
        }

        if (quest.Reward.Gold is null)
        {
            return (null,
                $"action {number} (add_quest \"{title}\"): reward.gold is required (non-negative integer).");
        }

        if (quest.Reward.Gold.Value < 0)
        {
            return (null,
                $"action {number} (add_quest \"{title}\"): reward.gold must be >= 0 (got {quest.Reward.Gold.Value}).");
        }

        // Items pass through (item-pool membership is NOT on the card's
        // list); each item needs a non-empty item_id (structural — an item
        // without an id is unusable).
        var items = new List<ChroniclerRewardItem>();
        if (quest.Reward.Items is not null)
        {
            foreach (ChroniclerWireItem item in quest.Reward.Items)
            {
                string itemId = item?.ItemId?.Trim() ?? "";
                if (item is null || itemId.Length == 0)
                {
                    return (null,
                        $"action {number} (add_quest \"{title}\"): every reward item needs a non-empty item_id.");
                }

                items.Add(new ChroniclerRewardItem(itemId, item.Qty));
            }
        }

        // boss_id: when declared, it must come from the quest theme's boss
        // pool ("align final theme to boss" — the boss is checked against
        // the pool of the theme the quest names). The pool check applies
        // when the theme is known to the parser (a new_dungeon block); an
        // existing-dungeon reference hides its theme from the parser, so
        // its boss_id passes through unchecked.
        string? bossId = string.IsNullOrWhiteSpace(quest.BossId) ? null : quest.BossId.Trim();
        if (bossId is { Length: > 0 } && newDungeon is not null)
        {
            if (!BossCatalog.ForTheme(newDungeon.ThemeId).Any(b => b.Id == bossId))
            {
                return (null,
                    $"action {number} (add_quest \"{title}\"): boss '{bossId}' is not in the "
                    + $"'{newDungeon.ThemeId}' theme's boss pool — the final quest's theme must "
                    + $"be aligned to its boss ({string.Join(", ", BossCatalog.ForTheme(newDungeon.ThemeId).Select(b => b.Id))}).");
            }
        }

        return (
            new ChroniclerAddQuestAction(new ChroniclerQuest(
                title,
                description,
                dungeon,
                newDungeon,
                flags,
                new ChroniclerReward(quest.Reward.Gold.Value, items),
                bossId)),
            null);
    }

    private static (ChroniclerAction? Action, string? Error) ConvertCreateDungeon(ChroniclerWireAction wire, int number)
    {
        string name = wire.Name?.Trim() ?? "";
        if (name.Length == 0)
        {
            return (null, $"action {number} (create_dungeon): name must be non-empty.");
        }

        string? themeId = wire.ThemeId?.Trim();
        if (themeId is null || !ThemeCatalog.V1.Any(t => t.Id == themeId))
        {
            return (null,
                $"action {number} (create_dungeon \"{name}\"): unknown theme id '{themeId}' "
                + $"— v1 themes: {string.Join(", ", ThemeCatalog.V1.Select(t => t.Id))}.");
        }

        int? floors = wire.Floors;
        if (floors is null || floors < 1 || floors > 4)
        {
            return (null,
                $"action {number} (create_dungeon \"{name}\"): floors must be 1-4 "
                + $"(got {(floors?.ToString() ?? "missing")}).");
        }

        return (new ChroniclerCreateDungeonAction(themeId, floors.Value, name), null);
    }

    /// <summary>
    /// Maps a wire purpose string to Core's <see cref="FlagPurpose"/> enum
    /// (chest/door/teleport/monster); null when unknown (the card's rule).
    /// </summary>
    private static FlagPurpose? ParsePurpose(string? raw) =>
        raw?.Trim().ToLowerInvariant() switch
        {
            "chest" => FlagPurpose.Chest,
            "door" => FlagPurpose.Door,
            "teleport" => FlagPurpose.Teleport,
            "monster" => FlagPurpose.Monster,
            _ => null,
        };

    /// <summary>
    /// Defensive extraction of the JSON array from reply text: strips think
    /// markers (map §4 — ThinkStripper upstream guarantees no leak; the
    /// parser strips defensively anyway), strips code-fence marker lines
    /// (``` / ```json), drops leading/trailing prose, then takes the span
    /// from the FIRST '[' to the LAST ']'. Null when no such span exists
    /// (the caller turns that into an error result).
    /// </summary>
    private static string? ExtractArrayJson(string replyText)
    {
        if (string.IsNullOrWhiteSpace(replyText))
        {
            return null;
        }

        string text = replyText
            .Replace("<think>", "", StringComparison.Ordinal)
            .Replace("</think>", "", StringComparison.Ordinal);

        var lines = new List<string>();
        foreach (string line in text.Split('\n'))
        {
            if (!line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                lines.Add(line);
            }
        }

        text = string.Join("\n", lines);

        int open = text.IndexOf('[');
        int close = text.LastIndexOf(']');
        if (open < 0 || close <= open)
        {
            return null;
        }

        return text[open..(close + 1)];
    }

    // ---- Wire records (the reply contract pinned by ChroniclerPrompt.cs —
    // field names match the prompt EXACTLY; unknown extra fields are
    // tolerated by System.Text.Json's default). Nullable members so a
    // missing JSON property deserializes to null (validation then reports
    // it), and int? so "floors": 0 is distinguishable from "floors" being
    // absent.

    private sealed record ChroniclerWireAction
    {
        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("flag")]
        public string? Flag { get; init; }

        [JsonPropertyName("value")]
        public JsonElement Value { get; init; }

        [JsonPropertyName("quest")]
        public ChroniclerWireQuest? Quest { get; init; }

        [JsonPropertyName("theme_id")]
        public string? ThemeId { get; init; }

        [JsonPropertyName("floors")]
        public int? Floors { get; init; }

        [JsonPropertyName("name")]
        public string? Name { get; init; }
    }

    private sealed record ChroniclerWireQuest
    {
        [JsonPropertyName("title")]
        public string? Title { get; init; }

        [JsonPropertyName("description")]
        public string? Description { get; init; }

        [JsonPropertyName("dungeon")]
        public string? Dungeon { get; init; }

        [JsonPropertyName("new_dungeon")]
        public ChroniclerWireNewDungeon? NewDungeon { get; init; }

        [JsonPropertyName("flags")]
        public IReadOnlyList<ChroniclerWireFlag>? Flags { get; init; }

        [JsonPropertyName("reward")]
        public ChroniclerWireReward? Reward { get; init; }

        [JsonPropertyName("boss_id")]
        public string? BossId { get; init; }
    }

    private sealed record ChroniclerWireNewDungeon
    {
        [JsonPropertyName("theme_id")]
        public string? ThemeId { get; init; }

        [JsonPropertyName("floors")]
        public int? Floors { get; init; }
    }

    private sealed record ChroniclerWireFlag
    {
        [JsonPropertyName("name")]
        public string? Name { get; init; }

        [JsonPropertyName("purpose")]
        public string? Purpose { get; init; }

        [JsonPropertyName("detail")]
        public string? Detail { get; init; }
    }

    private sealed record ChroniclerWireReward
    {
        [JsonPropertyName("gold")]
        public int? Gold { get; init; }

        [JsonPropertyName("items")]
        public IReadOnlyList<ChroniclerWireItem>? Items { get; init; }
    }

    private sealed record ChroniclerWireItem
    {
        [JsonPropertyName("item_id")]
        public string? ItemId { get; init; }

        [JsonPropertyName("qty")]
        public int Qty { get; init; }
    }
}