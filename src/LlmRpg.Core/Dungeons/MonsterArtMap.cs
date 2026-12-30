using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

// Monster battle-art key map facade (spec §15.8 species pools + shared-art
// overlap, §15.5 reuse): the active theme pack owns species -> art-key data
// and precomputed per-theme/all-key lists (order rules unchanged from the
// original static catalog).

/// <summary>Species → battle-art key lookup for the active theme pack.</summary>
public static class MonsterArtMap
{
    public static string ArtKeyForSpecies(string themeId, string speciesId)
    {
        ThemePack pack = ThemePackRegistry.Current;
        ThemeDef theme = pack.ThemeById(themeId); // unknown theme id → KeyNotFoundException

        if (pack.MonsterArtKeyBySpecies.TryGetValue(speciesId, out string? artKey)
            && SpeciesInTheme(theme, speciesId))
        {
            return artKey;
        }

        throw new ArgumentException(
            $"Unknown species '{speciesId}' for theme '{theme.Id}' — the species must appear in "
            + $"one of the theme's party pools and carry an art key.", nameof(speciesId));
    }

    public static IReadOnlyList<string> ArtKeysForTheme(string themeId)
    {
        ThemePack pack = ThemePackRegistry.Current;
        ThemeDef theme = pack.ThemeById(themeId);
        return pack.ArtKeysByTheme[theme.Id];
    }

    public static IReadOnlyList<string> AllArtKeys => ThemePackRegistry.Current.AllMonsterArtKeys;

    public static IReadOnlyList<string> ThemesOf(string artKey)
    {
        ThemePack pack = ThemePackRegistry.Current;
        if (!pack.AllMonsterArtKeys.Contains(artKey))
        {
            throw new ArgumentException(
                $"Unknown monster art key '{artKey}' — keys must be one of the pack's production list "
                + $"({string.Join(", ", pack.AllMonsterArtKeys)}).", nameof(artKey));
        }

        var themes = new List<string>();
        foreach (ThemeDef theme in pack.DungeonThemes)
        {
            if (pack.ArtKeysByTheme[theme.Id].Contains(artKey))
            {
                themes.Add(theme.Id);
            }
        }
        return themes;
    }

    private static bool SpeciesInTheme(ThemeDef theme, string speciesId)
    {
        foreach (ThemeBand band in theme.Bands)
        {
            foreach (PartyDef party in band.Parties)
            {
                if (party.Species.Contains(speciesId))
                {
                    return true;
                }
            }
        }
        return false;
    }
}
