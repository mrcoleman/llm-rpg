using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Themes;

// Data-driven content packs: static catalog facades resolve the active pack
// through ThemePackRegistry, so engine rules stay shared while content is data.

public record RaceDef(string Id, string Name, ClassGrowth Modifiers);

/// <summary>One tileset style owned by a theme; generation assigns an index per cell and <see cref="Weight"/> (≥ 1) biases region sizes. A null surface list uses the single default variant; extra variants are explicit manifest paths.</summary>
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

public record BestiaryEntry(string Id, string Name, string ArtKey);

public record NpcDef(
    string Id,
    string Name,
    string Role,
    string Location,
    string ToneHint,
    string Persona,
    IReadOnlyList<string> CannedLines,
    string ThinkingFlavor);

public record TownLocationDef(string Role, string Label, string Flavor, string Art);

/// <summary>Town identity: hub flavor is <c>{Name} — {Tagline}</c>; locations are in hub order.</summary>
public record TownDef(string Name, string Tagline, IReadOnlyList<TownLocationDef> Locations)
{
    public TownLocationDef Location(string role) =>
        Locations.FirstOrDefault(l => l.Role == role)
            ?? throw new KeyNotFoundException($"Unknown town location role '{role}' in pack town.");
}

/// <summary>Story chapter guidance templates ({chapter}, {count}).</summary>
public record ChapterGuidanceDef(string Opening, string Middle, string Final);

/// <summary>Stub-arc sentence pools by chapter; templates may use <c>{theme_ref}</c>, <c>{boss_name}</c>, <c>{chapter}</c>, <c>{length}</c>, <c>{previous_ref}</c>, <c>{theme_role}</c>.</summary>
public record StubStoryDef(
    IReadOnlyList<string> Opening,
    IReadOnlyList<string> Middle,
    IReadOnlyList<string> Final,
    IReadOnlyList<string> OpeningSecond,
    IReadOnlyList<string> MiddleSecond,
    IReadOnlyList<string> FinalSecond);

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

public record SurfaceMaterialsDef(string Wall, string Floor, string Ceiling);

/// <summary>Art-direction metadata. <see cref="TilesetPrefix"/> overrides the prefix for tileset prompts; <see cref="SurfaceStyle"/> is the neutral material-only clause for surface textures.</summary>
public record ArtStyleDef(
    string Description,
    string Prefix,
    string Negative,
    string? TilesetPrefix = null,
    string? SurfaceStyle = null);

public record RecipeDef(
    string Id,
    string Name,
    string Kind,
    string OutputItemId,
    IReadOnlyList<InventoryItem> Inputs,
    int GoldCost,
    int ShardCost);

/// <summary>Immutable loaded pack with its source directory and lookup indexes.</summary>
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
