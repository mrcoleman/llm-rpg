using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Assets;

public record AssetEntry(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("path")] string Path);

public record AssetPack(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("entries")] IReadOnlyList<AssetEntry> Entries);

public record AssetManifest(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("themes")] IReadOnlyList<AssetPack> Themes,
    [property: JsonPropertyName("monsters")] IReadOnlyList<AssetEntry> Monsters,
    [property: JsonPropertyName("bosses")] IReadOnlyList<AssetEntry> Bosses,
    [property: JsonPropertyName("npc_portraits")] IReadOnlyList<AssetEntry> NpcPortraits,
    [property: JsonPropertyName("character_portraits")] IReadOnlyList<AssetEntry> CharacterPortraits,
    [property: JsonPropertyName("castles")] IReadOnlyList<AssetPack> Castles,
    [property: JsonPropertyName("town")] IReadOnlyList<AssetEntry> Town);

// Read-only: Load validates the schema only. Missing binaries degrade to
// placeholders in the game layer; this loader throws only on schema errors.
public static class AssetManifestLoader
{

    private const int ManifestVersion = 1;

    // Keys are the kind vocabulary. Image kinds are .png only; audio kinds
    // are .wav/.mp3. Extensions match case-sensitively.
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

    private static readonly Regex SnakeStemPattern = new("^[a-z0-9]+(?:_[a-z0-9]+)*$");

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
            throw new JsonException($"Malformed asset manifest '{path}': {ex.Message}");
        }

        Validate(manifest, validMonsterArtKeys, validCharacterKeys);
        return manifest;
    }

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

    // Returns the file stem: it is the entry's key, and for bosses the id.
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
        string extension = path[firstDot..];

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
