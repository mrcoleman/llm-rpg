using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Boss + castle-variant catalog checks (game spec Appendix A.7, §15.3/§15.6).
/// </summary>
public static class BossCastleTests
{
    private static readonly string[] V1Themes =
    [
        "crypt", "ember", "frost", "sunken_keep", "verdant_ruins", "storm_spire",
        "goblin_warrens", "spider_hollow", "barrow_deeps", "dragonspire_lair",
        "tidebound_grotto", "gilded_sanctum",
    ];

    private static readonly string[] ExpectedBossIds =
    [
        "skeleton_warlord", "bone_sovereign", "plague_king",
        "ember_titan", "magma_lord", "cinder_matron",
        "frost_mother", "glacier_monarch", "hoar_wraith",
        "tidal_gaoler", "drowned_castellan", "abyssal_keep_lord",
        "briar_warden", "verdant_matron", "blighted_archdruid",
        "gale_sentinel", "spire_archmage", "tempest_overlord",
        "warren_chieftain", "pitmaster_grok", "ember_goblin_king",
        "web_warden", "spider_matriarch", "hollow_queen",
        "mound_guardian", "barrow_king", "barrow_lord",
        "drake_warden", "magma_wyrm", "dragonspire_overlord",
        "grotto_lurker", "tidebound_queen", "drowned_leviathan",
        "gilded_sentinel", "choir_matriarch", "aureate_seraph",
    ];

    private static readonly string[] ExpectedCastleIds =
    [
        "royal", "fairy", "witch", "obsidian", "sky", "dragon", "sunken_palace", "elfwood",
    ];

    public static void Run()
    {
        // Bosses: nine v1 entries with exact snake_case ids, unique and grouped by theme.
        Checks.Equal(36, BossCatalog.All.Count, "BossCatalog.All has exactly 36 bosses");

        var bossIds = BossCatalog.All.Select(b => b.Id).ToArray();
        Checks.Equal(bossIds.Length, bossIds.Distinct(StringComparer.Ordinal).Count(), "boss ids are unique");
        Checks.True(
            ExpectedBossIds.ToHashSet(StringComparer.Ordinal).SetEquals(bossIds),
            "boss ids match the exact A.7 snake_case list");

        foreach (var boss in BossCatalog.All)
        {
            Checks.True(V1Themes.Contains(boss.ThemeId), $"boss '{boss.Id}' ThemeId is a v1 theme");
        }

        foreach (var theme in V1Themes)
        {
            Checks.Between(BossCatalog.ForTheme(theme).Count, 2, 3, $"theme '{theme}' has 2–3 bosses");
        }

        Checks.Equal(3, BossCatalog.ForTheme("crypt").Count, "ForTheme(\"crypt\") returns 3 bosses");

        // Castles: eight variants with exact ids, unique.
        Checks.Equal(8, CastleCatalog.All.Count, "CastleCatalog.All has exactly 8 variants");

        var castleIds = CastleCatalog.All.Select(c => c.Id).ToArray();
        Checks.Equal(castleIds.Length, castleIds.Distinct(StringComparer.Ordinal).Count(), "castle ids are unique");
        Checks.True(
            ExpectedCastleIds.ToHashSet(StringComparer.Ordinal).SetEquals(castleIds),
            "castle ids match the exact A.7 list");

        // BossDef extension (M7 T1.2): the nine entries carry the §15.3
        // composition/loot/art data, and the D5 guard keeps ForBoss unwired.
        CheckBossExtensionData();
        CheckForBossStaysSingleElite();
    }

    // ═══ M7 T1.2 — BossDef extension (composition/loot/art; D5 guard) ═══

    // The per-theme loot tier bands (pin 3: crypt T1–T2, ember T2–T3,
    // frost T2–T3 — the crypt band spans the pool's T1–T2 entries).
    private static readonly (string ThemeId, int MinTier, int MaxTier)[] LootTierBands =
    [
        ("crypt", 1, 2),
        ("ember", 2, 3),
        ("frost", 2, 3),
        ("sunken_keep", 1, 2),
        ("verdant_ruins", 1, 2),
        ("storm_spire", 2, 3),
        ("goblin_warrens", 1, 2),
        ("spider_hollow", 1, 2),
        ("barrow_deeps", 1, 2),
        ("dragonspire_lair", 2, 3),
        ("tidebound_grotto", 1, 2),
        ("gilded_sanctum", 2, 3),
    ];

    /// <summary>
    /// The nine-boss partition is unchanged (ForTheme regression), and every
    /// filled entry obeys the T1.2 bounds: minion species from the boss's
    /// OWN theme pool, minion band [1..4] with min ≤ max, loot ids resolving
    /// via ItemCatalog within the theme's tier band, non-negative shards,
    /// and ArtKey = the boss id (unique). Also pins the D5 source
    /// compatibility (the three-parameter construction still compiles) and
    /// record immutability (`with` leaves the original untouched).
    /// </summary>
    private static void CheckBossExtensionData()
    {
        // Regression: nine bosses, three per theme, the known ids in the
        // known catalog order (the pre-extension partition).
        Checks.Equal(36, BossCatalog.All.Count, "BossCatalog.All still has exactly 36 bosses");
        Checks.True(
            BossCatalog.ForTheme("crypt").Select(b => b.Id).SequenceEqual(
                new[] { "skeleton_warlord", "bone_sovereign", "plague_king" }),
            "ForTheme(\"crypt\") partition unchanged");
        Checks.True(
            BossCatalog.ForTheme("ember").Select(b => b.Id).SequenceEqual(
                new[] { "ember_titan", "magma_lord", "cinder_matron" }),
            "ForTheme(\"ember\") partition unchanged");
        Checks.True(
            BossCatalog.ForTheme("frost").Select(b => b.Id).SequenceEqual(
                new[] { "frost_mother", "glacier_monarch", "hoar_wraith" }),
            "ForTheme(\"frost\") partition unchanged");

        var artKeys = new List<string?>();
        foreach (BossDef boss in BossCatalog.All)
        {
            string where = boss.Id;
            ThemeDef theme = ThemeCatalog.ById(boss.ThemeId);

            // Minions: 2–4 species, every id in the boss's OWN theme pool
            // (§15.8 — the ThemeCatalog party pools).
            Checks.NotNull(boss.MinionSpecies, $"{where}: MinionSpecies declared");
            if (boss.MinionSpecies is { } species)
            {
                Checks.Between(species.Count, 2, 4, $"{where}: 2–4 minion species");
                HashSet<string> pool = SpeciesPoolOf(theme);
                foreach (string speciesId in species)
                {
                    Checks.True(pool.Contains(speciesId),
                        $"{where}: minion species '{speciesId}' is in theme '{theme.Id}'s pool");
                }
            }

            // Minion band: within [1..4], min ≤ max — all nine declare minions.
            Checks.Between(boss.MinionCountMin, 1, 4, $"{where}: MinionCountMin within [1..4]");
            Checks.Between(boss.MinionCountMax, 1, 4, $"{where}: MinionCountMax within [1..4]");
            Checks.True(boss.MinionCountMin <= boss.MinionCountMax, $"{where}: minion band min ≤ max");

            // Resistances: null = inherit the theme hook (pin 2 — MonsterStats
            // applies the hook at its ElementalResistanceMagnitude). A
            // non-null override would have to sit on the hook axes (the
            // MonsterStatsTests idiom: on-hook > 0, off-hook = 0).
            if (boss.Resistances is { } overrideRes)
            {
                switch (theme.ElementalHook)
                {
                    case "holy_dark":
                        Checks.True(overrideRes.Holy > 0 && overrideRes.Dark > 0,
                            $"{where}: override Holy/Dark on-hook");
                        Checks.True(overrideRes.Fire == 0 && overrideRes.Ice == 0 && overrideRes.Volt == 0,
                            $"{where}: override off-hook axes zero");
                        break;
                    case "fire":
                        Checks.True(overrideRes.Fire > 0, $"{where}: override Fire on-hook");
                        Checks.True(overrideRes.Ice == 0 && overrideRes.Volt == 0
                                && overrideRes.Holy == 0 && overrideRes.Dark == 0,
                            $"{where}: override off-hook axes zero");
                        break;
                    case "ice":
                        Checks.True(overrideRes.Ice > 0, $"{where}: override Ice on-hook");
                        Checks.True(overrideRes.Fire == 0 && overrideRes.Volt == 0
                                && overrideRes.Holy == 0 && overrideRes.Dark == 0,
                            $"{where}: override off-hook axes zero");
                        break;
                    default:
                        Checks.True(false, $"{where}: unknown elemental hook '{theme.ElementalHook}'");
                        break;
                }
            }

            // Loot: 1–3 ids, every entry resolves via ItemCatalog.ById and
            // sits within the theme's tier band (pin 3).
            Checks.NotNull(boss.LootItemIds, $"{where}: LootItemIds declared");
            if (boss.LootItemIds is { } loot)
            {
                Checks.Between(loot.Count, 1, 3, $"{where}: 1–3 loot ids");
                (string _, int minTier, int maxTier) = LootTierBands.First(b => b.ThemeId == boss.ThemeId);
                foreach (string lootId in loot)
                {
                    ItemDef? item = ItemCatalog.All.FirstOrDefault(i => i.Id == lootId);
                    if (item is null)
                    {
                        Checks.True(false, $"{where}: loot id '{lootId}' resolves via ItemCatalog.ById");
                        continue;
                    }

                    Checks.Between(TierNumber(item.Tier), minTier, maxTier,
                        $"{where}: loot '{lootId}' tier {item.Tier} within T{minTier}–T{maxTier}");
                }
            }

            // Shards: §10 — the boss drop carries a non-negative shard bonus.
            Checks.True(boss.LootShards >= 0, $"{where}: LootShards ≥ 0");

            // ArtKey: the boss id itself (bosses/<id>.png), unique per boss.
            Checks.Equal(boss.Id, boss.ArtKey, $"{where}: ArtKey equals the boss id");
            artKeys.Add(boss.ArtKey);
        }

        Checks.Equal(artKeys.Count, artKeys.Distinct(StringComparer.Ordinal).Count(),
            "ArtKeys are unique across the nine bosses");

        // D5 source compatibility: the original three-parameter form still
        // constructs — the trailing optionals default (null / 0 / null).
        BossDef legacy = new("skeleton_warlord", "Skeleton Warlord", "crypt");
        Checks.Equal("skeleton_warlord", legacy.Id, "the three-parameter construction still compiles (D5)");
        Checks.True(
            legacy.MinionSpecies is null && legacy.MinionCountMin == 0 && legacy.MinionCountMax == 0
                && legacy.Resistances is null && legacy.LootItemIds is null
                && legacy.LootShards == 0 && legacy.ArtKey is null,
            "the trailing optionals default (null / 0 / null)");

        // Immutability: records are immutable — `with` produces a new
        // instance and leaves the original untouched; a no-op copy compares
        // equal (record value semantics).
        BossDef first = BossCatalog.All[0];
        BossDef renamed = first with { Name = "Not The Warlord" };
        Checks.Equal("Skeleton Warlord", first.Name, "`with` leaves the catalog entry untouched");
        Checks.Equal("Not The Warlord", renamed.Name, "`with` produces the renamed copy");
        Checks.True(!ReferenceEquals(first, renamed), "`with` produces a new instance");
        Checks.Equal(first, first with { }, "a no-op copy compares equal (record value semantics)");
    }

    /// <summary>
    /// The D5 data-only guard: the T1.2 extension must not change
    /// <c>MonsterStats.ForBoss</c> — every boss still yields ONE elite
    /// combatant (no minion combatants appear despite the filled
    /// composition data), named/id'd from the BossDef, at full Hp and no
    /// TP, at several dungeon levels. The stat derivation itself is pinned
    /// by MonsterStatsTests; these checks pin the single-elite shape the
    /// extension must not change.
    /// </summary>
    private static void CheckForBossStaysSingleElite()
    {
        foreach (BossDef boss in BossCatalog.All)
        {
            foreach (int level in new[] { 5, 15, 30 })
            {
                IReadOnlyList<Combatant> combatants = MonsterStats.ForBoss(boss.ThemeId, boss.Id, level);
                string where = $"{boss.Id}@{level}";

                Checks.Equal(1, combatants.Count, $"{where}: ForBoss still returns ONE combatant (minions unwired)");
                Combatant b = combatants[0];
                Checks.True(b.IsBoss && !b.IsPlayer, $"{where}: the single combatant is the boss elite");
                Checks.Equal(boss.Name, b.Name, $"{where}: name from the BossDef");
                Checks.Equal(boss.Id, b.Id, $"{where}: id is the boss id");
                Checks.Equal(b.MaxHp, b.Hp, $"{where}: spawns at full Hp");
                Checks.True(b.MaxHp > 0 && b.Atk > 0 && b.Def >= 0, $"{where}: positive pools");
                Checks.Equal(0, b.Tp, $"{where}: no TP");
                Checks.Equal(0, b.MaxTp, $"{where}: no TP pool");
            }
        }
    }

    // The theme's §15.8 species pool — every species id appearing in one of
    // the theme's party pools (walked from the ThemeCatalog structure).
    private static HashSet<string> SpeciesPoolOf(ThemeDef theme)
    {
        var pool = new HashSet<string>(StringComparer.Ordinal);
        foreach (ThemeBand band in theme.Bands)
        {
            foreach (PartyDef party in band.Parties)
            {
                foreach (string species in party.Species)
                {
                    pool.Add(species);
                }
            }
        }

        return pool;
    }

    // The numeric part of a tier string ("T1".."T5" → 1..5; -1 when malformed).
    private static int TierNumber(string tier) =>
        tier.Length == 2 && tier[0] == 'T' && char.IsDigit(tier[1]) ? tier[1] - '0' : -1;
}
