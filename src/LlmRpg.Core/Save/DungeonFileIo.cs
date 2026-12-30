using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Save;

// The DungeonFile JSON serializer (spec §12.4 map files, Appendix A.3):
// the single write/read surface for dungeons/dg_<id>.json. T3.1 — T3.2's
// SaveRepository.WriteDungeon/ReadDungeon reuse it as-is, and T3.3's
// QuestBinder writes through it after appending flag placements.

/// <summary>
/// Serializes and deserializes <see cref="DungeonFile"/> records as the
/// Appendix A.3 map-file JSON (spec §12.4): indented, snake_case keys via
/// the models' <c>[JsonPropertyName]</c> attributes (A.3's "theme" for
/// <see cref="DungeonFile.ThemeId"/> included), <c>tiles</c> as the ONE
/// newline-joined row string, and A.3's null-OMITTING style.
/// </summary>
/// <remarks>
/// <para>
/// Serializer options (shared by both directions):
/// <list type="bullet">
/// <item><see cref="JsonSerializerOptions.WriteIndented"/> = <c>true</c> —
/// the indented, human-readable shape of the A.3 example;</item>
/// <item><see cref="JsonSerializerOptions.DefaultIgnoreCondition"/> =
/// <see cref="JsonIgnoreCondition.WhenWritingNull"/> — null members are
/// omitted from the output entirely (A.3's example shows no
/// <c>"party_id": null</c>-style entries; the DEFAULT options would emit
/// them — T1.3's documented finding and the intended switch for
/// byte-shape fidelity). Nulls in the INPUT deserialize to null
/// properties just fine — the switch only affects writing.</item>
/// </list>
/// Unknown properties are TOLERATED on read (System.Text.Json's default —
/// nothing strict is configured), so files written by a future format with
/// extra fields keep parsing.
/// </para>
/// <para>
/// Key order: System.Text.Json emits record properties in DECLARATION
/// order. <see cref="DungeonFile"/>, <see cref="FloorFile"/> and
/// <see cref="FlagPlacement"/> match the A.3 example exactly.
/// <see cref="FeatureEntry"/> deviates cosmetically — declaration order
/// emits <c>kind, x, y, level, party_id, item_id</c>, whereas the A.3
/// example shows <c>party_id</c> before <c>level</c> on monster_party
/// entries (DungeonModels.cs is not editable in T3.1; the deviation is
/// parse-invariant and byte-stable across round-trips).
/// </para>
/// <para>
/// Indexing convention: <see cref="FlagPlacement.Floor"/> is the 0-BASED
/// floor index (matching <see cref="FloorFile.Index"/>) — the A.3 example
/// shows <c>"floor": 1</c> on a single-floor dungeon whose floor index is
/// 0, an inconsistency in the example; the POC convention is 0-based
/// (T3.3's QuestBinder follows it). The serializer is a faithful
/// pass-through: it never reinterprets floor numbers.
/// </para>
/// </remarks>
public static class DungeonFileIo
{
    /// <summary>
    /// The shared options instance (both directions): indented output,
    /// null members omitted, unknown properties tolerated on read. Created
    /// once — the instance is never mutated after initialization, so the
    /// System.Text.Json metadata cache serves every caller.
    /// </summary>
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Serializes <paramref name="dungeon"/> to the A.3 map-file JSON
    /// (indented; null members omitted). Deterministic: the same record
    /// always produces byte-identical output (property order = the
    /// records' declaration order).
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="dungeon"/> is null.
    /// </exception>
    public static string ToJson(DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        return JsonSerializer.Serialize(dungeon, Options);
    }

    /// <summary>
    /// Deserializes map-file JSON into a <see cref="DungeonFile"/>. Unknown
    /// properties are tolerated (System.Text.Json's default); null members
    /// in the input deserialize to null properties.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="json"/> is null.
    /// </exception>
    /// <exception cref="JsonException">
    /// Thrown when the document is malformed, a value does not match the
    /// model's type, or the document is the JSON <c>null</c> literal.
    /// </exception>
    public static DungeonFile FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        DungeonFile? dungeon = JsonSerializer.Deserialize<DungeonFile>(json, Options);
        return dungeon ?? throw new JsonException("The JSON document is null — expected a dungeon object.");
    }
}