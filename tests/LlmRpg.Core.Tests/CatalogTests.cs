using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Tests;

/// <summary>
/// T1.4 suite — v1 theme + item catalogs (spec Appendix A.7, §15.1, §15.8,
/// §15.2). Checks: id uniqueness, pool resolution against
/// <see cref="ItemCatalog"/>, party shape (2–4 monsters, ≥1 species drawn
/// from the theme's §15.8 pool), band shape (exactly 3 bands × 3–4 parties
/// per theme), V1 == {crypt, ember, frost}, the spec's worked-example
/// items, the §15.2 item shape (tier T1–T5, full type vocabulary,
/// equipment bonuses, starter gear — T1.1), and the M14 D14-5 gear-pool
/// shape (exactly 3 band lists, 1–3 equipment ids each, all resolving in
/// the catalog as equipment types).
/// </summary>
public static class CatalogTests
{
    /// <summary>
    /// Species universes per §15.8 (converted to snake_case ids) — every
    /// party species must be drawn from its theme's set.
    /// </summary>
    private static readonly Dictionary<string, HashSet<string>> SpeciesUniverses = new(StringComparer.Ordinal)
    {
        ["crypt"] =
        [
            "skeleton_warrior", "skeleton_archer", "zombie", "ghoul", "ghost", "wraith",
            "mummy", "giant_rat", "cave_bat", "cave_spider", "crypt_goblin", "crypt_ooze",
            "crypt_shade",
        ],
        ["ember"] =
        [
            "fire_imp", "salamander", "magma_worm", "fire_elemental", "low_demon",
            "lava_crab", "fire_bat", "ash_zombie", "magma_ooze", "phoenix",
            "ember_ash_hound",
        ],
        ["frost"] =
        [
            "ice_skeleton", "frost_troll", "ice_wraith", "winter_wolf", "ice_elemental",
            "yeti", "ice_spider", "frost_giant_kin", "snow_bat", "frozen_ooze",
            "frost_rime_stalker",
        ],
        ["sunken_keep"] =
        [
            "barnacle_crawler", "cave_bat", "drowned_knight", "drowned_marine", "drowned_ooze", "ghost",
            "ghoul", "giant_rat", "kraken_spawn", "reef_spider", "skeleton_archer", "skeleton_warrior",
            "tide_wraith", "wraith", "zombie",
        ],
        ["verdant_ruins"] =
        [
            "ancient_treant", "bramble_shade", "briar_sprite", "cave_bat", "cave_spider", "crypt_shade",
            "ghoul", "giant_rat", "moss_goblin", "moss_stalker", "thorn_wolf",
        ],
        ["storm_spire"] =
        [
            "arcane_wraith", "cave_bat", "fire_bat", "fire_imp", "gale_wisp", "ghost", "low_demon",
            "snow_bat", "spark_wisp", "storm_gargoyle", "tempest_elemental", "thunder_gargoyle", "wraith",
        ],
        ["goblin_warrens"] =
        [
            "cave_bat", "cave_skulker", "cave_spider", "crypt_goblin", "ember_ash_hound", "fire_imp",
            "ghoul", "giant_rat", "goblin_sapper", "ogre_brute", "pit_hound", "warren_brute",
        ],
        ["spider_hollow"] =
        [
            "brood_husk", "cave_bat", "cave_spider", "crypt_ooze", "crypt_shade", "ghoul", "giant_rat",
            "hollow_weaver", "silk_spinner", "weaver_matriarch", "web_colossus",
        ],
        ["barrow_deeps"] =
        [
            "barrow_revenant", "barrow_wight", "cave_bat", "crypt_shade", "ghost", "ghoul", "grave_beetle",
            "grave_moth", "mummy", "skeleton_archer", "skeleton_warrior", "tomb_colossus", "wraith",
        ],
        ["dragonspire_lair"] =
        [
            "cinder_hatchling", "drake_whelp", "elder_wyrm", "ember_ash_hound", "fire_bat", "fire_elemental",
            "fire_imp", "lava_crab", "low_demon", "magma_drake", "magma_ooze", "magma_worm", "phoenix",
            "salamander",
        ],
        ["tidebound_grotto"] =
        [
            "abyssal_crawler", "cave_bat", "cave_spider", "drowned_knight", "drowned_ooze", "ghost", "ghoul",
            "giant_rat", "grotto_crab", "reef_spider", "smuggler_wraith", "tide_crawler", "tide_wraith",
            "wraith", "zombie",
        ],
        ["gilded_sanctum"] =
        [
            "cave_bat", "crypt_shade", "fallen_seraph", "ghost", "gilt_cherub", "grave_moth", "mummy",
            "phoenix", "radiant_colossus", "sanctum_gargoyle", "sanctum_guardian", "skeleton_archer",
            "skeleton_warrior", "wraith",
        ],
    };

    public static void Run()
    {
        CheckThemes();
        CheckItems();
        CheckItemShape();
    }

    private static void CheckThemes()
    {
        var themes = ThemeCatalog.V1;

        // V1 == the pack's twelve themes (the original crypt/ember/frost plus nine).
        Checks.Equal(12, themes.Count, "V1 theme count");
        Checks.Equal(
            "barrow_deeps,crypt,dragonspire_lair,ember,frost,gilded_sanctum,goblin_warrens,spider_hollow,storm_spire,sunken_keep,tidebound_grotto,verdant_ruins",
            string.Join(",", themes.Select(t => t.Id).OrderBy(x => x, StringComparer.Ordinal)),
            "V1 ids == the pack's twelve themes");

        // Theme ids unique.
        Checks.Equal(
            themes.Count,
            themes.Select(t => t.Id).Distinct(StringComparer.Ordinal).Count(),
            "theme ids unique");

        foreach (var theme in themes)
        {
            // Name fragments 3–4 and item pool 4–6 per theme.
            Checks.Between(theme.NameFragments.Count, 3, 4, $"{theme.Id}: 3–4 name fragments");
            Checks.Between(theme.ItemPool.Count, 4, 6, $"{theme.Id}: 4–6 item pool ids");

            // Every pool id resolves in ItemCatalog.
            foreach (var itemId in theme.ItemPool)
            {
                Checks.NotNull(TryGetItem(itemId), $"{theme.Id}: item pool id '{itemId}' resolves in ItemCatalog");
            }

            // M14 D14-5: the gear ladder — exactly 3 band lists (one per
            // band), 1–3 ids each, every id an equipment type resolving in
            // ItemCatalog.
            Checks.Equal(3, theme.GearPools.Count, $"{theme.Id}: exactly 3 gear-pool band lists");
            for (int g = 0; g < theme.GearPools.Count; g++)
            {
                Checks.Between(theme.GearPools[g].Count, 1, 3, $"{theme.Id}: gear band {g} holds 1–3 ids");
                foreach (var gearId in theme.GearPools[g])
                {
                    ItemDef? gear = TryGetItem(gearId);
                    Checks.NotNull(gear, $"{theme.Id}: gear-pool id '{gearId}' resolves in ItemCatalog");
                    if (gear is not null)
                    {
                        Checks.True(
                            gear.Type is "weapon" or "shield" or "head" or "armor" or "accessory",
                            $"{theme.Id}: gear-pool id '{gearId}' is an equipment type");
                    }
                }
            }

            // Exactly 3 bands (indexed 0..2), each with 3–4 parties (§15.1).
            Checks.Equal(3, theme.Bands.Count, $"{theme.Id}: exactly 3 bands");

            var universe = SpeciesUniverses.TryGetValue(theme.Id, out var u) ? u : null;
            Checks.NotNull(universe, $"{theme.Id}: species universe known to the test");
            if (universe is null)
            {
                continue;
            }

            var partyIds = new HashSet<string>(StringComparer.Ordinal);
            for (int b = 0; b < theme.Bands.Count; b++)
            {
                var band = theme.Bands[b];
                Checks.Equal(b, band.LevelBandIndex, $"{theme.Id}: band {b} has LevelBandIndex {b}");
                Checks.Between(band.Parties.Count, 3, 4, $"{theme.Id} band {b}: 3–4 parties");

                foreach (var party in band.Parties)
                {
                    string where = $"{theme.Id}/{party.Id}";

                    // Party ids unique per theme.
                    Checks.True(partyIds.Add(party.Id), $"{where}: party id unique within theme");

                    // Size bounds within [2, 4] and ordered.
                    Checks.Between(party.MinSize, 2, 4, $"{where}: MinSize in [2..4]");
                    Checks.Between(party.MaxSize, 2, 4, $"{where}: MaxSize in [2..4]");
                    Checks.True(party.MinSize <= party.MaxSize, $"{where}: MinSize <= MaxSize");

                    // At least one species, all drawn from the theme's pool.
                    Checks.True(party.Species.Count >= 1, $"{where}: at least one species");
                    foreach (var species in party.Species)
                    {
                        Checks.True(universe.Contains(species), $"{where}: species '{species}' in {theme.Id} pool");
                    }
                }
            }
        }

        // ById round-trips every v1 theme; unknown ids throw.
        foreach (var theme in themes)
        {
            Checks.Equal(theme.Id, ThemeCatalog.ById(theme.Id).Id, $"ThemeCatalog.ById('{theme.Id}') round-trips");
        }

        Checks.True(Throws<KeyNotFoundException>(() => ThemeCatalog.ById("no_such_theme")), "ThemeCatalog.ById throws KeyNotFoundException on unknown id");
    }

    private static void CheckItems()
    {
        var items = ItemCatalog.All;

        // Item ids unique across the catalog.
        Checks.Equal(
            items.Count,
            items.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count(),
            "item ids unique");

        // Spec worked-example items present with the right types.
        Checks.Equal("treasure", ItemCatalog.ById("amber_ruby").Type, "amber_ruby is a treasure");
        Checks.Equal("consumable", ItemCatalog.ById("potion_minor_heal").Type, "potion_minor_heal is a consumable");

        // ById round-trips every entry; unknown ids throw.
        foreach (var item in items)
        {
            Checks.Equal(item.Id, ItemCatalog.ById(item.Id).Id, $"ItemCatalog.ById('{item.Id}') round-trips");
        }

        Checks.True(Throws<KeyNotFoundException>(() => ItemCatalog.ById("no_such_item")), "ItemCatalog.ById throws KeyNotFoundException on unknown id");
    }

    /// <summary>
    /// T1.1 — §15.2 shape checks: tier T1–T5, the full type vocabulary,
    /// value bounds, equipment bonuses (non-null with ≥1 positive mod for
    /// the 5 equipment slots, null otherwise), the 5 starter gear ids, and
    /// the D4 tier remap (common→T1, uncommon→T2, rare→T3) for every
    /// pre-existing id.
    /// </summary>
    private static void CheckItemShape()
    {
        var items = ItemCatalog.All;

        // §15.2 vocabularies: tier T1–T5, the 8 type tokens, the 5
        // equipment slots.
        string[] tiers = ["T1", "T2", "T3", "T4", "T5"];
        string[] types = ["weapon", "shield", "head", "armor", "accessory", "consumable", "material", "treasure"];
        string[] slots = ["weapon", "shield", "head", "armor", "accessory"];

        foreach (var item in items)
        {
            string where = $"item '{item.Id}'";

            Checks.True(tiers.Contains(item.Tier, StringComparer.Ordinal), $"{where}: Tier in T1–T5");
            Checks.True(types.Contains(item.Type, StringComparer.Ordinal), $"{where}: Type in the §15.2 vocabulary");
            Checks.True(item.Value >= 0, $"{where}: Value >= 0");

            // Equipment entries carry a bonus with at least one positive
            // mod; everything else carries no bonus (D4 / §15.2).
            if (slots.Contains(item.Type, StringComparer.Ordinal))
            {
                Checks.NotNull(item.Bonus, $"{where}: equipment has a non-null Bonus");
                if (item.Bonus is { } bonus)
                {
                    Checks.True(
                        bonus.Atk > 0 || bonus.Def > 0 || bonus.Str > 0 || bonus.Vit > 0
                        || bonus.Int > 0 || bonus.Wis > 0 || bonus.Agi > 0 || bonus.Luc > 0,
                        $"{where}: Bonus has at least one positive mod");
                }
            }
            else
            {
                Checks.True(item.Bonus is null, $"{where}: non-equipment has a null Bonus");
            }
        }

        // No duplicate ids in All.
        Checks.Equal(
            items.Count,
            items.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count(),
            "item ids unique");

        // The 5 starter gear entries resolve via ById — one per equipment
        // slot, all Tier T1 (D4).
        (string Id, string Slot)[] starters =
        [
            ("training_sword", "weapon"),
            ("wooden_shield", "shield"),
            ("leather_cap", "head"),
            ("leather_armor", "armor"),
            ("copper_ring", "accessory"),
        ];
        foreach (var (id, slot) in starters)
        {
            ItemDef? starter = TryGetItem(id);
            Checks.NotNull(starter, $"starter gear '{id}' resolves via ById");
            if (starter is null)
            {
                continue;
            }

            Checks.Equal("T1", starter.Tier, $"starter '{id}' is Tier T1");
            Checks.Equal(slot, starter.Type, $"starter '{id}' is slot '{slot}'");
        }

        // Every pre-existing id still resolves, with its D4 remapped tier
        // (common→T1, uncommon→T2, rare→T3).
        (string Id, string Tier)[] remapped =
        [
            ("bone_dust", "T1"),
            ("crypt_coin_pouch", "T1"),
            ("tomb_relic", "T2"),
            ("minor_healing_herb", "T1"),
            ("chalk_of_warding", "T2"),
            ("ember_dust", "T1"),
            ("ember_coin_pouch", "T1"),
            ("cinder_gem", "T2"),
            ("magma_pearl", "T3"),
            ("fire_remedy", "T2"),
            ("frost_dust", "T1"),
            ("frost_coin_pouch", "T1"),
            ("glacier_gem", "T2"),
            ("rime_pearl", "T3"),
            ("warming_salve", "T2"),
            ("amber_ruby", "T3"),
            ("potion_minor_heal", "T1"),
        ];
        foreach (var (id, tier) in remapped)
        {
            ItemDef? item = TryGetItem(id);
            Checks.NotNull(item, $"existing id '{id}' still resolves in ItemCatalog");
            if (item is null)
            {
                continue;
            }

            Checks.Equal(tier, item.Tier, $"existing id '{id}' keeps its remapped tier {tier}");
        }
    }

    private static ItemDef? TryGetItem(string id)
    {
        try
        {
            return ItemCatalog.ById(id);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    private static bool Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }
}
