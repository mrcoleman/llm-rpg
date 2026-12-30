using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Town;

// Blacksmith crafting (T1.4, M2 Phase 1 — plan docs/plans/m2.md §6): the pure
// craft/upgrade rules on an InventoryFile (spec A.5 §10 — "Blacksmith
// crafting = recipe table (materials + gold → gear); upgrades = +tiers with
// rising cost (gold, then shards)"; design decision D5 — craft + upgrade are
// ONE static recipe table, NO item-instance/enchantment model: an upgrade
// swaps the recipe output for a tier-up variant, which keeps M2 honest and
// deterministic; per-item persistent upgrades belong to the M7 gear pass).
// PURE FUNCTIONS composing the M1 InventoryOps (the ShopOps pattern): every
// op returns a NEW InventoryFile — the input survives untouched, and every
// step validates BEFORE building (the InventoryOps contract), so even the
// rejected paths touch nothing: the consume → spend → add chain simply
// discards its intermediates on any throw. The recipe costs live in the ONE
// Recipes constants block below — tunable placeholders retuned by the M7
// balancing pass (D5).
//
// THROW CONVENTIONS (consistent with ShopOps/InventoryOps — "the id lookup
// runs first, then the held-balance rules"):
//   * an unknown recipeId throws KeyNotFoundException — the codebase's
//     unknown-id idiom — with the message naming the offending id.
//   * a recipe of the WRONG kind (an upgrade id passed to Craft, or a craft
//     id passed to Upgrade) throws InvalidOperationException naming the
//     recipe id and its actual kind — the recipe exists, the op/id mismatch
//     is the state violation (the codebase's state-violation type).
//   * a missing input stack (the inventory holds fewer than the recipe
//     requires) throws InvalidOperationException via RemoveItem, naming the
//     item id and the held amount (a rejected removal never partially
//     removes the stack).
//   * insufficient gold/shards throw InvalidOperationException via
//     SpendGold/SpendShards — leaned on, never re-implemented; the message
//     names the held amount.
// Step order within an op: the recipe lookup, then the kind guard, then the
// input stacks (table order), then gold, then shards — so a missing input is
// reported before an unaffordable cost.

/// <summary>
/// A blacksmith recipe (T1.4; spec §10, D5): <see cref="Id"/> the snake_case
/// table key, <see cref="Name"/> the display name, <see cref="Kind"/> one of
/// "craft"/"upgrade" (the table is shared — <see cref="BlacksmithOps.Craft"/>
/// and <see cref="BlacksmithOps.Upgrade"/> filter by it), <see
/// cref="OutputItemId"/> the crafted / tier-up gear id the recipe produces,
/// <see cref="Inputs"/> the consumed stacks (exact qty each; an upgrade
/// recipe's inputs include the owned base gear), and the <see
/// cref="GoldCost"/> / <see cref="ShardCost"/> — the shard cost is the §10
/// "rising cost" carried by the T3+ results (0 on every gold-only recipe).
/// </summary>
public record CraftRecipe(string Id, string Name, string Kind, string OutputItemId,
    IReadOnlyList<InventoryItem> Inputs, int GoldCost, int ShardCost);

/// <summary>
/// The pure blacksmith rules (T1.4; spec A.5 §10, D5): <see cref="Craft"/>
/// (materials + gold → a crafted variant) and <see cref="Upgrade"/> (owned
/// base gear + materials + gold — shards for the T3+ results — → a tier-up
/// variant), both driven by the ONE static <see cref="Recipes"/> table and
/// both returning a NEW <see cref="InventoryFile"/> — the input is never
/// mutated, including on the throwing paths. See the file header for the
/// throw conventions.
/// </summary>
public static class BlacksmithOps
{
    // ═══ Recipe table (D5 — ONE constants block; tunable placeholders) ═════
    // 3 craft recipes (materials + gold → a crafted variant) + 3 upgrade
    // recipes (owned base gear + materials + gold → a tier-up variant). The
    // steel_sword → runed_steel_blade upgrade carries the shard cost — the
    // §10 "rising cost (gold, then shards)" on the T3+ result. Every cost and
    // quantity is a tunable placeholder retuned by the M7 balancing pass; the
    // output variants live in ItemCatalog (steel_sword / studded_leather_armor
    // / ironwood_shield / runed_steel_blade — T2–T3, bonuses strictly better
    // than the T1 starter gear they improve on).

    /// <summary>
    /// The recipe table — every craft AND upgrade recipe (D5: one table; the
    /// ops filter by <see cref="CraftRecipe.Kind"/>). Recipe ids are
    /// snake_case; <see cref="CraftRecipe.Inputs"/> are the consumed stacks
    /// (exact qty each).
    /// </summary>
    public static IReadOnlyList<CraftRecipe> Recipes =>
        ThemePackRegistry.Current.Recipes
            .Select(r => new CraftRecipe(r.Id, r.Name, r.Kind, r.OutputItemId, r.Inputs, r.GoldCost, r.ShardCost))
            .ToArray();
    /// <summary>
    /// Crafts recipe <paramref name="recipeId"/>: consumes every input stack
    /// (exact qty each), spends the recipe's gold (and shard) cost, and adds
    /// ONE of <see cref="CraftRecipe.OutputItemId"/>. The recipe must be a
    /// "craft" recipe — an "upgrade" id throws
    /// <see cref="InvalidOperationException"/> naming the id. The input
    /// <paramref name="inv"/> is not mutated, including on the throwing
    /// paths.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="recipeId">A "craft" recipe id from <see cref="Recipes"/>.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the inputs consumed, the costs spent and the output added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="recipeId"/> is not a recipe id (the message names the id).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="recipeId"/> names an "upgrade" recipe (the message
    /// names the id); OR an input stack is not fully held (the message names
    /// the item and the held amount — no partial removal); OR the gold/shard
    /// cost is unaffordable (the message names the held amount).
    /// </exception>
    public static InventoryFile Craft(InventoryFile inv, string recipeId) =>
        Apply(inv, recipeId, "craft");

    /// <summary>
    /// Upgrades via recipe <paramref name="recipeId"/>: consumes the owned
    /// base gear + the material inputs (exact qty each), spends the recipe's
    /// gold (and shard) cost, and adds ONE of <see
    /// cref="CraftRecipe.OutputItemId"/>. The recipe must be an "upgrade"
    /// recipe — a "craft" id throws <see cref="InvalidOperationException"/>
    /// naming the id. The input <paramref name="inv"/> is not mutated,
    /// including on the throwing paths.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="recipeId">An "upgrade" recipe id from <see cref="Recipes"/>.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the inputs consumed, the costs spent and the output added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="recipeId"/> is not a recipe id (the message names the id).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="recipeId"/> names a "craft" recipe (the message names
    /// the id); OR an input stack is not fully held (the message names the
    /// item and the held amount — no partial removal); OR the gold/shard cost
    /// is unaffordable (the message names the held amount).
    /// </exception>
    public static InventoryFile Upgrade(InventoryFile inv, string recipeId) =>
        Apply(inv, recipeId, "upgrade");

    /// <summary>
    /// The shared craft/upgrade mechanics (D5 — identical for both kinds):
    /// look the recipe up, guard its kind, then consume → spend → add as pure
    /// InventoryOps steps. Every step validates BEFORE building, so any throw
    /// discards the intermediates and the input <paramref name="inv"/>
    /// survives untouched — the op is all-or-nothing from the caller's point
    /// of view.
    /// </summary>
    private static InventoryFile Apply(InventoryFile inv, string recipeId, string kind)
    {
        ArgumentNullException.ThrowIfNull(inv);

        // The recipe must exist (KeyNotFoundException otherwise — the message
        // names the id) and carry the requested kind: Craft takes "craft"
        // recipes, Upgrade takes "upgrade" recipes, and an id of the wrong
        // kind is the state violation (InvalidOperationException — the
        // message names the id and its actual kind).
        CraftRecipe recipe = Recipes.FirstOrDefault(r => r.Id == recipeId)
            ?? throw new KeyNotFoundException($"Unknown blacksmith recipe id '{recipeId}'.");
        if (!string.Equals(recipe.Kind, kind, StringComparison.Ordinal))
        {
            string correctOp = kind == "upgrade" ? "Craft" : "Upgrade";
            throw new InvalidOperationException(
                $"Recipe '{recipeId}' is a \"{recipe.Kind}\" recipe — pass it to {correctOp} instead.");
        }

        // Consume the inputs (exact qty each) — RemoveItem throws
        // InvalidOperationException naming the item id and the held amount on
        // a shortfall (a rejected removal never partially removes the stack).
        InventoryFile current = inv;
        foreach (InventoryItem input in recipe.Inputs)
        {
            current = InventoryOps.RemoveItem(current, input.ItemId, input.Qty);
        }

        // Then pay the costs — SpendGold/SpendShards throw on insufficient
        // funds (naming the held amount); a 0 cost is a no-op step.
        current = InventoryOps.SpendGold(current, recipe.GoldCost);
        current = InventoryOps.SpendShards(current, recipe.ShardCost);

        // Then add the output (ONE unit of the crafted / tier-up variant —
        // AddItems merges it into any held stack of the same id).
        return InventoryOps.AddItems(current, [new InventoryItem(recipe.OutputItemId, 1)]);
    }
}
