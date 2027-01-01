using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Combat;

// Battle effects for consumables, keyed by item id in their own table
// (unknown / non-consumable ids have no effect). Item use draws no RNG,
// so the session's SeededRng stream is untouched.

/// <summary>One consumable's battle effect: HP heal, TP restore, status cures and/or guard. All fields default to no effect.</summary>
public record ConsumableEffect(
    string ItemId,
    int HealFlat = 0,
    int HealPercent = 0,
    int RestoreTp = 0,
    IReadOnlyList<StatusEffectKind>? CureStatuses = null,
    bool GrantsGuard = false)
{
    /// <summary>True when this effect restores HP.</summary>
    public bool HealsHp => HealFlat > 0 || HealPercent > 0;

    /// <summary>HP restored before the MaxHp cap: max(1, flat + percent of maxHp, away from zero) if healing, else 0.</summary>
    public int HealAmount(int maxHp)
    {
        if (!HealsHp)
        {
            return 0;
        }

        int percent = HealPercent > 0
            ? (int)Math.Round(maxHp * (HealPercent / 100.0), MidpointRounding.AwayFromZero)
            : 0;
        return Math.Max(1, Math.Max(0, HealFlat) + percent);
    }
}

/// <summary>Consumable battle-effect table: one row per consumable, keyed by item id.</summary>
public static class ConsumableEffects
{
    /// <summary>Every consumable effect row of the active theme pack, in pack order.</summary>
    public static IReadOnlyList<ConsumableEffect> All => ThemePackRegistry.Current.ConsumableEffects;

    /// <summary>Looks up the battle effect for an item id (null/unknown → null).</summary>
    public static ConsumableEffect? Find(string? itemId)
    {
        ThemePack pack = ThemePackRegistry.Current;
        return itemId is not null && pack.ConsumableEffectsById.TryGetValue(itemId, out ConsumableEffect? effect)
            ? effect
            : null;
    }

    /// <summary>True when the item id is a catalog consumable with a battle effect row.</summary>
    public static bool IsBattleConsumable(string? itemId) =>
        Find(itemId) is not null
        && itemId is not null
        && ItemCatalog.ById(itemId).Type == "consumable";
}

/// <summary>Battle-scoped working item stock: decremented per item use; exposes remaining and consumed (first-use order) snapshots. No RNG.</summary>
internal sealed class BattleItemStock
{
    private readonly List<InventoryItem> _stacks;
    private readonly List<InventoryItem> _consumed = [];

    internal BattleItemStock(IReadOnlyList<InventoryItem>? items)
    {
        _stacks = items is null ? [] : [.. items];
    }

    /// <summary>The remaining stacks, in input order (snapshot copy).</summary>
    internal IReadOnlyList<InventoryItem> Remaining => [.. _stacks];

    /// <summary>The consumed stacks, aggregated by item id in first-use order (snapshot copy).</summary>
    internal IReadOnlyList<InventoryItem> Consumed => [.. _consumed];

    /// <summary>The total quantity of <paramref name="itemId"/> still held.</summary>
    internal int CountOf(string itemId)
    {
        int total = 0;
        foreach (InventoryItem stack in _stacks)
        {
            if (stack.ItemId == itemId)
            {
                total += Math.Max(0, stack.Qty);
            }
        }

        return total;
    }

    /// <summary>Consumes one unit of <paramref name="itemId"/>; throws if none is held.</summary>
    internal void Consume(string itemId)
    {
        int index = _stacks.FindIndex(stack => stack.ItemId == itemId && stack.Qty > 0);
        if (index < 0)
        {
            throw new InvalidOperationException($"No '{itemId}' remains in the battle item stock.");
        }

        int remaining = _stacks[index].Qty - 1;
        if (remaining == 0)
        {
            _stacks.RemoveAt(index);
        }
        else
        {
            _stacks[index] = new InventoryItem(itemId, remaining);
        }

        int consumedIndex = _consumed.FindIndex(item => item.ItemId == itemId);
        if (consumedIndex >= 0)
        {
            _consumed[consumedIndex] = new InventoryItem(itemId, _consumed[consumedIndex].Qty + 1);
        }
        else
        {
            _consumed.Add(new InventoryItem(itemId, 1));
        }
    }
}
