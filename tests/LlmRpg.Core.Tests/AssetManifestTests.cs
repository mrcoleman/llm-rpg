using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Tests;

// T0.1 suite — the asset-manifest loader + validator (M7; spec §15.1/§15.2,
// §15.7 pack layouts; D1/D2/D9). Every T0.1/T1.3 test runs on a Guid-named
// temp root under Path.GetTempPath()/opencode (created + cleaned per
// section) — the real data dir is NEVER touched; the T1.4 appended
// sections read the REAL themes/high_fantasy/asset-manifest.json READ-ONLY (the
// walk-up repo-root finder; never write — see FindRepoRoot). The "asset
// files" for the Missing checks are EMPTY placeholder files under the temp
// root (never binary assets — D1: binaries are owner-supplied; the
// placeholder path stays green). The 16-combo character-key rule is pinned
// via injected key sets (orchestrator pin 2); the real PortraitCatalog
// landed with T1.3. The loader's boss/theme id checks reference the LIVE
// BossCatalog/ThemeCatalog (invariant assertions, never magic outputs).

/// <summary>
/// T0.1 suite — the asset-manifest loader + validator (spec §15.1/§15.2,
/// §15.7 pack layouts; D1/D2/D9). Checks: a minimal valid fixture
/// round-trips; the pinned JSON shape parses into the documented records;
/// version ≠ 1 throws; unknown theme/castle/boss ids throw (including
/// "sky" as a castle id — a valid CastleCatalog variant but NOT a v1
/// manifest id); duplicate paths throw; non-snake_case paths throw (several
/// variants); an unknown kind throws; the extension whitelist holds per
/// kind (D3); injected monster-art/character key sets enforce ⊆ (null sets
/// = shape-only mode); <see cref="AssetManifestLoader.Missing"/> lists
/// absent files in manifest order and returns empty when all are present;
/// determinism (same file → structurally equal manifests); malformed JSON +
/// nonexistent file throw.
/// </summary>
public static class AssetManifestTests
{
    // The D7 16-combo character-key vocabulary (test-side mirror: races ×
    // base classes — StartingRoster's internal sets; the real
    // PortraitCatalog landed with T1.3).
    private static readonly string[] Races = ["human", "elf", "dwarf", "halfling"];
    private static readonly string[] BaseClasses = ["fighter", "mage", "acolyte", "rogue"];
    private static readonly string[] SixteenCombos =
        [.. Races.SelectMany(r => BaseClasses.Select(b => $"{r}_{b}"))];

    // The D8 v1 manifest castle ids (test-side mirror of the loader's
    // constant block — CastleCatalog carries eight variants, but only these
    // four ship in v1).
    private static readonly string[] V1CastleIds = ["royal", "fairy", "witch", "obsidian"];

    // T1.3 mirrors (PortraitCatalog key derivation): the M3 roster ids
    // (D7 — the roster is 10 ids, the spec's "12+" was a draft count)
    // and the §15.6 occupant roles.
    private static readonly string[] RosterNpcIds =
    [
        "guildmaster", "innkeeper", "inn_patron", "barkeep", "drunkard",
        "veteran_patron", "priest", "castle_ruler", "castle_warden", "castle_sage",
    ];
    private static readonly string[] OccupantRoleIds = ["ruler", "warden", "sage"];

    // The manifest contract's snake_case stem rule (AssetManifestLoader —
    // the NpcPortraitKey validation idiom).
    private static readonly Regex SnakeStemPattern = new("^[a-z0-9]+(?:_[a-z0-9]+)*$");

    /// <summary>
    /// The pinned manifest JSON shape (orchestrator pin 1) verbatim — the
    /// contract T1.4 authors against. Hand-written on purpose: this test
    /// pins the JSON contract independently of the loader's own record
    /// serialization. The royal castle pack carries a <c>town_backdrop</c>
    /// entry per the pin's note (castle packs reuse town_backdrop for the
    /// pack backdrop; T1.4 composes).
    /// </summary>
    private const string PinnedManifestJson = """
    {
      "version": 1,
      "themes": [
        { "id": "crypt", "entries": [
          { "kind": "tileset", "path": "themes/crypt/tileset.png" },
          { "kind": "decor", "path": "themes/crypt/decor_bones.png" },
          { "kind": "ambience", "path": "themes/crypt/ambience.wav" },
          { "kind": "music", "path": "themes/crypt/music.wav" } ] }
      ],
      "monsters": [ { "kind": "monster_art", "path": "monsters/goblin.png" } ],
      "bosses": [ { "kind": "boss_art", "path": "bosses/skeleton_warlord.png" } ],
      "npc_portraits": [ { "kind": "portrait_npc", "path": "portraits/npc/barkeep.png" } ],
      "character_portraits": [ { "kind": "portrait_character", "path": "portraits/characters/human_fighter.png" } ],
      "castles": [
        { "id": "royal", "entries": [
          { "kind": "town_backdrop", "path": "castles/royal/backdrop.png" },
          { "kind": "castle_entry", "path": "castles/royal/exterior.png" },
          { "kind": "portrait_occupant", "path": "castles/royal/occupants/ruler.png" },
          { "kind": "castle_ambient", "path": "castles/royal/ambient.wav" },
          { "kind": "castle_sigil", "path": "castles/royal/sigil.png" } ] }
      ],
      "town": [
        { "kind": "town_backdrop", "path": "town/town_backdrop.png" },
        { "kind": "town_location", "path": "town/locations/blacksmith.png" } ]
    }
    """;

    public static void Run()
    {
        CheckMinimalValidFixture();
        CheckPinnedShapeFixture();
        CheckVersion();
        CheckThemeIds();
        CheckCastleIds();
        CheckBossIds();
        CheckDuplicatePaths();
        CheckPathShape();
        CheckKindVocabulary();
        CheckInjectedKeySets();
        CheckMissing();
        CheckDeterminism();
        CheckMalformedInput();

        // T1.3 — PortraitCatalog key derivation (appended sections; the
        // 13 T0.1 checks above are untouched).
        CheckCharacterPortraitKeys();
        CheckNpcPortraitKeys();
        CheckCastleOccupantKeys();
        CheckPortraitDeterminism();

        // T1.4 — the real manifest (appended sections; the 17 sections
        // above are untouched). The real themes/high_fantasy/asset-manifest.json is the
        // authoritative krea2 generation file list (D1) — these checks pin
        // it against the LIVE catalogs (T1.1 MonsterArtMap / T1.2
        // BossCatalog / T1.3 PortraitCatalog) and the repo's assets/ root
        // via the walk-up finder (FindRepoRoot).
        CheckRealManifestLoads();
        CheckRealManifestIdSets();
        CheckRealManifestCounts();
        CheckRealManifestMissingPresenceConditional();
        CheckRealManifestPathHygiene();
        CheckRealManifestDeterminism();
        CheckRealPortraitAlphaChannels();
    }

    /// <summary>
    /// The minimal valid manifest — version 1 + every section empty: the
    /// schema rules hold vacuously and it round-trips through Load.
    /// </summary>
    private static void CheckMinimalValidFixture()
    {
        string root = NewTempRoot();
        try
        {
            AssetManifest minimal = new(
                Version: 1, Themes: [], Monsters: [], Bosses: [],
                NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []);
            string path = WriteManifest(root, minimal);

            AssetManifest loaded = AssetManifestLoader.Load(path);
            Checks.Equal(1, loaded.Version, "minimal fixture: Version == 1");
            Checks.Equal(0, loaded.Themes.Count, "minimal fixture: themes empty");
            Checks.Equal(0, loaded.Monsters.Count, "minimal fixture: monsters empty");
            Checks.Equal(0, loaded.Bosses.Count, "minimal fixture: bosses empty");
            Checks.Equal(0, loaded.NpcPortraits.Count, "minimal fixture: npc_portraits empty");
            Checks.Equal(0, loaded.CharacterPortraits.Count, "minimal fixture: character_portraits empty");
            Checks.Equal(0, loaded.Castles.Count, "minimal fixture: castles empty");
            Checks.Equal(0, loaded.Town.Count, "minimal fixture: town empty");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// The pinned JSON shape (hand-written literal) parses into the
    /// documented records — kinds, paths and pack ids in pinned order, with
    /// the catalog-id invariants checked against the LIVE catalogs.
    /// </summary>
    private static void CheckPinnedShapeFixture()
    {
        string root = NewTempRoot();
        try
        {
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "asset-manifest.json");
            File.WriteAllText(path, PinnedManifestJson);

            AssetManifest manifest = AssetManifestLoader.Load(path);

            Checks.Equal(1, manifest.Version, "pinned shape: Version == 1");

            // Theme pack: crypt, 4 entries in pinned order.
            Checks.Equal(1, manifest.Themes.Count, "pinned shape: one theme pack");
            AssetPack crypt = manifest.Themes[0];
            Checks.Equal("crypt", crypt.Id, "pinned shape: theme pack id");
            Checks.Equal(4, crypt.Entries.Count, "pinned shape: crypt pack has 4 entries");
            Checks.Equal(
                "tileset,decor,ambience,music",
                string.Join(",", crypt.Entries.Select(e => e.Kind)),
                "pinned shape: crypt entry kinds in order");
            Checks.Equal(
                "themes/crypt/tileset.png,themes/crypt/decor_bones.png,themes/crypt/ambience.wav,themes/crypt/music.wav",
                string.Join(",", crypt.Entries.Select(e => e.Path)),
                "pinned shape: crypt entry paths");

            Checks.Equal(1, manifest.Monsters.Count, "pinned shape: one monster entry");
            Checks.Equal("monster_art", manifest.Monsters[0].Kind, "pinned shape: monster kind");
            Checks.Equal("monsters/goblin.png", manifest.Monsters[0].Path, "pinned shape: monster path");

            // Catalog invariants (not magic outputs): the theme id resolves
            // in the live ThemeCatalog; the boss stem resolves in the live
            // BossCatalog (the boss id IS the file stem).
            Checks.True(
                ThemeCatalog.V1.Any(t => t.Id == crypt.Id),
                "pinned shape: theme id resolves in ThemeCatalog.V1");
            string bossStem = Path.GetFileNameWithoutExtension(manifest.Bosses[0].Path);
            Checks.True(
                BossCatalog.All.Any(b => b.Id == bossStem),
                $"pinned shape: boss stem '{bossStem}' resolves in BossCatalog.All");

            Checks.Equal("portrait_npc", manifest.NpcPortraits[0].Kind, "pinned shape: npc portrait kind");
            Checks.Equal("portraits/npc/barkeep.png", manifest.NpcPortraits[0].Path, "pinned shape: npc portrait path");
            Checks.Equal("portrait_character", manifest.CharacterPortraits[0].Kind, "pinned shape: character portrait kind");
            Checks.Equal(
                "portraits/characters/human_fighter.png",
                manifest.CharacterPortraits[0].Path,
                "pinned shape: character portrait path");

            // Castle pack: royal + the kinds T1.4 composes (town_backdrop
            // backdrop + castle_* entries).
            Checks.Equal(1, manifest.Castles.Count, "pinned shape: one castle pack");
            AssetPack royal = manifest.Castles[0];
            Checks.Equal("royal", royal.Id, "pinned shape: castle pack id");
            Checks.True(
                V1CastleIds.Contains(royal.Id, StringComparer.Ordinal),
                "pinned shape: castle id is a v1 id (D8)");
            Checks.Equal(5, royal.Entries.Count, "pinned shape: royal pack has 5 entries");
            Checks.Equal(
                "town_backdrop,castle_entry,portrait_occupant,castle_ambient,castle_sigil",
                string.Join(",", royal.Entries.Select(e => e.Kind)),
                "pinned shape: royal entry kinds in order");

            Checks.Equal(2, manifest.Town.Count, "pinned shape: two town entries");
            Checks.Equal(
                "town_backdrop,town_location",
                string.Join(",", manifest.Town.Select(e => e.Kind)),
                "pinned shape: town entry kinds");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>Version ≠ 1 throws ArgumentException naming the version (pin 4).</summary>
    private static void CheckVersion()
    {
        string root = NewTempRoot();
        try
        {
            foreach (int version in new[] { 0, 2 })
            {
                string path = WriteManifest(root, new AssetManifest(
                    Version: version, Themes: [], Monsters: [], Bosses: [],
                    NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
                Checks.True(
                    ThrowsNaming<ArgumentException>(
                        () => AssetManifestLoader.Load(path),
                        version.ToString(CultureInfo.InvariantCulture)),
                    $"version {version} throws ArgumentException naming it");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Theme ids: every live <see cref="ThemeCatalog.V1"/> id is accepted; a
    /// known post-v1 id (§15.7: gloomwood) throws naming it.
    /// </summary>
    private static void CheckThemeIds()
    {
        string root = NewTempRoot();
        try
        {
            foreach (ThemeDef theme in ThemeCatalog.V1)
            {
                string path = WriteManifest(root, new AssetManifest(
                    Version: 1,
                    Themes: [new AssetPack(theme.Id, [])],
                    Monsters: [], Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
                AssetManifest loaded = AssetManifestLoader.Load(path);
                Checks.Equal(theme.Id, loaded.Themes[0].Id, $"theme id '{theme.Id}' is accepted");
            }

            string gloomwood = WriteManifest(root, new AssetManifest(
                Version: 1,
                Themes: [new AssetPack("gloomwood", [])],
                Monsters: [], Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            Checks.True(
                ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(gloomwood), "gloomwood"),
                "unknown theme id 'gloomwood' throws ArgumentException naming it");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Castle ids: the D8 v1 four load; the other CastleCatalog variants
    /// ("sky" included — pin 3) throw naming the id.
    /// </summary>
    private static void CheckCastleIds()
    {
        string root = NewTempRoot();
        try
        {
            var v1Packs = new List<AssetPack>();
            foreach (string id in V1CastleIds)
            {
                v1Packs.Add(new AssetPack(id, []));
            }

            string allV1 = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [], Monsters: [], Bosses: [], NpcPortraits: [],
                CharacterPortraits: [], Castles: v1Packs, Town: []));
            AssetManifest loaded = AssetManifestLoader.Load(allV1);
            Checks.Equal(4, loaded.Castles.Count, "all four v1 castle ids load in one manifest");

            foreach (string id in new[] { "sky", "dragon", "sunken_palace", "elfwood" })
            {
                string path = WriteManifest(root, new AssetManifest(
                    Version: 1, Themes: [], Monsters: [], Bosses: [], NpcPortraits: [],
                    CharacterPortraits: [], Castles: [new AssetPack(id, [])], Town: []));
                Checks.True(
                    ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(path), id),
                    $"castle id '{id}' (a CastleCatalog variant, not v1) throws ArgumentException naming it");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Boss ids: all nine live <see cref="BossCatalog.All"/> ids load (the
    /// loader's boss check IS BossCatalog membership); a plausible-but-
    /// absent boss id throws naming it.
    /// </summary>
    private static void CheckBossIds()
    {
        string root = NewTempRoot();
        try
        {
            var bossEntries = new List<AssetEntry>();
            foreach (BossDef boss in BossCatalog.All)
            {
                bossEntries.Add(new AssetEntry("boss_art", $"bosses/{boss.Id}.png"));
            }

            string nineBosses = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [], Monsters: [], Bosses: bossEntries,
                NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            AssetManifest loaded = AssetManifestLoader.Load(nineBosses);
            Checks.Equal(BossCatalog.All.Count, loaded.Bosses.Count, "all nine BossCatalog boss ids load");

            string bogus = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [], Monsters: [],
                Bosses: [new AssetEntry("boss_art", "bosses/fire_titan.png")],
                NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            Checks.True(
                ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(bogus), "fire_titan"),
                "unknown boss id 'fire_titan' throws ArgumentException naming it");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>Duplicate paths throw naming the path — within one section and across sections.</summary>
    private static void CheckDuplicatePaths()
    {
        string root = NewTempRoot();
        try
        {
            string withinSection = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [
                    new AssetEntry("monster_art", "monsters/goblin.png"),
                    new AssetEntry("monster_art", "monsters/goblin.png"),
                ],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            Checks.True(
                ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(withinSection), "monsters/goblin.png"),
                "a duplicate path within one section throws ArgumentException naming the path");

            string acrossSections = WriteManifest(root, new AssetManifest(
                Version: 1,
                Themes: [new AssetPack("crypt", [new AssetEntry("tileset", "themes/crypt/tileset.png")])],
                Monsters: [], Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [],
                Town: [new AssetEntry("town_backdrop", "themes/crypt/tileset.png")]));
            Checks.True(
                ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(acrossSections), "themes/crypt/tileset.png"),
                "a duplicate path across sections throws ArgumentException naming the path");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Path shape (pin 4): every non-snake_case / malformed variant throws
    /// naming the path; digits are snake-safe; the empty path throws.
    /// </summary>
    private static void CheckPathShape()
    {
        string root = NewTempRoot();
        try
        {
            string[] invalidPaths =
            [
                "monsters/Goblin.png",        // uppercase stem
                "monsters/fire-imp.png",      // hyphen instead of underscore
                "monsters/_goblin.png",       // leading underscore
                "monsters/goblin_.png",       // trailing underscore
                "monsters/gob__lin.png",      // double underscore
                "monsters/gob.lin.png",       // dot inside a stem
                "/monsters/goblin.png",       // leading slash (not repo-relative)
                "themes\\crypt\\tileset.png", // backslashes
                "../outside.png",             // '..' segment
                "monsters//goblin.png",       // empty segment
                "monsters/goblin.png.png",    // two dots — not exactly one extension
                "monsters/goblin",            // no extension
            ];
            foreach (string path in invalidPaths)
            {
                string manifestPath = WriteManifest(root, new AssetManifest(
                    Version: 1, Themes: [],
                    Monsters: [new AssetEntry("monster_art", path)],
                    Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
                Checks.True(
                    ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(manifestPath), path),
                    $"invalid path '{path}' throws ArgumentException naming it");
            }

            // The empty path has nothing to name — it still throws.
            string emptyPath = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [], Monsters: [new AssetEntry("monster_art", "")],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            Checks.True(
                Throws<ArgumentException>(() => AssetManifestLoader.Load(emptyPath)),
                "an empty path throws ArgumentException");

            // Digits are snake-safe (stems may contain [a-z0-9] tokens).
            string digitPath = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [new AssetEntry("monster_art", "monsters/goblin_2.png")],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            AssetManifest loaded = AssetManifestLoader.Load(digitPath);
            Checks.Equal("monsters/goblin_2.png", loaded.Monsters[0].Path, "a digit-containing stem is snake-safe");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Kind vocabulary + extension whitelist (D3): an unknown kind throws
    /// naming the kind; image kinds are .png only, audio kinds .wav/.mp3.
    /// </summary>
    private static void CheckKindVocabulary()
    {
        string root = NewTempRoot();
        try
        {
            string unknownKind = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [new AssetEntry("sprite", "monsters/goblin.png")],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            Checks.True(
                ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(unknownKind), "sprite"),
                "an unknown kind throws ArgumentException naming the kind");

            string tilesetWav = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [new AssetEntry("tileset", "themes/crypt/tileset.wav")],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            Checks.True(
                ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(tilesetWav), ".wav"),
                "a .png-only kind rejects .wav (names the extension)");

            string ambiencePng = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [new AssetEntry("ambience", "themes/crypt/ambience.png")],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            Checks.True(
                ThrowsNaming<ArgumentException>(() => AssetManifestLoader.Load(ambiencePng), ".png"),
                "an audio kind rejects .png (names the extension)");

            string ambienceMp3 = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [new AssetEntry("ambience", "themes/crypt/ambience.mp3")],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            AssetManifest loaded = AssetManifestLoader.Load(ambienceMp3);
            Checks.Equal("themes/crypt/ambience.mp3", loaded.Monsters[0].Path, "an audio kind accepts .mp3 (D3)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Injected key sets (pin 2): null sets = shape-only mode; a non-null
    /// set enforces ⊆ on the monster_art / portrait_character stems — the
    /// D7 16-combo rule pinned via the test-side mirror set (the real
    /// PortraitCatalog landed with T1.3).
    /// </summary>
    private static void CheckInjectedKeySets()
    {
        string root = NewTempRoot();
        try
        {
            // Shape-only mode: keys outside any real catalog pass.
            string shapeOnly = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [new AssetEntry("monster_art", "monsters/troll.png")],
                Bosses: [], NpcPortraits: [],
                CharacterPortraits: [new AssetEntry("portrait_character", "portraits/characters/orc_fighter.png")],
                Castles: [], Town: []));
            AssetManifest shapeLoaded = AssetManifestLoader.Load(shapeOnly);
            Checks.Equal(
                "monsters/troll.png",
                shapeLoaded.Monsters[0].Path,
                "null sets: shape-only mode accepts any snake_case key");

            AssetManifest explicitNulls = AssetManifestLoader.Load(
                shapeOnly, validMonsterArtKeys: null, validCharacterKeys: null);
            Checks.Equal(1, explicitNulls.Monsters.Count, "explicit null sets behave like the defaults");

            // The 16-combo set: 4 races × 4 base classes, exactly 16 keys.
            Checks.Equal(16, SixteenCombos.Length, "the 16-combo set has exactly 16 keys (4 races × 4 base classes)");

            var allCombos = new List<AssetEntry>();
            foreach (string combo in SixteenCombos)
            {
                allCombos.Add(new AssetEntry("portrait_character", $"portraits/characters/{combo}.png"));
            }

            string sixteen = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [], Monsters: [], Bosses: [], NpcPortraits: [],
                CharacterPortraits: allCombos, Castles: [], Town: []));
            AssetManifest comboLoaded = AssetManifestLoader.Load(sixteen, validCharacterKeys: SixteenCombos);
            Checks.Equal(
                16,
                comboLoaded.CharacterPortraits.Count,
                "all 16 race×base-class combos load under the injected set");

            string badCombo = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [], Monsters: [], Bosses: [], NpcPortraits: [],
                CharacterPortraits: [new AssetEntry("portrait_character", "portraits/characters/orc_fighter.png")],
                Castles: [], Town: []));
            Checks.True(
                ThrowsNaming<ArgumentException>(
                    () => AssetManifestLoader.Load(badCombo, validCharacterKeys: SixteenCombos),
                    "orc_fighter"),
                "a character key outside the 16-combo set throws ArgumentException naming the key");

            // Monster-art keys: subset check when a set is injected.
            string[] monsterArtKeys = ["goblin", "cave_bat"];
            string monsterOk = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [
                    new AssetEntry("monster_art", "monsters/goblin.png"),
                    new AssetEntry("monster_art", "monsters/cave_bat.png"),
                ],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            AssetManifest monsterLoaded = AssetManifestLoader.Load(monsterOk, validMonsterArtKeys: monsterArtKeys);
            Checks.Equal(2, monsterLoaded.Monsters.Count, "monster art keys within the injected set load");

            string badMonster = WriteManifest(root, new AssetManifest(
                Version: 1, Themes: [],
                Monsters: [new AssetEntry("monster_art", "monsters/troll.png")],
                Bosses: [], NpcPortraits: [], CharacterPortraits: [], Castles: [], Town: []));
            Checks.True(
                ThrowsNaming<ArgumentException>(
                    () => AssetManifestLoader.Load(badMonster, validMonsterArtKeys: monsterArtKeys),
                    "troll"),
                "a monster art key outside the injected set throws ArgumentException naming the key");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// <see cref="AssetManifestLoader.Missing"/>: empty when every entry
    /// file is present; the absent files' paths in manifest order otherwise;
    /// deterministic across calls.
    /// </summary>
    private static void CheckMissing()
    {
        string root = NewTempRoot();
        try
        {
            string assetsRoot = Path.Combine(root, "assets");
            Directory.CreateDirectory(assetsRoot);

            // A manifest spanning every section — one entry per section (the
            // walk order matters: Themes → Monsters → Bosses →
            // NpcPortraits → CharacterPortraits → Castles → Town).
            AssetManifest manifest = new(
                Version: 1,
                Themes: [new AssetPack("crypt", [new AssetEntry("tileset", "themes/crypt/tileset.png")])],
                Monsters: [new AssetEntry("monster_art", "monsters/goblin.png")],
                Bosses: [new AssetEntry("boss_art", "bosses/skeleton_warlord.png")],
                NpcPortraits: [new AssetEntry("portrait_npc", "portraits/npc/barkeep.png")],
                CharacterPortraits: [new AssetEntry("portrait_character", "portraits/characters/human_fighter.png")],
                Castles: [new AssetPack("royal", [new AssetEntry("castle_entry", "castles/royal/exterior.png")])],
                Town: [new AssetEntry("town_backdrop", "town/town_backdrop.png")]);

            // All present → empty. (Empty placeholder files under the temp
            // root — never binary assets, D1.)
            string[] allPaths =
            [
                "themes/crypt/tileset.png",
                "monsters/goblin.png",
                "bosses/skeleton_warlord.png",
                "portraits/npc/barkeep.png",
                "portraits/characters/human_fighter.png",
                "castles/royal/exterior.png",
                "town/town_backdrop.png",
            ];
            foreach (string p in allPaths)
            {
                string filePath = Path.Combine(assetsRoot, p);
                string? dir = Path.GetDirectoryName(filePath);
                if (dir is not null)
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllBytes(filePath, []);
            }

            Checks.Equal(
                0,
                AssetManifestLoader.Missing(assetsRoot, manifest).Count,
                "Missing is empty when every entry file is present");

            // Two absent → reported in manifest order (the theme tileset is
            // first; the town backdrop is last).
            File.Delete(Path.Combine(assetsRoot, "town/town_backdrop.png"));
            File.Delete(Path.Combine(assetsRoot, "themes/crypt/tileset.png"));

            IReadOnlyList<string> missing = AssetManifestLoader.Missing(assetsRoot, manifest);
            Checks.Equal(2, missing.Count, "Missing reports the two absent files");
            Checks.Equal(
                "themes/crypt/tileset.png,town/town_backdrop.png",
                string.Join(",", missing),
                "Missing returns paths in manifest order");

            Checks.True(
                AssetManifestLoader.Missing(assetsRoot, manifest).SequenceEqual(missing),
                "Missing is deterministic (same inputs → same list)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Determinism: loading the same file twice yields structurally equal
    /// manifests. NB: record equality compares list members by reference
    /// (System.Text.Json materializes a fresh List per parse), so the
    /// assertion flattens both manifests into section/kind/path sequences.
    /// </summary>
    private static void CheckDeterminism()
    {
        string root = NewTempRoot();
        try
        {
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "asset-manifest.json");
            File.WriteAllText(path, PinnedManifestJson);

            AssetManifest first = AssetManifestLoader.Load(path);
            AssetManifest second = AssetManifestLoader.Load(path);

            Checks.Equal(
                string.Join("|", Flatten(first)),
                string.Join("|", Flatten(second)),
                "same file → structurally equal manifests (determinism)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>Malformed JSON throws JsonException naming the file path; a nonexistent manifest file throws FileNotFoundException naming the path.</summary>
    private static void CheckMalformedInput()
    {
        string root = NewTempRoot();
        try
        {
            Directory.CreateDirectory(root);

            string malformedPath = Path.Combine(root, "malformed.json");
            File.WriteAllText(malformedPath, "{ this is not json");
            Checks.True(
                ThrowsNaming<JsonException>(() => AssetManifestLoader.Load(malformedPath), malformedPath),
                "malformed JSON throws JsonException naming the file path");

            string missingPath = Path.Combine(root, "no_such_manifest.json");
            Checks.True(
                ThrowsNaming<FileNotFoundException>(() => AssetManifestLoader.Load(missingPath), missingPath),
                "a nonexistent manifest file throws FileNotFoundException naming the path");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// T1.3 — character portrait keys: the full D7 16-combo set derives
    /// (4 races × 4 base paths, every combo == its full repo-relative
    /// path), the production list holds the 16 bare stems in the pinned
    /// order (race order per CharacterModels, base-path order per
    /// ClassTree), EVERY branch/elite class of the live ClassTree maps
    /// to its base path's key, and an unknown race / class id throws
    /// naming it.
    /// </summary>
    private static void CheckCharacterPortraitKeys()
    {
        // The live base-path ids (ClassTree's declared order) — they
        // must match the test-side mirror.
        IReadOnlyList<string> basePaths =
            ClassTree.All.Where(c => c.Tier == "base").Select(c => c.Id).ToArray();
        Checks.Equal(4, basePaths.Count, "ClassTree declares 4 base classes");
        Checks.Equal(
            string.Join(",", BaseClasses),
            string.Join(",", basePaths),
            "the live base-path ids match the test-side mirror");

        // (a) The FULL 16-combo set: every race × base path derives its
        // full repo-relative path (the manifest shape, T0.1).
        foreach (string race in Races)
        {
            foreach (string basePath in basePaths)
            {
                Checks.Equal(
                    $"portraits/characters/{race}_{basePath}.png",
                    PortraitCatalog.CharacterPortraitKey(race, basePath),
                    $"{race} × {basePath} derives its character portrait path");
            }
        }

        // The production list: the 16 bare stems in the pinned order —
        // race order (the Races mirror, CharacterModels' declaration),
        // base-path order (ClassTree's declaration). T1.4 injects it as
        // the loader's validCharacterKeys set.
        string[] expectedStems = [.. Races.SelectMany(r => basePaths.Select(b => $"{r}_{b}"))];
        Checks.Equal(16, PortraitCatalog.CharacterPortraitKeys.Count,
            "CharacterPortraitKeys: 16 stems (4 races × 4 base paths)");
        for (int i = 0; i < expectedStems.Length; i++)
        {
            Checks.Equal(expectedStems[i], PortraitCatalog.CharacterPortraitKeys[i],
                $"CharacterPortraitKeys[{i}]: pinned order (race outer, base path inner)");
        }

        // (b) EVERY branch/elite class maps to its base path's key —
        // iterating the live tree, not examples (branch → parent base;
        // elite → its branch's parent base).
        foreach (ClassDef def in ClassTree.All)
        {
            ClassDef current = def;
            while (current.Tier != "base")
            {
                current = ClassTree.ById(current.ParentId!); // the tree guarantees the parents
            }

            Checks.Equal(
                PortraitCatalog.CharacterPortraitKey("human", current.Id),
                PortraitCatalog.CharacterPortraitKey("human", def.Id),
                $"class '{def.Id}' ({def.Tier}) maps to its base path '{current.Id}' portrait");
        }

        // The card's worked example: paladin (elite) → the fighter
        // lineage for EVERY race.
        foreach (string race in Races)
        {
            Checks.Equal(
                PortraitCatalog.CharacterPortraitKey(race, "fighter"),
                PortraitCatalog.CharacterPortraitKey(race, "paladin"),
                $"paladin → the {race}_fighter lineage key");
        }

        // (c) Unknown vocabulary throws naming the value: an unknown race
        // → ArgumentException (the CastleCatalog idiom); an unknown class
        // id → KeyNotFoundException (ClassTree.ById's idiom, propagated).
        Checks.True(
            ThrowsNaming<ArgumentException>(() => PortraitCatalog.CharacterPortraitKey("orc", "fighter"), "orc"),
            "unknown race 'orc' throws ArgumentException naming it");
        Checks.True(
            ThrowsNaming<KeyNotFoundException>(
                () => PortraitCatalog.CharacterPortraitKey("human", "barbarian"), "barbarian"),
            "unknown class id 'barbarian' throws KeyNotFoundException naming it");
    }

    /// <summary>
    /// T1.3 — NPC portrait keys: the 10 roster ids (D7 amendment) each
    /// derive their full snake_case path, stable across calls; an empty
    /// or non-snake_case id (uppercase / leading underscore / double
    /// underscore) throws ArgumentException naming it.
    /// </summary>
    private static void CheckNpcPortraitKeys()
    {
        Checks.Equal(10, RosterNpcIds.Length,
            "the v1 roster is 10 ids (D7 — the spec's '12+' was a draft count)");

        foreach (string id in RosterNpcIds)
        {
            string key = PortraitCatalog.NpcPortraitKey(id);
            Checks.Equal($"portraits/npc/{id}.png", key, $"npc '{id}' derives its portrait path");
            Checks.True(SnakeStemPattern.IsMatch(id), $"npc id '{id}' is snake_case");
            Checks.Equal(key, PortraitCatalog.NpcPortraitKey(id), $"npc '{id}': stable across calls");
        }

        // Invalid ids throw (the empty id has nothing to name — it still
        // throws, the CheckPathShape precedent).
        Checks.True(
            Throws<ArgumentException>(() => PortraitCatalog.NpcPortraitKey("")),
            "an empty npc id throws ArgumentException");
        Checks.True(
            ThrowsNaming<ArgumentException>(() => PortraitCatalog.NpcPortraitKey("Barkeep"), "Barkeep"),
            "an uppercase npc id throws ArgumentException naming it");
        Checks.True(
            ThrowsNaming<ArgumentException>(() => PortraitCatalog.NpcPortraitKey("_barkeep"), "_barkeep"),
            "a leading-underscore npc id throws ArgumentException naming it");
        Checks.True(
            ThrowsNaming<ArgumentException>(() => PortraitCatalog.NpcPortraitKey("bar__keep"), "bar__keep"),
            "a double-underscore npc id throws ArgumentException naming it");
    }

    /// <summary>
    /// T1.3 — castle occupant keys: the D8 v1 four × the three §15.6
    /// roles = 12 exact pack paths (each pinned), the non-v1 four
    /// variants → null (the D8 placeholder path, never throws), an
    /// unknown variant / role throws naming it, and the public lists
    /// pin their content + order (V1CastleVariants == the D8 four in
    /// CastleCatalog order; OccupantRoles == ruler, warden, sage).
    /// </summary>
    private static void CheckCastleOccupantKeys()
    {
        // The v1 4 × 3 roles = 12 exact paths (each pinned — §15.6: the
        // occupant portraits ship inside the variant packs).
        foreach (string variant in V1CastleIds)
        {
            foreach (string role in OccupantRoleIds)
            {
                Checks.Equal(
                    $"castles/{variant}/occupants/{role}.png",
                    PortraitCatalog.CastleOccupantKey(variant, role),
                    $"{variant}/{role} derives its occupant path");
            }
        }

        // Non-v1 variants (valid CastleCatalog ids) → null for every
        // role — the caller takes the D8 placeholder path (never throws).
        foreach (string variant in new[] { "sky", "dragon", "sunken_palace", "elfwood" })
        {
            Checks.True(
                CastleCatalog.All.Any(v => v.Id == variant),
                $"non-v1 variant '{variant}' is a live CastleCatalog id");
            foreach (string role in OccupantRoleIds)
            {
                Checks.True(
                    PortraitCatalog.CastleOccupantKey(variant, role) is null,
                    $"non-v1 '{variant}' × {role} → null (D8 placeholder)");
            }
        }

        // Unknown vocabulary throws naming the value (the catalog
        // idioms: CastleCatalog.ById's ArgumentException propagates; the
        // role check is this catalog's).
        Checks.True(
            ThrowsNaming<ArgumentException>(
                () => PortraitCatalog.CastleOccupantKey("cloud_keep", "ruler"), "cloud_keep"),
            "an unknown variant id throws ArgumentException naming it");
        Checks.True(
            ThrowsNaming<ArgumentException>(
                () => PortraitCatalog.CastleOccupantKey("royal", "Knight"), "Knight"),
            "an unknown role 'Knight' throws ArgumentException naming it");

        // The public lists: V1CastleVariants == the D8 four, in
        // CastleCatalog order; OccupantRoles == {ruler, warden, sage}.
        Checks.Equal(
            string.Join(",", V1CastleIds),
            string.Join(",", PortraitCatalog.V1CastleVariants),
            "V1CastleVariants == the D8 v1 four");
        IReadOnlyList<string> catalogV1Order = CastleCatalog.All.Select(v => v.Id)
            .Where(id => V1CastleIds.Contains(id)).ToArray();
        Checks.Equal(
            string.Join(",", catalogV1Order),
            string.Join(",", PortraitCatalog.V1CastleVariants),
            "V1CastleVariants follow CastleCatalog order");
        Checks.Equal(
            string.Join(",", OccupantRoleIds),
            string.Join(",", PortraitCatalog.OccupantRoles),
            "OccupantRoles == ruler, warden, sage");
    }

    /// <summary>
    /// T1.3 — determinism/purity: repeated calls yield equal values and
    /// the precomputed lists are stable sequences (no IO, no wall
    /// clock, no hashing-dependent order).
    /// </summary>
    private static void CheckPortraitDeterminism()
    {
        foreach (string race in Races)
        {
            foreach (string basePath in BaseClasses)
            {
                Checks.Equal(
                    PortraitCatalog.CharacterPortraitKey(race, basePath),
                    PortraitCatalog.CharacterPortraitKey(race, basePath),
                    $"{race} × {basePath}: CharacterPortraitKey is deterministic");
            }
        }

        foreach (string id in RosterNpcIds)
        {
            Checks.Equal(
                PortraitCatalog.NpcPortraitKey(id),
                PortraitCatalog.NpcPortraitKey(id),
                $"npc '{id}': NpcPortraitKey is deterministic");
        }

        foreach (string variant in V1CastleIds)
        {
            foreach (string role in OccupantRoleIds)
            {
                Checks.Equal(
                    PortraitCatalog.CastleOccupantKey(variant, role),
                    PortraitCatalog.CastleOccupantKey(variant, role),
                    $"{variant}/{role}: CastleOccupantKey is deterministic");
            }
        }

        Checks.True(
            PortraitCatalog.CharacterPortraitKeys.SequenceEqual(PortraitCatalog.CharacterPortraitKeys),
            "CharacterPortraitKeys is a stable sequence");
        Checks.True(
            PortraitCatalog.V1CastleVariants.SequenceEqual(PortraitCatalog.V1CastleVariants),
            "V1CastleVariants is a stable sequence");
        Checks.True(
            PortraitCatalog.OccupantRoles.SequenceEqual(PortraitCatalog.OccupantRoles),
            "OccupantRoles is a stable sequence");
    }

    // ═══ T1.4 — the real manifest (themes/high_fantasy/asset-manifest.json) ═══════════
    // The real manifest is the authoritative krea2 generation file list
    // (D1): these sections pin it against the LIVE catalogs and the repo's
    // assets/ root. NO binaries are authored with the card (rule 9) — at
    // authoring time every entry is absent, so the Missing checks pin the
    // placeholder contract PRESENCE-CONDITIONALLY (the phase-0 handoff
    // pin): absent → listed, present → not listed — the suite stays green
    // when the generated binaries land later without breaking it.

    /// <summary>
    /// T1.4 — the real manifest loads + passes FULL validation through the
    /// T0.1 loader: the LIVE key sets are injected (validMonsterArtKeys =
    /// <see cref="MonsterArtMap.AllArtKeys"/>, validCharacterKeys =
    /// <see cref="PortraitCatalog.CharacterPortraitKeys"/>), so the load
    /// throws on ANY schema violation (version pin, theme/castle/boss ids,
    /// kind vocabulary, extension whitelist, path rules, whole-manifest
    /// uniqueness, the injected key subsets). A throw fails the suite (the
    /// runner catches it); passing the load == full validation.
    /// </summary>
    private static void CheckRealManifestLoads()
    {
        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);
        Checks.Equal(1, manifest.Version, "real manifest: Version == 1");
    }

    /// <summary>
    /// T1.4 — id sets exactly match the LIVE catalogs, no orphans in either
    /// direction (sorted-join set equality — equal sorted joins ⇔ equal
    /// sets; duplicates on either side would break the equality): theme ids
    /// == <see cref="ThemeCatalog.V1"/>; boss path stems ==
    /// <see cref="BossCatalog.All"/> ids; monster path stems ==
    /// <see cref="MonsterArtMap.AllArtKeys"/>; character path stems ==
    /// <see cref="PortraitCatalog.CharacterPortraitKeys"/>; castle pack ids
    /// == <see cref="PortraitCatalog.V1CastleVariants"/>.
    /// </summary>
    private static void CheckRealManifestIdSets()
    {
        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);

        Checks.Equal(
            string.Join(",", ThemeCatalog.V1.Select(t => t.Id).Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Themes.Select(p => p.Id).Order(StringComparer.Ordinal)),
            "real manifest: theme ids == ThemeCatalog.V1 (set, both directions)");

        Checks.Equal(
            string.Join(",", BossCatalog.All.Select(b => b.Id).Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Bosses.Select(b => Path.GetFileNameWithoutExtension(b.Path)).Order(StringComparer.Ordinal)),
            "real manifest: boss stems == BossCatalog.All ids (set, both directions)");

        Checks.Equal(
            string.Join(",", MonsterArtMap.AllArtKeys.Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Monsters.Select(m => Path.GetFileNameWithoutExtension(m.Path)).Order(StringComparer.Ordinal)),
            "real manifest: monster stems == MonsterArtMap.AllArtKeys (set, both directions)");

        Checks.Equal(
            string.Join(",", PortraitCatalog.CharacterPortraitKeys.Order(StringComparer.Ordinal)),
            string.Join(",", manifest.CharacterPortraits.Select(c => Path.GetFileNameWithoutExtension(c.Path)).Order(StringComparer.Ordinal)),
            "real manifest: character stems == PortraitCatalog.CharacterPortraitKeys (set, both directions)");

        Checks.Equal(
            string.Join(",", PortraitCatalog.V1CastleVariants.Order(StringComparer.Ordinal)),
            string.Join(",", manifest.Castles.Select(p => p.Id).Order(StringComparer.Ordinal)),
            "real manifest: castle pack ids == PortraitCatalog.V1CastleVariants (set, both directions)");
    }

    /// <summary>
    /// T1.4 — the per-section counts: monsters 22, bosses 9, themes 3 (each
    /// 4 individual tileset surface textures (wall/floor/ceiling/door) + 3–4
    /// decor + 1 ambience + 1 music, nothing outside the §15.1 shape),
    /// npc_portraits 10 (paths ==
    /// <see cref="PortraitCatalog.NpcPortraitKey"/> per roster id, D7
    /// amendment), character_portraits 16, castles 4 × 8 == 32 (per pack:
    /// 1 town_backdrop + 2 castle_entry + 3 portrait_occupant + 1
    /// castle_ambient + 1 castle_sigil — the card's composition pins; NB:
    /// the card's summary "4 × 7 = 28" is an arithmetic slip — its own
    /// kind breakdown and the pinned shape note (5 example entries +
    /// interior + warden + sage) both compose 8 per pack), town 9
    /// (1 town_backdrop + 8 town_location — the hub's 8 rows).
    /// </summary>
    private static void CheckRealManifestCounts()
    {
        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);

        // Themes: 3 packs, each carrying the §15.1 entry shape.
        Checks.Equal(12, manifest.Themes.Count, "real manifest: 12 theme packs");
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
                $"real manifest: theme '{pack.Id}' has 4 surface textures + {expectedHazards} hazard floor textures");
            Checks.True(decor >= 3 && decor <= 4, $"real manifest: theme '{pack.Id}' has 3–4 decor (got {decor})");
            Checks.Equal(1, poi, $"real manifest: theme '{pack.Id}' has 1 poi marker");
            Checks.Equal(1, ambience, $"real manifest: theme '{pack.Id}' has 1 ambience");
            Checks.Equal(1, music, $"real manifest: theme '{pack.Id}' has 1 music");
            Checks.Equal(
                pack.Entries.Count,
                tilesets + decor + poi + ambience + music,
                $"real manifest: theme '{pack.Id}' has no entries outside the §15.1 shape");
        }

        Checks.Equal(52, manifest.Monsters.Count, "real manifest: 52 monster entries");
        Checks.Equal(36, manifest.Bosses.Count, "real manifest: 36 boss entries");

        // NPC portraits: 10 (D7 amendment — the roster is confirmed), in
        // roster order, each path == NpcPortraitKey(id).
        Checks.Equal(10, manifest.NpcPortraits.Count, "real manifest: 10 npc portrait entries");
        for (int i = 0; i < RosterNpcIds.Length; i++)
        {
            Checks.Equal("portrait_npc", manifest.NpcPortraits[i].Kind, $"real manifest: npc slot {i} kind");
            Checks.Equal(
                PortraitCatalog.NpcPortraitKey(RosterNpcIds[i]),
                manifest.NpcPortraits[i].Path,
                $"real manifest: npc slot {i} == NpcPortraitKey('{RosterNpcIds[i]}')");
        }

        Checks.Equal(16, manifest.CharacterPortraits.Count, "real manifest: 16 character portrait entries");

        // Castles: 4 packs × 8 entries == 32 (the §15.6 pack shape —
        // town_backdrop backdrop + exterior/interior castle_entry + the
        // three occupant portraits + ambient + sigil; the card's
        // composition pins compose 8 per pack — its "4 × 7 = 28" summary
        // is an arithmetic slip, see the method doc).
        Checks.Equal(4, manifest.Castles.Count, "real manifest: 4 castle packs");
        Checks.Equal(32, manifest.Castles.Sum(p => p.Entries.Count), "real manifest: 32 castle entries total");
        foreach (AssetPack pack in manifest.Castles)
        {
            Checks.Equal(8, pack.Entries.Count, $"real manifest: castle '{pack.Id}' has 8 entries");
            Checks.Equal(1, pack.Entries.Count(e => e.Kind == "town_backdrop"), $"real manifest: castle '{pack.Id}' has 1 town_backdrop");
            Checks.Equal(2, pack.Entries.Count(e => e.Kind == "castle_entry"), $"real manifest: castle '{pack.Id}' has 2 castle_entry (exterior + interior)");
            Checks.Equal(3, pack.Entries.Count(e => e.Kind == "portrait_occupant"), $"real manifest: castle '{pack.Id}' has 3 portrait_occupant");
            Checks.Equal(1, pack.Entries.Count(e => e.Kind == "castle_ambient"), $"real manifest: castle '{pack.Id}' has 1 castle_ambient");
            Checks.Equal(1, pack.Entries.Count(e => e.Kind == "castle_sigil"), $"real manifest: castle '{pack.Id}' has 1 castle_sigil");

            // The occupant paths == CastleOccupantKey per role (§15.6:
            // ruler / warden / sage — stable across variants).
            string[] expectedOccupants =
                [.. OccupantRoleIds.Select(role => PortraitCatalog.CastleOccupantKey(pack.Id, role)!)];
            Checks.Equal(
                string.Join(",", expectedOccupants),
                string.Join(",", pack.Entries.Where(e => e.Kind == "portrait_occupant").Select(e => e.Path)),
                $"real manifest: castle '{pack.Id}' occupant paths == CastleOccupantKey per role");
        }

        // Town: 9 entries — the hub backdrop + the 8 location rows (§7 /
        // TownScene's menu).
        Checks.Equal(9, manifest.Town.Count, "real manifest: 9 town entries");
        Checks.Equal(1, manifest.Town.Count(e => e.Kind == "town_backdrop"), "real manifest: 1 town backdrop");
        Checks.Equal(8, manifest.Town.Count(e => e.Kind == "town_location"), "real manifest: 8 town location arts");
    }

    /// <summary>
    /// T1.4 — presence-conditional <see cref="AssetManifestLoader.Missing"/>
    /// (the phase-0 handoff pin): for EVERY entry path,
    /// <c>File.Exists(repoRoot/assets/&lt;path&gt;)</c> absent → the path
    /// MUST be listed by Missing; present → MUST NOT be. The expected list
    /// is computed from the filesystem at test time (manifest walk order),
    /// so the authoring-time fact ("every binary absent → Missing == every
    /// entry") is pinned WITHOUT breaking the suite when the krea2 binaries
    /// land later (the placeholder contract stays green in both states).
    /// </summary>
    private static void CheckRealManifestMissingPresenceConditional()
    {
        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);
        string assetsRoot = Path.Combine(repoRoot, "themes", "high_fantasy", "assets");

        List<string> allPaths = AllEntryPaths(manifest);

        // The presence-conditional expectation: absent → listed, present →
        // not listed — computed from the filesystem NOW, in manifest walk
        // order (the order Missing returns).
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
            "real manifest: Missing == the presence-conditional expectation (absent → listed, present → not listed)");

        // Per-entry spot assertions (the pin's two directions), independent
        // of the sequence equality above.
        foreach (string path in allPaths)
        {
            bool exists = File.Exists(Path.Combine(assetsRoot, path.Replace('/', Path.DirectorySeparatorChar)));
            bool listed = missing.Contains(path);
            Checks.True(exists ? !listed : listed, $"real manifest: '{path}' presence matches its Missing listing");
        }

        // The authoring-time fact (rule 9 — no binaries land with this
        // card): every entry is absent, so Missing lists every entry.
        // Asserted CONDITIONALLY (only while the all-absent state holds) so
        // the suite stays green when the generated binaries land.
        if (expected.Count == allPaths.Count)
        {
            Checks.Equal(
                allPaths.Count,
                missing.Count,
                "real manifest: all entries absent → Missing lists every entry (authoring-time fact)");
        }
    }

    /// <summary>
    /// Owner directive 2026-12-26 — every portrait PNG ships with a real
    /// alpha channel: the 10 NPC + 16 character + 12 castle occupant
    /// portrait entries must be RGBA PNGs (IHDR color type 6). Presence-
    /// conditional per rule 9 (absent file → skipped, placeholder tier
    /// stays green).
    /// </summary>
    private static void CheckRealPortraitAlphaChannels()
    {
        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);
        string assetsRoot = Path.Combine(repoRoot, "themes", "high_fantasy", "assets");

        List<string> portraitPaths = [.. manifest.NpcPortraits.Select(e => e.Path)];
        portraitPaths.AddRange(manifest.CharacterPortraits.Select(e => e.Path));
        foreach (AssetPack pack in manifest.Castles)
        {
            portraitPaths.AddRange(pack.Entries.Where(e => e.Kind == "portrait_occupant").Select(e => e.Path));
        }

        Checks.Equal(38, portraitPaths.Count, "real portraits: 38 portrait entries (10 npc + 16 character + 12 occupant)");

        foreach (string path in portraitPaths)
        {
            string full = Path.Combine(assetsRoot, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                continue; // rule 9 — placeholder tier stays green
            }

            byte[] header = new byte[26];
            using (FileStream stream = File.OpenRead(full))
            {
                int read = stream.Read(header, 0, header.Length);
                Checks.Equal(26, read, $"real portrait '{path}': PNG header present");
            }

            Checks.True(
                header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A,
                $"real portrait '{path}': PNG signature");
            Checks.True(
                header[12] == (byte)'I' && header[13] == (byte)'H' && header[14] == (byte)'D' && header[15] == (byte)'R',
                $"real portrait '{path}': IHDR chunk first");
            // PNG IHDR: 8-byte signature + 4 length + 4 type + 4 width +
            // 4 height + 1 bit depth + 1 color type → color type at 25.
            Checks.Equal(
                (byte)6, header[25],
                $"real portrait '{path}': color type 6 (RGBA — alpha channel present)");
        }
    }

    /// <summary>
    /// T1.4 — path hygiene spot assertions. The loader enforces all of these
    /// on load (CheckRealManifestLoads passing IS the enforcement); these
    /// re-assert the invariants directly on every path: forward slashes
    /// (no backslashes), repo-relative (no leading '/'), exactly one '.'
    /// (the extension), every stem segment snake_case, and global uniqueness
    /// across the whole manifest.
    /// </summary>
    private static void CheckRealManifestPathHygiene()
    {
        string repoRoot = FindRepoRoot();
        AssetManifest manifest = LoadRealManifest(repoRoot);

        List<string> allPaths = AllEntryPaths(manifest);

        foreach (string path in allPaths)
        {
            Checks.True(!path.Contains('\\'), $"real manifest: '{path}' uses forward slashes");
            Checks.True(!path.StartsWith('/'), $"real manifest: '{path}' is repo-relative");

            int firstDot = path.IndexOf('.');
            bool exactlyOneExtension = firstDot >= 0 && path.IndexOf('.', firstDot + 1) < 0;
            Checks.True(exactlyOneExtension, $"real manifest: '{path}' has exactly one extension");
            if (exactlyOneExtension)
            {
                string stem = path[..firstDot];
                Checks.True(
                    stem.Split('/').All(segment => SnakeStemPattern.IsMatch(segment)),
                    $"real manifest: '{path}' stem segments are snake_case");
            }
        }

        // Global uniqueness (the loader enforces; re-asserted directly).
        Checks.Equal(
            allPaths.Count,
            allPaths.Distinct(StringComparer.Ordinal).Count(),
            "real manifest: all paths globally unique");
    }

    /// <summary>
    /// T1.4 — determinism: loading the real manifest twice yields
    /// structurally equal manifests (the existing <see cref="Flatten"/>
    /// helper is the equality basis — the T0.1 CheckDeterminism precedent).
    /// </summary>
    private static void CheckRealManifestDeterminism()
    {
        string repoRoot = FindRepoRoot();
        AssetManifest first = LoadRealManifest(repoRoot);
        AssetManifest second = LoadRealManifest(repoRoot);

        Checks.Equal(
            string.Join("|", Flatten(first)),
            string.Join("|", Flatten(second)),
            "real manifest: same file → structurally equal manifests (determinism)");
    }

    // ═══ T1.4 helpers ════════════════════════════════════════════════════

    /// <summary>
    /// T1.4 — walks up from the test binary's directory
    /// (<see cref="AppContext.BaseDirectory"/> — under the solution layout
    /// that is tests/LlmRpg.Core.Tests/bin/Release/net10.0/) looking for the
    /// repo root. The chosen marker is the M3 roster file
    /// <c>themes/high_fantasy/manifest.json</c> (the asset root's identity — the real
    /// manifest lives beside it); the first ancestor carrying it wins.
    /// Throws <see cref="InvalidOperationException"/> naming the starting
    /// directory when no ancestor carries the marker.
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
    /// Loads the real themes/high_fantasy/asset-manifest.json with the LIVE key sets
    /// injected (the T1.4 composition: <see cref="MonsterArtMap.AllArtKeys"/>
    /// + <see cref="PortraitCatalog.CharacterPortraitKeys"/> — the T0.1
    /// loader's optional ⊆ checks). Throws on any schema violation (the
    /// loader's contract — the suite's failure path).
    /// </summary>
    private static AssetManifest LoadRealManifest(string repoRoot) =>
        AssetManifestLoader.Load(
            Path.Combine(repoRoot, "themes", "high_fantasy", "asset-manifest.json"),
            validMonsterArtKeys: MonsterArtMap.AllArtKeys,
            validCharacterKeys: PortraitCatalog.CharacterPortraitKeys);

    /// <summary>
    /// Every entry path of <paramref name="manifest"/>, in the loader's
    /// walk order (Themes → Monsters → Bosses → NpcPortraits →
    /// CharacterPortraits → Castles → Town — the
    /// <see cref="AssetManifestLoader.Missing"/> walk order).
    /// </summary>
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

    /// <summary>
    /// Flattens a manifest into a deterministic string sequence (section
    /// markers + "kind:path" per entry, in the loader's walk order) — the
    /// structural-equality basis for the determinism check.
    /// </summary>
    private static List<string> Flatten(AssetManifest manifest)
    {
        var flat = new List<string>();
        foreach (AssetPack pack in manifest.Themes)
        {
            flat.Add($"theme:{pack.Id}");
            foreach (AssetEntry entry in pack.Entries)
            {
                flat.Add($"theme/{pack.Id}:{entry.Kind}:{entry.Path}");
            }
        }

        foreach (AssetEntry entry in manifest.Monsters)
        {
            flat.Add($"monsters:{entry.Kind}:{entry.Path}");
        }

        foreach (AssetEntry entry in manifest.Bosses)
        {
            flat.Add($"bosses:{entry.Kind}:{entry.Path}");
        }

        foreach (AssetEntry entry in manifest.NpcPortraits)
        {
            flat.Add($"npc:{entry.Kind}:{entry.Path}");
        }

        foreach (AssetEntry entry in manifest.CharacterPortraits)
        {
            flat.Add($"character:{entry.Kind}:{entry.Path}");
        }

        foreach (AssetPack pack in manifest.Castles)
        {
            flat.Add($"castle:{pack.Id}");
            foreach (AssetEntry entry in pack.Entries)
            {
                flat.Add($"castle/{pack.Id}:{entry.Kind}:{entry.Path}");
            }
        }

        foreach (AssetEntry entry in manifest.Town)
        {
            flat.Add($"town:{entry.Kind}:{entry.Path}");
        }

        return flat;
    }

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the section creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-assetmanifest-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Serializes <paramref name="manifest"/> to the pinned JSON shape (the
    /// records' [JsonPropertyName] attributes), writes it under
    /// <paramref name="root"/>, and returns the file path.
    /// </summary>
    private static string WriteManifest(string root, AssetManifest manifest)
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "asset-manifest.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest));
        return path;
    }

    /// <summary>True when <paramref name="action"/> throws <typeparamref name="TException"/> (the CatalogTests pattern).</summary>
    private static bool Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    /// <summary>
    /// True when <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message carries <paramref name="fragment"/> (the
    /// BattleSessionTests pattern — the loader's errors must name the
    /// offending value).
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
