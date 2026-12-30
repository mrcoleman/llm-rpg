using System.Text.Json;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Save;

// The DungeonState JSON serializer (spec §5.2 save layout + D1): the single
// write/read surface for campaigns/<campaign_id>/dungeons/<dungeon_id>.state.json —
// the runtime state file stored alongside (never inside) the immutable map
// file (§12.7). T1.2's SaveRepository.WriteDungeonState/ReadDungeonState
// reuse it as-is.

/// <summary>
/// Serializes and deserializes <see cref="DungeonState"/> records as the
/// D1 <c>.state.json</c> runtime file: indented, snake_case keys via the
/// record's <c>[JsonPropertyName]</c> attributes, property order = the
/// record's declaration order.
/// </summary>
/// <remarks>
/// <para>
/// Serializer options (shared by both directions): the DEFAULT
/// <see cref="JsonSerializerOptions"/> with only
/// <see cref="JsonSerializerOptions.WriteIndented"/> = <c>true</c> — the
/// record has no nullable members (nothing to omit) and the snake_case keys
/// come from the attributes, so no other option setup is needed.
/// </para>
/// <para>
/// Unknown properties are TOLERATED on read (System.Text.Json's default —
/// nothing strict is configured), so files written by a future format with
/// extra fields keep parsing.
/// </para>
/// </remarks>
public static class DungeonStateIo
{
    /// <summary>
    /// The shared options instance (both directions): indented output,
    /// otherwise defaults. Created once — the instance is never mutated
    /// after initialization, so the System.Text.Json metadata cache serves
    /// every caller.
    /// </summary>
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
    };

    /// <summary>
    /// Serializes <paramref name="state"/> to the <c>.state.json</c> file
    /// content (indented; snake_case keys). Deterministic: the same record
    /// always produces byte-identical output (property order = the record's
    /// declaration order).
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="state"/> is null.
    /// </exception>
    public static string ToJson(DungeonState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Serialize(state, Options);
    }

    /// <summary>
    /// Deserializes <c>.state.json</c> content into a <see cref="DungeonState"/>.
    /// Unknown properties are tolerated (System.Text.Json's default).
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="json"/> is null.
    /// </exception>
    /// <exception cref="JsonException">
    /// Thrown when the document is malformed, a value does not match the
    /// model's type, or the document is the JSON <c>null</c> literal.
    /// </exception>
    public static DungeonState FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        DungeonState? state = JsonSerializer.Deserialize<DungeonState>(json, Options);
        return state ?? throw new JsonException("The JSON document is null — expected a dungeon state object.");
    }
}
