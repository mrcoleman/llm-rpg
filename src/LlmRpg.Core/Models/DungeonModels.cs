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
    [property: JsonPropertyName("flags")] IReadOnlyList<FlagPlacement> Flags,
    // NB: EncounterPool defaults to null (an empty pool), not [] — a
    // collection expression is not a legal primary-constructor default;
    // null and [] are both "no pool" (legacy / hand-built files).
    [property: JsonPropertyName("encounter_pool")] IReadOnlyList<PartyRoster>? EncounterPool = null,
    [property: JsonPropertyName("format_version")] int FormatVersion = 1);

/// <summary>
/// A pre-composed monster party persisted at creation time (dead-end
/// features, quest Q tiles and POI placements). <see cref="InstanceId"/>
/// is deterministic, never RNG: <c>f{floor}_{x}_{y}</c> for tile parties,
/// <c>flag:{name}</c> for POI placements. <see cref="TemplateId"/> is a
/// band-party id for normal parties or <c>boss_{bossId}</c> for boss
/// rosters (boss at slot 0, then minions). <see cref="Level"/> is the dungeon level at
/// creation; battle composition takes its level from the dungeon file.
/// </summary>
public record PartyRoster(
    [property: JsonPropertyName("instance_id")] string InstanceId,
    [property: JsonPropertyName("template_id")] string TemplateId,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("members")] IReadOnlyList<RosterMember> Members)
{
    // Deep equality: the synthesized record equality would compare Members
    // by reference, breaking FeatureEntry equality across regenerations
    // and JSON round-trips (the pre-roster tests rely on it).
    public virtual bool Equals(PartyRoster? other) =>
        other is not null
        && InstanceId == other.InstanceId
        && TemplateId == other.TemplateId
        && Level == other.Level
        && Members.SequenceEqual(other.Members);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(InstanceId);
        hash.Add(TemplateId);
        hash.Add(Level);
        foreach (RosterMember member in Members)
        {
            hash.Add(member);
        }
        return hash.ToHashCode();
    }
}

/// <summary>One member of a <see cref="PartyRoster"/>: a species name, a
/// boss flag (exactly one, at slot 0, for boss rosters) and pre-rolled
/// affix ids (Phase 4: non-null at creation — an empty list means an
/// unmodified spawn; null only on pre-Phase-4 rosters, which battle
/// prep resolves as unmodified).</summary>
public record RosterMember(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("is_boss")] bool IsBoss,
    [property: JsonPropertyName("affix_ids")] IReadOnlyList<string>? AffixIds = null)
{
    // Deep equality on AffixIds (reference comparison in the synthesized
    // record equality would break roster equality after a round-trip).
    public virtual bool Equals(RosterMember? other) =>
        other is not null
        && Name == other.Name
        && IsBoss == other.IsBoss
        && (AffixIds is null ? other.AffixIds is null : other.AffixIds is not null && AffixIds.SequenceEqual(other.AffixIds));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Name);
        hash.Add(IsBoss);
        if (AffixIds is not null)
        {
            foreach (string affixId in AffixIds)
            {
                hash.Add(affixId);
            }
        }
        return hash.ToHashCode();
    }
}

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
    [property: JsonPropertyName("item_id")] string? ItemId,
    [property: JsonPropertyName("party_roster")] PartyRoster? Roster = null);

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
    [property: JsonPropertyName("party_id")] string? PartyId,
    [property: JsonPropertyName("party_roster")] PartyRoster? Roster = null);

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
