using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlmRpg.Core.Models;

// Dungeon files (dungeons/dg_<id>.json). The theme id serializes as
// "theme", not "theme_id"; Tiles is one newline-joined string, not an
// array. FeatureKind/FlagPurpose mirror plain-string fields for typed
// domain code and serialize snake_case via SnakeCaseEnumConverter —
// JsonStringEnumConverter emits PascalCase and ignores [EnumMember].

/// <summary>
/// Root record of <c>dungeons/dg_&lt;id&gt;.json</c>. <see cref="Status"/>
/// is a plain string. The theme id serializes as "theme".
/// </summary>
public record DungeonFile(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("theme")] string ThemeId,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("seed")] long Seed,
    [property: JsonPropertyName("encounter_rate")] int EncounterRate,
    [property: JsonPropertyName("created_day")] int CreatedDay,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("floors")] IReadOnlyList<FloorFile> Floors,
    [property: JsonPropertyName("flags")] IReadOnlyList<FlagPlacement> Flags);

/// <summary>
/// One floor of a <see cref="DungeonFile"/>. <see cref="Tiles"/> is the
/// whole map as one "\n"-joined string: exactly <see cref="Height"/> rows,
/// each exactly <see cref="Width"/> characters.
/// </summary>
public record FloorFile(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("tiles")] string Tiles,
    [property: JsonPropertyName("features")] IReadOnlyList<FeatureEntry> Features,
    [property: JsonPropertyName("tileset_cells")] string? TilesetCells = null);

/// <summary>
/// A feature placed on a floor. Kind is "monster_party", "chest" or
/// "decor"; doors and teleports are tile codes, never features. Level and
/// PartyId apply only to monster_party; ItemId only to chest.
/// </summary>
public record FeatureEntry(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("level")] int? Level,
    [property: JsonPropertyName("party_id")] string? PartyId,
    [property: JsonPropertyName("item_id")] string? ItemId);

/// <summary>
/// A named map spot that campaign state flips. Purpose is "chest",
/// "door", "teleport" or "monster" (see <see cref="FlagPurpose"/>);
/// PartyId is null when the purpose needs no party.
/// </summary>
public record FlagPlacement(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("purpose")] string Purpose,
    [property: JsonPropertyName("floor")] int Floor,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("party_id")] string? PartyId);

/// <summary>Why a flag placement exists; serializes snake_case.</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<FlagPurpose>))]
public enum FlagPurpose
{
    Chest,

    Door,

    Teleport,

    Monster,

    /// <summary>Point of interest: stepping on the tile triggers scripted dialogue (and optional battle).</summary>
    Poi,
}

/// <summary>The kind of a floor feature; serializes snake_case.</summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<FeatureKind>))]
public enum FeatureKind
{
    MonsterParty,

    Chest,

    Decor,
}

/// <summary>
/// Maps enum members between PascalCase C# names and snake_case JSON
/// strings. Applied on the enum itself, so default
/// <see cref="JsonSerializerOptions"/> handle it everywhere.
/// </summary>
internal sealed class SnakeCaseEnumConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"Expected a string for {typeof(TEnum).Name}, got {reader.TokenType}.");
        }

        string raw = reader.GetString()!;
        string pascal = ToPascalCase(raw);
        return Enum.TryParse(pascal, ignoreCase: true, out TEnum value)
            ? value
            : throw new JsonException($"Unknown {typeof(TEnum).Name} value '{raw}'.");
    }

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
        => writer.WriteStringValue(ToSnakeCase(value.ToString()));

    /// <summary>"MonsterParty" → "monster_party".</summary>
    private static string ToSnakeCase(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]))
            {
                sb.Append('_');
            }

            sb.Append(char.ToLowerInvariant(name[i]));
        }

        return sb.ToString();
    }

    /// <summary>"monster_party" → "MonsterParty" (accepts casing variants).</summary>
    private static string ToPascalCase(string snake) =>
        string.Concat(snake.Split('_').Select(segment =>
            segment.Length == 0 ? segment : char.ToUpperInvariant(segment[0]) + segment[1..]));
}
