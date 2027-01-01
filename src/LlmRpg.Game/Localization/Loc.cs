using System.Globalization;
using System.Resources;
using LlmRpg.Core.Story;

namespace LlmRpg.Game.Localization;

/// <summary>
/// Single access point for player-facing UI strings, stored in
/// Localization/Strings.resx plus one satellite .resx per language.
/// Missing keys return the key itself, so a missing translation is
/// visible rather than crashing.
/// </summary>
internal static class Loc
{
    internal static readonly ResourceManager Resources =
        new("LlmRpg.Game.Localization.Strings", typeof(Loc).Assembly);

    /// <summary>Returns the localized string for <paramref name="key"/> (or the key when missing).</summary>
    internal static string Get(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Resources.GetString(key, CultureInfo.CurrentUICulture) ?? key;
    }

    /// <summary>Returns the localized format string for <paramref name="key"/> with <paramref name="args"/> applied ({0}, {1}, …).</summary>
    internal static string Format(string key, params object?[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return string.Format(CultureInfo.CurrentUICulture, Get(key), args);
    }

    /// <summary>The localized display name for a campaign language id.</summary>
    internal static string LanguageName(string? languageId) =>
        Get($"Language_{CampaignLanguages.Normalize(languageId)}");

    /// <summary>Maps a campaign language id to the culture name used for satellite resources.</summary>
    internal static string CultureName(string? languageId) => CampaignLanguages.Normalize(languageId) switch
    {
        CampaignLanguages.Japanese => "ja",
        CampaignLanguages.ChineseSimplified => "zh-Hans",
        CampaignLanguages.Spanish => "es",
        CampaignLanguages.French => "fr",
        CampaignLanguages.German => "de",
        _ => "en",
    };
}
