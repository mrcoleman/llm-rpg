using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

/// <summary>A monster party in a theme band; size range is within [2, 4].</summary>
public record PartyDef(string Id, string Name, int MinSize, int MaxSize, IReadOnlyList<string> Species);

/// <summary>One level band of a theme; themes have exactly 3 bands, indexed 0..2.</summary>
public record ThemeBand(int LevelBandIndex, IReadOnlyList<PartyDef> Parties);

/// <summary>
/// A dungeon theme. <see cref="GearPools"/> is chest loot's equipment half
/// (three band lists). <see cref="ImpassableFloors"/> optionally names
/// impassable floor hazards the generator may place; null/empty keeps
/// generated floors byte-identical.
/// </summary>
public record ThemeDef(
    string Id,
    string DisplayName,
    string ElementalHook,
    IReadOnlyList<string> NameFragments,
    IReadOnlyList<string> ItemPool,
    IReadOnlyList<IReadOnlyList<string>> GearPools,
    IReadOnlyList<ThemeBand> Bands,
    IReadOnlyList<TilesetDef>? Tilesets = null,
    string? Family = null,
    string? StoryRole = null,
    string? Description = null,
    IReadOnlyList<TileCode>? ImpassableFloors = null);

/// <summary>The active pack's dungeon themes, in pack declaration order.</summary>
public static class ThemeCatalog
{
    public static IReadOnlyList<ThemeDef> V1 => ThemePackRegistry.Current.DungeonThemes;

    public static ThemeDef ById(string id) =>
        V1.FirstOrDefault(t => t.Id == id)
            ?? throw new KeyNotFoundException($"Unknown theme id '{id}'.");
}
