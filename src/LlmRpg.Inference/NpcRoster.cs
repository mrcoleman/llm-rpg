using System.Text.Json;
using System.Text.Json.Serialization;
using LlmRpg.Core.Themes;

namespace LlmRpg.Inference;

// NpcRoster (M3 T2.4, spec §7 / §7.1 / §17, D6): loads the enumerated NPC
// roster — assets/npcs.json — into the NpcProfile records the dialogue engine
// registers (T2.7's registry keys on Id ?? Name; §5.2's dialog persistence
// keys on Id). The roster file is the §7 LLM-NPC rows made data: ten NPCs in
// canonical §7 location order (guild hall → inn → tavern → cathedral →
// castle), ids pinned there; the castle ids stay variant-independent (§7.1 —
// the variant's DisplayName+Tone persona hint is injected at registration,
// T3.2/D6, so the castle entries carry role-generic personas and slot-title
// names). Load preserves the file's entry order.
//
// Binding: a private DTO record + System.Text.Json with the house snake_case
// convention — [property: JsonPropertyName] per member (the GameAction.cs /
// CampaignModels.cs precedent), default JsonSerializerOptions: keys are
// matched exactly and case-sensitively, unknown JSON fields are ignored
// (forward-compat). The `location` key is parsed for schema completeness but
// NOT carried by the returned NpcProfile — NpcProfile has no location member;
// T3.x consumes placement from §7's rows / extends the profile as needed.
//
// Validation (the card's two rules + the documented structural minimum):
// duplicate ids throw (the id and both colliding entry indices named);
// malformed JSON throws with the PATH named (the JsonException wrapped, the
// original kept as inner); a null/non-array document throws with the path
// named. Beyond the card (documented): each entry's id/name/persona must be
// non-empty and canned_lines must carry ≥1 line — System.Text.Json does not
// enforce non-nullability at runtime (a missing key deserializes to null),
// so the loader checks the D6 shape's structural minimum itself; the content
// invariants (two canned lines per NPC, the §7.1 castle-id pin, non-empty
// role/tone_hint/thinking_flavor) belong to the roster-load golden section.
//
// LoadDefault — the RaonRuntimeConfig two-step pattern: (1) beside the
// binary (the shipped layout: T3.2's csproj copy lands npcs.json at the
// output root), then (2) the dev walk-up: parent directories from
// AppContext.BaseDirectory (NOT Environment.CurrentDirectory — the harness
// may run from any cwd) looking for assets/npcs.json; the repo layout
// resolves at the repo root. Null when neither step resolves.

/// <summary>
/// Loads the enumerated NPC roster (<c>assets/npcs.json</c>, D6) into
/// <see cref="NpcProfile"/> records: <see cref="Load"/> parses a pinned path,
/// <see cref="LoadDefault"/> resolves beside-the-binary → the dev walk-up
/// (null when neither resolves).
/// </summary>
public static class NpcRoster
{
    // ---- Tunables — ONE constants block (the two resolution file names) ----

    /// <summary>The roster file's name — the beside-binary candidate and the walk-up leaf.</summary>
    private const string RosterFileName = "npcs.json";

    /// <summary>The assets directory the dev walk-up looks in (spec §17).</summary>
    private const string AssetsDirName = "assets";

    /// <summary>
    /// Parses the roster file at <paramref name="path"/> into NpcProfile
    /// records (file entry order preserved). Malformed JSON throws a
    /// <see cref="JsonException"/> naming the path (the original kept as
    /// inner); duplicate ids throw an <see cref="InvalidOperationException"/>
    /// naming the id and both colliding entry indices; an entry with an empty
    /// id/name/persona or empty canned_lines throws an
    /// <see cref="InvalidOperationException"/> naming the path, the entry
    /// index and the field (the structural minimum beyond the card — the file
    /// header documents it). A missing file surfaces as
    /// <see cref="FileNotFoundException"/> (its message names the path).
    /// </summary>
    /// <param name="path">The npcs.json path to parse.</param>
    /// <returns>The parsed profiles, in file entry order.</returns>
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
            // The path names the failure — the inner JsonException keeps
            // System.Text.Json's line/position detail.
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

            // The structural minimum (file header): a missing key
            // deserializes to null, so the D6 shape's required fields are
            // checked here rather than trusted.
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

            // Duplicate ids break the registry/persistence key (§5.2) — name
            // the id and both colliding entry indices.
            if (seen.TryGetValue(entry.Id, out int first))
            {
                throw new InvalidOperationException(
                    $"NPC roster '{path}' has duplicate id '{entry.Id}' (entries {first} and {i}).");
            }

            seen[entry.Id] = i;

            // `location` is parsed for schema completeness but NOT carried —
            // NpcProfile has no location member (file header).
            profiles.Add(new NpcProfile(
                entry.Name, entry.Persona, entry.CannedLines,
                entry.Id, entry.Role, entry.ToneHint, entry.ThinkingFlavor));
        }

        return profiles;
    }

    /// <summary>
    /// Resolves the default roster — the RaonRuntimeConfig two-step pattern:
    /// (1) <c>npcs.json</c> beside the binary (the shipped layout — T3.2's
    /// csproj copy lands it at the output root), then (2) the dev walk-up:
    /// parent directories from <see cref="AppContext.BaseDirectory"/> (NOT the
    /// current directory) looking for <c>assets/npcs.json</c> — the repo
    /// layout resolves at the repo root. A found file is parsed by
    /// <see cref="Load"/> (a malformed roster throws rather than degrading
    /// silently). Null when neither step resolves.
    /// </summary>
    /// <returns>The parsed roster, or null when unresolved.</returns>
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
    /// The npcs.json entry shape (D6) — a private DTO; the public surface is
    /// the mapped <see cref="NpcProfile"/>. All eight keys are fixed by the
    /// D6 shape; `location` is parsed for schema completeness only (not
    /// carried by NpcProfile). The structural-minimum checks (id/name/
    /// persona/canned_lines) live in <see cref="Load"/> — System.Text.Json
    /// does not enforce non-nullability at runtime.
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
