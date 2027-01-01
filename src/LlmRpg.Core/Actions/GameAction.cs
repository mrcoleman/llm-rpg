using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Actions;

[JsonConverter(typeof(SnakeCaseEnumConverter<ActionMood>))]
public enum ActionMood
{
    Neutral,

    Warm,

    Grim,

    Urgent,

    Amused,

    Fearful,
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(DisplayDialogAction), "display_dialog")]
[JsonDerivedType(typeof(SetFlagAction), "set_flag")]
[JsonDerivedType(typeof(GiveItemAction), "give_item")]
[JsonDerivedType(typeof(TakeItemAction), "take_item")]
[JsonDerivedType(typeof(CreateDungeonAction), "create_dungeon")]
[JsonDerivedType(typeof(AddQuestAction), "add_quest")]
[JsonDerivedType(typeof(CompleteQuestAction), "complete_quest")]
// The "type" key discriminates the records, so plain JsonSerializer with
// default options parses the array. A missing type throws
// NotSupportedException; an unknown value throws JsonException.
public abstract record GameAction;

public sealed record DisplayDialogAction(
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("mood")] ActionMood? Mood = null) : GameAction;

public sealed record SetFlagAction(
    [property: JsonPropertyName("flag")] string Flag,
    [property: JsonPropertyName("value")] FlagValue Value) : GameAction;

// Exactly one member is non-null. On the wire this is a bare true/false/
// string token, not an object.
[JsonConverter(typeof(FlagValueJsonConverter))]
public sealed record FlagValue(
    [property: JsonPropertyName("bool")] bool? Bool,
    [property: JsonPropertyName("str")] string? Str);

public sealed record GiveItemAction(
    [property: JsonPropertyName("item_id")] string ItemId,
    [property: JsonPropertyName("qty")] int Qty) : GameAction;

public sealed record TakeItemAction(
    [property: JsonPropertyName("item_id")] string ItemId,
    [property: JsonPropertyName("qty")] int Qty) : GameAction;

public sealed record CreateDungeonAction(
    [property: JsonPropertyName("theme_id")] string ThemeId,
    [property: JsonPropertyName("floors")] int Floors,
    [property: JsonPropertyName("name")] string? Name) : GameAction;

public sealed record AddQuestAction(
    [property: JsonPropertyName("quest")] QuestSpec Quest) : GameAction;

public sealed record CompleteQuestAction(
    [property: JsonPropertyName("quest_id")] string QuestId) : GameAction;

public sealed record QuestSpec(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("dungeon")] string Dungeon,
    [property: JsonPropertyName("new_dungeon")] NewDungeonSpec? NewDungeon,
    [property: JsonPropertyName("flags")] IReadOnlyList<QuestFlagSpec> Flags,
    [property: JsonPropertyName("reward")] QuestReward Reward,
    [property: JsonPropertyName("boss_id")] string? BossId);

public sealed record NewDungeonSpec(
    [property: JsonPropertyName("theme_id")] string ThemeId,
    [property: JsonPropertyName("floors")] int Floors);

public sealed record QuestFlagSpec(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("purpose")] FlagPurpose Purpose,
    [property: JsonPropertyName("detail")] string Detail);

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
