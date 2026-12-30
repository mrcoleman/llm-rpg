namespace LlmRpg.Core.Story;

/// <summary>
/// One selectable language for generated campaign content. <see cref="Id"/>
/// is the stable persistence/prompt id (snake_case), <see cref="DisplayName"/>
/// is the exact UI label, and <see cref="PromptName"/> is how the language is
/// named in the generator instruction.
/// </summary>
/// <param name="Id">Stable snake_case identifier stored in campaign.json.</param>
/// <param name="DisplayName">Player-facing label shown in the creation flow.</param>
/// <param name="PromptName">Language name written into the generation prompt.</param>
public sealed record CampaignLanguage(string Id, string DisplayName, string PromptName);

/// <summary>
/// The language choices offered when creating a new campaign/dungeon:
/// English, Japanese, Chinese Simplified, Spanish, French and German. The
/// selected language is persisted on <see cref="Models.CampaignMeta"/> and
/// appended to every campaign-generation prompt so prose, titles, dialogue
/// and the epilogue are written in that language while JSON keys and ids
/// stay in English for parsing and catalog lookups.
/// </summary>
public static class CampaignLanguages
{
    public const string English = "english";
    public const string Japanese = "japanese";
    public const string ChineseSimplified = "chinese_simplified";
    public const string Spanish = "spanish";
    public const string French = "french";
    public const string German = "german";

    /// <summary>The ordered language picker list (English is the default).</summary>
    public static IReadOnlyList<CampaignLanguage> All { get; } =
    [
        new(English, "English", "English"),
        new(Japanese, "Japanese", "Japanese"),
        new(ChineseSimplified, "Chinese Simplified", "Simplified Chinese"),
        new(Spanish, "Spanish", "Spanish"),
        new(French, "French", "French"),
        new(German, "German", "German"),
    ];

    public static CampaignLanguage Default => All[0];

    /// <summary>
    /// Normalizes a persisted or user-supplied language id; null, blank or
    /// unknown values fall back to English so old saves remain readable.
    /// </summary>
    public static string Normalize(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return Default.Id;
        }

        string normalized = id.Trim().ToLowerInvariant()
            .Replace('-', '_')
            .Replace(' ', '_');
        foreach (CampaignLanguage language in All)
        {
            if (string.Equals(language.Id, normalized, StringComparison.Ordinal))
            {
                return language.Id;
            }
        }

        return Default.Id;
    }

    /// <summary>Resolves <paramref name="id"/> to its catalog entry (unknown → English).</summary>
    public static CampaignLanguage ById(string? id)
    {
        string normalized = Normalize(id);
        foreach (CampaignLanguage language in All)
        {
            if (string.Equals(language.Id, normalized, StringComparison.Ordinal))
            {
                return language;
            }
        }

        return Default;
    }

    /// <summary>
    /// The prompt instruction appended to every generation context: write
    /// all player-facing text in the chosen language, keep schema keys/ids in
    /// English.
    /// </summary>
    public static string PromptInstruction(string? id)
    {
        CampaignLanguage language = ById(id);
        return $"LANGUAGE: Write all player-facing narrative prose, titles, descriptions, personalities, dialogue, objectives, points of interest and the epilogue in {language.PromptName}. "
            + "Keep JSON field names and all ids/keys/enum values (npc ids, flag names, theme ids, item ids, boss ids, state ids, event names) in English exactly as specified in the schema; do not translate ids or enum values.";
    }
}
