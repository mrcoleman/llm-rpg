using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Assets;

// The asset-manifest contract (M7 T0.1; spec §15.1/§15.2 theme + item
// layouts, §15.7 pack inventory; design decisions D1/D2/D9). The manifest
// describes the BINARY art/audio files the game loads (D2 — plain files, no
// MGCB); the JSON catalogs stay static C# (D9) and are NOT covered here.
// Binaries are owner-supplied (D1): files drop into assets/ per the manifest
// and a missing file degrades to the placeholder path (tinted quads /
// silence) — the loader never fails on a missing binary, only on a schema
// violation.
//
// JSON SHAPE (pinned — T1.4 authors the real manifest against it): camel-
// case-style lowercase property names via the records' [JsonPropertyName]
// attributes; multi-word names follow the pinned example's snake spelling
// ("npc_portraits", "character_portraits"):
//
//   {
//     "version": 1,
//     "themes": [ { "id": "crypt", "entries": [
//         { "kind": "tileset", "path": "themes/crypt/tileset.png" },
//         { "kind": "decor", "path": "themes/crypt/decor_bones.png" },
//         { "kind": "ambience", "path": "themes/crypt/ambience.wav" },
//         { "kind": "music", "path": "themes/crypt/music.wav" } ] } ],
//     "monsters": [ { "kind": "monster_art", "path": "monsters/goblin.png" } ],
//     "bosses": [ { "kind": "boss_art", "path": "bosses/skeleton_warlord.png" } ],
//     "npc_portraits": [ { "kind": "portrait_npc", "path": "portraits/npc/barkeep.png" } ],
//     "character_portraits": [ { "kind": "portrait_character", "path": "portraits/characters/human_fighter.png" } ],
//     "castles": [ { "id": "royal", "entries": [
//         { "kind": "town_backdrop", "path": "castles/royal/backdrop.png" },
//         { "kind": "castle_entry", "path": "castles/royal/exterior.png" },
//         { "kind": "portrait_occupant", "path": "castles/royal/occupants/ruler.png" },
//         { "kind": "castle_ambient", "path": "castles/royal/ambient.wav" },
//         { "kind": "castle_sigil", "path": "castles/royal/sigil.png" } ] } ],
//     "town": [ { "kind": "town_backdrop", "path": "town/town_backdrop.png" },
//               { "kind": "town_location", "path": "town/locations/blacksmith.png" } ]
//   }
//
// The loader is READ-ONLY by contract (no Write/Save API) and carries no
// repo-root coupling: Load takes a file path, Missing takes an assets root.

/// <summary>
/// One asset file in the manifest: a <see cref="AssetEntry.Kind"/> from the 14-kind
/// vocabulary (tileset / decor / ambience / music / monster_art / boss_art /
/// portrait_npc / portrait_character / portrait_occupant / town_backdrop /
/// town_location / castle_entry / castle_ambient / castle_sigil) and a
/// repo-relative snake_case <see cref="AssetEntry.Path"/> with forward slashes. The
/// file stem doubles as the entry's key for the art-key rules (monster art
/// keys, character portrait keys, boss ids). Dumb record — the loader
/// (<see cref="AssetManifestLoader"/>) validates, the model stays raw (D6
/// convention).
/// </summary>
/// <param name="Kind">The entry kind — one of the 14 vocabulary tokens above.</param>
/// <param name="Path">Repo-relative asset path, forward slashes, snake_case segments, exactly one extension.</param>
public record AssetEntry(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("path")] string Path);

/// <summary>
/// A named asset pack (a dungeon theme or a castle variant): a stable
/// snake_case <see cref="AssetPack.Id"/> checked against the live catalogs by the
/// loader (theme ids ⊆ <see cref="ThemeCatalog.V1"/>, castle ids ⊆ the D8
/// v1 four) and its <see cref="AssetPack.Entries"/>. Castle packs reuse
/// <c>town_backdrop</c> for the pack backdrop and <c>castle_entry</c> for
/// exterior/interior (T1.4 composes). Dumb record — validated by
/// <see cref="AssetManifestLoader"/>.
/// </summary>
/// <param name="Id">The pack id — a theme id (crypt / ember / frost) or a v1 castle id (royal / fairy / witch / obsidian).</param>
/// <param name="Entries">The pack's asset entries.</param>
public record AssetPack(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entries")] IReadOnlyList<AssetEntry> Entries);

/// <summary>
/// The parsed asset manifest (spec §15.1/§15.2/§15.7 layouts): the version
/// pin plus the seven sections — theme packs, monster art, boss art, NPC
/// portraits, character portraits, castle packs, and the fixed town. Dumb
/// record — <see cref="AssetManifestLoader.Load"/> validates the schema
/// (version, catalog ids, kind vocabulary, path rules, path uniqueness, the
/// optional injected art-key sets) and throws naming the offending value on
/// any violation (the PartyOps/StartingRoster idiom).
/// </summary>
/// <param name="Version">The manifest schema version — must be 1.</param>
/// <param name="Themes">The dungeon theme packs (ids ⊆ <see cref="ThemeCatalog.V1"/>).</param>
/// <param name="Monsters">The monster battle-art entries (keys ⊆ the injected monster-art set when one is given).</param>
/// <param name="Bosses">The boss art entries — each stem must be a <see cref="BossCatalog.All"/> boss id.</param>
/// <param name="NpcPortraits">The NPC portrait entries.</param>
/// <param name="CharacterPortraits">The character portrait entries — keys ⊆ the injected 16-combo character-key set when one is given (D7).</param>
/// <param name="Castles">The castle variant packs (ids ⊆ the D8 v1 four).</param>
/// <param name="Town">The fixed Town of Valoria entries (backdrop + location arts).</param>
public record AssetManifest(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("themes")] IReadOnlyList<AssetPack> Themes,
    [property: JsonPropertyName("monsters")] IReadOnlyList<AssetEntry> Monsters,
    [property: JsonPropertyName("bosses")] IReadOnlyList<AssetEntry> Bosses,
    [property: JsonPropertyName("npc_portraits")] IReadOnlyList<AssetEntry> NpcPortraits,
    [property: JsonPropertyName("character_portraits")] IReadOnlyList<AssetEntry> CharacterPortraits,
    [property: JsonPropertyName("castles")] IReadOnlyList<AssetPack> Castles,
    [property: JsonPropertyName("town")] IReadOnlyList<AssetEntry> Town);

/// <summary>
/// The asset-manifest loader + schema validator (M7 T0.1; spec §15.1/§15.2,
/// §15.7 pack layouts; design decisions D1/D2/D9). <see cref="Load"/> parses
/// a manifest JSON file into the <see cref="AssetManifest"/> records and
/// validates the schema; <see cref="Missing"/> queries entry presence under
/// an assets root (the smoke-report path — absent binaries degrade to the
/// placeholder path in the Game layer, D1). Read-only by contract: no
/// Write/Save API. Every validation failure throws an
/// <see cref="ArgumentException"/> naming the offending value (version /
/// theme id / castle id / boss id / kind / path / key — the
/// PartyOps/StartingRoster idiom); malformed JSON throws
/// <see cref="JsonException"/> carrying the file path + parser detail; a
/// missing manifest file throws <see cref="FileNotFoundException"/> naming
/// the path.
/// </summary>
public static class AssetManifestLoader
{
    // ═══ Schema constants (ONE block — the whole validator's vocabulary) ═══
    // Not tunables (D7): these pin the manifest contract (orchestrator pins
    // 1–4); T1.4 authors the real manifest against them.

    /// <summary>The manifest schema version — the only accepted value (pin 4).</summary>
    private const int ManifestVersion = 1;

    // The 14-kind vocabulary AND the extension whitelist by kind (D3): image
    // kinds are .png only; the three audio kinds are .wav or .mp3. Extensions
    // match case-sensitively (lowercase, like the snake_case stems). The
    // dictionary's keys ARE the kind vocabulary — one source of truth.
    private static readonly IReadOnlyDictionary<string, string[]> ExtensionsByKind =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["tileset"] = [".png"],
            ["decor"] = [".png"],
            ["poi_marker"] = [".png"],
            ["ambience"] = [".wav", ".mp3"],
            ["music"] = [".wav", ".mp3"],
            ["monster_art"] = [".png"],
            ["boss_art"] = [".png"],
            ["portrait_npc"] = [".png"],
            ["portrait_character"] = [".png"],
            ["portrait_occupant"] = [".png"],
            ["town_backdrop"] = [".png"],
            ["town_location"] = [".png"],
            ["castle_entry"] = [".png"],
            ["castle_ambient"] = [".wav", ".mp3"],
            ["castle_sigil"] = [".png"],
        };

    // The snake_case stem rule per path segment (pin 4): lowercase letters +
    // digits, single underscores between tokens — no uppercase, no
    // leading/trailing/double underscore, no dots inside a stem.
    private static readonly Regex SnakeStemPattern = new("^[a-z0-9]+(?:_[a-z0-9]+)*$");

    /// <summary>
    /// Parses and schema-validates the asset-manifest JSON at
    /// <paramref name="path"/>. Validation order: version pin → theme packs
    /// (id then entries) → monsters → bosses (entries then the boss-id
    /// check) → NPC portraits → character portraits → castle packs (id then
    /// entries) → town; path uniqueness is checked across the WHOLE manifest
    /// as entries are walked. The optional key sets (pin 2 — the real
    /// MonsterArtMap/PortraitCatalog catalogs do not exist yet) add subset
    /// checks on top of the shape rules: a non-null set enforces that every
    /// <c>monster_art</c> / <c>portrait_character</c> entry's file stem is a
    /// member; null (the default) keeps the loader shape-only. T1.4 injects
    /// the real sets once T1.1/T1.3 land them. Deterministic: the same file
    /// yields the same records.
    /// </summary>
    /// <param name="path">The manifest JSON file path — no repo-root coupling in Core; the caller decides where the file lives.</param>
    /// <param name="validMonsterArtKeys">
    /// When non-null: every <c>monster_art</c> entry's key (file stem, e.g.
    /// <c>goblin</c> from <c>monsters/goblin.png</c>) must be a member. Null
    /// skips the subset check (shape-only mode).
    /// </param>
    /// <param name="validCharacterKeys">
    /// When non-null: every <c>portrait_character</c> entry's key (file
    /// stem, e.g. <c>human_fighter</c>) must be a member — the D7
    /// 16-combo (race × base class) rule; the exact-set "== the 16 combos"
    /// half of the rule is the caller's composition concern (inject the full
    /// set + author all 16 entries), the loader enforces the ⊆ half.
    /// </param>
    /// <returns>The parsed + validated manifest.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="FileNotFoundException">
    /// The manifest file does not exist — the message names the path.
    /// </exception>
    /// <exception cref="JsonException">
    /// The document is malformed (or a required property is missing or of the
    /// wrong type) — the message carries the file path + the parser detail.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A schema rule fails — the message names the offending value (version
    /// number / theme id / castle id / boss id / kind / path / key), the
    /// PartyOps/StartingRoster idiom.
    /// </exception>
    public static AssetManifest Load(
        string path,
        IReadOnlyCollection<string>? validMonsterArtKeys = null,
        IReadOnlyCollection<string>? validCharacterKeys = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"Asset manifest file not found: '{path}'.", path);
        }

        string json = File.ReadAllText(path);
        AssetManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<AssetManifest>(json)
                ?? throw new JsonException("The JSON document is null — expected an asset manifest object.");
        }
        catch (JsonException ex)
        {
            // JsonException has no (message, inner) constructor — the parser
            // detail rides in the message instead.
            throw new JsonException($"Malformed asset manifest '{path}': {ex.Message}");
        }

        Validate(manifest, validMonsterArtKeys, validCharacterKeys);
        return manifest;
    }

    /// <summary>
    /// Queries entry presence: walks the manifest in fixed order (Themes →
    /// Monsters → Bosses → NpcPortraits → CharacterPortraits → Castles →
    /// Town — pin 6) and returns the repo-relative <see cref="AssetEntry.Path"/>
    /// strings of the entries whose file is absent under
    /// <paramref name="assetsRoot"/> (<see cref="Path.Combine"/>), empty when
    /// all are present. Deterministic: the same manifest + root yield the
    /// same list. This is the smoke-report input — the Game layer's
    /// placeholder path stays green for whatever it reports (D1).
    /// </summary>
    /// <param name="assetsRoot">The assets root directory the entry paths resolve under.</param>
    /// <param name="manifest">The parsed manifest to walk.</param>
    /// <returns>The absent entries' repo-relative paths, in manifest order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="assetsRoot"/> or <paramref name="manifest"/> is null.</exception>
    public static IReadOnlyList<string> Missing(string assetsRoot, AssetManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(assetsRoot);
        ArgumentNullException.ThrowIfNull(manifest);

        var missing = new List<string>();

        void Walk(IReadOnlyList<AssetEntry> entries)
        {
            foreach (AssetEntry entry in entries)
            {
                if (!File.Exists(Path.Combine(assetsRoot, entry.Path)))
                {
                    missing.Add(entry.Path);
                }
            }
        }

        foreach (AssetPack theme in manifest.Themes)
        {
            Walk(theme.Entries);
        }

        Walk(manifest.Monsters);
        Walk(manifest.Bosses);
        Walk(manifest.NpcPortraits);
        Walk(manifest.CharacterPortraits);

        foreach (AssetPack castle in manifest.Castles)
        {
            Walk(castle.Entries);
        }

        Walk(manifest.Town);
        return missing;
    }

    /// <summary>
    /// The schema validator (pins 1–4): version pin, catalog id checks
    /// against the LIVE catalogs (ThemeCatalog.V1 / BossCatalog.All) and the
    /// D8 castle constant, then the per-entry rules (kind vocabulary, path
    /// shape, extension whitelist, whole-manifest path uniqueness, optional
    /// injected key-set subsets). Throws ArgumentException naming the
    /// offending value on the first violation.
    /// </summary>
    private static void Validate(
        AssetManifest manifest,
        IReadOnlyCollection<string>? validMonsterArtKeys,
        IReadOnlyCollection<string>? validCharacterKeys)
    {
        if (manifest.Version != ManifestVersion)
        {
            throw new ArgumentException(
                $"Asset manifest version must be {ManifestVersion}, got {manifest.Version}.");
        }

        var seenPaths = new HashSet<string>(StringComparer.Ordinal);

        foreach (AssetPack theme in manifest.Themes)
        {
            if (ThemeCatalog.V1.All(t => t.Id != theme.Id))
            {
                throw new ArgumentException(
                    $"Unknown theme id '{theme.Id}' — theme ids must be one of the v1 themes "
                    + $"({string.Join(", ", ThemeCatalog.V1.Select(t => t.Id))}).");
            }

            foreach (AssetEntry entry in theme.Entries)
            {
                ValidateEntry(entry, $"theme '{theme.Id}'", seenPaths, validMonsterArtKeys, validCharacterKeys);
            }
        }

        foreach (AssetEntry monster in manifest.Monsters)
        {
            ValidateEntry(monster, "monsters", seenPaths, validMonsterArtKeys, validCharacterKeys);
        }

        foreach (AssetEntry boss in manifest.Bosses)
        {
            // The boss id IS the file stem (pin 3 — e.g. "skeleton_warlord"
            // from "bosses/skeleton_warlord.png"): it must resolve in the
            // live BossCatalog.
            string bossId = ValidateEntry(boss, "bosses", seenPaths, validMonsterArtKeys, validCharacterKeys);
            if (BossCatalog.All.All(b => b.Id != bossId))
            {
                throw new ArgumentException(
                    $"Unknown boss id '{bossId}' (path '{boss.Path}') — boss ids must be one of the nine v1 bosses "
                    + $"({string.Join(", ", BossCatalog.All.Select(b => b.Id))}).");
            }
        }

        foreach (AssetEntry npcPortrait in manifest.NpcPortraits)
        {
            ValidateEntry(npcPortrait, "npc_portraits", seenPaths, validMonsterArtKeys, validCharacterKeys);
        }

        foreach (AssetEntry characterPortrait in manifest.CharacterPortraits)
        {
            ValidateEntry(characterPortrait, "character_portraits", seenPaths, validMonsterArtKeys, validCharacterKeys);
        }

        IReadOnlyList<string> manifestCastleIds = PortraitCatalog.V1CastleVariants;
        foreach (AssetPack castle in manifest.Castles)
        {
            if (!manifestCastleIds.Contains(castle.Id, StringComparer.Ordinal))
            {
                throw new ArgumentException(
                    $"Unknown castle pack id '{castle.Id}' — the active theme pack's manifest castle ids are "
                    + $"{string.Join(", ", manifestCastleIds)} (variants without art are not manifest-shippable).");
            }

            foreach (AssetEntry entry in castle.Entries)
            {
                ValidateEntry(entry, $"castle '{castle.Id}'", seenPaths, validMonsterArtKeys, validCharacterKeys);
            }
        }

        foreach (AssetEntry townEntry in manifest.Town)
        {
            ValidateEntry(townEntry, "town", seenPaths, validMonsterArtKeys, validCharacterKeys);
        }
    }

    /// <summary>
    /// Validates one entry — kind vocabulary, path shape, extension
    /// whitelist, whole-manifest path uniqueness, then the optional injected
    /// key-set subset checks (by kind: <c>monster_art</c> /
    /// <c>portrait_character</c>, wherever the entry lives) — and returns
    /// its file stem (the key for the art-key and boss-id rules). Throws
    /// ArgumentException naming the offending kind / path / key on the first
    /// violation (the PartyOps/StartingRoster idiom).
    /// </summary>
    /// <param name="section">Where the entry lives, for the error message (e.g. <c>theme 'crypt'</c>, <c>monsters</c>).</param>
    private static string ValidateEntry(
        AssetEntry entry,
        string section,
        HashSet<string> seenPaths,
        IReadOnlyCollection<string>? validMonsterArtKeys,
        IReadOnlyCollection<string>? validCharacterKeys)
    {
        if (!ExtensionsByKind.TryGetValue(entry.Kind, out string[]? allowedExtensions))
        {
            throw new ArgumentException(
                $"Unknown asset kind '{entry.Kind}' (path '{entry.Path}' in {section}).");
        }

        (string FullStem, string Extension) = ValidatePath(entry.Path, section);

        // The entry's key is the FILE stem — the last '/'-separated segment
        // minus the extension (pin 2: "goblin" from "monsters/goblin.png",
        // "human_fighter" from "portraits/characters/human_fighter.png").
        string fileStem = FullStem[(FullStem.LastIndexOf('/') + 1)..];

        if (!allowedExtensions.Contains(Extension, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Asset kind '{entry.Kind}' (path '{entry.Path}' in {section}) allows only "
                + $"{string.Join(" or ", allowedExtensions.Select(e => $"'{e}'"))}, got '{Extension}'.");
        }

        if (!seenPaths.Add(entry.Path))
        {
            throw new ArgumentException(
                $"Duplicate asset path '{entry.Path}' (in {section}) — paths must be unique across the whole manifest.");
        }

        if (validMonsterArtKeys is not null && entry.Kind == "monster_art"
            && !validMonsterArtKeys.Contains(fileStem, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Monster art key '{fileStem}' (path '{entry.Path}' in {section}) is not in the injected monster-art key set.");
        }

        if (validCharacterKeys is not null && entry.Kind == "portrait_character"
            && !validCharacterKeys.Contains(fileStem, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Character portrait key '{fileStem}' (path '{entry.Path}' in {section}) is not in the injected character-key set.");
        }

        return fileStem;
    }

    /// <summary>
    /// Validates the repo-relative path shape of <paramref name="path"/>
    /// (pin 4) and returns its (stem, extension) split at the single '.'
    /// separator — the stem is the full path minus the extension (the
    /// caller takes its last '/'-separated segment as the file stem for the
    /// key rules), the extension carries its leading dot (whitelist form). Rules: non-empty, forward slashes only (no backslashes),
    /// repo-relative (no leading '/'), no '..' or empty segments, every
    /// '/'-separated segment of the stem snake_case
    /// (<c>^[a-z0-9]+(?:_[a-z0-9]+)*$</c>), and exactly one '.' in the whole
    /// path (the extension separator — no dots inside stems, no double
    /// extensions). Throws ArgumentException naming the path on the first
    /// violation.
    /// </summary>
    private static (string Stem, string Extension) ValidatePath(string path, string section)
    {
        if (path.Length == 0)
        {
            throw new ArgumentException($"Asset path must not be empty (in {section}).");
        }

        if (path.Contains('\\'))
        {
            throw new ArgumentException(
                $"Asset path '{path}' (in {section}) must use forward slashes — backslashes are not allowed.");
        }

        if (path.StartsWith('/'))
        {
            throw new ArgumentException(
                $"Asset path '{path}' (in {section}) must be repo-relative — a leading '/' is not allowed.");
        }

        int firstDot = path.IndexOf('.');
        if (firstDot < 0 || path.IndexOf('.', firstDot + 1) >= 0)
        {
            throw new ArgumentException(
                $"Asset path '{path}' (in {section}) must have exactly one extension.");
        }

        string stem = path[..firstDot];
        string extension = path[firstDot..]; // includes the leading '.' (whitelist form)

        foreach (string segment in stem.Split('/'))
        {
            if (!SnakeStemPattern.IsMatch(segment))
            {
                throw new ArgumentException(
                    $"Asset path '{path}' (in {section}) must be snake_case — every '/'-separated segment of the stem "
                    + $"must match ^[a-z0-9]+(?:_[a-z0-9]+)*$ (got '{segment}').");
            }
        }

        return (stem, extension);
    }
}
