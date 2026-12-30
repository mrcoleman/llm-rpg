using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

// Theme models (spec Appendix A.7 / §15.7) + the active-pack catalog facade.
// The actual v1 theme data lives in the active theme pack's theme.json
// (built-in high_fantasy preserves crypt/ember/frost exactly); ThemeCatalog
// delegates to ThemePackRegistry.Current so engine code stays unchanged
// while packs remain fully data-driven.

/// <summary>
/// A monster party within a theme band: a unique id (unique per theme), a
/// display name, a size range within [2, 4] (spec §15.1), and the
/// snake_case species ids that may appear in it (spec §15.8).
/// </summary>
public record PartyDef(string Id, string Name, int MinSize, int MaxSize, IReadOnlyList<string> Species);

/// <summary>
/// One level band of a theme. Themes have exactly 3 bands, indexed 0..2
/// (spec §15.1).
/// </summary>
public record ThemeBand(int LevelBandIndex, IReadOnlyList<PartyDef> Parties);

/// <summary>
/// A dungeon theme (spec Appendix A.7 / §15.7). <see cref="ElementalHook"/>
/// is a short snake_case token naming the theme's elemental flavor.
/// <see cref="GearPools"/> is the chest loot's equipment half (three band
/// lists). <see cref="Tilesets"/> lists the ordered tileset styles/sections
/// the dungeon generator can mix; <see cref="Family"/> groups variations
/// (e.g. multiple crypt-themed entries); <see cref="StoryRole"/> is the
/// chapter-fit phrase used by stub narrative; <see cref="Description"/> is
/// art/prompt copy. <see cref="ImpassableFloors"/> optionally names the
/// theme-appropriate impassable floor hazards (water, sewage, pit, lava,
/// mire, void) the generator may place in rooms and the asset planner emits
/// floor textures for; null/empty keeps legacy floors byte-identical.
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

/// <summary>
/// The active pack's dungeon themes, in pack declaration order, with
/// <see cref="ById"/> throwing <see cref="KeyNotFoundException"/> on an
/// unknown id.
/// </summary>
public static class ThemeCatalog
{
    /// <summary>The active theme pack's dungeon themes, in pack order.</summary>
    public static IReadOnlyList<ThemeDef> V1 => ThemePackRegistry.Current.DungeonThemes;

    /// <summary>Looks up a theme by its snake_case id.</summary>
    public static ThemeDef ById(string id) =>
        V1.FirstOrDefault(t => t.Id == id)
            ?? throw new KeyNotFoundException($"Unknown theme id '{id}'.");
}
