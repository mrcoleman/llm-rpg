using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

// StoryNarrative (M8 story/dialogue depth, theme-pack data-driven): the shared
// narrative frame for campaign creation and dialogue conditioning. The text
// templates and pools live in the active theme pack's story block.

/// <summary>Where a story quest sits in the campaign's book.</summary>
public enum ChapterRole
{
    Opening,
    Middle,
    Final,
}

/// <summary>Theme-pack-driven narrative helpers shared by stub + Chronicler paths.</summary>
public static class StoryNarrative
{
    /// <summary>The campaign's one-sentence frame (active pack).</summary>
    public static string CampaignTheme => ThemePackRegistry.Current.Story.CampaignTheme;

    /// <summary>Maps a 0-based story-quest index and arc length to its chapter role.</summary>
    public static ChapterRole RoleFor(int index, int count)
    {
        if (index <= 0)
        {
            return ChapterRole.Opening;
        }
        return index >= count - 1 ? ChapterRole.Final : ChapterRole.Middle;
    }

    /// <summary>The theme's chapter-role phrase (active pack).</summary>
    public static string ThemeRole(string themeId)
    {
        ThemePack pack = ThemePackRegistry.Current;
        if (pack.ThemesById.TryGetValue(themeId, out ThemeDef? theme) && !string.IsNullOrWhiteSpace(theme.StoryRole))
        {
            return theme.StoryRole;
        }
        return "a dungeon whose dangers fit this chapter of the campaign";
    }

    /// <summary>The reading-order guidance for one chapter (active pack templates).</summary>
    public static string ChapterGuidance(int index, int count)
    {
        ChapterGuidanceDef g = ThemePackRegistry.Current.Story.ChapterGuidance;
        string template = RoleFor(index, count) switch
        {
            ChapterRole.Opening => g.Opening,
            ChapterRole.Middle => g.Middle,
            _ => g.Final,
        };
        return template
            .Replace("{chapter}", (index + 1).ToString(), StringComparison.Ordinal)
            .Replace("{count}", count.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Picks a middle chapter's dungeon theme from the pack's ordered theme
    /// list: preferred rotation early (skip the first) vs late (last first),
    /// never repeating the previous theme, consuming exactly one
    /// <see cref="SeededRng.NextInt"/> draw (same draw budget as before).
    /// </summary>
    public static string SelectMiddleThemeId(SeededRng rng, int index, int count, string? previousThemeId)
    {
        ArgumentNullException.ThrowIfNull(rng);
        IReadOnlyList<string> ids = ThemePackRegistry.Current.DungeonThemes.Select(t => t.Id).ToArray();
        if (ids.Count == 0)
        {
            throw new InvalidOperationException("The active theme pack declares no dungeon themes.");
        }

        IReadOnlyList<string> preferred;
        if (ids.Count == 1)
        {
            preferred = ids;
        }
        else if (index * 2 < count)
        {
            preferred = [.. ids.Skip(1), ids[0]];
        }
        else
        {
            preferred = [ids[^1], .. ids.Take(ids.Count - 1)];
        }

        string[] candidates = preferred.Where(id => id != previousThemeId).ToArray();
        if (candidates.Length == 0)
        {
            candidates = [.. ids];
        }

        int draw = rng.NextInt(0, Math.Max(1, ids.Count));
        return candidates[draw % candidates.Length];
    }
}
