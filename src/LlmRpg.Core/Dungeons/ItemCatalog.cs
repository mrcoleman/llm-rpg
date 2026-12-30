using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

// Item catalog facade over the active theme pack (spec §15.2, Appendix A.7).

/// <summary>Stat modifiers an equipment item grants (spec §15.2).</summary>
public record ItemBonus(int Atk, int Def, int Str, int Vit, int Int, int Wis, int Agi, int Luc);

/// <summary>
/// A catalog item (spec §15.2). Equipment items carry the theme-pack class
/// ids that may equip them in <see cref="Classes"/> (empty for non-equipment).
/// </summary>
public record ItemDef(
    string Id,
    string Name,
    string Tier,
    string Type,
    ItemBonus? Bonus,
    int Value,
    IReadOnlyList<string>? Classes = null)
{
    /// <summary>Whether <paramref name="classId"/> may equip this item.</summary>
    public bool AllowsClass(string classId) =>
        Classes is not null && Classes.Contains(classId, StringComparer.Ordinal);
}

/// <summary>The active theme pack's item table, in declaration order.</summary>
public static class ItemCatalog
{
    public static IReadOnlyList<ItemDef> All => ThemePackRegistry.Current.Items;

    /// <summary>Looks up an item by id (throws KeyNotFoundException on unknown).</summary>
    public static ItemDef ById(string id) => ThemePackRegistry.Current.ItemById(id);
}
