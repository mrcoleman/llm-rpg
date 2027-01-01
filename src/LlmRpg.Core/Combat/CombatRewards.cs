using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Combat;

// Victory payouts and the total-party-wipe gold penalty. ForVictory returns
// the total xp pool (the caller splits it); gold is a seeded base scaled by
// dungeon level, with no jitter. Determinism: the rng is consumed in a fixed
// order — gold base, item count, item picks. Boss loot appends catalog
// entries with no extra draws; affix bonus loot draws only when affixCount > 0.

/// <summary>One victory's payout: total xp pool (caller splits it), gold, loot, and shards (boss only).</summary>
public record BattleRewards(int Xp, int Gold, IReadOnlyList<InventoryItem> Items, int Shards = 0);

/// <summary>Battle reward rules. Boss loot adds catalog stacks with no extra rng draws; the caller applies the TPK penalty.</summary>
public static class CombatRewards
{
    // XP = 12 + 20 * level; steep enough for late bands, low enough that two Lv-3 wins do not level up early.
    private const int XpBase = 12;
    private const int XpPerLevel = 20;

    // Gold base 12-48, scaled by level (mean 30 ≈ one early item).
    private const int GoldBaseMin = 12;
    private const int GoldBaseMaxExclusive = 49;

    // Loot: 0-2 picks, one stack each (also the boss loot-table stack size).
    private const int ItemCountMaxExclusive = 3;
    private const int ItemStackQty = 1;

    // TPK penalty: integer division by 10 (10% of party gold).
    private const int TpkGoldDivisor = 10;

    /// <summary>Regular victory payout: xp pool, seeded gold scaled by level, 0-2 loot picks. Draw order: gold, item count, picks.</summary>
    public static BattleRewards ForVictory(string themeId, int dungeonLevel, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        if (dungeonLevel < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(dungeonLevel), dungeonLevel,
                $"Dungeon level must be ≥ 1, got {dungeonLevel}.");
        }

        ThemeDef theme = ThemeCatalog.ById(themeId);

        // Fixed draw order: gold base, item count, item picks.
        int baseGold = rng.NextInt(GoldBaseMin, GoldBaseMaxExclusive);
        double multiplier = LevelScaling.StatMultiplier(dungeonLevel);
        int gold = (int)Math.Round(baseGold * multiplier);

        int itemCount = rng.NextInt(0, ItemCountMaxExclusive);
        var items = new List<InventoryItem>(itemCount);
        for (int i = 0; i < itemCount; i++)
        {
            items.Add(new InventoryItem(rng.Pick(theme.ItemPool), ItemStackQty));
        }

        return new BattleRewards(XpBase + XpPerLevel * dungeonLevel, gold, items);
    }

    /// <summary>Boss victory: the ForVictory curve plus the boss's catalog loot stacks and shards, with no extra rng draws.</summary>
    public static BattleRewards ForBossVictory(string themeId, string bossId, int dungeonLevel, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(rng);

        ThemeDef theme = ThemeCatalog.ById(themeId);
        BossDef boss = BossCatalog.All.FirstOrDefault(b => b.Id == bossId)
            ?? throw new ArgumentException($"Unknown boss id '{bossId}'.", nameof(bossId));
        if (boss.ThemeId != theme.Id)
        {
            throw new ArgumentException(
                $"Boss '{bossId}' belongs to theme '{boss.ThemeId}', not '{theme.Id}'.", nameof(bossId));
        }

        // Base curve first (same rng order as ForVictory), then append the
        // deterministic loot table with no extra draws.
        BattleRewards baseRewards = ForVictory(themeId, dungeonLevel, rng);
        IReadOnlyList<string>? lootIds = boss.LootItemIds;
        var items = new List<InventoryItem>(baseRewards.Items.Count + (lootIds?.Count ?? 0));
        items.AddRange(baseRewards.Items);
        if (lootIds is not null)
        {
            foreach (string itemId in lootIds)
            {
                items.Add(new InventoryItem(itemId, ItemStackQty));
            }
        }

        return baseRewards with { Items = items, Shards = boss.LootShards };
    }

    /// <summary>Adds affix bonus loot after the base payout draws. affixCount 0 draws nothing and returns the payout unchanged.</summary>
    public static BattleRewards ApplyAffixBonusLoot(
        string themeId, BattleRewards rewards, SeededRng rng, int affixCount)
    {
        ArgumentNullException.ThrowIfNull(rewards);
        ArgumentNullException.ThrowIfNull(rng);
        if (affixCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(affixCount), affixCount,
                $"Affix count must be ≥ 0, got {affixCount}.");
        }

        if (affixCount == 0)
        {
            return rewards;
        }

        ThemeDef theme = ThemeCatalog.ById(themeId);
        BonusLootRoll bonus = Affixes.RollBonusLoot(rng, affixCount);

        var items = new List<InventoryItem>(rewards.Items.Count + bonus.ExtraItemCount);
        items.AddRange(rewards.Items);
        for (int i = 0; i < bonus.ExtraItemCount; i++)
        {
            items.Add(new InventoryItem(rng.Pick(theme.ItemPool), ItemStackQty));
        }

        return rewards with { Items = items, Shards = rewards.Shards + bonus.BonusShards };
    }

    /// <summary>Total-party-wipe gold penalty: partyGold / 10 (integer division). The caller applies it.</summary>
    public static int TpkPenaltyGold(int partyGold)
    {
        if (partyGold < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(partyGold), partyGold,
                $"Party gold must be ≥ 0, got {partyGold}.");
        }

        return partyGold / TpkGoldDivisor;
    }
}
