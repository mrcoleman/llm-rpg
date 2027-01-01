using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Town;

/// <summary>A town shop: snake_case <see cref="Id"/>, display <see cref="Name"/>, and stock-rule <see cref="Kind"/> ("apothecary" or "blacksmith").</summary>
public record ShopDef(string Id, string Name, string Kind);

/// <summary>
/// The two town shops. Stock is derived from <see cref="ItemCatalog"/> (no
/// shop-item tables); buy = <see cref="ItemDef.Value"/> gold, sell =
/// floor(Value / 2) gold, and rare treasure (Value ≥ 40) is shard-priced
/// ceil(Value / 10), apothecary rare stock only.
/// </summary>
public static class ShopCatalog
{
    // Pricing rules: sell = floor(Value / SellDivisor); rare treasure
    // (Value ≥ RareValueThreshold, never equipment) costs
    // ceil(Value / ShardDivisor) shards. Both shops buy any owned item.
    private const int SellDivisor = 2;
    private const int RareValueThreshold = 40;
    private const int ShardDivisor = 10;

    /// <summary>The 5 equipment-slot types — the blacksmith's whole stock.</summary>
    private static readonly string[] EquipmentSlots = ["weapon", "shield", "head", "armor", "accessory"];

    /// <summary>The two town shops in table order: blacksmith, then apothecary.</summary>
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

    /// <summary>Looks up a shop by id; throws <see cref="KeyNotFoundException"/> for an unknown id.</summary>
    public static ShopDef ById(string id) =>
        All.FirstOrDefault(s => s.Id == id)
            ?? throw new KeyNotFoundException($"Unknown shop id '{id}'.");

    /// <summary>
    /// Stock derived from <see cref="ItemCatalog"/>: the apothecary stocks
    /// every consumable + material plus rare items (treasure reaches a shop
    /// only through this shard-priced rule); the blacksmith stocks only
    /// the 5 equipment-slot items.
    /// </summary>
    /// <exception cref="KeyNotFoundException"><paramref name="shopId"/> is not a known shop id.</exception>
    /// <exception cref="InvalidOperationException">The shop's <see cref="ShopDef.Kind"/> is not a known stock rule.</exception>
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

    /// <summary>Gold buy price: <see cref="ItemDef.Value"/>.</summary>
    public static int BuyPriceGold(ItemDef item) => item.Value;

    /// <summary>Gold sell price: floor(<see cref="ItemDef.Value"/> / 2); both shops buy any owned item.</summary>
    public static int SellPriceGold(ItemDef item) => item.Value / SellDivisor;

    /// <summary>
    /// Whether <paramref name="item"/> is rare: treasure with Value ≥ 40.
    /// Equipment is never rare, so gear stays gold-priced. Rare items are
    /// shard-priced and stocked only by the apothecary.
    /// </summary>
    public static bool IsRare(ItemDef item) =>
        item.Type == "treasure" && item.Value >= RareValueThreshold;

    /// <summary>Shard buy price: ceil(Value / 10) for rare items, 0 otherwise (gold only).</summary>
    public static int BuyPriceShards(ItemDef item) =>
        IsRare(item) ? (item.Value + ShardDivisor - 1) / ShardDivisor : 0;
}
