using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Themes;

// Theme pack runtime model (data-driven content packs). A pack owns all of
// the theme-specific content the game used to hardcode in static C# tables:
// races, classes/skills/abilities, items + consumables + blacksmith recipes,
// dungeon themes (ordered, any count; each with one or more tilesets),
// bestiary/species art keys, bosses, NPC roster, castles, town labels/art,
// side quests, story copy/name pools and art style. The static catalog
// facades (ThemeCatalog, ItemCatalog, ClassTree, ...) resolve the ACTIVE pack
// through ThemePackRegistry, so engine rules stay shared while content is
// data-driven.

/// <summary>A playable race in a theme pack (spec §8.1).</summary>
public record RaceDef(string Id, string Name, ClassGrowth Modifiers);

/// <summary>
/// One tileset style/section owned by a dungeon theme. A theme may declare
/// several tilesets (e.g. crypt halls, sewer channels, mixed sewer-through-
/// crypt); dungeon generation assigns a tileset index per cell and stores the
/// assignment on the floor. <see cref="Weight"/> biases the region sizes
/// (≥ 1).
///
/// Each surface role owns one or more individual pack-relative PNG paths
/// (<see cref="Walls"/>, <see cref="Floors"/>, <see cref="Ceilings"/>,
/// <see cref="Doors"/>). A null list uses the single default variant for that
/// role (<c>themes/{theme}/wall_01.png</c> etc. for a single-tileset theme,
/// <c>themes/{theme}/tilesets/{tilesetId}/wall_01.png</c> for a multi-
/// tileset theme); additional variants are declared explicitly in the
/// manifest (<c>_02.png</c>, ...) or by count.
/// </summary>
public record TilesetDef(
    string Id,
    string Name,
    string Description,
    int Weight = 1,
    IReadOnlyList<string>? Walls = null,
    IReadOnlyList<string>? Floors = null,
    IReadOnlyList<string>? Ceilings = null,
    IReadOnlyList<string>? Doors = null,
    SurfaceMaterialsDef? SurfaceMaterials = null);

/// <summary>One bestiary species -> battle-art key mapping (spec §15.8).</summary>
public record BestiaryEntry(string Id, string Name, string ArtKey);

/// <summary>A theme-pack NPC roster entry (spec §7.1).</summary>
public record NpcDef(
    string Id,
    string Name,
    string Role,
    string Location,
    string ToneHint,
    string Persona,
    IReadOnlyList<string> CannedLines,
    string ThinkingFlavor);

/// <summary>One town location role (stable routing id) + theme label/flavor/art.</summary>
public record TownLocationDef(string Role, string Label, string Flavor, string Art);

/// <summary>
/// The town identity of a theme pack: name, tagline (the hub flavor line is
/// <c>{Name} — {Tagline}</c>) and the eight location rows in hub order.
/// </summary>
public record TownDef(string Name, string Tagline, IReadOnlyList<TownLocationDef> Locations)
{
    /// <summary>Looks up a location by its stable role id.</summary>
    public TownLocationDef Location(string role) =>
        Locations.FirstOrDefault(l => l.Role == role)
            ?? throw new KeyNotFoundException($"Unknown town location role '{role}' in pack town.");
}

/// <summary>Story chapter guidance templates ({chapter}, {count}).</summary>
public record ChapterGuidanceDef(string Opening, string Middle, string Final);

/// <summary>
/// The stub-arc narrative sentence pools: first-sentence templates by chapter
/// role and optional second-sentence pools. Templates may reference
/// <c>{theme_ref}</c>, <c>{boss_name}</c>, <c>{chapter}</c>, <c>{length}</c>,
/// <c>{previous_ref}</c> and <c>{theme_role}</c>.
/// </summary>
public record StubStoryDef(
    IReadOnlyList<string> Opening,
    IReadOnlyList<string> Middle,
    IReadOnlyList<string> Final,
    IReadOnlyList<string> OpeningSecond,
    IReadOnlyList<string> MiddleSecond,
    IReadOnlyList<string> FinalSecond);

/// <summary>
/// All theme-specific story/name-pool data consumed by campaign generation
/// and prompts.
/// </summary>
public record StoryPackDef(
    string CampaignTheme,
    ChapterGuidanceDef ChapterGuidance,
    IReadOnlyList<string> Adjectives,
    IReadOnlyList<string> Nouns,
    IReadOnlyList<string> FirstNames,
    IReadOnlyList<string> Surnames,
    IReadOnlyList<string> FlagNamePatterns,
    IReadOnlyList<string> FlagDetails,
    IReadOnlyList<string> TitleTemplates,
    StubStoryDef Stub,
    string EpilogueFallback);

/// <summary>A material-only surface prompt spec per tileset role.</summary>
public record SurfaceMaterialsDef(string Wall, string Floor, string Ceiling);

/// <summary>
/// Art-direction metadata: human description + prompt prefix/negative. The
/// optional <see cref="TilesetPrefix"/> overrides the prefix for legacy
/// tileset prompts; <see cref="SurfaceStyle"/> is the neutral material-only
/// style clause used for wall/floor/ceiling/door/hazard surface textures.
/// </summary>
public record ArtStyleDef(
    string Description,
    string Prefix,
    string Negative,
    string? TilesetPrefix = null,
    string? SurfaceStyle = null);

/// <summary>
/// One blacksmith recipe (craft or upgrade) from a theme pack (spec §10).
/// </summary>
public record RecipeDef(
    string Id,
    string Name,
    string Kind,
    string OutputItemId,
    IReadOnlyList<InventoryItem> Inputs,
    int GoldCost,
    int ShardCost);

/// <summary>
/// A fully loaded, validated theme pack. Instances are immutable and carry
/// their source directory (for asset resolution) plus dictionary indexes used
/// by the static catalog facades.
/// </summary>
public sealed class ThemePack
{
    public required string RootDir { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public required string Author { get; init; }
    public required string Description { get; init; }
    public required ArtStyleDef ArtStyle { get; init; }
    public required TownDef Town { get; init; }
    public required IReadOnlyList<RaceDef> Races { get; init; }
    public required IReadOnlyList<ClassDef> Classes { get; init; }
    public required IReadOnlyList<AbilityDef> Abilities { get; init; }
    public required IReadOnlyList<ItemDef> Items { get; init; }
    public required IReadOnlyList<ConsumableEffect> ConsumableEffects { get; init; }
    public required IReadOnlyList<RecipeDef> Recipes { get; init; }
    public required IReadOnlyList<ThemeDef> DungeonThemes { get; init; }
    public required IReadOnlyList<BestiaryEntry> Bestiary { get; init; }
    public required IReadOnlyList<BossDef> Bosses { get; init; }
    public required IReadOnlyList<NpcDef> Npcs { get; init; }
    public required IReadOnlyList<CastleVariant> Castles { get; init; }
    public required IReadOnlyList<SideQuestDef> SideQuests { get; init; }
    public required StoryPackDef Story { get; init; }

    /// <summary>The pack's asset root: <c>&lt;RootDir&gt;/assets</c>.</summary>
    public string AssetsRoot => Path.Combine(RootDir, "assets");

    public IReadOnlyDictionary<string, ThemeDef> ThemesById { get; init; } = null!;
    public IReadOnlyDictionary<string, RaceDef> RacesById { get; init; } = null!;
    public IReadOnlyDictionary<string, ClassDef> ClassesById { get; init; } = null!;
    public IReadOnlyDictionary<string, AbilityDef> AbilitiesById { get; init; } = null!;
    public IReadOnlyDictionary<string, ItemDef> ItemsById { get; init; } = null!;
    public IReadOnlyDictionary<string, ConsumableEffect> ConsumableEffectsById { get; init; } = null!;
    public IReadOnlyDictionary<string, RecipeDef> RecipesById { get; init; } = null!;
    public IReadOnlyDictionary<string, BossDef> BossesById { get; init; } = null!;
    public IReadOnlyDictionary<string, NpcDef> NpcsById { get; init; } = null!;
    public IReadOnlyDictionary<string, CastleVariant> CastlesById { get; init; } = null!;
    public IReadOnlyDictionary<string, BestiaryEntry> BestiaryById { get; init; } = null!;

    /// <summary>Species id -> battle-art key (built from <see cref="Bestiary"/>).</summary>
    public IReadOnlyDictionary<string, string> MonsterArtKeyBySpecies { get; init; } = null!;

    /// <summary>Theme id -> unique art keys in first-occurrence pool order.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ArtKeysByTheme { get; init; } = null!;

    /// <summary>All monster art keys across themes, catalog order, deduped.</summary>
    public IReadOnlyList<string> AllMonsterArtKeys { get; init; } = null!;

    /// <summary>Castle variants that actually ship art in this pack (manifest castle packs).</summary>
    public IReadOnlyList<CastleVariant> CastleArtPacks => Castles.Where(c => c.HasArt).ToArray();

    public ThemeDef ThemeById(string id) =>
        ThemesById.TryGetValue(id, out ThemeDef? theme)
            ? theme
            : throw new KeyNotFoundException($"Unknown theme id '{id}'.");

    public ItemDef ItemById(string id) =>
        ItemsById.TryGetValue(id, out ItemDef? item)
            ? item
            : throw new KeyNotFoundException($"Unknown item id '{id}'.");

    public ClassDef ClassById(string id) =>
        ClassesById.TryGetValue(id, out ClassDef? cls)
            ? cls
            : throw new KeyNotFoundException($"Unknown class id '{id}'.");

    public RaceDef RaceById(string id) =>
        RacesById.TryGetValue(id, out RaceDef? race)
            ? race
            : throw new ArgumentException($"Unknown race '{id}'.", nameof(id));

    public CastleVariant CastleById(string id) =>
        CastlesById.TryGetValue(id, out CastleVariant? castle)
            ? castle
            : throw new ArgumentException($"Unknown castle variant id '{id}'.", nameof(id));

    public NpcDef? NpcById(string id) =>
        NpcsById.TryGetValue(id, out NpcDef? npc) ? npc : null;
}
