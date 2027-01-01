using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

public record ItemBonus(int Atk, int Def, int Str, int Vit, int Int, int Wis, int Agi, int Luc);

/// <summary>A catalog item. Equipment items carry the theme-pack class ids that may equip them in <see cref="Classes"/> (empty for non-equipment).</summary>
public record ItemDef(
    string Id,
    string Name,
    string Tier,
    string Type,
    ItemBonus? Bonus,
    int Value,
    IReadOnlyList<string>? Classes = null)
{
    public bool AllowsClass(string classId) =>
        Classes is not null && Classes.Contains(classId, StringComparer.Ordinal);
}

public static class ItemCatalog
{
    public static IReadOnlyList<ItemDef> All => ThemePackRegistry.Current.Items;

    /// <summary>Looks up an item by id (throws KeyNotFoundException on unknown).</summary>
    public static ItemDef ById(string id) => ThemePackRegistry.Current.ItemById(id);
}
