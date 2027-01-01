using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Themes;

namespace LlmRpg.Inference;

// NPC roster source: the active theme pack's NPC definitions (LoadDefault)
// or the legacy npcs.json shape (Load). Load preserves entry order and
// validates the structural minimum itself — System.Text.Json does not
// enforce non-nullability, so a missing key deserializes to null.

/// <summary>Loads NPC rosters into <see cref="NpcProfile"/> records.</summary>
public static class NpcRoster
{
    private const string RosterFileName = "npcs.json";

    private const string AssetsDirName = "assets";

    /// <summary>
    /// Parses the npcs.json roster at <paramref name="path"/> (entry order
    /// preserved). Malformed JSON and duplicate ids throw naming the path
    /// (and, for duplicates, the id and both entry indices); empty
    /// id/name/persona or canned_lines throws naming path, index and field.
    /// </summary>
    public static IReadOnlyList<NpcProfile> Load(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        string json = File.ReadAllText(path);

        List<NpcRosterEntry>? entries;
        try
        {
            entries = JsonSerializer.Deserialize<List<NpcRosterEntry>>(json);
        }
        catch (JsonException ex)
        {
            // Name the path; the inner exception keeps line/position detail.
            throw new JsonException($"Malformed NPC roster at '{path}'.", ex);
        }

        if (entries is null)
        {
            throw new JsonException($"NPC roster '{path}' must be a JSON array; the document is null.");
        }

        var profiles = new List<NpcProfile>(entries.Count);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < entries.Count; i++)
        {
            NpcRosterEntry entry = entries[i];

            // Missing keys deserialize to null, so check required fields here.
            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                throw new InvalidOperationException($"NPC roster entry {i} in '{path}' has an empty 'id'.");
            }

            if (string.IsNullOrWhiteSpace(entry.Name))
            {
                throw new InvalidOperationException($"NPC roster entry {i} in '{path}' has an empty 'name'.");
            }

            if (string.IsNullOrWhiteSpace(entry.Persona))
            {
                throw new InvalidOperationException($"NPC roster entry {i} in '{path}' has an empty 'persona'.");
            }

            if (entry.CannedLines is null || entry.CannedLines.Count == 0)
            {
                throw new InvalidOperationException(
                    $"NPC roster entry {i} ('{entry.Id}') in '{path}' has empty 'canned_lines'.");
            }

            // Duplicate ids break the registry/persistence key.
            if (seen.TryGetValue(entry.Id, out int first))
            {
                throw new InvalidOperationException(
                    $"NPC roster '{path}' has duplicate id '{entry.Id}' (entries {first} and {i}).");
            }

            seen[entry.Id] = i;

            // `location` is parsed but not carried — NpcProfile has no such member.
            profiles.Add(new NpcProfile(
                entry.Name, entry.Persona, entry.CannedLines,
                entry.Id, entry.Role, entry.ToneHint, entry.ThinkingFlavor));
        }

        return profiles;
    }

    /// <summary>
    /// Resolves the active theme pack's NPC definitions via <see cref="FromPack"/>.
    /// Null when they fail to resolve, so a bad pack degrades dialog instead
    /// of breaking town.
    /// </summary>
    public static IReadOnlyList<NpcProfile>? LoadDefault()
    {
        try
        {
            return FromPack(ThemePackRegistry.Current);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Maps a theme pack's NPC definitions to the engine's profiles.</summary>
    public static IReadOnlyList<NpcProfile> FromPack(ThemePack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return pack.Npcs.Select(n => new NpcProfile(
            n.Name, n.Persona, n.CannedLines, n.Id, n.Role, n.ToneHint, n.ThinkingFlavor)).ToArray();
    }

    /// <summary>
    /// npcs.json entry shape. `location` is parsed only (not carried by
    /// <see cref="NpcProfile"/>); required-field checks live in <see cref="Load"/>.
    /// </summary>
    private sealed record NpcRosterEntry(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("location")] string Location,
        [property: JsonPropertyName("tone_hint")] string ToneHint,
        [property: JsonPropertyName("persona")] string Persona,
        [property: JsonPropertyName("canned_lines")] IReadOnlyList<string> CannedLines,
        [property: JsonPropertyName("thinking_flavor")] string ThinkingFlavor);
}
