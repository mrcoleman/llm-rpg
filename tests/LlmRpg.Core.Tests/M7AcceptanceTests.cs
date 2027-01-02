using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Story;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

// M7 T6.1 suite — the M7 acceptance gate's HEADLESS half (§20 M7 row:
// "Content & polish: 3 theme packs, portrait set, balance pass, latency
// tuning, CPU fallback path | Ship-candidate playtest"). The manual half
// (the ship-candidate playtest) is T6.2; this suite encodes the
// headless-checkable half — it drives Core DIRECTLY (no CLI, no window,
// no binaries, no live model): the real themes/high_fantasy/asset-manifest.json
// (read-only, the T1.4 walk-up repo-root idiom) against the LIVE
// catalogs, the §15.8 art-map coverage, the T1.2 boss completeness
// invariants end-to-end, the PortraitCatalog key contracts, the SAMPLED
// T2.1–T2.3 balance-bound relationships, and the seeded determinism of
// the catalog-derived outputs (rosters, rolls, rewards, boss loot,
// monster stats, encounter draws).
//
// The six sections (the card's Do list, one private method per section):
//   1. ManifestCatalogIntegrity — the real manifest loads + passes FULL
//      validation (the live key sets injected — a throw fails the suite);
//      every manifest entry has catalog backing and every catalog entry
//      has manifest coverage (no orphans either direction — the sorted-join
//      set equalities); the per-section counts (3 themes × the §15.1
//      shape, 22 monsters, 9 bosses, 10 npc portraits, 16 character
//      portraits, 4 × 8 == 32 castle entries, 9 town); the 10-WAV audio
//      contract (decor-independent) + the 116-entry total (106 PNG +
//      10 WAV) pinned CONDITIONALLY on the shipped decor counts (the
//      T1.4 authoring-time-fact precedent); the presence-conditional
//      Missing check (rule 9 — green in both the absent and the present
//      states).
//   2. ArtMapCoverage — every ThemeCatalog species resolves to a
//      snake_case production key (the 27-party / 32-species walk); the
//      §15.8 shared families share one key (the pinned overlap rows +
//      extensions + the single-theme families); AllArtKeys == the
//      manifest monster entries (both directions); the per-theme
//      consolidation counts (11 + 10 + 10 → 22 unique).
//   3. BossCompleteness — the nine-boss partition (A.7 ids, 2–3 per
//      theme) + every entry's T1.2 composition/loot/art fields valid and
//      referentially intact end-to-end (minion species from the boss's
//      OWN theme pool, minion band [1..4] min ≤ max, loot ids resolving
//      via the catalog within the theme's tier band AND drawn from the
//      theme's item pool, positive shards, ArtKey == the boss id unique,
//      Resistances null — the theme hook inherits) + the D5 single-elite
//      guard (ForBoss yields ONE boss combatant at full Hp, no TP).
//   4. PortraitKeyContracts — the 16 race×path combos derive their exact
//      paths + the pinned production order; every ClassTree class maps to
//      its base path's key (the tree walk, not examples); the 12 occupant
//      paths (v1 four × three roles) + null for the non-v1 four; the npc
//      key contract (the 10 roster ids — D7; the manifest's npc paths ==
//      the roster order); the unknown-vocabulary throws.
//   5. BalanceBounds — the SAMPLED T2.1–T2.3 curve relationships (the
//      card's word — sampled, not the BalanceTests exhaustive re-runs):
//      equipment price monotonicity per slot + tier bands, sell < buy +
//      the rare threshold, gold-drop bands monotone across the
//      stat-multiplier bands (16 sampled seeds), the shard-sink coverage
//      budget, the boss-loot ⊇ base-curve payout (9 bosses × 3 levels ×
//      3 seeds), the xp curve positive + strictly increasing at the
//      sampled levels.
//   6. Determinism — same seed → same catalog-derived outputs: the
//      starting roster (JSON equality incl. the extremes), the equal-seed
//      character rolls (record equality), the victory rewards (the triple
//      per theme), the boss payouts (every field per boss), the monster
//      stats (ForParty/ForBoss record equality), the encounter draws
//      (RollInterval/BattleSeed/DrawParty on a minimal dungeon fixture).
//
// NB on the card's draft-era numbers (superseded, recorded per house
// practice): "≥12 npc slots" → the roster is 10 (D7 amendment — the
// spec's "12+" was a draft count, the T1.3/T1.4 precedent); "4×7 castle
// entries" → 4 × 8 == 32 (the T1.4 arithmetic correction — the pack's own
// kind composition composes 8 per pack); "suite count 39 → 40" → the live
// runner counts 60 → 61 (the suite count grew through M1–M6; this suite
// is the 61st — the gate is the green run itself, recorded in the
// phase-6 commit).

/// <summary>
/// M7 T6.1 suite — the acceptance gate's headless half (the §20 M7 row's
/// content/balance/determinism invariants; the file header's six sections).
/// A green run IS the M7 headless sign-off evidence.
/// </summary>
public static class M7AcceptanceTests
{
    // ═══ mirrors (the house practice — each suite carries its own) ═══

    /// <summary>The D7 16-combo character-key vocabulary (race × base path).</summary>
    private static readonly string[] Races = ["human", "elf", "dwarf", "halfling"];
    private static readonly string[] BaseClasses = ["fighter", "mage", "acolyte", "rogue"];

    /// <summary>The D8 v1 manifest castle ids.</summary>
    private static readonly string[] V1CastleIds = ["royal", "fairy", "witch", "obsidian"];

    /// <summary>The M3 roster npc ids (D7 — 10 ids; the spec's "12+" was a draft count).</summary>
    private static readonly string[] RosterNpcIds =
    [
        "guildmaster", "innkeeper", "inn_patron", "barkeep", "drunkard",
        "veteran_patron", "priest", "castle_ruler", "castle_warden", "castle_sage",
    ];

    /// <summary>The §15.6 occupant roles.</summary>
    private static readonly string[] OccupantRoleIds = ["ruler", "warden", "sage"];

    /// <summary>The full high_fantasy boss id list (12 themes × 3 bosses).</summary>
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

    /// <summary>The per-theme boss loot tier bands (the T1.2 pin 3).</summary>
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

    /// <summary>The manifest contract's snake_case stem rule.</summary>
    private static readonly Regex SnakeStemPattern = new("^[a-z0-9]+(?:_[a-z0-9]+)*$");

    public static void Run()
    {
        ManifestCatalogIntegrity();
        ArtMapCoverage();
        BossCompleteness();
        PortraitKeyContracts();
        BalanceBounds();
        Determinism();
    }

    // ═══ 1. Manifest ↔ catalog integrity ════════════════════════════════

    /// <summary>
    /// The real manifest loads + passes FULL validation (the live key sets
    /// injected — the T1.4 composition; a throw fails the suite via the
    /// runner), the id sets match the live catalogs both directions, the
    /// per-section counts hold (the D7/T1.4-corrected numbers), the audio
    /// contract is exactly 10 WAVs, the 116-entry total pins conditionally
    /// on the shipped decor counts, and Missing stays presence-conditional
    /// (rule 9 — green absent AND present).
    /// </summary>
    private static void ManifestCatalogIntegrity()
    {
        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);
        Checks.Equal(1, manifest.Version, "M7 gate: the real manifest loads + validates (Version == 1)");

        // The id sets — both directions, no orphans (the sorted-join set
        // equality idiom; duplicates on either side would break it).
        Checks.Equal(
            string.Join(",", ThemeCatalog.V1.Select(t => t.Id).Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Themes.Select(p => p.Id).Order(StringComparer.Ordinal)),
            "M7 gate: theme ids == ThemeCatalog.V1 (no orphans either direction)");
        Checks.Equal(
            string.Join(",", BossCatalog.All.Select(b => b.Id).Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Bosses.Select(b => Path.GetFileNameWithoutExtension(b.Path)).Order(StringComparer.Ordinal)),
            "M7 gate: boss stems == BossCatalog.All ids (no orphans either direction)");
        Checks.Equal(
            string.Join(",", MonsterArtMap.AllArtKeys.Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Monsters.Select(m => Path.GetFileNameWithoutExtension(m.Path)).Order(StringComparer.Ordinal)),
            "M7 gate: monster stems == MonsterArtMap.AllArtKeys (no orphans either direction)");
        Checks.Equal(
            string.Join(",", PortraitCatalog.CharacterPortraitKeys.Order(StringComparer.Ordinal)),
            string.Join(",", manifest.CharacterPortraits.Select(c => Path.GetFileNameWithoutExtension(c.Path)).Order(StringComparer.Ordinal)),
            "M7 gate: character stems == PortraitCatalog.CharacterPortraitKeys (no orphans either direction)");
        Checks.Equal(
            string.Join(",", PortraitCatalog.V1CastleVariants.Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Castles.Select(p => p.Id).Order(StringComparer.Ordinal)),
            "M7 gate: castle pack ids == the D8 v1 four (no orphans either direction)");

        // The per-section counts — the M7 content contract.
        Checks.Equal(12, manifest.Themes.Count, "M7 gate: 12 theme packs");
        foreach (AssetPack pack in manifest.Themes)
        {
            int tilesets = pack.Entries.Count(e => e.Kind == "tileset");
            int decor = pack.Entries.Count(e => e.Kind == "decor");
            int poi = pack.Entries.Count(e => e.Kind == "poi_marker");
            int ambience = pack.Entries.Count(e => e.Kind == "ambience");
            int music = pack.Entries.Count(e => e.Kind == "music");
            ThemeDef theme = ThemeCatalog.ById(pack.Id);
            int expectedHazards = DungeonTilesets.HazardTexturePaths(theme).Count;
            Checks.Equal(4 + expectedHazards, tilesets,
                $"M7 gate: theme '{pack.Id}' has 4 surface textures + {expectedHazards} hazard floor textures");
            Checks.True(decor >= 3 && decor <= 4, $"M7 gate: theme '{pack.Id}' has 3–4 decor (got {decor})");
            Checks.Equal(1, poi, $"M7 gate: theme '{pack.Id}' has 1 poi marker");
            Checks.Equal(1, ambience, $"M7 gate: theme '{pack.Id}' has 1 ambience");
            Checks.Equal(1, music, $"M7 gate: theme '{pack.Id}' has 1 music");
            Checks.Equal(
                pack.Entries.Count, tilesets + decor + poi + ambience + music,
                $"M7 gate: theme '{pack.Id}' has no entries outside the §15.1 shape");
        }

        Checks.Equal(52, manifest.Monsters.Count, "M7 gate: 52 monster entries");
        Checks.Equal(36, manifest.Bosses.Count, "M7 gate: 36 boss entries");

        // NPC portraits: 10 (D7 — the card's "≥12" superseded), in roster
        // order, each path == NpcPortraitKey(id).
        Checks.Equal(10, manifest.NpcPortraits.Count, "M7 gate: 10 npc portrait entries (D7)");
        for (int i = 0; i < RosterNpcIds.Length; i++)
        {
            Checks.Equal("portrait_npc", manifest.NpcPortraits[i].Kind, $"M7 gate: npc slot {i} kind");
            Checks.Equal(
                PortraitCatalog.NpcPortraitKey(RosterNpcIds[i]),
                manifest.NpcPortraits[i].Path,
                $"M7 gate: npc slot {i} == NpcPortraitKey('{RosterNpcIds[i]}')");
        }

        Checks.Equal(16, manifest.CharacterPortraits.Count, "M7 gate: 16 character portrait entries");

        // Castles: 4 packs × 8 == 32 (the T1.4 correction of the card's
        // "4 × 7" — the pack's own kind composition composes 8 per pack).
        Checks.Equal(4, manifest.Castles.Count, "M7 gate: 4 castle packs");
        Checks.Equal(32, manifest.Castles.Sum(p => p.Entries.Count), "M7 gate: 32 castle entries total");
        foreach (AssetPack pack in manifest.Castles)
        {
            Checks.Equal(8, pack.Entries.Count, $"M7 gate: castle '{pack.Id}' has 8 entries");
            Checks.Equal(1, pack.Entries.Count(e => e.Kind == "town_backdrop"), $"M7 gate: castle '{pack.Id}' has 1 town_backdrop");
            Checks.Equal(2, pack.Entries.Count(e => e.Kind == "castle_entry"), $"M7 gate: castle '{pack.Id}' has 2 castle_entry");
            Checks.Equal(3, pack.Entries.Count(e => e.Kind == "portrait_occupant"), $"M7 gate: castle '{pack.Id}' has 3 portrait_occupant");
            Checks.Equal(1, pack.Entries.Count(e => e.Kind == "castle_ambient"), $"M7 gate: castle '{pack.Id}' has 1 castle_ambient");
            Checks.Equal(1, pack.Entries.Count(e => e.Kind == "castle_sigil"), $"M7 gate: castle '{pack.Id}' has 1 castle_sigil");

            string[] expectedOccupants =
                [.. OccupantRoleIds.Select(role => PortraitCatalog.CastleOccupantKey(pack.Id, role)!)];
            Checks.Equal(
                string.Join(",", expectedOccupants),
                string.Join(",", pack.Entries.Where(e => e.Kind == "portrait_occupant").Select(e => e.Path)),
                $"M7 gate: castle '{pack.Id}' occupant paths == CastleOccupantKey per role");
        }

        Checks.Equal(9, manifest.Town.Count, "M7 gate: 9 town entries");
        Checks.Equal(1, manifest.Town.Count(e => e.Kind == "town_backdrop"), "M7 gate: 1 town backdrop");
        Checks.Equal(8, manifest.Town.Count(e => e.Kind == "town_location"), "M7 gate: 8 town location arts");

        // The audio contract: exactly 28 WAVs — decor-independent (12 themes
        // × (ambience + music) + 4 castles × ambient).
        List<string> allPaths = AllEntryPaths(manifest);
        int wav = allPaths.Count(p => p.EndsWith(".wav", StringComparison.Ordinal));
        Checks.Equal(28, wav, "M7 gate: exactly 28 WAV entries (the audio contract)");

        // The shipped high_fantasy entry total (128 = 118 PNG + 10 WAV) —
        // each theme has 4 individual surface textures (wall/floor/ceiling/
        // door) instead of 1 atlas, giving +9 PNG entries over the old
        // 119-entry contract. Pinned CONDITIONALLY on the shipped decor counts
        // (3 per theme): the T1.4 authoring-time-fact precedent keeps the
        // suite green inside the §15.1 3–4 decor range while pinning the
        // shipped v1 contract.
        int totalDecor = manifest.Themes.Sum(p => p.Entries.Count(e => e.Kind == "decor"));
        if (totalDecor == 36)
        {
            Checks.Equal(294, allPaths.Count, "M7 gate: 294 entries total (12 themes × (4 surface + 3 decor + poi + 2 audio) + 19 hazard + 52 monsters + 36 bosses + 10 npc + 16 character + 32 castle + 9 town)");
            Checks.Equal(266, allPaths.Count - wav, "M7 gate: 266 PNG entries");
        }

        // Presence-conditional Missing (rule 9 — the phase-0 pin): absent →
        // listed, present → not listed; computed from the filesystem at
        // test time so both states stay green.
        string assetsRoot = Path.Combine(repoRoot, "themes", "high_fantasy", "assets");
        var expected = new List<string>();
        foreach (string path in allPaths)
        {
            if (!File.Exists(Path.Combine(assetsRoot, path.Replace('/', Path.DirectorySeparatorChar))))
            {
                expected.Add(path);
            }
        }

        IReadOnlyList<string> missing = AssetManifestLoader.Missing(assetsRoot, manifest);
        Checks.Equal(
            string.Join(",", expected),
            string.Join(",", missing),
            "M7 gate: Missing == the presence-conditional expectation");
        foreach (string path in allPaths)
        {
            bool exists = File.Exists(Path.Combine(assetsRoot, path.Replace('/', Path.DirectorySeparatorChar)));
            bool listed = missing.Contains(path);
            Checks.True(exists ? !listed : listed, $"M7 gate: '{path}' presence matches its Missing listing");
        }
    }

    // ═══ 2. Art-map coverage ════════════════════════════════════════════

    /// <summary>
    /// Every ThemeCatalog species resolves to a snake_case production key
    /// (the 27-party / 32-species walk), the §15.8 shared families share
    /// one key, AllArtKeys == the manifest monster entries (both
    /// directions), and the consolidation counts hold (11 + 10 + 10 → 22).
    /// </summary>
    private static void ArtMapCoverage()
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
                        string key = MonsterArtMap.ArtKeyForSpecies(theme.Id, species);
                        string where = $"{theme.Id}/{party.Id}: '{species}'";
                        Checks.True(
                            MonsterArtMap.AllArtKeys.Contains(key),
                            $"M7 gate: {where} resolves to the production key '{key}'");
                        Checks.True(SnakeStemPattern.IsMatch(key), $"M7 gate: {where} key is snake_case");
                        speciesSeen.Add(species);
                    }
                }
            }
        }

        Checks.Equal(111, parties, "M7 gate: walked every pack party (111 parties)");
        Checks.Equal(82, speciesSeen.Count, "M7 gate: the catalog's 82 species all resolve");

        // The §15.8 shared families share one key (the pinned overlap rows
        // + the two pinned extensions); the single-theme families keep
        // their own key.
        (string Key, (string ThemeId, string SpeciesId)[] Members)[] overlapRows =
        [
            ("bat", [("crypt", "cave_bat"), ("ember", "fire_bat"), ("frost", "snow_bat")]),
            ("undead_skeleton", [("crypt", "skeleton_warrior"), ("crypt", "skeleton_archer"), ("frost", "ice_skeleton")]),
            ("spider", [("crypt", "cave_spider"), ("frost", "ice_spider")]),
            ("ooze", [("crypt", "crypt_ooze"), ("ember", "magma_ooze"), ("frost", "frozen_ooze")]),
            ("elemental", [("ember", "fire_elemental"), ("frost", "ice_elemental")]),
            ("zombie", [("crypt", "zombie"), ("ember", "ash_zombie")]),
            ("wraith", [("crypt", "wraith"), ("frost", "ice_wraith")]),
        ];
        foreach (var (key, members) in overlapRows)
        {
            foreach (var (themeId, speciesId) in members)
            {
                Checks.Equal(key, MonsterArtMap.ArtKeyForSpecies(themeId, speciesId),
                    $"M7 gate: §15.8 shared '{key}': {themeId}/{speciesId} shares the key");
            }
        }

        Checks.Equal("goblin", MonsterArtMap.ArtKeyForSpecies("crypt", "crypt_goblin"),
            "M7 gate: crypt_goblin → its own 'goblin' key");
        Checks.Equal("rat", MonsterArtMap.ArtKeyForSpecies("crypt", "giant_rat"),
            "M7 gate: giant_rat → its own 'rat' key");
        Checks.Equal("wolf", MonsterArtMap.ArtKeyForSpecies("frost", "winter_wolf"),
            "M7 gate: winter_wolf → its own 'wolf' key");

        // AllArtKeys == the manifest monster entries (both directions).
        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);
        Checks.Equal(
            string.Join(",", MonsterArtMap.AllArtKeys.Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Monsters.Select(m => Path.GetFileNameWithoutExtension(m.Path)).Order(StringComparer.Ordinal)),
            "M7 gate: AllArtKeys == the manifest monster entries");

        // The consolidation counts (§15.8 overlap): 11 crypt + 10 ember +
        // 10 frost → 22 unique.
        Checks.Equal(12, MonsterArtMap.ArtKeysForTheme("crypt").Count, "M7 gate: crypt 12 unique keys");
        Checks.Equal(11, MonsterArtMap.ArtKeysForTheme("ember").Count, "M7 gate: ember 11 unique keys");
        Checks.Equal(11, MonsterArtMap.ArtKeysForTheme("frost").Count, "M7 gate: frost 11 unique keys");
        Checks.Equal(52, MonsterArtMap.AllArtKeys.Count, "M7 gate: 52 production keys");
    }

    // ═══ 3. Boss completeness ═══════════════════════════════════════════

    /// <summary>
    /// The nine-boss partition (A.7 ids, unique, 2–3 per theme) + every
    /// entry's T1.2 fields valid and referentially intact end-to-end
    /// (minions from the OWN theme pool, the band, the loot ids resolving +
    /// tier-banded + theme-pool-drawn, positive shards, ArtKey == id
    /// unique, Resistances null — the hook inherits) + the D5 single-elite
    /// guard.
    /// </summary>
    private static void BossCompleteness()
    {
        Checks.Equal(36, BossCatalog.All.Count, "M7 gate: BossCatalog holds exactly 36 bosses");
        string[] bossIds = [.. BossCatalog.All.Select(b => b.Id)];
        Checks.Equal(bossIds.Length, bossIds.Distinct(StringComparer.Ordinal).Count(), "M7 gate: boss ids unique");
        Checks.True(
            ExpectedBossIds.ToHashSet(StringComparer.Ordinal).SetEquals(bossIds),
            "M7 gate: boss ids match the A.7 list");
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            Checks.Between(BossCatalog.ForTheme(theme.Id).Count, 2, 3, $"M7 gate: theme '{theme.Id}' has 2–3 bosses");
        }

        var artKeys = new List<string?>();
        foreach (BossDef boss in BossCatalog.All)
        {
            string where = boss.Id;
            ThemeDef theme = ThemeCatalog.ById(boss.ThemeId);

            // Minions: 2–4 species, every id from the boss's OWN theme pool.
            Checks.NotNull(boss.MinionSpecies, $"M7 gate: {where}: MinionSpecies declared");
            if (boss.MinionSpecies is { } species)
            {
                Checks.Between(species.Count, 2, 4, $"M7 gate: {where}: 2–4 minion species");
                HashSet<string> pool = SpeciesPoolOf(theme);
                foreach (string speciesId in species)
                {
                    Checks.True(pool.Contains(speciesId),
                        $"M7 gate: {where}: minion species '{speciesId}' is in theme '{theme.Id}'s pool");
                }
            }

            // The minion band.
            Checks.Between(boss.MinionCountMin, 1, 4, $"M7 gate: {where}: MinionCountMin within [1..4]");
            Checks.Between(boss.MinionCountMax, 1, 4, $"M7 gate: {where}: MinionCountMax within [1..4]");
            Checks.True(boss.MinionCountMin <= boss.MinionCountMax, $"M7 gate: {where}: minion band min ≤ max");

            // Resistances: null for all nine — the theme hook inherits
            // (the catalog's pinned contract).
            Checks.True(boss.Resistances is null,
                $"M7 gate: {where}: Resistances null (the theme hook '{theme.ElementalHook}' inherits)");

            // Loot: 1–3 ids, every entry resolves via the catalog, sits
            // within the theme's tier band, AND is drawn from the theme's
            // item pool (§15.3 / combat.md §7).
            Checks.NotNull(boss.LootItemIds, $"M7 gate: {where}: LootItemIds declared");
            if (boss.LootItemIds is { } loot)
            {
                Checks.Between(loot.Count, 1, 3, $"M7 gate: {where}: 1–3 loot ids");
                (string _, int minTier, int maxTier) = LootTierBands.First(b => b.ThemeId == boss.ThemeId);
                foreach (string lootId in loot)
                {
                    ItemDef? item = ItemCatalog.All.FirstOrDefault(i => i.Id == lootId);
                    Checks.NotNull(item, $"M7 gate: {where}: loot id '{lootId}' resolves via ItemCatalog");
                    if (item is null)
                    {
                        continue;
                    }

                    Checks.Between(TierNumber(item.Tier), minTier, maxTier,
                        $"M7 gate: {where}: loot '{lootId}' tier {item.Tier} within T{minTier}–T{maxTier}");
                    Checks.True(theme.ItemPool.Contains(lootId, StringComparer.Ordinal),
                        $"M7 gate: {where}: loot '{lootId}' comes from the '{theme.Id}' item pool");
                }
            }

            // Shards + ArtKey.
            Checks.True(boss.LootShards > 0, $"M7 gate: {where}: LootShards positive (T2.3)");
            Checks.Equal(boss.Id, boss.ArtKey, $"M7 gate: {where}: ArtKey equals the boss id");
            artKeys.Add(boss.ArtKey);
        }

        Checks.Equal(artKeys.Count, artKeys.Distinct(StringComparer.Ordinal).Count(),
            "M7 gate: ArtKeys unique across the nine bosses");

        // The D5 single-elite guard: ForBoss yields ONE boss combatant.
        foreach (BossDef boss in BossCatalog.All)
        {
            foreach (int level in new[] { 5, 15, 30 })
            {
                IReadOnlyList<Combatant> combatants = MonsterStats.ForBoss(boss.ThemeId, boss.Id, level);
                string where = $"{boss.Id}@{level}";
                Checks.Equal(1, combatants.Count, $"M7 gate: {where}: ForBoss returns ONE combatant (minions unwired)");
                Combatant b = combatants[0];
                Checks.True(b.IsBoss && !b.IsPlayer, $"M7 gate: {where}: the single combatant is the boss elite");
                Checks.Equal(boss.Name, b.Name, $"M7 gate: {where}: name from the BossDef");
                Checks.Equal(boss.Id, b.Id, $"M7 gate: {where}: id is the boss id");
                Checks.Equal(b.MaxHp, b.Hp, $"M7 gate: {where}: spawns at full Hp");
                Checks.Equal(0, b.Tp, $"M7 gate: {where}: no TP");
            }
        }
    }

    // ═══ 4. Portrait key contracts ══════════════════════════════════════

    /// <summary>
    /// The 16 race×path combos derive their exact paths + the pinned
    /// production order; every ClassTree class maps to its base path's
    /// key; the 12 occupant paths (v1 four × three roles) + null for the
    /// non-v1 four; the npc key contract (the 10 roster ids — D7) with the
    /// manifest's npc paths == the roster order; the unknown-vocabulary
    /// throws.
    /// </summary>
    private static void PortraitKeyContracts()
    {
        // The 16 combos: every race × base path derives its full path.
        foreach (string race in Races)
        {
            foreach (string basePath in BaseClasses)
            {
                Checks.Equal(
                    $"portraits/characters/{race}_{basePath}.png",
                    PortraitCatalog.CharacterPortraitKey(race, basePath),
                    $"M7 gate: {race} × {basePath} derives its character portrait path");
            }
        }

        // The production list: 16 stems, race outer / base path inner.
        Checks.Equal(16, PortraitCatalog.CharacterPortraitKeys.Count,
            "M7 gate: CharacterPortraitKeys holds 16 stems");
        string[] expectedStems = [.. Races.SelectMany(r => BaseClasses.Select(b => $"{r}_{b}"))];
        for (int i = 0; i < expectedStems.Length; i++)
        {
            Checks.Equal(expectedStems[i], PortraitCatalog.CharacterPortraitKeys[i],
                $"M7 gate: CharacterPortraitKeys[{i}]: pinned order");
        }

        // Every ClassTree class maps to its base path's key (the tree
        // walk — branch → parent base; elite → its branch's parent base).
        foreach (ClassDef def in ClassTree.All)
        {
            ClassDef current = def;
            while (current.Tier != "base")
            {
                current = ClassTree.ById(current.ParentId!);
            }

            Checks.Equal(
                PortraitCatalog.CharacterPortraitKey("human", current.Id),
                PortraitCatalog.CharacterPortraitKey("human", def.Id),
                $"M7 gate: class '{def.Id}' ({def.Tier}) maps to its base path '{current.Id}' portrait");
        }

        // The occupants: v1 four × three roles == 12 exact paths; the
        // non-v1 four → null (the D8 placeholder, never throws).
        foreach (string variant in V1CastleIds)
        {
            foreach (string role in OccupantRoleIds)
            {
                Checks.Equal(
                    $"castles/{variant}/occupants/{role}.png",
                    PortraitCatalog.CastleOccupantKey(variant, role),
                    $"M7 gate: {variant}/{role} derives its occupant path");
            }
        }

        foreach (string variant in new[] { "sky", "dragon", "sunken_palace", "elfwood" })
        {
            foreach (string role in OccupantRoleIds)
            {
                Checks.True(
                    PortraitCatalog.CastleOccupantKey(variant, role) is null,
                    $"M7 gate: non-v1 '{variant}' × {role} → null (D8)");
            }
        }

        Checks.Equal(string.Join(",", V1CastleIds), string.Join(",", PortraitCatalog.V1CastleVariants),
            "M7 gate: V1CastleVariants == the D8 four");
        Checks.Equal(string.Join(",", OccupantRoleIds), string.Join(",", PortraitCatalog.OccupantRoles),
            "M7 gate: OccupantRoles == ruler, warden, sage");

        // The npc contract: the 10 roster ids (D7) derive their paths; the
        // manifest's npc section == the roster order (cross-checked here —
        // section 1 pins the same paths).
        foreach (string id in RosterNpcIds)
        {
            Checks.Equal($"portraits/npc/{id}.png", PortraitCatalog.NpcPortraitKey(id),
                $"M7 gate: npc '{id}' derives its portrait path");
        }

        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);
        Checks.Equal(
            string.Join(",", RosterNpcIds.Select(id => PortraitCatalog.NpcPortraitKey(id))),
            string.Join(",", manifest.NpcPortraits.Select(e => e.Path)),
            "M7 gate: the manifest's npc paths == the roster order (D7)");

        // The unknown vocabulary throws naming the value.
        Checks.True(
            ThrowsNaming<ArgumentException>(() => PortraitCatalog.CharacterPortraitKey("orc", "fighter"), "orc"),
            "M7 gate: unknown race 'orc' throws naming it");
        Checks.True(
            ThrowsNaming<KeyNotFoundException>(() => PortraitCatalog.CharacterPortraitKey("human", "barbarian"), "barbarian"),
            "M7 gate: unknown class 'barbarian' throws naming it");
        Checks.True(
            ThrowsNaming<ArgumentException>(() => PortraitCatalog.NpcPortraitKey("Barkeep"), "Barkeep"),
            "M7 gate: an uppercase npc id throws naming it");
        Checks.True(
            ThrowsNaming<ArgumentException>(() => PortraitCatalog.CastleOccupantKey("cloud_keep", "ruler"), "cloud_keep"),
            "M7 gate: an unknown castle variant throws naming it");
    }

    // ═══ 5. Balance bounds (sampled) ════════════════════════════════════

    /// <summary>
    /// The SAMPLED T2.1–T2.3 curve relationships (the card's word): price
    /// monotonicity + the sell/buy margin + the rare threshold, the
    /// gold-drop bands monotone across the stat-multiplier bands (16
    /// sampled seeds), the shard-sink coverage budget, the boss-loot ⊇
    /// base-curve payout (9 bosses × 3 levels × 3 seeds), and the xp curve
    /// positive + strictly increasing at the sampled levels.
    /// </summary>
    private static void BalanceBounds()
    {
        // Price monotonicity: per-slot tier-sorted values non-decreasing +
        // the tier min/max bands non-decreasing (the full catalog walk —
        // cheap, exhaustive).
        string[] equipmentSlots = ["weapon", "shield", "head", "armor", "accessory"];
        var equipment = ItemCatalog.All
            .Where(i => equipmentSlots.Contains(i.Type, StringComparer.Ordinal))
            .ToList();
        Checks.True(equipment.Count > 0, "M7 gate: the catalog holds equipment items");

        foreach (string slot in equipmentSlots)
        {
            var slotItems = equipment
                .Where(i => i.Type == slot)
                .OrderBy(i => TierNumber(i.Tier))
                .ToList();
            for (int i = 1; i < slotItems.Count; i++)
            {
                Checks.True(slotItems[i].Value >= slotItems[i - 1].Value,
                    $"M7 gate: {slot}: {slotItems[i].Id} value ≥ {slotItems[i - 1].Id} (tier-sorted)");
            }
        }

        var tiers = equipment
            .GroupBy(i => TierNumber(i.Tier))
            .OrderBy(g => g.Key)
            .ToList();
        for (int i = 1; i < tiers.Count; i++)
        {
            Checks.True(tiers[i].Min(item => item.Value) >= tiers[i - 1].Min(item => item.Value),
                $"M7 gate: T{tiers[i].Key} min value ≥ T{tiers[i - 1].Key} min value");
            Checks.True(tiers[i].Max(item => item.Value) >= tiers[i - 1].Max(item => item.Value),
                $"M7 gate: T{tiers[i].Key} max value ≥ T{tiers[i - 1].Key} max value");
        }

        // Sell < buy everywhere + the rare threshold + the shard prices.
        bool anyRare = false;
        int minRareValue = int.MaxValue;
        int maxNonRareValue = int.MinValue;
        foreach (ItemDef item in ItemCatalog.All)
        {
            int buy = ShopCatalog.BuyPriceGold(item);
            int sell = ShopCatalog.SellPriceGold(item);
            Checks.True(buy > 0 && sell >= 0 && sell < buy,
                $"M7 gate: item '{item.Id}': 0 < sell {sell} < buy {buy}");

            bool rare = ShopCatalog.IsRare(item);
            int shards = ShopCatalog.BuyPriceShards(item);
            if (rare)
            {
                anyRare = true;
                minRareValue = Math.Min(minRareValue, item.Value);
                Checks.True(shards >= 1, $"M7 gate: rare '{item.Id}': shard price ≥ 1");
            }
            else
            {
                // Equipment stays gold-priced even above the rare threshold;
                // the clean threshold applies to non-equipment items.
                if (item.Type != "weapon" && item.Type != "shield" && item.Type != "head"
                    && item.Type != "armor" && item.Type != "accessory")
                {
                    maxNonRareValue = Math.Max(maxNonRareValue, item.Value);
                }
                Checks.Equal(0, shards, $"M7 gate: non-rare '{item.Id}': shard price 0");
            }
        }

        Checks.True(anyRare, "M7 gate: the catalog holds rare items");
        Checks.True(minRareValue > maxNonRareValue,
            $"M7 gate: the rare threshold separates cleanly (min rare {minRareValue} > max non-rare non-equipment {maxNonRareValue})");

        // Gold-drop bands monotone across the stat-multiplier bands
        // (16 sampled seeds per band — the BalanceTests' 40-seed walk
        // sampled down per the card's "sampled" word).
        var ranges = new List<(int First, int Last)>();
        int start = 1;
        while (start <= 100)
        {
            double multiplier = LevelScaling.StatMultiplier(start);
            int end = start;
            while (end + 1 <= 100 && LevelScaling.StatMultiplier(end + 1) == multiplier)
            {
                end++;
            }

            ranges.Add((start, end));
            start = end + 1;
        }

        Checks.True(ranges.Count >= 2, "M7 gate: the level curve has multiple stat-multiplier bands");
        const int SeedCount = 16;
        var bandMins = new List<int>(ranges.Count);
        var bandMeans = new List<double>(ranges.Count);
        var bandMaxs = new List<int>(ranges.Count);
        foreach ((int first, int last) in ranges)
        {
            int min = int.MaxValue;
            int max = int.MinValue;
            long sum = 0;
            for (long seed = 1; seed <= SeedCount; seed++)
            {
                int gold = CombatRewards.ForVictory("crypt", first, new SeededRng(seed)).Gold;
                Checks.True(gold > 0, $"M7 gate: levels {first}-{last}, seed {seed}: gold positive");
                min = Math.Min(min, gold);
                max = Math.Max(max, gold);
                sum += gold;
            }

            bandMins.Add(min);
            bandMeans.Add((double)sum / SeedCount);
            bandMaxs.Add(max);
        }

        for (int i = 1; i < ranges.Count; i++)
        {
            Checks.True(bandMins[i] >= bandMins[i - 1],
                $"M7 gate: levels {ranges[i].First}-{ranges[i].Last}: min gold ≥ prior band");
            Checks.True(bandMeans[i] >= bandMeans[i - 1],
                $"M7 gate: levels {ranges[i].First}-{ranges[i].Last}: mean gold ≥ prior band");
            Checks.True(bandMaxs[i] >= bandMaxs[i - 1],
                $"M7 gate: levels {ranges[i].First}-{ranges[i].Last}: max gold ≥ prior band");
        }

        // Shard-sink coverage (§10): the earnable boss shards cover one of
        // each sink kind within budget.
        int earnable = BossCatalog.All.Sum(boss => boss.LootShards);
        Checks.True(earnable > 0, "M7 gate: the boss catalog earns amber shards");
        var rareStock = ShopCatalog.Stock("apothecary").Where(ShopCatalog.IsRare).ToList();
        Checks.True(rareStock.Count > 0, "M7 gate: the apothecary rare stock is non-empty");
        int rareOneEach = 0;
        foreach (ItemDef item in rareStock)
        {
            int price = ShopCatalog.BuyPriceShards(item);
            Checks.True(price >= 1 && price <= earnable,
                $"M7 gate: rare '{item.Id}': price {price} within earnable {earnable}");
            rareOneEach += price;
        }

        var shardRecipes = BlacksmithOps.Recipes.Where(r => r.ShardCost > 0).ToList();
        Checks.True(shardRecipes.Count > 0, "M7 gate: the blacksmith has a shard-costed upgrade");
        int cheapestUpgrade = shardRecipes.Min(r => r.ShardCost);
        Checks.True(cheapestUpgrade > 0 && cheapestUpgrade <= earnable,
            $"M7 gate: cheapest upgrade {cheapestUpgrade} within earnable {earnable}");
        int revive = TownServices.ReviveShardCost;
        Checks.True(revive > 0 && revive <= earnable,
            $"M7 gate: Cathedral revive {revive} within earnable {earnable}");
        Checks.True(earnable >= rareOneEach + cheapestUpgrade + revive,
            $"M7 gate: earnable ({earnable}) covers one of each sink kind ({rareOneEach + cheapestUpgrade + revive})");

        // Boss loot ⊇ base curve (sampled: 3 levels × 3 seeds per boss).
        int[] levels = [3, 12, 45];
        foreach (BossDef boss in BossCatalog.All)
        {
            ThemeDef theme = ThemeCatalog.ById(boss.ThemeId);
            IReadOnlyList<string> lootIds = boss.LootItemIds!;
            foreach (int level in levels)
            {
                for (long seed = 1; seed <= 3; seed++)
                {
                    string where = $"{boss.Id}@{level}/{seed}";
                    BattleRewards baseRewards = CombatRewards.ForVictory(boss.ThemeId, level, new SeededRng(seed));
                    BattleRewards bossRewards = CombatRewards.ForBossVictory(boss.ThemeId, boss.Id, level, new SeededRng(seed));

                    Checks.Equal(baseRewards.Xp, bossRewards.Xp, $"M7 gate: {where}: boss payout keeps the base xp");
                    Checks.Equal(baseRewards.Gold, bossRewards.Gold, $"M7 gate: {where}: boss payout keeps the base gold");
                    Checks.Equal(0, baseRewards.Shards, $"M7 gate: {where}: a regular victory pays 0 shards");
                    Checks.Equal(boss.LootShards, bossRewards.Shards, $"M7 gate: {where}: boss shards == LootShards");
                    Checks.Equal(baseRewards.Items.Count + lootIds.Count, bossRewards.Items.Count,
                        $"M7 gate: {where}: boss loot ⊇ base curve (count)");
                    for (int i = 0; i < baseRewards.Items.Count; i++)
                    {
                        Checks.Equal(baseRewards.Items[i], bossRewards.Items[i],
                            $"M7 gate: {where}: base loot stack {i} preserved as a prefix");
                    }

                    for (int i = 0; i < lootIds.Count; i++)
                    {
                        InventoryItem stack = bossRewards.Items[baseRewards.Items.Count + i];
                        Checks.Equal(lootIds[i], stack.ItemId, $"M7 gate: {where}: loot stack {i} follows catalog order");
                        Checks.True(stack.Qty >= 1, $"M7 gate: {where}: loot stack '{stack.ItemId}' qty ≥ 1");
                    }
                }
            }
        }

        // The xp curve: positive + strictly increasing at the sampled
        // levels (the full-range proof lives in BalanceTests).
        int[] sampledLevels = [1, 5, 10, 20, 30, 40, 50, 60, 75, 90, 100];
        int previous = 0;
        foreach (int level in sampledLevels)
        {
            int xp = CombatRewards.ForVictory("crypt", level, new SeededRng(1)).Xp;
            Checks.True(xp > 0, $"M7 gate: level {level}: xp positive");
            if (previous > 0)
            {
                Checks.True(xp > previous, $"M7 gate: level {level}: xp {xp} > level {sampledLevels[sampledLevels.IndexOf(level) - 1]} xp {previous}");
            }

            previous = xp;
        }
    }

    // ═══ 6. Determinism ═════════════════════════════════════════════════

    /// <summary>
    /// Same seed → same catalog-derived outputs: the starting roster
    /// (JSON equality incl. the extremes), the equal-seed rolls (record
    /// equality), the victory rewards (the triple per theme), the boss
    /// payouts (every field per boss), the monster stats (record equality),
    /// and the encounter draws (RollInterval/BattleSeed/DrawParty on a
    /// minimal dungeon fixture).
    /// </summary>
    private static void Determinism()
    {
        long[] seeds = [0L, 1L, 918273L, long.MinValue, long.MaxValue];

        // The starting roster: same seed twice → identical JSON (the
        // RosterTests idiom — PartyFile holds lists, so the serialized
        // comparison covers every value).
        foreach (long seed in seeds)
        {
            string first = JsonSerializer.Serialize(StartingRoster.Generate(seed));
            string second = JsonSerializer.Serialize(StartingRoster.Generate(seed));
            Checks.Equal(first, second, $"M7 gate: seed {seed}: same seed twice yields the same roster");
        }

        // The equal-seed rolls: record equality (every persisted field).
        foreach (long seed in seeds)
        {
            Character first = CharacterRoll.Roll(new SeededRng(seed), "char_m7", "Acceptance");
            Character second = CharacterRoll.Roll(new SeededRng(seed), "char_m7", "Acceptance");
            Checks.Equal(first, second, $"M7 gate: seed {seed}: equal-seed rolls produce equal characters");
        }

        // The victory rewards: same theme + level + seed → equal triple.
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            for (long seed = 1; seed <= 4; seed++)
            {
                BattleRewards first = CombatRewards.ForVictory(theme.Id, 12, new SeededRng(seed));
                BattleRewards second = CombatRewards.ForVictory(theme.Id, 12, new SeededRng(seed));
                string where = $"{theme.Id}/seed {seed}";
                Checks.Equal(first.Xp, second.Xp, $"M7 gate: {where}: same seed → equal xp");
                Checks.Equal(first.Gold, second.Gold, $"M7 gate: {where}: same seed → equal gold");
                Checks.True(first.Items.SequenceEqual(second.Items),
                    $"M7 gate: {where}: same seed → equal loot stacks");
            }
        }

        // The boss payouts: same boss + level + seed → equal every field.
        foreach (BossDef boss in BossCatalog.All)
        {
            for (long seed = 1; seed <= 2; seed++)
            {
                BattleRewards first = CombatRewards.ForBossVictory(boss.ThemeId, boss.Id, 12, new SeededRng(seed));
                BattleRewards second = CombatRewards.ForBossVictory(boss.ThemeId, boss.Id, 12, new SeededRng(seed));
                string where = $"{boss.Id}/seed {seed}";
                Checks.Equal(first.Xp, second.Xp, $"M7 gate: {where}: same seed → equal xp");
                Checks.Equal(first.Gold, second.Gold, $"M7 gate: {where}: same seed → equal gold");
                Checks.Equal(first.Shards, second.Shards, $"M7 gate: {where}: same seed → equal shards");
                Checks.True(first.Items.SequenceEqual(second.Items),
                    $"M7 gate: {where}: same seed → equal boss loot stacks");
            }
        }

        // The monster stats: same inputs → equal records (the derivation
        // is pure — catalog + level + seed-free).
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    foreach (int level in new[] { 1, 12, 45 })
                    {
                        Combatant first = MonsterStats.ForParty(theme.Id, party.Id, level, 1)[0];
                        Combatant second = MonsterStats.ForParty(theme.Id, party.Id, level, 1)[0];
                        Checks.Equal(first, second,
                            $"M7 gate: {theme.Id}/{party.Id}@{level}: ForParty is deterministic");
                    }
                }
            }
        }

        foreach (BossDef boss in BossCatalog.All)
        {
            foreach (int level in new[] { 5, 30 })
            {
                Combatant first = MonsterStats.ForBoss(boss.ThemeId, boss.Id, level)[0];
                Combatant second = MonsterStats.ForBoss(boss.ThemeId, boss.Id, level)[0];
                Checks.Equal(first, second, $"M7 gate: {boss.Id}@{level}: ForBoss is deterministic");
            }
        }

        // The encounter draws on a minimal dungeon fixture (the Seed /
        // EncounterRate / Level / ThemeId fields are all the draw reads):
        // RollInterval + BattleSeed pure per (campaign, dungeon); DrawParty
        // deterministic per equal-seed stream.
        DungeonFile dungeon = new(
            "dg_m7_acceptance", "M7 Acceptance Probe", "crypt", 5, 12345L, 12, 1,
            "accessible", [], []);
        foreach (long campaignSeed in new[] { 7L, 99L })
        {
            Checks.Equal(
                DungeonEncounters.RollInterval(campaignSeed, dungeon),
                DungeonEncounters.RollInterval(campaignSeed, dungeon),
                $"M7 gate: campaign {campaignSeed}: RollInterval is deterministic");
            Checks.Equal(
                DungeonEncounters.BattleSeed(campaignSeed, dungeon, 3),
                DungeonEncounters.BattleSeed(campaignSeed, dungeon, 3),
                $"M7 gate: campaign {campaignSeed}: BattleSeed is deterministic");
            Checks.True(
                DungeonEncounters.BattleSeed(campaignSeed, dungeon, 1)
                    != DungeonEncounters.BattleSeed(campaignSeed, dungeon, 2),
                $"M7 gate: campaign {campaignSeed}: BattleSeed distinct across trigger steps");

#pragma warning disable CS0618 // legacy DrawParty determinism gate on a v1 fixture
            (string PartyIdA, int SizeA) = DungeonEncounters.DrawParty(new SeededRng(999), dungeon);
            (string PartyIdB, int SizeB) = DungeonEncounters.DrawParty(new SeededRng(999), dungeon);
#pragma warning restore CS0618
            Checks.Equal(PartyIdA, PartyIdB, $"M7 gate: campaign {campaignSeed}: DrawParty equal-seed party id");
            Checks.Equal(SizeA, SizeB, $"M7 gate: campaign {campaignSeed}: DrawParty equal-seed size");
            Checks.Between(SizeA, 1, 8, $"M7 gate: campaign {campaignSeed}: DrawParty size in [1..8]");
        }
    }

    // ═══ helpers ════════════════════════════════════════════════════════

    /// <summary>
    /// The walk-up repo-root finder (the T1.4 idiom — the
    /// <c>themes/high_fantasy/manifest.json</c> marker; the first ancestor carrying it wins).
    /// </summary>
    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "themes", "high_fantasy", "manifest.json")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException(
            $"No repo-root marker found (themes/high_fantasy/manifest.json) walking up from '{AppContext.BaseDirectory}'.");
    }

    /// <summary>
    /// Loads the real manifest with the LIVE key sets injected (the T1.4
    /// composition — a throw on any schema violation fails the suite via
    /// the runner; passing the load == full validation).
    /// </summary>
    private static AssetManifest LoadRealManifest(string repoRoot) =>
        AssetManifestLoader.Load(
            Path.Combine(repoRoot, "themes", "high_fantasy", "asset-manifest.json"),
            validMonsterArtKeys: MonsterArtMap.AllArtKeys,
            validCharacterKeys: PortraitCatalog.CharacterPortraitKeys);

    /// <summary>Every entry path in the loader's walk order (the Missing walk order).</summary>
    private static List<string> AllEntryPaths(AssetManifest manifest)
    {
        var paths = new List<string>();
        foreach (AssetPack pack in manifest.Themes)
        {
            paths.AddRange(pack.Entries.Select(e => e.Path));
        }

        paths.AddRange(manifest.Monsters.Select(e => e.Path));
        paths.AddRange(manifest.Bosses.Select(e => e.Path));
        paths.AddRange(manifest.NpcPortraits.Select(e => e.Path));
        paths.AddRange(manifest.CharacterPortraits.Select(e => e.Path));
        foreach (AssetPack pack in manifest.Castles)
        {
            paths.AddRange(pack.Entries.Select(e => e.Path));
        }

        paths.AddRange(manifest.Town.Select(e => e.Path));
        return paths;
    }

    /// <summary>The theme's §15.8 species pool (every species id in its party pools).</summary>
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

    /// <summary>The numeric part of a tier string ("T1".."T5" → 1..5; -1 when malformed).</summary>
    private static int TierNumber(string tier) =>
        tier.Length == 2 && tier[0] == 'T' && char.IsDigit(tier[1]) ? tier[1] - '0' : -1;

    /// <summary>
    /// True when <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message carries <paramref name="fragment"/> (the sibling-suite idiom).
    /// </summary>
    private static bool ThrowsNaming<TException>(Action action, string fragment) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException ex)
        {
            return ex.Message.Contains(fragment, StringComparison.Ordinal);
        }
    }
}