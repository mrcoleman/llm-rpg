using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Models;

// Pure inventory ops: each returns a NEW InventoryFile (inputs untouched,
// all throws before any list is built). Negative amounts and stack qty ≤ 0
// throw ArgumentOutOfRangeException; unknown ids throw KeyNotFoundException;
// spending/removing more than held throws InvalidOperationException.

/// <summary>Pure inventory rules: gold/shard add &amp; spend, item add/remove, and combined rewards.</summary>
public static class InventoryOps
{
    /// <summary>Adds gold; amount must be ≥ 0 (0 is a no-op).</summary>
    public static InventoryFile AddGold(InventoryFile inv, int amount)
    {
        ArgumentNullException.ThrowIfNull(inv);
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount,
                $"Gold amount must be ≥ 0, got {amount}.");
        }

        return new InventoryFile(inv.Gold + amount, inv.AmberShards, new List<InventoryItem>(inv.Items));
    }

    /// <summary>Spends gold; amount must be ≥ 0 and no greater than held (no partial spend).</summary>
    public static InventoryFile SpendGold(InventoryFile inv, int amount)
    {
        ArgumentNullException.ThrowIfNull(inv);
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount,
                $"Gold amount must be ≥ 0, got {amount}.");
        }

        if (amount > inv.Gold)
        {
            throw new InvalidOperationException(
                $"Cannot spend {amount} gold: the inventory holds only {inv.Gold}.");
        }

        return new InventoryFile(inv.Gold - amount, inv.AmberShards, new List<InventoryItem>(inv.Items));
    }

    /// <summary>Adds amber shards; amount must be ≥ 0 (0 is a no-op).</summary>
    public static InventoryFile AddShards(InventoryFile inv, int amount)
    {
        ArgumentNullException.ThrowIfNull(inv);
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount,
                $"Amber-shard amount must be ≥ 0, got {amount}.");
        }

        return new InventoryFile(inv.Gold, inv.AmberShards + amount, new List<InventoryItem>(inv.Items));
    }

    /// <summary>Spends amber shards; amount must be ≥ 0 and no greater than held (no partial spend).</summary>
    public static InventoryFile SpendShards(InventoryFile inv, int amount)
    {
        ArgumentNullException.ThrowIfNull(inv);
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount,
                $"Amber-shard amount must be ≥ 0, got {amount}.");
        }

        if (amount > inv.AmberShards)
        {
            throw new InvalidOperationException(
                $"Cannot spend {amount} amber shards: the inventory holds only {inv.AmberShards}.");
        }

        return new InventoryFile(inv.Gold, inv.AmberShards - amount, new List<InventoryItem>(inv.Items));
    }

    /// <summary>
    /// Adds stacks, merging by <c>item_id</c> (existing stacks keep their
    /// position; duplicates within <paramref name="items"/> also merge).
    /// Every id and qty (≥ 1) is validated before anything is built.
    /// </summary>
    public static InventoryFile AddItems(InventoryFile inv, IReadOnlyList<InventoryItem> items)
    {
        ArgumentNullException.ThrowIfNull(inv);
        ArgumentNullException.ThrowIfNull(items);

        // Validate every id before building anything.
        foreach (InventoryItem entry in items)
        {
            ItemCatalog.ById(entry.ItemId);
        }

        foreach (InventoryItem entry in items)
        {
            if (entry.Qty <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(items),
                    $"Item quantity must be ≥ 1, got {entry.Qty} for '{entry.ItemId}'.");
            }
        }

        List<InventoryItem> stacks = new(inv.Items);
        foreach (InventoryItem entry in items)
        {
            int existing = IndexOfId(stacks, entry.ItemId);
            if (existing >= 0)
            {
                stacks[existing] = new InventoryItem(entry.ItemId, stacks[existing].Qty + entry.Qty);
            }
            else
            {
                stacks.Add(new InventoryItem(entry.ItemId, entry.Qty));
            }
        }

        return new InventoryFile(inv.Gold, inv.AmberShards, stacks);
    }

    /// <summary>
    /// Removes <paramref name="qty"/> (≥ 1) of <paramref name="itemId"/>.
    /// Removing more than held throws without partially removing the stack;
    /// the stack is dropped when it empties.
    /// </summary>
    public static InventoryFile RemoveItem(InventoryFile inv, string itemId, int qty)
    {
        ArgumentNullException.ThrowIfNull(inv);
        ItemCatalog.ById(itemId);
        if (qty <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(qty), qty,
                $"Quantity must be ≥ 1, got {qty}.");
        }

        int index = IndexOfId(inv.Items, itemId);
        int held = index >= 0 ? inv.Items[index].Qty : 0;
        if (held < qty)
        {
            throw new InvalidOperationException(
                $"Cannot remove {qty} '{itemId}': the inventory holds only {held}.");
        }

        List<InventoryItem> stacks = new(inv.Items);
        int remaining = stacks[index].Qty - qty;
        if (remaining == 0)
        {
            stacks.RemoveAt(index);
        }
        else
        {
            stacks[index] = new InventoryItem(itemId, remaining);
        }

        return new InventoryFile(inv.Gold, inv.AmberShards, stacks);
    }

    /// <summary>
    /// Applies a reward (gold, shards, then items) by composing the
    /// individual ops, so the first invalid part throws and the input is
    /// left untouched.
    /// </summary>
    public static InventoryFile ApplyRewards(InventoryFile inv, int gold, int shards, IReadOnlyList<InventoryItem> items)
    {
        InventoryFile rewarded = AddGold(inv, gold);
        rewarded = AddShards(rewarded, shards);
        return AddItems(rewarded, items);
    }

    private static int IndexOfId(IReadOnlyList<InventoryItem> stacks, string id)
    {
        for (int i = 0; i < stacks.Count; i++)
        {
            if (stacks[i].ItemId == id)
            {
                return i;
            }
        }

        return -1;
    }
}
