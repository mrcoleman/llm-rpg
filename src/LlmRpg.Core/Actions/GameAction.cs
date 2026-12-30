using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Actions;

// The §13.2 action protocol as C# records (spec §14 calls this model
// ActionModel — shared by Inference and Game, zero external deps per §17):
// every LLM reply is a single JSON array of actions, executed in order by
// the ActionExecutor (worker thread; never the render thread, §13.7). The
// "type" key is the polymorphic discriminator — [JsonPolymorphic]/
// [JsonDerivedType] are the BCL mechanism, so PLAIN JsonSerializer with
// default options parses the array (no options setup anywhere). Every param
// carries the CampaignModels.cs snake_case [property: JsonPropertyName]
// convention; QuestSpec reuses the persisted QuestReward, and QuestFlagSpec
// reuses the FlagPurpose enum (its type-level converter serializes
// snake_case). FlagValue is the one wire shape that is NOT an object: the
// A.3 "value" is a bare true/false/string token, so FlagValueJsonConverter
// owns (de)serialization. Thinking never reaches this layer — ThinkStripper
// removes the reasoning block before the protocol layer parses (§13.1).

/// <summary>
/// The tone of a <see cref="DisplayDialogAction"/> line (§13.2 "mood" — an
/// optional enum): one of "neutral", "warm", "grim", "urgent", "amused",
/// "fearful". Serializes as lowercase strings via the
/// SnakeCaseEnumConverter attribute below (single-word members, so the
/// snake_case form IS the lowercase form) — the same mechanism the
/// persisted <see cref="FlagPurpose"/> enum uses, reused rather than
/// recreated.
/// </summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<ActionMood>))]
public enum ActionMood
{
    /// <summary>A neutral delivery ("neutral").</summary>
    Neutral,

    /// <summary>A warm delivery ("warm").</summary>
    Warm,

    /// <summary>A grim delivery ("grim").</summary>
    Grim,

    /// <summary>An urgent delivery ("urgent").</summary>
    Urgent,

    /// <summary>An amused delivery ("amused").</summary>
    Amused,

    /// <summary>A fearful delivery ("fearful").</summary>
    Fearful,
}

/// <summary>
/// The §13.2 action hierarchy — every LLM reply is a JSON array of these,
/// executed in order. The "type" key is the discriminator: each derived
/// record pins its snake_case value via [JsonDerivedType] (the BCL
/// polymorphism mechanism — plain JsonSerializer, default options).
/// Malformed documents throw: a MISSING "type" key raises
/// NotSupportedException, an UNKNOWN discriminator value raises
/// JsonException (.NET 10 behaviour, pinned by ActionValidatorTests) — the
/// T1.2 validator catches those per-action (§13.7 degrades gracefully: a
/// bad take_item doesn't cancel the display_dialog beside it).
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(DisplayDialogAction), "display_dialog")]
[JsonDerivedType(typeof(SetFlagAction), "set_flag")]
[JsonDerivedType(typeof(GiveItemAction), "give_item")]
[JsonDerivedType(typeof(TakeItemAction), "take_item")]
[JsonDerivedType(typeof(CreateDungeonAction), "create_dungeon")]
[JsonDerivedType(typeof(AddQuestAction), "add_quest")]
[JsonDerivedType(typeof(CompleteQuestAction), "complete_quest")]
public abstract record GameAction;

/// <summary>
/// A line of dialog (§13.2 "display_dialog" — the only action whose text
/// streams into the typewriter). M8 story/dialogue depth: <see cref="Text"/>
/// is required, non-empty, up to 160 words (the validator's ceiling; the
/// prompt asks for 3–6 sentences / under 120 words with the NPC's own point
/// of view), no markdown — semantic rules are the validator's job, §13.7);
/// <see cref="Mood"/> is the optional tone enum (null = the renderer's
/// default tone).
/// </summary>
public sealed record DisplayDialogAction(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("mood")] ActionMood? Mood = null) : GameAction;

/// <summary>
/// Flips a campaign flag (§13.2 "set_flag"). <see cref="Flag"/> is a
/// snake_case name — quest-bound flags must be declared flags, free flags
/// become lore flags (§13.7); the reserved "castle_variant" is Chronicler
/// mode only (§6.2) and carries a catalog variant id as a STRING value.
/// <see cref="Value"/> holds exactly one non-null member (bool for normal
/// flags, string for the chronicler variant).
/// </summary>
public sealed record SetFlagAction(
    [property: JsonPropertyName("flag")] string Flag,
    [property: JsonPropertyName("value")] FlagValue Value) : GameAction;

/// <summary>
/// The payload of a <see cref="SetFlagAction"/> — exactly one member is
/// non-null: <see cref="Bool"/> for a boolean flag, <see cref="Str"/> for
/// the Chronicler "castle_variant" catalog id (§6.2). The A.3 wire form is
/// a BARE token ("value": true / "value": "ramparts"), not an object, so
/// <see cref="FlagValueJsonConverter"/> owns (de)serialization; the
/// [property: JsonPropertyName] attributes below are the house convention
/// placeholders and are inert under the converter.
/// </summary>
[JsonConverter(typeof(FlagValueJsonConverter))]
public sealed record FlagValue(
    [property: JsonPropertyName("bool")] bool? Bool,
    [property: JsonPropertyName("str")] string? Str);

/// <summary>
/// Adds items to the party inventory (§13.2 "give_item"). <see
/// cref="ItemId"/> is a catalog item id or the pseudo-ids "gold"/"shards";
/// <see cref="Qty"/> must be ≥ 1 (validator §13.7).
/// </summary>
public sealed record GiveItemAction(
    [property: JsonPropertyName("item_id")] string ItemId,
    [property: JsonPropertyName("qty")] int Qty) : GameAction;

/// <summary>
/// Removes items from the party inventory (§13.2 "take_item") — validated
/// against the inventory (§13.7). Same id/qty rules as <see
/// cref="GiveItemAction"/>.
/// </summary>
public sealed record TakeItemAction(
    [property: JsonPropertyName("item_id")] string ItemId,
    [property: JsonPropertyName("qty")] int Qty) : GameAction;

/// <summary>
/// Carves a new dungeon (§13.2 "create_dungeon"): <see cref="ThemeId"/> ∈
/// theme catalog, <see cref="Floors"/> 1–4 (validator §13.7); the engine
/// assigns the id and level (§12.3). <see cref="Name"/> is the display
/// name — optional, since the field table requires theme_id and floors
/// only.
/// </summary>
public sealed record CreateDungeonAction(
    [property: JsonPropertyName("theme_id")] string ThemeId,
    [property: JsonPropertyName("floors")] int Floors,
    [property: JsonPropertyName("name")] string? Name) : GameAction;

/// <summary>
/// Adds a quest to the campaign (§13.2 "add_quest") — the whole quest spec
/// travels in the single "quest" key (the A.3 shape). Semantic validation
/// (description non-empty ≤2 sentences, dungeon = known id or "new" +
/// new_dungeon, 1–4 flags, reward scaled to the level band) is the
/// validator's job (§13.7).
/// </summary>
public sealed record AddQuestAction(
    [property: JsonPropertyName("quest")] QuestSpec Quest) : GameAction;

/// <summary>
/// Completes a quest (§13.2 "complete_quest"): the quest must be active
/// with all its flags set — otherwise the action is rejected (the dialog
/// beside it still executes; §13.2 per-action rule). <see cref="QuestId"/>
/// is the quest id.
/// </summary>
public sealed record CompleteQuestAction(
    [property: JsonPropertyName("quest_id")] string QuestId) : GameAction;

/// <summary>
/// The quest payload of an <see cref="AddQuestAction"/> (the A.3 "quest"
/// object) — distinct from the persisted <see cref="Quest"/> record, which
/// carries the id/status/visibility the LLM never supplies. <see
/// cref="Dungeon"/> is a known dungeon id or "new", in which case <see
/// cref="NewDungeon"/> carries the carve spec (present iff "new" — the
/// validator enforces the rule, §13.7); <see cref="Flags"/> are the 1–4
/// campaign flags; <see cref="Reward"/> reuses the persisted QuestReward
/// shape; <see cref="BossId"/> is null when no boss is involved (final-quest
/// marker, from the boss catalog).
/// </summary>
public sealed record QuestSpec(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("dungeon")] string Dungeon,
    [property: JsonPropertyName("new_dungeon")] NewDungeonSpec? NewDungeon,
    [property: JsonPropertyName("flags")] IReadOnlyList<QuestFlagSpec> Flags,
    [property: JsonPropertyName("reward")] QuestReward Reward,
    [property: JsonPropertyName("boss_id")] string? BossId);

/// <summary>
/// The carve spec inside a <see cref="QuestSpec"/> whose <see
/// cref="QuestSpec.Dungeon"/> is "new" (the A.3 "new_dungeon" block):
/// theme id ∈ catalog, floors 1–4 (validator §13.7).
/// </summary>
public sealed record NewDungeonSpec(
    [property: JsonPropertyName("theme_id")] string ThemeId,
    [property: JsonPropertyName("floors")] int Floors);

/// <summary>
/// One campaign flag an added quest flips (the A.3 "flags" rows). <see
/// cref="Purpose"/> reuses the persisted <see cref="FlagPurpose"/> enum
/// (chest|door|teleport|monster, snake_case via its type-level converter) —
/// the same role <see cref="FlagDecl.Purpose"/> plays in the save model.
/// </summary>
public sealed record QuestFlagSpec(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("purpose")] FlagPurpose Purpose,
    [property: JsonPropertyName("detail")] string Detail);

/// <summary>
/// (De)serializes a <see cref="FlagValue"/> as a BARE JSON token — the A.3
/// wire form ("value": true / "value": "ramparts"), not an object: a
/// true/false token maps to Bool (Str null), a string token maps to Str
/// (Bool null), anything else is a JsonException. Write mirrors: a non-null
/// Bool wins, else a non-null Str; zero or BOTH non-null violates the
/// record's "exactly one non-null" contract and is a JsonException.
/// Internal, activated only via the [JsonConverter] attribute on FlagValue
/// — the SnakeCaseEnumConverter precedent, no options setup.
/// </summary>
internal sealed class FlagValueJsonConverter : JsonConverter<FlagValue>
{
    public override FlagValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.True => new FlagValue(true, null),
            JsonTokenType.False => new FlagValue(false, null),
            JsonTokenType.String => new FlagValue(null, reader.GetString()),
            _ => throw new JsonException($"Expected a boolean or string for a flag value, got {reader.TokenType}."),
        };

    public override void Write(Utf8JsonWriter writer, FlagValue value, JsonSerializerOptions options)
    {
        if (value.Bool is not null && value.Str is not null)
        {
            throw new JsonException("A FlagValue requires exactly one non-null member (Bool or Str), got both.");
        }

        if (value.Bool is { } b)
        {
            writer.WriteBooleanValue(b);
        }
        else if (value.Str is { } s)
        {
            writer.WriteStringValue(s);
        }
        else
        {
            throw new JsonException("A FlagValue requires exactly one non-null member (Bool or Str), got neither.");
        }
    }
}
