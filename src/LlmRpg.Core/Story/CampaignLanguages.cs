namespace LlmRpg.Core.Story;

/// <summary>
/// One selectable campaign-content language. <see cref="Id"/> is the stable
/// snake_case persistence/prompt id, <see cref="DisplayName"/> the UI label,
/// and <see cref="PromptName"/> how it is named in generator instructions.
/// </summary>
public sealed record CampaignLanguage(string Id, string DisplayName, string PromptName);

/// <summary>
/// Languages offered at campaign creation. The selection is persisted and
/// appended to every generation prompt: prose is written in that language
/// while JSON keys and ids stay in English for parsing and catalog lookups.
/// </summary>
public static class CampaignLanguages
{
    public const string English = "english";
    public const string Japanese = "japanese";
    public const string ChineseSimplified = "chinese_simplified";
    public const string Spanish = "spanish";
    public const string French = "french";
    public const string German = "german";

    /// <summary>Ordered language picker list (English first).</summary>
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

    /// <summary>Normalizes a language id; null, blank or unknown values fall back to English.</summary>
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

    /// <summary>Resolves an id to its catalog entry (unknown → English).</summary>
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

    /// <summary>Prompt instruction appended to generation contexts: player-facing text in the chosen language, schema keys/ids in English.</summary>
    public static string PromptInstruction(string? id)
    {
        CampaignLanguage language = ById(id);
        return $"LANGUAGE: Write all player-facing narrative prose, titles, descriptions, personalities, dialogue, objectives, points of interest and the epilogue in {language.PromptName}. "
            + "Keep JSON field names and all ids/keys/enum values (npc ids, flag names, theme ids, item ids, boss ids, state ids, event names) in English exactly as specified in the schema; do not translate ids or enum values.";
    }
}
