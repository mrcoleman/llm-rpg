using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Combat;

// Battle consumable effect table (M10 T10.1; D-M10-1): the deterministic
// effect schema for every ItemCatalog entry whose Type is "consumable",
// kept in its OWN static table keyed by item id (least invasive — ItemDef
// and the save shape are unchanged; unknown ids / non-consumables resolve
// to no battle effect). One row per consumable:
//   minor_healing_herb  heal 12 HP (flat)                T1 value 5
//   potion_minor_heal   heal 8 HP + 25% MaxHp            T1 value 10
//   chalk_of_warding    grant guard (x0.5 incoming)      T2 value 12
//   fire_remedy         cure Burn + heal 8 HP (flat)     T2 value 15
//   warming_salve       cure Freeze + restore 4 TP       T2 value 14
// All items target a living party ally (TargetId null = the acting item
// user itself; a dead/unknown/enemy TargetId is rejected by the engine
// before any state change or RNG draw). Item use draws NO RNG at all: the
// effects are fixed arithmetic + guaranteed guard/status removals, so the
// session's single SeededRng stream stays untouched (the determinism
// contract is identical to heals/guards/cleanse in ResolveAbility).
// Damage/heal magnitudes are tunable constants inline in the table below
// and calibrated against the M5/M7 combat bands (a level-1 pool is 28–40
// HP; Mend heals ~10–15 HP for 3 TP; Guard gives +2 TP) — the tests assert
// invariants and effect-table consistency, never magic outputs.

/// <summary>
/// One consumable's deterministic battle effect (M10 T10.1; D-M10-1): the
/// HP heal (flat + percent of the target's MaxHp), TP restore, status cures
/// and/or guard grant. Every field defaults to "no effect"; the
/// <see cref="ConsumableEffects"/> table holds the single row per catalog
/// consumable.
/// </summary>
/// <param name="ItemId">The catalog item id this effect row keys on (must be a consumable).</param>
/// <param name="HealFlat">Flat HP restored before the percent component (≥ 0).</param>
/// <param name="HealPercent">HP restored as a percent of the target's MaxHp (≥ 0, rounded away from zero).</param>
/// <param name="RestoreTp">TP restored (≥ 0, capped at the target's MaxTp).</param>
/// <param name="CureStatuses">The specific status kinds removed from the target (null = none).</param>
/// <param name="GrantsGuard">True when the target gains the guard state (×0.5 incoming damage until its next turn start; no TP gain).</param>
public record ConsumableEffect(
    string ItemId,
    int HealFlat = 0,
    int HealPercent = 0,
    int RestoreTp = 0,
    IReadOnlyList<StatusEffectKind>? CureStatuses = null,
    bool GrantsGuard = false)
{
    /// <summary>True when this effect restores HP (flat and/or percent).</summary>
    public bool HealsHp => HealFlat > 0 || HealPercent > 0;

    /// <summary>
    /// The HP restored to a target with <paramref name="maxHp"/> before the
    /// MaxHp cap: <c>max(1, HealFlat + round(MaxHp × HealPercent / 100,
    /// AwayFromZero))</c> when <see cref="HealsHp"/>; 0 otherwise.
    /// Deterministic, no RNG.
    /// </summary>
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

/// <summary>
/// The single deterministic consumable battle-effect table (M10 T10.1;
/// D-M10-1): one row per <c>ItemCatalog</c> "consumable" entry, keyed by
/// item id. <see cref="Find"/> resolves an id (null/unknown/non-consumable
/// → null); <see cref="All"/> is the declaration-order view.
/// </summary>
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

/// <summary>
/// The battle-scoped working item stock shared by <see cref="CombatEngine"/>
/// and <see cref="BattleSession"/> (M10 T10.1): initialized from the battle
/// request's inventory stacks (null = no stock), decremented one unit per
/// <see cref="BattleActionKind.Item"/> resolution, and exposes snapshots of
/// the remaining stacks (inventory order — the BattleScene picker source)
/// and the consumed stacks (aggregated by item id in first-use order — the
/// <see cref="BattleResult.ConsumedItems"/> persistence delta consumed by
/// <see cref="CombatFlow.ResolveOutcome"/>). Deterministic, pure list
/// bookkeeping — no RNG.
/// </summary>
internal sealed class BattleItemStock
{
    private readonly List<InventoryItem> _stacks;
    private readonly List<InventoryItem> _consumed = [];

    /// <summary>Builds the working stock from the request's item stacks (null = empty).</summary>
    internal BattleItemStock(IReadOnlyList<InventoryItem>? items)
    {
        _stacks = items is null ? [] : [.. items];
    }

    /// <summary>The remaining stacks, in input order (a fresh snapshot copy).</summary>
    internal IReadOnlyList<InventoryItem> Remaining => [.. _stacks];

    /// <summary>The consumed stacks, aggregated by item id in first-use order (a fresh snapshot copy).</summary>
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

    /// <summary>
    /// Consumes one unit of <paramref name="itemId"/> (decrementing the first
    /// matching stack, dropping it when empty) and records it in the consumed
    /// delta (aggregated by id). Throws <see cref="InvalidOperationException"/>
    /// when no unit is held — callers validate stock before calling.
    /// </summary>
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
