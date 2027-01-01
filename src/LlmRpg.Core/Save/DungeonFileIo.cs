using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Save;

/// <summary>
/// Serializes <see cref="DungeonFile"/> records as indented, snake_case
/// map-file JSON with null members omitted. Unknown properties are tolerated
/// on read. <see cref="FlagPlacement.Floor"/> is 0-based, matching
/// <see cref="FloorFile.Index"/>. Property order is declaration order;
/// <see cref="FeatureEntry"/> therefore emits <c>kind, x, y, level, party_id,
/// item_id</c> (parse-invariant, byte-stable across round-trips).
/// </summary>
public static class DungeonFileIo
{
    // Shared, never mutated after initialization, so the System.Text.Json
    // metadata cache serves every caller.
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Serializes <paramref name="dungeon"/> deterministically (declaration property order).</summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dungeon"/> is null.</exception>
    public static string ToJson(DungeonFile dungeon)
    {
        ArgumentNullException.ThrowIfNull(dungeon);
        return JsonSerializer.Serialize(dungeon, Options);
    }

    /// <summary>
    /// Deserializes map-file JSON. Unknown properties are tolerated; a JSON
    /// <c>null</c> literal throws <see cref="JsonException"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="json"/> is null.</exception>
    /// <exception cref="JsonException">Thrown when the document is malformed, mistyped, or JSON <c>null</c>.</exception>
    public static DungeonFile FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        DungeonFile? dungeon = JsonSerializer.Deserialize<DungeonFile>(json, Options);
        return dungeon ?? throw new JsonException("The JSON document is null — expected a dungeon object.");
    }
}
