using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Town;

// Pure craft/upgrade rules: every op returns a new InventoryFile and
// validates before building, so throws leave the input untouched. Unknown
// recipe -> KeyNotFoundException; wrong kind, missing inputs, or
// unaffordable gold/shards -> InvalidOperationException. Step order:
// lookup, kind guard, inputs, gold, then shards.

/// <summary>Recipe: snake_case id, kind "craft"/"upgrade", output item, consumed inputs (exact qty; upgrades include the owned base gear), gold/shard costs.</summary>
public record CraftRecipe(string Id, string Name, string Kind, string OutputItemId,
    IReadOnlyList<InventoryItem> Inputs, int GoldCost, int ShardCost);

public static class BlacksmithOps
{
    /// <summary>Recipe table from the active theme pack; ops filter by <see cref="CraftRecipe.Kind"/>.</summary>
    public static IReadOnlyList<CraftRecipe> Recipes =>
        ThemePackRegistry.Current.Recipes
            .Select(r => new CraftRecipe(r.Id, r.Name, r.Kind, r.OutputItemId, r.Inputs, r.GoldCost, r.ShardCost))
            .ToArray();
    /// <summary>Crafts a "craft" recipe: consumes inputs, spends gold/shards, adds one output. Input is not mutated, including on throws.</summary>
    public static InventoryFile Craft(InventoryFile inv, string recipeId) =>
        Apply(inv, recipeId, "craft");

    /// <summary>Upgrades via an "upgrade" recipe: consumes base gear and materials, spends gold/shards, adds one output. Input is not mutated, including on throws.</summary>
    public static InventoryFile Upgrade(InventoryFile inv, string recipeId) =>
        Apply(inv, recipeId, "upgrade");

    // Shared mechanics: lookup, kind guard, then consume -> spend -> add
    // as pure InventoryOps steps; any throw discards intermediates.
    private static InventoryFile Apply(InventoryFile inv, string recipeId, string kind)
    {
        ArgumentNullException.ThrowIfNull(inv);

        CraftRecipe recipe = Recipes.FirstOrDefault(r => r.Id == recipeId)
            ?? throw new KeyNotFoundException($"Unknown blacksmith recipe id '{recipeId}'.");
        if (!string.Equals(recipe.Kind, kind, StringComparison.Ordinal))
        {
            string correctOp = kind == "upgrade" ? "Craft" : "Upgrade";
            throw new InvalidOperationException(
                $"Recipe '{recipeId}' is a \"{recipe.Kind}\" recipe — pass it to {correctOp} instead.");
        }

        InventoryFile current = inv;
        foreach (InventoryItem input in recipe.Inputs)
        {
            current = InventoryOps.RemoveItem(current, input.ItemId, input.Qty);
        }

        current = InventoryOps.SpendGold(current, recipe.GoldCost);
        current = InventoryOps.SpendShards(current, recipe.ShardCost);

        return InventoryOps.AddItems(current, [new InventoryItem(recipe.OutputItemId, 1)]);
    }
}
