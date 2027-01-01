using System.Text.Json;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Save;

/// <summary>
/// Serializes <see cref="DungeonState"/> records as indented, snake_case
/// <c>.state.json</c> content, in declaration property order. Unknown
/// properties are tolerated on read.
/// </summary>
public static class DungeonStateIo
{
    // Shared, never mutated after initialization, so the System.Text.Json
    // metadata cache serves every caller.
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
    };

    /// <summary>Serializes <paramref name="state"/> deterministically (declaration property order).</summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="state"/> is null.</exception>
    public static string ToJson(DungeonState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return JsonSerializer.Serialize(state, Options);
    }

    /// <summary>
    /// Deserializes <c>.state.json</c> content. Unknown properties are
    /// tolerated; a JSON <c>null</c> literal throws <see cref="JsonException"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="json"/> is null.</exception>
    /// <exception cref="JsonException">Thrown when the document is malformed, mistyped, or JSON <c>null</c>.</exception>
    public static DungeonState FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        DungeonState? state = JsonSerializer.Deserialize<DungeonState>(json, Options);
        return state ?? throw new JsonException("The JSON document is null — expected a dungeon state object.");
    }
}
