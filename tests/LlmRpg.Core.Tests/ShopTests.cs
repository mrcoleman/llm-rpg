using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

/// <summary>
/// T1.2 suite — shop catalog (spec §7 town table / Appendix A.4, §10
/// economy / Appendix A.5, §15.2 item shape / Appendix A.8; D4). Checks:
/// the two §7 shops with pinned ids/names/kinds, the D4 stock derivation
/// (apothecary = every consumable + material + exactly the rare items and
/// no equipment; blacksmith = every equipment item and nothing else), the
/// three new material entries, and the D4 pricing invariants (buy ==
/// Value, sell == floor(Value / 2) ≥ 0, rare == Value ≥ 40, shard price
/// ceil(Value / 10) ≥ 1 for rare / 0 otherwise). The T1.3 addition
/// (<see cref="CheckBuySell"/>) covers the pure ShopOps buy/sell rules: the
/// spend-then-add / remove-then-add-gold composition, the stock /
/// ownership / qty ≤ 0 / unknown-shop guards, the rare shard pricing, the
/// treasure sell rule (shops buy ANY owned item), the buy→sell round-trip
/// gold delta, and the input-unchanged contract after every op.
/// </summary>
public static class ShopTests
{
    /// <summary>The 5 §15.2 equipment slots — the blacksmith's whole stock (D4).</summary>
    private static readonly string[] EquipmentSlots = ["weapon", "shield", "head", "armor", "accessory"];

    /// <summary>The current catalog's rare entries (treasure Value ≥ 40 — the three treasure-tier gems).</summary>
    private static readonly string[] CurrentRareIds = ["magma_pearl", "rime_pearl", "amber_ruby"];

    public static void Run()
    {
        CheckShopList();
        CheckStock();
        CheckMaterials();
        CheckPricing();
        CheckBuySell();
    }

    /// <summary>
    /// Two shops with the pinned §7 ids/names/kinds; ById round-trips and
    /// throws on unknown ids.
    /// </summary>
    private static void CheckShopList()
    {
        var shops = ShopCatalog.All;

        Checks.Equal(2, shops.Count, "shop count");

        Checks.Equal("blacksmith", shops[0].Id, "shop 0 id");
        Checks.Equal("Blacksmith's Forge", shops[0].Name, "shop 0 name");
        Checks.Equal("blacksmith", shops[0].Kind, "shop 0 kind");

        Checks.Equal("apothecary", shops[1].Id, "shop 1 id");
        Checks.Equal("Apothecary & Shop", shops[1].Name, "shop 1 name");
        Checks.Equal("apothecary", shops[1].Kind, "shop 1 kind");

        foreach (var shop in shops)
        {
            Checks.Equal(shop.Id, ShopCatalog.ById(shop.Id).Id, $"ShopCatalog.ById('{shop.Id}') round-trips");
        }

        Checks.True(Throws<KeyNotFoundException>(() => ShopCatalog.ById("no_such_shop")),
            "ShopCatalog.ById throws KeyNotFoundException on unknown id");
        Checks.True(Throws<KeyNotFoundException>(() => ShopCatalog.Stock("no_such_shop")),
            "ShopCatalog.Stock throws KeyNotFoundException on unknown shop id");
    }

    /// <summary>
    /// D4 stock derivation: the apothecary stocks every consumable +
    /// material, no equipment, and its non-consumable/material entries are
    /// exactly the rare items; the blacksmith stocks exactly the 5
    /// equipment types (every equipment item, no consumables/materials/
    /// treasures/rare).
    /// </summary>
    private static void CheckStock()
    {
        var items = ItemCatalog.All;

        // Apothecary: every consumable + material id is stocked...
        var apothecary = ShopCatalog.Stock("apothecary");
        var apothecaryIds = apothecary.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var item in items.Where(i => IsConsumableOrMaterial(i.Type)))
        {
            Checks.True(apothecaryIds.Contains(item.Id), $"apothecary stocks consumable/material '{item.Id}'");
        }

        // ...no equipment...
        foreach (var item in apothecary)
        {
            Checks.True(!EquipmentSlots.Contains(item.Type, StringComparer.Ordinal),
                $"apothecary stocks no equipment ('{item.Id}' is '{item.Type}')");
        }

        // ...and its non-consumable/material entries are exactly the rare
        // items (D4 — treasure reaches a shop only via this rule).
        var rareIds = items.Where(ShopCatalog.IsRare).Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var apothecaryOtherIds = apothecary
            .Where(i => !IsConsumableOrMaterial(i.Type))
            .Select(i => i.Id)
            .ToHashSet(StringComparer.Ordinal);
        Checks.True(rareIds.SetEquals(apothecaryOtherIds),
            "apothecary non-consumable/material stock == the rare items");
        Checks.True(rareIds.SetEquals(CurrentRareIds),
            "current rare set == {magma_pearl, rime_pearl, amber_ruby}");

        // Blacksmith: every equipment item is stocked...
        var blacksmith = ShopCatalog.Stock("blacksmith");
        var blacksmithIds = blacksmith.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var item in items.Where(i => EquipmentSlots.Contains(i.Type, StringComparer.Ordinal)))
        {
            Checks.True(blacksmithIds.Contains(item.Id), $"blacksmith stocks equipment '{item.Id}'");
        }

        // ...and nothing else (so no consumables/materials/treasures/rare).
        foreach (var item in blacksmith)
        {
            Checks.True(EquipmentSlots.Contains(item.Type, StringComparer.Ordinal),
                $"blacksmith stocks only equipment ('{item.Id}' is '{item.Type}')");
            Checks.True(!ShopCatalog.IsRare(item), $"blacksmith stocks no rare item ('{item.Id}')");
        }
    }

    /// <summary>
    /// T1.2 — the three new craft materials resolve in ItemCatalog with the
    /// §15.2 material shape (type "material", null bonus).
    /// </summary>
    private static void CheckMaterials()
    {
        (string Id, string Tier)[] materials =
        [
            ("iron_ingot", "T1"),
            ("leather_strip", "T1"),
            ("enchanted_dust", "T2"),
        ];
        foreach (var (id, tier) in materials)
        {
            ItemDef? item = TryGetItem(id);
            Checks.NotNull(item, $"material '{id}' resolves in ItemCatalog");
            if (item is null)
            {
                continue;
            }

            Checks.Equal("material", item.Type, $"material '{id}' is type 'material'");
            Checks.Equal(tier, item.Tier, $"material '{id}' is Tier {tier}");
            Checks.True(item.Bonus is null, $"material '{id}' has a null Bonus");
        }
    }

    /// <summary>
    /// D4 pricing invariants over the whole catalog: buy == Value, sell ==
    /// floor(Value / 2) ≥ 0, rare == treasure && Value ≥ 40, shard price ==
    /// ceil(Value / 10) ≥ 1 for rare and 0 otherwise.
    /// </summary>
    private static void CheckPricing()
    {
        foreach (var item in ItemCatalog.All)
        {
            string where = $"item '{item.Id}'";

            Checks.Equal(item.Value, ShopCatalog.BuyPriceGold(item), $"{where}: BuyPriceGold == Value");

            int expectedSell = (int)Math.Floor(item.Value / 2.0);
            Checks.Equal(expectedSell, ShopCatalog.SellPriceGold(item), $"{where}: SellPriceGold == floor(Value / 2)");
            Checks.True(ShopCatalog.SellPriceGold(item) >= 0, $"{where}: SellPriceGold >= 0");

            Checks.Equal(item.Type == "treasure" && item.Value >= 40, ShopCatalog.IsRare(item),
                $"{where}: IsRare == (treasure && Value >= 40)");

            int shards = ShopCatalog.BuyPriceShards(item);
            if (ShopCatalog.IsRare(item))
            {
                Checks.True(shards >= 1, $"{where}: rare BuyPriceShards >= 1");
                Checks.Equal((int)Math.Ceiling(item.Value / 10.0), shards, $"{where}: rare BuyPriceShards == ceil(Value / 10)");
            }
            else
            {
                Checks.Equal(0, shards, $"{where}: non-rare BuyPriceShards == 0");
            }
        }
    }

    /// <summary>
    /// T1.3 — the pure ShopOps buy/sell rules (spec A.5 §10 commerce, D4
    /// pricing): buy a consumable (gold down BuyPriceGold·qty, stack up by
    /// qty), buy the rare gem (shards down, gold untouched), the
    /// out-of-stock / unknown-item / unknown-shop / qty ≤ 0 throws (each
    /// naming the id where the card requires it), the unaffordable throws in
    /// BOTH currencies, selling a treasure the shops do not stock (gold up
    /// SellPriceGold·qty, stack removed — "shops buy ANY owned item"), a
    /// partial sell keeping the remainder, selling more than owned, the
    /// buy→sell round-trip gold delta, and the input InventoryFile unchanged
    /// after every op. Prices are read from ShopCatalog — no magic outputs.
    /// </summary>
    private static void CheckBuySell()
    {
        const string at = "ShopOps";

        // Real catalog ids covering the D4 paths: a consumable (apothecary,
        // gold-priced), equipment (blacksmith stock), a rare gem (apothecary
        // rare stock — shard-priced) and an unstocked treasure (both shops
        // still BUY it — D4 sell rule).
        ItemDef potion = ItemCatalog.ById("potion_minor_heal");
        ItemDef armor = ItemCatalog.ById("leather_armor");
        ItemDef pearl = ItemCatalog.ById("magma_pearl");
        ItemDef dust = ItemCatalog.ById("bone_dust");

        // Fixture: enough gold for the buys below, enough shards for exactly
        // ONE rare buy (×1), and a treasure stack to sell from.
        InventoryFile inv = new(
            Gold: 100,
            AmberShards: 10,
            Items:
            [
                new InventoryItem("bone_dust", 2),
            ]);

        // (a) Buy a consumable ×2: gold down by BuyPriceGold·qty, the new
        // stack up by qty, the amber shards untouched.
        InventoryFile before = Snapshot(inv);
        InventoryFile boughtPotion = ShopOps.Buy(inv, "apothecary", potion.Id, 2);
        Checks.Equal(inv.Gold - ShopCatalog.BuyPriceGold(potion) * 2, boughtPotion.Gold,
            $"{at}: buying a consumable spends BuyPriceGold·qty gold");
        Checks.Equal(inv.AmberShards, boughtPotion.AmberShards,
            $"{at}: a gold-priced buy keeps the amber shards");
        Checks.Equal(2, FindStack(boughtPotion.Items, potion.Id)?.Qty,
            $"{at}: the bought stack carries the qty");
        CheckUnchanged(before, inv, $"{at}: Buy(consumable) left the input untouched");

        // (b) Buy the rare gem ×1: shards down by BuyPriceShards·1, the gold
        // UNTOUCHED (D4 — rare items are shard-priced).
        InventoryFile beforeRare = Snapshot(boughtPotion);
        InventoryFile boughtPearl = ShopOps.Buy(boughtPotion, "apothecary", pearl.Id, 1);
        Checks.Equal(boughtPotion.AmberShards - ShopCatalog.BuyPriceShards(pearl), boughtPearl.AmberShards,
            $"{at}: buying a rare item spends BuyPriceShards amber shards");
        Checks.Equal(boughtPotion.Gold, boughtPearl.Gold,
            $"{at}: a shard-priced buy leaves the gold untouched");
        Checks.Equal(1, FindStack(boughtPearl.Items, pearl.Id)?.Qty,
            $"{at}: the rare buy adds the stack");
        CheckUnchanged(beforeRare, boughtPotion, $"{at}: Buy(rare) left the input untouched");

        // (c) Out-of-stock and unknown-id throws — each message names the id.
        // bone_dust is a treasure but NOT rare → stocked nowhere; the rare
        // gem is apothecary-only; equipment is blacksmith-only.
        InventoryFile beforeRejected = Snapshot(boughtPearl);
        ThrowsNaming<KeyNotFoundException>(
            () => ShopOps.Buy(boughtPearl, "apothecary", dust.Id, 1),
            dust.Id,
            $"{at}: buying an item the shop does not stock throws, naming the id");
        Checks.True(Throws<KeyNotFoundException>(
            () => ShopOps.Buy(boughtPearl, "blacksmith", potion.Id, 1)),
            $"{at}: the blacksmith stocks no consumable");
        Checks.True(Throws<KeyNotFoundException>(
            () => ShopOps.Buy(boughtPearl, "blacksmith", pearl.Id, 1)),
            $"{at}: the blacksmith stocks no rare item");
        Checks.True(Throws<KeyNotFoundException>(
            () => ShopOps.Buy(boughtPearl, "apothecary", armor.Id, 1)),
            $"{at}: the apothecary stocks no equipment");
        ThrowsNaming<KeyNotFoundException>(
            () => ShopOps.Buy(boughtPearl, "apothecary", "no_such_item", 1),
            "no_such_item",
            $"{at}: buying an unknown item id throws, naming the id");
        CheckUnchanged(beforeRejected, boughtPearl,
            $"{at}: the rejected buys left the input untouched");

        // (d) Unaffordable throws in BOTH currencies (InvalidOperationException
        // via the currency ops — the message names the held amount). Gold:
        // one more armor than the held gold can buy costs more than the held
        // gold. Shards: the pearl ×3 costs BuyPriceShards·3, more than the
        // held shards.
        InventoryFile beforeUnaffordable = Snapshot(boughtPearl);
        int unaffordableQty = (boughtPearl.Gold / ShopCatalog.BuyPriceGold(armor)) + 1;
        ThrowsNaming<InvalidOperationException>(
            () => ShopOps.Buy(boughtPearl, "blacksmith", armor.Id, unaffordableQty),
            boughtPearl.Gold.ToString(),
            $"{at}: buying more gold than held throws, naming the held gold");
        ThrowsNaming<InvalidOperationException>(
            () => ShopOps.Buy(boughtPearl, "apothecary", pearl.Id, 3),
            boughtPearl.AmberShards.ToString(),
            $"{at}: buying more shards than held throws, naming the held shards");
        CheckUnchanged(beforeUnaffordable, boughtPearl,
            $"{at}: the unaffordable buys left the input untouched");

        // (e) Sell the treasure stack ×2 (its whole qty) at the apothecary:
        // gold up by SellPriceGold·qty and the stack removed — bone_dust is
        // stocked NOWHERE (D4 — both shops buy ANY owned item, treasures
        // included), so there is no stock check on the sell side.
        InventoryFile beforeSell = Snapshot(boughtPearl);
        InventoryFile soldDust = ShopOps.Sell(boughtPearl, "apothecary", dust.Id, 2);
        Checks.Equal(boughtPearl.Gold + ShopCatalog.SellPriceGold(dust) * 2, soldDust.Gold,
            $"{at}: selling raises the gold by SellPriceGold·qty");
        Checks.True(FindStack(soldDust.Items, dust.Id) is null,
            $"{at}: the fully-sold stack is removed");
        Checks.Equal(boughtPearl.AmberShards, soldDust.AmberShards,
            $"{at}: a gold sell keeps the amber shards");
        CheckUnchanged(beforeSell, boughtPearl, $"{at}: Sell(treasure) left the input untouched");

        // (f) A partial sell keeps the remainder; selling more than owned
        // throws InvalidOperationException naming the id (via RemoveItem).
        InventoryFile beforePartial = Snapshot(soldDust);
        InventoryFile partial = ShopOps.Sell(soldDust, "apothecary", potion.Id, 1);
        Checks.Equal(1, FindStack(partial.Items, potion.Id)?.Qty,
            $"{at}: a partial sell leaves the remainder");
        Checks.Equal(soldDust.Gold + ShopCatalog.SellPriceGold(potion), partial.Gold,
            $"{at}: a partial sell adds SellPriceGold·qty gold");
        CheckUnchanged(beforePartial, soldDust, $"{at}: Sell(partial) left the input untouched");

        ThrowsNaming<InvalidOperationException>(
            () => ShopOps.Sell(partial, "apothecary", dust.Id, 1),
            dust.Id,
            $"{at}: selling an id not held throws, naming the id");

        // (g) qty ≤ 0 throws ArgumentOutOfRangeException (both ops)...
        InventoryFile beforeGuards = Snapshot(partial);
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => ShopOps.Buy(partial, "apothecary", potion.Id, 0)),
            $"{at}: Buy(qty 0) throws ArgumentOutOfRangeException");
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => ShopOps.Buy(partial, "apothecary", potion.Id, -2)),
            $"{at}: Buy(negative qty) throws ArgumentOutOfRangeException");
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => ShopOps.Sell(partial, "apothecary", potion.Id, 0)),
            $"{at}: Sell(qty 0) throws ArgumentOutOfRangeException");
        Checks.True(Throws<ArgumentOutOfRangeException>(
            () => ShopOps.Sell(partial, "apothecary", potion.Id, -1)),
            $"{at}: Sell(negative qty) throws ArgumentOutOfRangeException");

        // ...and (h) an unknown shopId throws in both ops (the message names
        // the id). The input survived every guard above.
        ThrowsNaming<KeyNotFoundException>(
            () => ShopOps.Buy(partial, "no_such_shop", potion.Id, 1),
            "no_such_shop",
            $"{at}: Buy(unknown shopId) throws, naming the id");
        ThrowsNaming<KeyNotFoundException>(
            () => ShopOps.Sell(partial, "no_such_shop", potion.Id, 1),
            "no_such_shop",
            $"{at}: Sell(unknown shopId) throws, naming the id");
        CheckUnchanged(beforeGuards, partial,
            $"{at}: every op and guard left the input untouched");

        // (i) Round-trip: buy then sell the same item — the gold delta is
        // exactly SellPriceGold·qty − BuyPriceGold·qty (D4 pricing is
        // asymmetric by design) and the stack ends up removed again.
        InventoryFile roundTrip = new(Gold: 1000, AmberShards: 0, Items: []);
        InventoryFile rtBefore = Snapshot(roundTrip);
        InventoryFile rtBought = ShopOps.Buy(roundTrip, "blacksmith", armor.Id, 2);
        InventoryFile rtSold = ShopOps.Sell(rtBought, "blacksmith", armor.Id, 2);
        Checks.Equal(
            roundTrip.Gold - ShopCatalog.BuyPriceGold(armor) * 2 + ShopCatalog.SellPriceGold(armor) * 2,
            rtSold.Gold,
            $"{at}: the round-trip gold delta is SellPriceGold·qty − BuyPriceGold·qty");
        Checks.True(FindStack(rtSold.Items, armor.Id) is null,
            $"{at}: the round-trip ends with the stack removed");
        CheckUnchanged(rtBefore, roundTrip,
            $"{at}: the round-trip left the original input untouched");
    }

    private static bool IsConsumableOrMaterial(string type) =>
        type is "consumable" or "material";

    private static ItemDef? TryGetItem(string id)
    {
        try
        {
            return ItemCatalog.ById(id);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    private static bool Throws<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ---- T1.3 helpers (the InventoryOpsTests pattern) ----

    /// <summary>
    /// A copy of <paramref name="inv"/> for the unchanged checks: NEW lists
    /// holding the same (immutable) InventoryItem records — a ShopOps call
    /// that mutated the input's items list in place would diverge from this
    /// snapshot.
    /// </summary>
    private static InventoryFile Snapshot(InventoryFile inv) => new(
        Gold: inv.Gold,
        AmberShards: inv.AmberShards,
        Items: inv.Items.ToList());

    /// <summary>
    /// Asserts <paramref name="actual"/> still holds exactly the gold, shards
    /// and item stacks of <paramref name="expected"/> (counts + element-wise
    /// record equality).
    /// </summary>
    private static void CheckUnchanged(InventoryFile expected, InventoryFile actual, string what)
    {
        Checks.Equal(expected.Gold, actual.Gold, $"{what}: gold");
        Checks.Equal(expected.AmberShards, actual.AmberShards, $"{what}: amber shards");
        Checks.Equal(expected.Items.Count, actual.Items.Count, $"{what}: item stack count");
        for (int i = 0; i < expected.Items.Count && i < actual.Items.Count; i++)
        {
            Checks.Equal(expected.Items[i], actual.Items[i], $"{what}: item stack [{i}]");
        }
    }

    /// <summary>The stack with <paramref name="id"/> in <paramref name="stacks"/>, or null.</summary>
    private static InventoryItem? FindStack(IReadOnlyList<InventoryItem> stacks, string id) =>
        stacks.FirstOrDefault(s => s.ItemId == id);

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message contains <paramref name="expectedInMessage"/>; a missing
    /// throw or a different exception type is recorded as a failure (never
    /// crashes the suite run).
    /// </summary>
    private static void ThrowsNaming<TException>(Action action, string expectedInMessage, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException ex)
        {
            Checks.True(ex.Message.Contains(expectedInMessage, StringComparison.Ordinal),
                $"{what}: the message names \"{expectedInMessage}\" (got: {ex.Message})");
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }
}
