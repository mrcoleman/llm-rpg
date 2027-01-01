using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Town;

/// <summary>
/// Pure buy/sell ops returning a new <see cref="InventoryFile"/>; all guards
/// fire before any change is built. <see cref="Buy"/> requires the item to
/// be in the shop's stock (rare items cost shards, others gold);
/// <see cref="Sell"/> accepts any owned item. Validation order: shop, item,
/// stock/qty, then funds — unknown ids throw
/// <see cref="KeyNotFoundException"/> naming the id.
/// </summary>
public static class ShopOps
{
    /// <summary>
    /// Buys <paramref name="qty"/> of <paramref name="itemId"/> at
    /// <paramref name="shopId"/>: spends first, then adds the stack
    /// (all-or-nothing; <paramref name="inv"/> is not mutated). Rare items
    /// cost shards each, everything else gold.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="shopId">A <see cref="ShopCatalog.All"/> id.</param>
    /// <param name="itemId">A catalog id in the shop's stock.</param>
    /// <param name="qty">How many to buy; must be ≥ 1.</param>
    /// <returns>A new inventory with currency spent and the stack merged in.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">Unknown shop or item id, or item not in stock (message names the id).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="qty"/> is ≤ 0.</exception>
    /// <exception cref="InvalidOperationException">Insufficient gold (non-rare) or shards (rare).</exception>
    public static InventoryFile Buy(InventoryFile inv, string shopId, string itemId, int qty)
    {
        ArgumentNullException.ThrowIfNull(inv);

        IReadOnlyList<ItemDef> stock = ShopCatalog.Stock(shopId);
        ItemDef item = ItemCatalog.ById(itemId);
        if (!stock.Any(entry => string.Equals(entry.Id, itemId, StringComparison.Ordinal)))
        {
            throw new KeyNotFoundException(
                $"Item '{itemId}' is not in the stock of shop '{shopId}'.");
        }

        if (qty < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(qty), qty,
                $"Quantity must be ≥ 1, got {qty}.");
        }

        // Spend then add: rare costs shards, else gold. The spend throws on
        // insufficient funds before anything is built, so the buy is all-or-nothing.
        InventoryFile afterSpend = ShopCatalog.IsRare(item)
            ? InventoryOps.SpendShards(inv, ShopCatalog.BuyPriceShards(item) * qty)
            : InventoryOps.SpendGold(inv, ShopCatalog.BuyPriceGold(item) * qty);

        return InventoryOps.AddItems(afterSpend, [new InventoryItem(itemId, qty)]);
    }

    /// <summary>
    /// Sells <paramref name="qty"/> of <paramref name="itemId"/> at
    /// <paramref name="shopId"/>: removes the stack first, then adds the
    /// gold. Any owned item is sellable (no stock check); the shop must be
    /// known. <paramref name="inv"/> is not mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="shopId">A <see cref="ShopCatalog.All"/> id.</param>
    /// <param name="itemId">A catalog id — any owned item, stocked or not.</param>
    /// <param name="qty">How many to sell; must be ≥ 1 and ≤ the held qty.</param>
    /// <returns>A new inventory with stacks reduced and gold added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">Unknown shop or item id (message names the id).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="qty"/> is ≤ 0.</exception>
    /// <exception cref="InvalidOperationException">Fewer than <paramref name="qty"/> held (stack never partially removed).</exception>
    public static InventoryFile Sell(InventoryFile inv, string shopId, string itemId, int qty)
    {
        ArgumentNullException.ThrowIfNull(inv);

        // Shop must be known, though sell has no stock check.
        ShopCatalog.ById(shopId);

        ItemDef item = ItemCatalog.ById(itemId);

        if (qty < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(qty), qty,
                $"Quantity must be ≥ 1, got {qty}.");
        }

        // Remove then add gold; RemoveItem throws if fewer than qty are held.
        InventoryFile afterRemove = InventoryOps.RemoveItem(inv, itemId, qty);
        return InventoryOps.AddGold(afterRemove, ShopCatalog.SellPriceGold(item) * qty);
    }
}
