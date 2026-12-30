using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlmRpg.Core.Models;

// Dungeon file records for spec §12.4 (map files), Appendix A.3 shape
// (dungeons/dg_<id>.json). JSON names are snake_case via [JsonPropertyName]
// attributes on the record parameters — note A.3 calls the theme id "theme"
// even though the C# member is ThemeId. Tiles are ONE newline-joined string
// of row strings (A.3), not a JSON array. FeatureEntry.Kind and
// FlagPlacement.Purpose are plain snake_case strings per A.3; the
// FeatureKind / FlagPurpose enums mirror those values for typed domain code
// and serialize snake_case via SnakeCaseEnumConverter (System.Text.Json's
// built-in JsonStringEnumConverter emits PascalCase member names and ignores
// [EnumMember], so the custom converter is the reusable mechanism).

/// <summary>
/// A persisted dungeon file — the root record of <c>dungeons/dg_&lt;id&gt;.json</c>
/// (spec §12.4, Appendix A.3). <see cref="Status"/> is a plain string for now
/// (POC 1 writes "accessible"). JSON note: the theme id serializes as
/// "theme" (A.3), not "theme_id".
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
/// One floor of a <see cref="DungeonFile"/> (spec Appendix A.3).
/// </summary>
/// <param name="Index">0-based floor index within the dungeon.</param>
/// <param name="Width">Grid width in tiles.</param>
/// <param name="Height">Grid height in tiles.</param>
/// <param name="Tiles">
/// The whole map as ONE string: the row strings joined with "\n" (A.3 shape —
/// not a JSON array). Each row is exactly <see cref="Width"/> characters and
/// there are exactly <see cref="Height"/> rows. Tile codes per §12.7
/// ('#' wall, '.' floor, 'E' entrance, …).
/// </param>
/// <param name="Features">Things placed on the floor that are not tiles.</param>
public record FloorFile(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("tiles")] string Tiles,
    [property: JsonPropertyName("features")] IReadOnlyList<FeatureEntry> Features,
    [property: JsonPropertyName("tileset_cells")] string? TilesetCells = null);

/// <summary>
/// A feature placed on a floor (spec Appendix A.3, "features").
/// </summary>
/// <param name="Kind">
/// Feature kind — one of "monster_party", "chest", "decor". Doors and
/// teleports are conveyed by tile codes alone (§12.7), never as features.
/// </param>
/// <param name="X">Tile x coordinate.</param>
/// <param name="Y">Tile y coordinate.</param>
/// <param name="Level">Monster level — set for "monster_party", null otherwise.</param>
/// <param name="PartyId">Party id — set for "monster_party", null otherwise.</param>
/// <param name="ItemId">Item id — set for "chest", null otherwise.</param>
public record FeatureEntry(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("level")] int? Level,
    [property: JsonPropertyName("party_id")] string? PartyId,
    [property: JsonPropertyName("item_id")] string? ItemId);

/// <summary>
/// A flag placement — a named map spot that campaign state flips
/// (spec §12.4, Appendix A.3, "flags").
/// </summary>
/// <param name="Name">Unique snake_case flag name, e.g. "slain_crypt_warden".</param>
/// <param name="Purpose">
/// Why the flag exists — one of "chest", "door", "teleport", "monster"
/// (mirrors <see cref="FlagPurpose"/>).
/// </param>
/// <param name="Floor">0-based index of the floor the flag sits on.</param>
/// <param name="X">Tile x coordinate.</param>
/// <param name="Y">Tile y coordinate.</param>
/// <param name="PartyId">
/// Party id associated with the flag (e.g. the warden party for a "monster"
/// flag); null when the purpose needs no party.
/// </param>
public record FlagPlacement(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("purpose")] string Purpose,
    [property: JsonPropertyName("floor")] int Floor,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("party_id")] string? PartyId);

/// <summary>
/// Why a flag placement exists. Serializes as snake_case strings
/// ("chest", "door", "teleport", "monster") via the converter attribute below.
/// </summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<FlagPurpose>))]
public enum FlagPurpose
{
    /// <summary>A treasure flag — the spot holds or spawns a chest.</summary>
    Chest,

    /// <summary>A door flag — the spot is (or unlocks) a door.</summary>
    Door,

    /// <summary>A teleport flag — the spot is a teleport destination.</summary>
    Teleport,

    /// <summary>A monster flag — the spot spawns a monster party.</summary>
    Monster,

    /// <summary>A point-of-interest flag — stepping on the tile triggers scripted dialogue (and optional battle).</summary>
    Poi,
}

/// <summary>
/// The kind of a floor feature. Serializes as snake_case strings
/// ("monster_party", "chest", "decor") via the converter attribute below.
/// </summary>
[JsonConverter(typeof(SnakeCaseEnumConverter<FeatureKind>))]
public enum FeatureKind
{
    /// <summary>A monster party ("monster_party").</summary>
    MonsterParty,

    /// <summary>A chest ("chest").</summary>
    Chest,

    /// <summary>A decoration ("decor").</summary>
    Decor,
}

/// <summary>
/// Maps enum members between their PascalCase C# names and snake_case JSON
/// strings ("MonsterParty" ↔ "monster_party"). Apply via
/// <c>[JsonConverter(typeof(SnakeCaseEnumConverter&lt;TEnum&gt;))]</c> on the
/// enum itself — then default <see cref="JsonSerializerOptions"/> handle it
/// everywhere (no options setup, and it survives any global converter list),
/// which System.Text.Json's built-in <see cref="JsonStringEnumConverter"/>
/// cannot do: it emits member names verbatim and ignores
/// <see cref="EnumMemberAttribute"/>.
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

    /// <summary>"MonsterParty" → "monster_party" (underscore before each upper-case letter).</summary>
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

    /// <summary>"monster_party" → "MonsterParty" (lenient: accepts casing variants).</summary>
    private static string ToPascalCase(string snake) =>
        string.Concat(snake.Split('_').Select(segment =>
            segment.Length == 0 ? segment : char.ToUpperInvariant(segment[0]) + segment[1..]));
}
