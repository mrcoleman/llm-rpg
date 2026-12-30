using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Tests;

/// <summary>
/// M7 T1.1 suite — MonsterArtMap (spec §15.8 species pools + the
/// shared-species overlap table, §15.5 shared-art reuse): every real
/// ThemeCatalog species resolves to a snake_case production key, the
/// v1-applicable §15.8 overlap rows (+ the two pinned extensions) share
/// one key across themes, per-theme key lists are unique subsets of the
/// production list, AllArtKeys is the deduped union in catalog
/// first-occurrence order (the pinned 22-key sequence), ThemesOf
/// round-trips every (theme, species) pair and pins the shared/own key
/// theme lists, unknown ids throw naming them, and the lookups are
/// deterministic. Per D7 the assertions are invariants and the pinned
/// §15.8 contract — never magic outputs.
/// </summary>
public static class MonsterArtMapTests
{
    /// <summary>The manifest contract's snake_case stem rule (AssetManifestLoader).</summary>
    private static readonly Regex SnakeStemPattern = new("^[a-z0-9]+(?:_[a-z0-9]+)*$");

    public static void Run()
    {
        EveryCatalogSpeciesResolves();
        OverlapRowsShareOneKey();
        ThemeKeyListsAreUniqueSubsets();
        AllArtKeysIsTheDedupedUnion();
        ThemesOfRoundTripsAndPinsKeyLists();
        UnknownIdsThrowNamingThem();
        LookupsAreDeterministic();
    }

    /// <summary>
    /// (a) Every species id of every REAL ThemeCatalog v1 party resolves
    /// via ArtKeyForSpecies (iterating the catalog's actual
    /// parties/bands) into a snake_case key that is in the production
    /// list.
    /// </summary>
    private static void EveryCatalogSpeciesResolves()
    {
        int parties = 0;
        var speciesSeen = new HashSet<string>(StringComparer.Ordinal);

        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    parties++;
                    foreach (string species in party.Species)
                    {
                        // A throw here fails the suite run loudly — the
                        // map must cover the whole catalog universe.
                        string key = MonsterArtMap.ArtKeyForSpecies(theme.Id, species);
                        string where = $"{theme.Id}/{party.Id}: '{species}'";

                        Checks.True(MonsterArtMap.AllArtKeys.Contains(key),
                            $"{where} resolves to the production key '{key}'");
                        Checks.True(SnakeStemPattern.IsMatch(key),
                            $"{where}: key '{key}' is snake_case");
                        speciesSeen.Add(species);
                    }
                }
            }
        }

        Checks.Equal(111, parties, "walked every pack party (12 themes × 3 bands × 3 parties + crypt band-2 extra)");
        Checks.Equal(82, speciesSeen.Count,
            "the catalog's 82 species all resolve");
    }

    /// <summary>
    /// (b) The v1-applicable §15.8 overlap rows, pinned: shared species
    /// from different themes return EQUAL keys (§15.5 reuse) — plus the
    /// two pinned extensions (zombie, wraith) and the single-theme
    /// families (goblin, rat, wolf).
    /// </summary>
    private static void OverlapRowsShareOneKey()
    {
        (string Key, (string ThemeId, string SpeciesId)[] Members)[] overlapRows =
        [
            ("bat", [("crypt", "cave_bat"), ("ember", "fire_bat"), ("frost", "snow_bat")]),
            ("undead_skeleton", [("crypt", "skeleton_warrior"), ("crypt", "skeleton_archer"), ("frost", "ice_skeleton")]),
            ("spider", [("crypt", "cave_spider"), ("frost", "ice_spider")]),
            ("ooze", [("crypt", "crypt_ooze"), ("ember", "magma_ooze"), ("frost", "frozen_ooze")]),
            ("elemental", [("ember", "fire_elemental"), ("frost", "ice_elemental")]),

            // Pinned extensions (same creature beyond the table rows —
            // the §15.8 intro principle):
            ("zombie", [("crypt", "zombie"), ("ember", "ash_zombie")]),
            ("wraith", [("crypt", "wraith"), ("frost", "ice_wraith")]),
        ];

        foreach (var (key, members) in overlapRows)
        {
            foreach (var (themeId, speciesId) in members)
            {
                Checks.Equal(key, MonsterArtMap.ArtKeyForSpecies(themeId, speciesId),
                    $"§15.8 overlap '{key}': {themeId}/{speciesId} shares the key");
            }
        }

        // Single-theme families keep their own key.
        Checks.Equal("goblin", MonsterArtMap.ArtKeyForSpecies("crypt", "crypt_goblin"),
            "crypt_goblin → its own 'goblin' key");
        Checks.Equal("rat", MonsterArtMap.ArtKeyForSpecies("crypt", "giant_rat"),
            "giant_rat → its own 'rat' key");
        Checks.Equal("wolf", MonsterArtMap.ArtKeyForSpecies("frost", "winter_wolf"),
            "winter_wolf → its own 'wolf' key");
    }

    /// <summary>
    /// (c) Per-theme key lists: unique keys, every key in the production
    /// list, every theme species maps into the theme's own list, and the
    /// pinned consolidation counts (11 crypt + 10 ember + 10 frost →
    /// 22 unique overall — the map header's saving).
    /// </summary>
    private static void ThemeKeyListsAreUniqueSubsets()
    {
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            IReadOnlyList<string> keys = MonsterArtMap.ArtKeysForTheme(theme.Id);
            string where = theme.Id;

            Checks.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count(),
                $"{where}: no duplicate keys");
            Checks.True(keys.Count > 0, $"{where}: non-empty key list");

            foreach (string key in keys)
            {
                Checks.True(MonsterArtMap.AllArtKeys.Contains(key),
                    $"{where}: '{key}' is in the production list");
                Checks.True(SnakeStemPattern.IsMatch(key),
                    $"{where}: key '{key}' is snake_case");
            }

            // Every theme species maps into the theme's own list.
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    foreach (string species in party.Species)
                    {
                        Checks.True(keys.Contains(MonsterArtMap.ArtKeyForSpecies(theme.Id, species)),
                            $"{where}: '{species}' maps into the theme's key list");
                    }
                }
            }
        }

        // The pinned consolidation counts per theme (§15.8 overlap).
        Checks.Equal(12, MonsterArtMap.ArtKeysForTheme("crypt").Count, "crypt: 12 unique keys");
        Checks.Equal(11, MonsterArtMap.ArtKeysForTheme("ember").Count, "ember: 11 unique keys");
        Checks.Equal(11, MonsterArtMap.ArtKeysForTheme("frost").Count, "frost: 11 unique keys");
    }

    /// <summary>
    /// (d) AllArtKeys: the deduped union of the three themes' key lists
    /// in catalog order (sequence equality — the order rules), unique,
    /// snake_case, and the pinned 22-key production sequence (T1.4's
    /// manifest cross-check quotes it verbatim).
    /// </summary>
    private static void AllArtKeysIsTheDedupedUnion()
    {
        // The union, rebuilt through the public per-theme API: catalog
        // theme order × first-occurrence order within each theme,
        // deduped.
        var union = new List<string>();
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            foreach (string key in MonsterArtMap.ArtKeysForTheme(theme.Id))
            {
                if (!union.Contains(key))
                {
                    union.Add(key);
                }
            }
        }

        Checks.Equal(union.Count, MonsterArtMap.AllArtKeys.Count,
            "AllArtKeys: the union size");
        for (int i = 0; i < union.Count; i++)
        {
            Checks.Equal(union[i], MonsterArtMap.AllArtKeys[i],
                $"AllArtKeys[{i}]: catalog first-occurrence order");
        }

        // Unique + snake_case.
        Checks.Equal(MonsterArtMap.AllArtKeys.Count,
            MonsterArtMap.AllArtKeys.Distinct(StringComparer.Ordinal).Count(),
            "AllArtKeys: unique");
        foreach (string key in MonsterArtMap.AllArtKeys)
        {
            Checks.True(SnakeStemPattern.IsMatch(key),
                $"production key '{key}' is snake_case");
        }

        // The pinned v1 production sequence (22 keys — the §15.8
        // collapse of the 32 species, in catalog first-occurrence order).
        string[] pinned =
        [
            "rat", "bat", "undead_skeleton", "goblin", "spider", "zombie", "ooze", "ghoul", "wraith",
            "ghost", "mummy", "crypt_shade", "fire_imp", "lava_crab", "salamander", "magma_worm",
            "elemental", "low_demon", "phoenix", "ember_ash_hound", "wolf", "frost_troll", "yeti",
            "frost_giant_kin", "frost_rime_stalker", "barnacle_crawler", "drowned_marine", "kraken_spawn",
            "briar_sprite", "moss_stalker", "ancient_treant", "spark_wisp", "thunder_gargoyle",
            "tempest_elemental", "cave_skulker", "goblin_sapper", "ogre_brute", "silk_spinner", "brood_husk",
            "web_colossus", "grave_beetle", "barrow_revenant", "tomb_colossus", "cinder_hatchling",
            "magma_drake", "elder_wyrm", "grotto_crab", "smuggler_wraith", "abyssal_crawler", "gilt_cherub",
            "sanctum_gargoyle", "radiant_colossus",
        ];
        Checks.Equal(pinned.Length, MonsterArtMap.AllArtKeys.Count,
            "AllArtKeys: 52 production keys");
        for (int i = 0; i < pinned.Length; i++)
        {
            Checks.Equal(pinned[i], MonsterArtMap.AllArtKeys[i],
                $"AllArtKeys[{i}]: pinned production order");
        }
    }

    /// <summary>
    /// (e) ThemesOf: for every real (theme, species) pair the key's
    /// theme list carries the theme (catalog order, unique); the shared
    /// keys list exactly their contributing themes; own keys list
    /// exactly one theme.
    /// </summary>
    private static void ThemesOfRoundTripsAndPinsKeyLists()
    {
        List<string> catalogOrder = ThemeCatalog.V1.Select(t => t.Id).ToList();

        // Round-trip over every real catalog pair: the theme carries its
        // species' key, the list is unique and in catalog order.
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    foreach (string species in party.Species)
                    {
                        string key = MonsterArtMap.ArtKeyForSpecies(theme.Id, species);
                        IReadOnlyList<string> themes = MonsterArtMap.ThemesOf(key);
                        string where = $"ThemesOf('{key}') via {theme.Id}/{species}";

                        Checks.True(themes.Contains(theme.Id), $"{where}: carries '{theme.Id}'");
                        Checks.Equal(themes.Count, themes.Distinct(StringComparer.Ordinal).Count(),
                            $"{where}: unique");

                        int[] positions = themes.Select(t => catalogOrder.IndexOf(t)).ToArray();
                        bool ascending = true;
                        for (int i = 1; i < positions.Length; i++)
                        {
                            if (positions[i] <= positions[i - 1])
                            {
                                ascending = false;
                            }
                        }

                        Checks.True(ascending, $"{where}: themes in catalog order");
                    }
                }
            }
        }

        // The shared keys (§15.8 rows + extensions) list exactly their
        // contributing themes — the pinned v1 overlap.
        (string Key, string[] Themes)[] sharedKeyThemes =
        [
            ("rat", ["crypt", "sunken_keep", "verdant_ruins", "goblin_warrens", "spider_hollow", "tidebound_grotto"]),
            ("bat", ["crypt", "ember", "frost", "sunken_keep", "verdant_ruins", "storm_spire", "goblin_warrens", "spider_hollow", "barrow_deeps", "dragonspire_lair", "tidebound_grotto", "gilded_sanctum"]),
            ("undead_skeleton", ["crypt", "frost", "sunken_keep", "barrow_deeps", "tidebound_grotto", "gilded_sanctum"]),
            ("goblin", ["crypt", "verdant_ruins", "goblin_warrens"]),
            ("spider", ["crypt", "frost", "sunken_keep", "verdant_ruins", "goblin_warrens", "spider_hollow", "tidebound_grotto"]),
            ("zombie", ["crypt", "ember", "sunken_keep", "tidebound_grotto"]),
            ("ooze", ["crypt", "ember", "frost", "sunken_keep", "spider_hollow", "dragonspire_lair", "tidebound_grotto"]),
            ("ghoul", ["crypt", "sunken_keep", "verdant_ruins", "goblin_warrens", "spider_hollow", "barrow_deeps", "tidebound_grotto"]),
            ("wraith", ["crypt", "frost", "sunken_keep", "storm_spire", "barrow_deeps", "tidebound_grotto", "gilded_sanctum"]),
            ("ghost", ["crypt", "sunken_keep", "storm_spire", "barrow_deeps", "tidebound_grotto", "gilded_sanctum"]),
            ("mummy", ["crypt", "barrow_deeps", "gilded_sanctum"]),
            ("crypt_shade", ["crypt", "verdant_ruins", "spider_hollow", "barrow_deeps", "gilded_sanctum"]),
            ("fire_imp", ["ember", "storm_spire", "goblin_warrens", "dragonspire_lair"]),
            ("lava_crab", ["ember", "dragonspire_lair", "tidebound_grotto"]),
            ("salamander", ["ember", "dragonspire_lair"]),
            ("magma_worm", ["ember", "dragonspire_lair"]),
            ("elemental", ["ember", "frost", "dragonspire_lair"]),
            ("low_demon", ["ember", "storm_spire", "dragonspire_lair"]),
            ("phoenix", ["ember", "dragonspire_lair", "gilded_sanctum"]),
            ("ember_ash_hound", ["ember", "goblin_warrens", "dragonspire_lair"]),
            ("wolf", ["frost", "verdant_ruins"]),
        ];
        foreach (var (key, themes) in sharedKeyThemes)
        {
            Checks.Equal(
                string.Join(",", themes),
                string.Join(",", MonsterArtMap.ThemesOf(key)),
                $"shared key '{key}': themes == [{string.Join(", ", themes)}]");
        }

        // Own keys list exactly one theme — the pinned single-theme
        // key → theme (21 shared + 4 own == the 25-key production list).
        (string Key, string ThemeId)[] ownKeyThemes =
        [
            ("frost_troll", "frost"), ("yeti", "frost"), ("frost_giant_kin", "frost"),
            ("frost_rime_stalker", "frost"),
            ("barnacle_crawler", "sunken_keep"), ("drowned_marine", "sunken_keep"), ("kraken_spawn", "sunken_keep"),
            ("briar_sprite", "verdant_ruins"), ("moss_stalker", "verdant_ruins"), ("ancient_treant", "verdant_ruins"),
            ("spark_wisp", "storm_spire"), ("thunder_gargoyle", "storm_spire"), ("tempest_elemental", "storm_spire"),
            ("cave_skulker", "goblin_warrens"), ("goblin_sapper", "goblin_warrens"), ("ogre_brute", "goblin_warrens"),
            ("silk_spinner", "spider_hollow"), ("brood_husk", "spider_hollow"), ("web_colossus", "spider_hollow"),
            ("grave_beetle", "barrow_deeps"), ("barrow_revenant", "barrow_deeps"), ("tomb_colossus", "barrow_deeps"),
            ("cinder_hatchling", "dragonspire_lair"), ("magma_drake", "dragonspire_lair"), ("elder_wyrm", "dragonspire_lair"),
            ("grotto_crab", "tidebound_grotto"), ("smuggler_wraith", "tidebound_grotto"), ("abyssal_crawler", "tidebound_grotto"),
            ("gilt_cherub", "gilded_sanctum"), ("sanctum_gargoyle", "gilded_sanctum"), ("radiant_colossus", "gilded_sanctum"),
        ];
        foreach (var (key, themeId) in ownKeyThemes)
        {
            IReadOnlyList<string> themes = MonsterArtMap.ThemesOf(key);
            Checks.Equal(1, themes.Count, $"own key '{key}': exactly one theme");
            Checks.Equal(themeId, themes[0], $"own key '{key}': the single theme is '{themeId}'");
        }

        Checks.Equal(52, sharedKeyThemes.Length + ownKeyThemes.Length,
            "the pinned key→theme tables cover the whole 52-key production list");
    }

    /// <summary>
    /// (f) Unknown ids throw naming them: unknown theme →
    /// KeyNotFoundException (the ThemeCatalog.ById idiom) naming the
    /// theme; unknown species → ArgumentException naming BOTH the theme
    /// id and the species id (including a species that belongs to
    /// ANOTHER theme — the theme-scoped check); unknown art key →
    /// ArgumentException naming the key.
    /// </summary>
    private static void UnknownIdsThrowNamingThem()
    {
        ThrowsNaming<KeyNotFoundException>(
            () => MonsterArtMap.ArtKeyForSpecies("no_such_theme", "giant_rat"),
            "no_such_theme", "ArtKeyForSpecies: unknown theme id");
        ThrowsNaming<KeyNotFoundException>(
            () => MonsterArtMap.ArtKeysForTheme("no_such_theme"),
            "no_such_theme", "ArtKeysForTheme: unknown theme id");

        ThrowsNamingBoth<ArgumentException>(
            () => MonsterArtMap.ArtKeyForSpecies("crypt", "no_such_species"),
            "crypt", "no_such_species", "ArtKeyForSpecies: unknown species id");
        ThrowsNamingBoth<ArgumentException>(
            () => MonsterArtMap.ArtKeyForSpecies("crypt", "fire_bat"),
            "crypt", "fire_bat", "ArtKeyForSpecies: another theme's species id");

        ThrowsNaming<ArgumentException>(
            () => MonsterArtMap.ThemesOf("no_such_key"),
            "no_such_key", "ThemesOf: unknown art key");
    }

    /// <summary>
    /// (g) Determinism: repeated calls yield equal sequences (value
    /// equality — the house practice) and ArtKeyForSpecies is pure.
    /// </summary>
    private static void LookupsAreDeterministic()
    {
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            IReadOnlyList<string> first = MonsterArtMap.ArtKeysForTheme(theme.Id);
            IReadOnlyList<string> again = MonsterArtMap.ArtKeysForTheme(theme.Id);
            Checks.True(first.SequenceEqual(again),
                $"{theme.Id}: ArtKeysForTheme is deterministic");

            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    foreach (string species in party.Species)
                    {
                        Checks.Equal(MonsterArtMap.ArtKeyForSpecies(theme.Id, species),
                            MonsterArtMap.ArtKeyForSpecies(theme.Id, species),
                            $"{theme.Id}/{species}: ArtKeyForSpecies is deterministic");
                    }
                }
            }
        }

        Checks.True(MonsterArtMap.AllArtKeys.SequenceEqual(MonsterArtMap.AllArtKeys),
            "AllArtKeys is deterministic");

        foreach (string key in MonsterArtMap.AllArtKeys)
        {
            Checks.True(MonsterArtMap.ThemesOf(key).SequenceEqual(MonsterArtMap.ThemesOf(key)),
                $"ThemesOf('{key}') is deterministic");
        }
    }

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message contains <paramref name="id"/>; a missing throw or a
    /// different exception type is recorded as a failure (never crashes the
    /// suite run — the MonsterStatsTests idiom).
    /// </summary>
    private static void ThrowsNaming<TException>(Action action, string id, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException ex)
        {
            Checks.True(ex.Message.Contains(id, StringComparison.Ordinal),
                $"{what}: the message names \"{id}\" (got: {ex.Message})");
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message names BOTH <paramref name="themeId"/> and
    /// <paramref name="speciesId"/> (the ArtKeyForSpecies contract).
    /// </summary>
    private static void ThrowsNamingBoth<TException>(Action action, string themeId, string speciesId, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException ex)
        {
            Checks.True(ex.Message.Contains(themeId, StringComparison.Ordinal),
                $"{what}: the message names the theme \"{themeId}\" (got: {ex.Message})");
            Checks.True(ex.Message.Contains(speciesId, StringComparison.Ordinal),
                $"{what}: the message names the species \"{speciesId}\" (got: {ex.Message})");
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }
}