using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Town;

// ShopCatalog (T1.2, M2 Phase 1 — plan docs/plans/m2.md §6): the two town
// shops of the §7 table (Appendix A.4) — "Apothecary & Shop: Potions,
// consumables, materials, rare stock (shards)" and "Blacksmith's Forge:
// Buy/sell weapons & armor, craft from materials, upgrade gear". Stock and
// pricing are DERIVED from ItemCatalog (design decision D4 — no shop-item
// tables): the apothecary stocks every consumable + material plus its rare
// stock (the IsRare items — in the current catalog exactly the three
// treasure-tier gems magma_pearl / rime_pearl / amber_ruby), so treasure
// reaches a shop ONLY through this shard-priced rare-stock rule; the
// blacksmith stocks the 5 equipment-slot items and NO consumables,
// materials or rare items. Shops are deterministic UI (spec §10) — the LLM
// does not run commerce. Tuning notes for M4/M7 (D4): a quest-item
// exclusion (e.g. amber_ruby in the §11.3 worked example) and rare
// consumables are content-pass concerns; every price below is a tunable
// placeholder (M7 balancing pass).

/// <summary>
/// A town shop (§7 table row): <see cref="Id"/> is the snake_case key
/// referenced by saves/quests, <see cref="Name"/> the display name, and
/// <see cref="Kind"/> the stock rule — "apothecary" or "blacksmith" (D4).
/// </summary>
public record ShopDef(string Id, string Name, string Kind);

/// <summary>
/// The two town shops (T1.2; spec §7 / Appendix A.4, D4). <see cref="All"/>
/// lists them in §7 order; <see cref="Stock"/> derives each shop's stock
/// from <see cref="ItemCatalog"/> (no shop-item tables); the pricing
/// helpers implement the D4 placeholder rules — buy = <see cref="ItemDef.Value"/>
/// gold, sell = floor(Value / 2) gold, rare treasure = Value ≥ 40 priced in
/// shards (ceil(Value / 10), apothecary rare stock only).
/// </summary>
public static class ShopCatalog
{
    // ═══ Pricing-rule constants (D4 — M7 T2.2 balance-pass review) ════════
    // ONE block for the shop pricing rules. M7 T2.2 re-verified the D4 shape
    // against the live ItemCatalog and the T2.1 level curve: equipment values
    // are tier-monotone (T1 ≤ T2 ≤ T3 per slot), sell < buy holds for every
    // catalog item, and the rare gate at 40 applies to treasure only,
    // selecting exactly the three T3 gems (values 40 / 45 / 60 → shard
    // prices 4 / 5 / 6, all ≥ 1), which matches the 24-shard boss-drop
    // budget pinned by BalanceTests. Equipment is never rare, so scaled
    // gear prices remain gold-priced in the blacksmith's stock. SellDivisor
    // turns Value into the sell price (floor — both
    // shops buy any owned item); RareValueThreshold is the rare gate;
    // ShardDivisor turns a rare Value into its shard price (ceil — ≥ 1
    // because a rare Value is ≥ RareValueThreshold).

    // Sell price = floor(Value / SellDivisor).
    private const int SellDivisor = 2;

    // A treasure item is rare when Value >= RareValueThreshold → shard-priced.
    // Equipment is never rare (gear prices scale by tier and stay gold-priced).
    private const int RareValueThreshold = 40;

    // Rare buy price = ceil(Value / ShardDivisor) Amber Shards.
    private const int ShardDivisor = 10;

    /// <summary>The 5 equipment-slot types — the blacksmith's whole stock (D4).</summary>
    private static readonly string[] EquipmentSlots = ["weapon", "shield", "head", "armor", "accessory"];

    /// <summary>
    /// The two town shops in §7 table order: the Blacksmith's Forge, then
    /// the Apothecary & Shop (spec L229–230).
    /// </summary>
    public static IReadOnlyList<ShopDef> All
    {
        get
        {
            TownDef town = ThemePackRegistry.Current.Town;
            return
            [
                new("blacksmith", town.Location("blacksmith").Label, "blacksmith"),
                new("apothecary", town.Location("apothecary").Label, "apothecary"),
            ];
        }
    }

    /// <summary>
    /// Looks up a shop by its snake_case id. Throws
    /// <see cref="KeyNotFoundException"/> if the id is not in <see cref="All"/>.
    /// </summary>
    public static ShopDef ById(string id) =>
        All.FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Unknown shop id '{id}'.");

    /// <summary>
    /// The shop's stock, derived from <see cref="ItemCatalog"/> (D4 — no
    /// shop-item tables): the apothecary stocks every consumable + material
    /// plus its rare stock (the <see cref="IsRare"/> items — treasure
    /// reaches a shop ONLY through this shard-priced rule); the blacksmith
    /// stocks the 5 equipment-slot items and nothing else (no consumables,
    /// materials or rare items).
    /// </summary>
    /// <exception cref="KeyNotFoundException">
    /// <paramref name="shopId"/> is not a known shop id (see <see cref="ById"/>).
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A shop's <see cref="ShopDef.Kind"/> is not one of the two known stock
    /// rules — unreachable while <see cref="All"/> holds only the two §7 shops.
    /// </exception>
    public static IReadOnlyList<ItemDef> Stock(string shopId)
    {
        ShopDef shop = ById(shopId);
        return shop.Kind switch
        {
            "apothecary" => ItemCatalog.All
                .Where(i => i.Type is "consumable" or "material" || IsRare(i))
                .ToList(),
            "blacksmith" => ItemCatalog.All
                .Where(i => EquipmentSlots.Contains(i.Type, StringComparer.Ordinal))
                .ToList(),
            _ => throw new InvalidOperationException(
                $"Unknown shop kind '{shop.Kind}' for shop '{shop.Id}' — expected \"apothecary\" or \"blacksmith\"."),
        };
    }

    /// <summary>
    /// The gold buy price (D4): <see cref="ItemDef.Value"/> — placeholder,
    /// retuned at M7.
    /// </summary>
    public static int BuyPriceGold(ItemDef item) => item.Value;

    /// <summary>
    /// The gold sell price (D4): floor(<see cref="ItemDef.Value"/> / 2) —
    /// both shops buy any owned item. Placeholder, retuned at M7. Integer
    /// division is an exact floor here because catalog values are ≥ 0
    /// (§15.2 item shape).
    /// </summary>
    public static int SellPriceGold(ItemDef item) => item.Value / SellDivisor;

    /// <summary>
    /// Whether <paramref name="item"/> is rare (D4 placeholder: a treasure
    /// item with <see cref="ItemDef.Value"/> ≥ 40). Equipment is never rare,
    /// so scaled gear prices stay in the blacksmith's gold stock. Rare items
    /// are shard-priced (<see cref="BuyPriceShards"/>) and stocked ONLY by
    /// the apothecary's rare-stock rule (§10 shard sink).
    /// </summary>
    public static bool IsRare(ItemDef item) =>
        item.Type == "treasure" && item.Value >= RareValueThreshold;

    /// <summary>
    /// The shard buy price (D4): a rare item costs
    /// ceil(<see cref="ItemDef.Value"/> / 10) Amber Shards — ≥ 1 because a
    /// rare value is ≥ 40; every other item costs 0 shards (gold only).
    /// Placeholder, retuned at M7.
    /// </summary>
    public static int BuyPriceShards(ItemDef item) =>
        IsRare(item) ? (item.Value + ShardDivisor - 1) / ShardDivisor : 0;
}
