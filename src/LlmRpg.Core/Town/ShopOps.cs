using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Town;

// Shop commerce (T1.3, M2 Phase 1 — plan docs/plans/m2.md §6): the pure
// buy/sell ops on an InventoryFile (spec A.5 §10 — "Shops are deterministic
// UI (buy/sell/craft/upgrade menus) — the LLM does not run commerce"; D4).
// PURE FUNCTIONS composing the M1 InventoryOps (the InventoryOps pattern):
// every op returns a NEW InventoryFile — the input survives untouched, and
// every throw fires BEFORE any currency/item change is built, so even the
// rejected paths touch nothing. NO new tunables live here: every price is
// delegated to ShopCatalog's D4 pricing rules (its ONE constants block —
// retuned at M7): buy = BuyPriceGold (Value) for everything except the rare
// items (shard-priced BuyPriceShards, apothecary rare stock only), sell =
// SellPriceGold (floor(Value / 2)) — and BOTH shops buy ANY owned item
// (treasures included), so the sell side has NO stock check.
//
// THROW CONVENTIONS (consistent with InventoryOps — "the id lookup runs
// first, then the quantity guard, then the held-balance rule"):
//   * an unknown shopId, an itemId outside the catalog, or an itemId outside
//     the shop's stock throws KeyNotFoundException — the codebase's
//     unknown-id idiom — with the message naming the offending id.
//   * qty < 1 throws ArgumentOutOfRangeException (the stack-quantity rule).
//   * insufficient funds throw InvalidOperationException via the currency
//     ops (SpendGold/SpendShards) — leaned on, never re-implemented; the
//     message names the held amount. Selling more than held throws
//     InvalidOperationException via RemoveItem, naming the id and the held
//     amount (a rejected removal never partially removes the stack).
// Validation order within an op: the shop lookup, then the item id, then the
// stock / qty guards, then the currency rule — so a typo'd id is reported as
// such even when the quantity would also be bad.

/// <summary>
/// The pure shop commerce rules (T1.3; spec A.5 §10, D4): <see cref="Buy"/>
/// (stock check + D4 pricing — gold for everything except the rare items,
/// which cost amber shards) and <see cref="Sell"/> (ANY owned item is
/// sellable at floor(Value / 2) gold — treasures included). Both compose the
/// M1 <see cref="InventoryOps"/> and return a NEW <see cref="InventoryFile"/> —
/// the input is never mutated, including on the throwing paths. See the file
/// header for the throw conventions.
/// </summary>
public static class ShopOps
{
    /// <summary>
    /// Buys <paramref name="qty"/> of <paramref name="itemId"/> at the shop
    /// <paramref name="shopId"/>: SPENDS first, then adds the stack (one op
    /// via the currency + item ops — all-or-nothing: every guard fires before
    /// anything is built). The shop must be known, the item must be a catalog
    /// id AND part of the shop's stock (D4 — derived from ItemCatalog), and
    /// <paramref name="qty"/> must be ≥ 1. A rare item (D4: shard-priced,
    /// apothecary rare stock only) costs <see cref="ShopCatalog.BuyPriceShards"/>
    /// amber shards each — the held shards must suffice; everything else
    /// costs <see cref="ShopCatalog.BuyPriceGold"/> gold each — the held gold
    /// must suffice. The input <paramref name="inv"/> is not mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="shopId">The shop id (a <see cref="ShopCatalog.All"/> id).</param>
    /// <param name="itemId">The catalog id to buy — must be in the shop's stock.</param>
    /// <param name="qty">How many to buy; must be ≥ 1.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the currency spent and the stack merged in.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="shopId"/> is not a known shop; <paramref name="itemId"/>
    /// is not a catalog id; or the item is not in the shop's stock — each
    /// message names the offending id.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="qty"/> is ≤ 0.</exception>
    /// <exception cref="InvalidOperationException">
    /// The currency is insufficient — gold for a non-rare item, amber shards
    /// for a rare one (the message names the held amount).
    /// </exception>
    public static InventoryFile Buy(InventoryFile inv, string shopId, string itemId, int qty)
    {
        ArgumentNullException.ThrowIfNull(inv);

        // The shop must be known — Stock throws KeyNotFoundException otherwise.
        IReadOnlyList<ItemDef> stock = ShopCatalog.Stock(shopId);

        // The item must be a catalog id (the message names the id) AND part of
        // the shop's stock (D4 — the message names the id).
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

        // Spend THEN add (D4 pricing): a rare item costs amber shards,
        // everything else gold. The spend ops throw InvalidOperationException
        // on insufficient funds (no re-implementation), so the buy is
        // all-or-nothing — nothing is built until the spend succeeds, and
        // AddItems cannot fail afterwards (id + qty are validated above).
        InventoryFile afterSpend = ShopCatalog.IsRare(item)
            ? InventoryOps.SpendShards(inv, ShopCatalog.BuyPriceShards(item) * qty)
            : InventoryOps.SpendGold(inv, ShopCatalog.BuyPriceGold(item) * qty);

        return InventoryOps.AddItems(afterSpend, [new InventoryItem(itemId, qty)]);
    }

    /// <summary>
    /// Sells <paramref name="qty"/> of <paramref name="itemId"/> at the shop
    /// <paramref name="shopId"/>: REMOVES the stacks first, then adds the gold
    /// <see cref="ShopCatalog.SellPriceGold"/> · <paramref name="qty"/>. ANY
    /// owned item is sellable (D4 — both shops buy, treasures included), so
    /// there is NO stock check: the shop only has to be known, the item a
    /// catalog id, the inventory must hold at least <paramref name="qty"/>,
    /// and <paramref name="qty"/> must be ≥ 1. The input
    /// <paramref name="inv"/> is not mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="shopId">The shop id (a <see cref="ShopCatalog.All"/> id).</param>
    /// <param name="itemId">The catalog id to sell — any owned item, stocked or not.</param>
    /// <param name="qty">How many to sell; must be ≥ 1 and ≤ the held qty.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the stacks reduced and the gold added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="shopId"/> is not a known shop, or <paramref name="itemId"/>
    /// is not a catalog id — each message names the offending id.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="qty"/> is ≤ 0.</exception>
    /// <exception cref="InvalidOperationException">
    /// The inventory holds fewer than <paramref name="qty"/> (the message
    /// names the id and the held amount; the stack is never partially removed).
    /// </exception>
    public static InventoryFile Sell(InventoryFile inv, string shopId, string itemId, int qty)
    {
        ArgumentNullException.ThrowIfNull(inv);

        // The shop must be known (KeyNotFoundException otherwise) — even
        // though the sell side has NO stock rule: both shops buy ANY owned
        // item (D4 — "treasures included; shops buy").
        ShopCatalog.ById(shopId);

        ItemDef item = ItemCatalog.ById(itemId);

        if (qty < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(qty), qty,
                $"Quantity must be ≥ 1, got {qty}.");
        }

        // Remove THEN add gold (D4: floor(Value / 2) per unit). RemoveItem
        // throws InvalidOperationException when the inventory holds fewer
        // than qty — the message names the id and the held amount, and a
        // rejected removal never partially removes the stack.
        InventoryFile afterRemove = InventoryOps.RemoveItem(inv, itemId, qty);
        return InventoryOps.AddGold(afterRemove, ShopCatalog.SellPriceGold(item) * qty);
    }
}
