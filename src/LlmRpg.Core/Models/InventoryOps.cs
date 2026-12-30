using LlmRpg.Core.Dungeons;

namespace LlmRpg.Core.Models;

// Inventory rules (T2.3, spec A.7 §5.2 inventory line): the pure operations
// on an InventoryFile — add/spend gold and amber shards, add item stacks
// (merged by item_id), remove an item stack, and apply a whole reward (gold +
// shards + items) in one call. PURE FUNCTIONS: every op returns a NEW
// InventoryFile built from NEW lists — the input InventoryFile and its
// item-stack list survive untouched (all throws fire BEFORE any list is
// built, so even the rejected paths touch nothing). InventoryItem records are
// immutable, so a merged/removed stack is always a NEW record placed in a NEW
// list — the input's Items list is never mutated in place.
//
// THROW CONVENTIONS (decided — plan §5 "throws when insufficient/negative";
// there is NO HasGold-style pre-check API — a caller wanting a non-throwing
// path compares inv.Gold >= amount itself, the ops here always throw):
//   * a negative amount (AddGold/AddShards/SpendGold/SpendShards) or an item
//     stack quantity ≤ 0 (AddItems/RemoveItem) throws
//     ArgumentOutOfRangeException. An amount of 0 on an ADD is a no-op
//     returning an equal new file; a quantity of 0 on a stack is rejected
//     (throwing on ≤ 0 is the simplest consistent rule).
//   * an unknown item id throws KeyNotFoundException — the ItemCatalog.ById
//     idiom (the message names the id). "gold"/"shards" are CURRENCIES, not
//     catalog ids, and never reach these ops as item ids (they go through the
//     currency ops).
//   * spending/removing MORE than held throws InvalidOperationException — the
//     codebase's state-violation type (PartyOps, QuestBinder) — and the
//     message names the held amount. A rejected removal never partially
//     removes the stack.
// Validation order within an op: the id lookup (when present) runs first,
// then the quantity/amount guard, then the held-balance rule — so a typo'd id
// is reported as such even when the quantity would also be bad.

/// <summary>
/// The pure inventory rules (spec A.7 §5.2, T2.3): gold/shard add &amp; spend,
/// item add (stack merge by item_id), item removal and a combined reward
/// application on an <see cref="InventoryFile"/>. Every op returns a NEW
/// <see cref="InventoryFile"/> built from NEW lists — the input is never
/// mutated, including on the throwing paths. See the file header for the
/// throw conventions.
/// </summary>
public static class InventoryOps
{
    /// <summary>
    /// Adds <paramref name="amount"/> gold to the inventory (§5.2 "gold").
    /// <paramref name="amount"/> must be ≥ 0 — 0 is a no-op returning an equal
    /// new file. The input <paramref name="inv"/> is not mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="amount">The gold to add; must be ≥ 0.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the gold added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is negative.</exception>
    public static InventoryFile AddGold(InventoryFile inv, int amount)
    {
        ArgumentNullException.ThrowIfNull(inv);
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount,
                $"Gold amount must be ≥ 0, got {amount}.");
        }

        // New lists everywhere — the input survives untouched.
        return new InventoryFile(inv.Gold + amount, inv.AmberShards, new List<InventoryItem>(inv.Items));
    }

    /// <summary>
    /// Spends <paramref name="amount"/> gold from the inventory. The amount
    /// must be ≥ 0 and no greater than the held gold — spending more throws
    /// (no partial spend); the message names the held amount. 0 is a no-op
    /// returning an equal new file. The input <paramref name="inv"/> is not
    /// mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="amount">The gold to spend; must be ≥ 0 and ≤ <see cref="InventoryFile.Gold"/>.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the gold spent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is negative.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="amount"/> exceeds the held gold.</exception>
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

        // New lists everywhere — the input survives untouched.
        return new InventoryFile(inv.Gold - amount, inv.AmberShards, new List<InventoryItem>(inv.Items));
    }

    /// <summary>
    /// Adds <paramref name="amount"/> amber shards to the inventory (§5.2
    /// "amber shards"). <paramref name="amount"/> must be ≥ 0 — 0 is a no-op
    /// returning an equal new file. The input <paramref name="inv"/> is not
    /// mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="amount">The amber shards to add; must be ≥ 0.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the amber shards added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is negative.</exception>
    public static InventoryFile AddShards(InventoryFile inv, int amount)
    {
        ArgumentNullException.ThrowIfNull(inv);
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount,
                $"Amber-shard amount must be ≥ 0, got {amount}.");
        }

        // New lists everywhere — the input survives untouched.
        return new InventoryFile(inv.Gold, inv.AmberShards + amount, new List<InventoryItem>(inv.Items));
    }

    /// <summary>
    /// Spends <paramref name="amount"/> amber shards from the inventory. The
    /// amount must be ≥ 0 and no greater than the held shards — spending more
    /// throws (no partial spend); the message names the held amount. 0 is a
    /// no-op returning an equal new file. The input <paramref name="inv"/> is
    /// not mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="amount">The amber shards to spend; must be ≥ 0 and ≤ <see cref="InventoryFile.AmberShards"/>.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the amber shards spent.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is negative.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="amount"/> exceeds the held amber shards.</exception>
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

        // New lists everywhere — the input survives untouched.
        return new InventoryFile(inv.Gold, inv.AmberShards - amount, new List<InventoryItem>(inv.Items));
    }

    /// <summary>
    /// Adds item stacks to the inventory, merging by <c>item_id</c>: an id
    /// already held has its quantity summed (existing stacks keep their
    /// position), a newly-seen id appends (input order), and duplicate ids
    /// WITHIN <paramref name="items"/> also merge into one stack. EVERY id is
    /// validated via <see cref="ItemCatalog.ById"/> and EVERY quantity must be
    /// ≥ 1 BEFORE anything is built, so a rejected list changes nothing. The
    /// "gold"/"shards" currencies never appear here — they go through
    /// <see cref="AddGold"/>/<see cref="AddShards"/>. The input
    /// <paramref name="inv"/> is not mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="items">The stacks to add; each id must be a catalog id and each qty ≥ 1. May be empty.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the stacks merged in.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> or <paramref name="items"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">An id in <paramref name="items"/> is not in the catalog (the message names the id).</exception>
    /// <exception cref="ArgumentOutOfRangeException">A stack quantity in <paramref name="items"/> is ≤ 0.</exception>
    public static InventoryFile AddItems(InventoryFile inv, IReadOnlyList<InventoryItem> items)
    {
        ArgumentNullException.ThrowIfNull(inv);
        ArgumentNullException.ThrowIfNull(items);

        // Validate EVERY id against the catalog BEFORE building anything — a
        // list with one unknown id throws (naming the id) and changes nothing.
        foreach (InventoryItem entry in items)
        {
            ItemCatalog.ById(entry.ItemId);
        }

        // Every stack quantity must be ≥ 1 (≤ 0 is rejected — the simplest
        // consistent rule; the message names the offending id and qty).
        foreach (InventoryItem entry in items)
        {
            if (entry.Qty <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(items),
                    $"Item quantity must be ≥ 1, got {entry.Qty} for '{entry.ItemId}'.");
            }
        }

        // Merge by item_id into a NEW list: existing stacks keep their
        // position and their qty is summed; newly-seen ids append (input
        // order); duplicate ids WITHIN the input also merge. The input's Items
        // list is never mutated — a merged stack is a NEW record.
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
    /// Removes <paramref name="qty"/> of <paramref name="itemId"/> from the
    /// inventory. The id must be a catalog id (validated via
    /// <see cref="ItemCatalog.ById"/>) and the inventory must hold at least
    /// <paramref name="qty"/> — removing more throws WITHOUT partially removing
    /// the stack; the message names the held amount. <paramref name="qty"/>
    /// must be ≥ 1. The stack is dropped entirely when it empties. The input
    /// <paramref name="inv"/> is not mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="itemId">The catalog id of the item to remove.</param>
    /// <param name="qty">How many to remove; must be ≥ 1 and ≤ the held qty.</param>
    /// <returns>A new <see cref="InventoryFile"/> with the stack reduced (or dropped when it empties).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="KeyNotFoundException"><paramref name="itemId"/> is not in the catalog (the message names the id).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="qty"/> is ≤ 0.</exception>
    /// <exception cref="InvalidOperationException">The inventory holds fewer than <paramref name="qty"/>.</exception>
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

        // New list everywhere — the input's Items list survives untouched; a
        // reduced stack is a NEW record (records are immutable).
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
    /// Applies a whole reward — gold, amber shards AND item stacks — in one
    /// call by composing <see cref="AddGold"/>, <see cref="AddShards"/> and
    /// <see cref="AddItems"/> (gold, then shards, then items). Each part
    /// carries the same guard as its individual op (gold/shards must be ≥ 0,
    /// item ids must be catalog ids, item quantities must be ≥ 1), so the
    /// first invalid part throws and the input is left untouched — the reward
    /// is all-or-nothing from the caller's point of view. An empty
    /// <paramref name="items"/> is fine. The input <paramref name="inv"/> is
    /// not mutated.
    /// </summary>
    /// <param name="inv">The current inventory file.</param>
    /// <param name="gold">The gold to add; must be ≥ 0.</param>
    /// <param name="shards">The amber shards to add; must be ≥ 0.</param>
    /// <param name="items">The item stacks to add; may be empty.</param>
    /// <returns>A new <see cref="InventoryFile"/> with all three parts applied.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="inv"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A gold/shard amount is negative or an item quantity is ≤ 0.</exception>
    /// <exception cref="KeyNotFoundException">An item id is not in the catalog (the message names the id).</exception>
    public static InventoryFile ApplyRewards(InventoryFile inv, int gold, int shards, IReadOnlyList<InventoryItem> items)
    {
        // Pure composition — each op validates before building and never
        // mutates its input, so a rejected reward leaves <paramref name="inv"/>
        // untouched and the intermediates are simply discarded.
        InventoryFile rewarded = AddGold(inv, gold);
        rewarded = AddShards(rewarded, shards);
        return AddItems(rewarded, items);
    }

    /// <summary>
    /// The index of the stack with <paramref name="id"/> in
    /// <paramref name="stacks"/>, or -1 when no stack carries that id.
    /// </summary>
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
