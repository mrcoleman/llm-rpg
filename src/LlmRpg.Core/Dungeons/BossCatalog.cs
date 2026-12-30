using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

// Boss catalog facade over the active theme pack (spec Appendix A.7, §15.3).

/// <summary>
/// A dungeon boss entry (game spec Appendix A.7, §15.3).
/// </summary>
public record BossDef(
    string Id,
    string Name,
    string ThemeId,
    IReadOnlyList<string>? MinionSpecies = null,
    int MinionCountMin = 0,
    int MinionCountMax = 0,
    CharacterResistances? Resistances = null,
    IReadOnlyList<string>? LootItemIds = null,
    int LootShards = 0,
    string? ArtKey = null,
    string? Description = null);

/// <summary>The active theme pack's boss catalog (declaration order).</summary>
public static class BossCatalog
{
    public static IReadOnlyList<BossDef> All => ThemePackRegistry.Current.Bosses;

    /// <summary>The bosses of one theme, in catalog order (unknown theme id → empty).</summary>
    public static IReadOnlyList<BossDef> ForTheme(string themeId) =>
        All.Where(b => b.ThemeId == themeId).ToArray();
}
