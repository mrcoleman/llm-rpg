using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Combat;

// Battle rewards (T3.3; spec §9 resolution / §12.3 reward scaling, design
// decisions D8/D9): what a VICTORY pays out — the TOTAL xp pool, the gold
// and the theme-pool loot — plus the total-party-wipe (TPK) gold penalty
// (§9 "lose 10% gold"; D8 — the engine only returns Defeat and the CALLER
// applies the penalty via CombatRewards.TpkPenaltyGold +
// InventoryOps.SpendGold; the Cathedral revive flow is M2 and the dungeon
// state persists).
//
// XP DISTRIBUTION (D9): ForVictory returns the TOTAL xp pool — the equal
// split among all active party members ("distributed by participation",
// §8.3 refined by the combat design pass) is applied by the CALLER
// (T3.4 CombatFlow), NOT here.
//
// GOLD FORMULA (documented judgment call — T3.3 integration notes): the
// card's LITERAL formula — seeded base (12–48) × StatMultiplier
// (dungeonLevel), (int)Math.Round — WITHOUT the StubArcGenerator jitter
// (0.8–1.2): the reward curve keeps one tunable multiplier instead of
// two, mirroring the turn-in-reward shape one multiplier fewer. Gold
// therefore scales with the §12.3 dungeon level (A.6: "reward
// gold/items scale the same way").
//
// RNG DRAW ORDER (determinism contract): ForVictory consumes the
// caller's rng stream in a FIXED order —
//   1. gold base draw   rng.NextInt(12, 49)   (12–48)
//   2. item-count draw  rng.NextInt(0, 3)     (0–2 items)
//   3. item picks       rng.Pick(theme.ItemPool), one per item
// so the same seed always yields an equal BattleRewards (the combat
// determinism contract — no wall clock, no System.Random, no GUIDs).
//
// BOSS LOOT (M7 T2.3; §15.3 loot + §10 shards): ForBossVictory pays the
// ForVictory curve PLUS the boss's catalog loot table — a boss fight's
// base payout (xp, gold, theme-pool picks) is byte-identical to ForVictory
// for the same seed, then each BossDef.LootItemIds entry is appended as
// one stack (ItemStackQty) in catalog order and Shards = BossDef.LootShards.
// Those catalog appends draw NO additional rng values, so the fixed draw
// order is unchanged (gold base → item count → item picks → deterministic
// boss table). CombatFlow.ResolveOutcome detects the boss from the battle
// FinalState (the single IsBoss enemy's id == BossDef.Id) and routes boss
// victories through ForBossVictory; regular victories keep ForVictory
// byte-identical (Shards stays 0).
//
// AFFIX BONUS LOOT (M7 T2.4; §15.9 "Affixed spawns roll bonus loot
// (risk/reward)"): ApplyAffixBonusLoot extends a finished payout on the
// SAME caller stream AFTER the base payout draws, in the extended fixed
// draw order — gold base → item count → item picks → [boss table] →
// bonus item count → shard gate → bonus item picks. The count + shard gate
// come from Affixes.RollBonusLoot(rng, affixCount); ExtraItemCount extra
// stacks (ItemStackQty, qty 1) are rng.Pick'd from the theme's ItemPool
// (the ForVictory idiom) and BonusShards is added to Shards. affixCount 0
// draws NOTHING and returns the payout unchanged (zero-affix battles stay
// byte-identical to today).

/// <summary>
/// The reward payout of one won battle (T3.3, spec §9 resolution / §12.3
/// scaling; M7 T2.3 boss loot): the TOTAL xp pool (<see cref="Xp"/> — D9's
/// equal split among the active party is the CALLER's job, T3.4), the gold
/// (<see cref="Gold"/> — the seeded base × the §12.3 dungeon-level
/// multiplier), the loot (<see cref="Items"/> — 0–2 single-stack picks from
/// the theme's item pool for a regular battle, PLUS the boss's catalog loot
/// stacks on a boss victory) and the amber shards (<see cref="Shards"/> —
/// 0 for a regular battle, the boss's <see cref="BossDef.LootShards"/> on a
/// boss victory; §10 shards come from boss drops). Deterministic: the same
/// theme + level + seed (+ boss id) yields equal payouts.
/// </summary>
/// <param name="Xp">The TOTAL xp pool (D9 — the caller splits it equally among the active party).</param>
/// <param name="Gold">The gold payout — positive; the seeded base × the §12.3 multiplier.</param>
/// <param name="Items">The loot stacks — theme-pool picks (each qty 1), plus the boss loot-table stacks (each qty 1) on a boss victory.</param>
/// <param name="Shards">The amber-shard payout — 0 for a regular victory, <see cref="BossDef.LootShards"/> for a boss victory.</param>
public record BattleRewards(int Xp, int Gold, IReadOnlyList<InventoryItem> Items, int Shards = 0);

/// <summary>
/// The battle reward rules (T3.3; spec §9 resolution / §12.3 scaling,
/// D8/D9; M7 T2.3 boss loot): <see cref="ForVictory"/> computes a regular
/// victory's payout (xp pool, gold, theme-pool loot) from the caller's
/// seeded stream in the documented fixed draw order,
/// <see cref="ForBossVictory"/> adds the T1.2 boss loot table
/// (<see cref="BossDef.LootItemIds"/> stacks + <see cref="BossDef.LootShards"/>)
/// on top of that curve without extra rng draws, and
/// <see cref="TpkPenaltyGold"/> computes the total-party-wipe gold penalty
/// (10%, integer division — the caller applies it; D8). Tunable curve
/// numbers live in the ONE constants block below (D7); boss loot is
/// catalog-driven (the T1.2 BossCatalog data is the single source).
/// </summary>
public static class CombatRewards
{
    // ═══ Tunable placeholder constants (D7) ═══════════════════════════════
    // ONE block for the combat design pass (docs/design/combat.md, before
    // M5) to retune: the xp curve, the gold base range, the loot bounds
    // and the TPK penalty divisor. No magic number appears anywhere else
    // in the file.

    // XP curve (M5 combat pass set 12 + 12·level, docs/design/combat.md §7;
    // M7 T2.2 retune): Xp = XpBase + XpPerLevel·dungeonLevel = 12 + 20·level
    // (was 12 + 12·level) — total pool Lv 3: 72, Lv 30: 612, Lv 100: 2012.
    // Rationale against the Progression XP curve (round(40·level^2.2)) and
    // the T2.1 §12.3 stat-multiplier bands: steeper per-level slope keeps
    // late-band battles meaningful, while the Lv-3 D9 share (72 / 6 active =
    // 12 per member) keeps two consecutive Lv-3 victories below the Lv-1→2
    // threshold (2 × 12 = 24 < 40 XP) — the pinned no-level-up early-victory
    // scenarios (CombatFlowTests / M1AcceptanceTests). Positive for every
    // level ≥ 1 and strictly increasing with the level (the tests pin the
    // scaling invariants, never the exact outputs). The D9 equal split is
    // the CALLER's job.
    private const int XpBase = 12;
    private const int XpPerLevel = 20;

    // Gold base range (the StubArcGenerator turn-in-reward idiom): the
    // seeded base lies in [12, 48] and the §12.3 StatMultiplier scales it
    // (the documented formula — no jitter; see the file header). M7 T2.2
    // retune (was [10, 40], mean 25): T1 equipment costs 10–25 gold, the eat
    // meal 10 gold and T2 crafted gear 30–38 plus 16–24 gold of materials,
    // so a mean base of 30 keeps an early battle worth ~one T1 item and
    // scales through the §12.3 bands to mean 150 at Lv 75–100.
    private const int GoldBaseMin = 12;
    private const int GoldBaseMaxExclusive = 49;

    // Loot: 0–2 seeded picks from the theme's item pool, each a single
    // stack (qty 1 — the documented choice; the same id may be picked
    // twice, matching StubArcGenerator). M7 T2.2 re-verified against the
    // level curve: band kept at 0–2 / qty 1 — it matches the quest-reward
    // loot band and the existing suites pin the 0–2 upper bound
    // (CombatEngineTests). M7 T2.3: ItemStackQty is also the stack size of
    // each boss loot-table entry (a boss's LootItemIds is a guaranteed drop
    // list — 2–3 distinct theme-pool ids per boss, one stack each).
    private const int ItemCountMaxExclusive = 3;
    private const int ItemStackQty = 1;

    // TPK penalty (§9 "lose 10% gold"; D8): the integer-division divisor —
    // the lost gold is partyGold / TpkGoldDivisor. M7 T2.2 re-verified: the
    // 10% anchors (1000→100 / 99→9 / 0→0) stay pinned, so the divisor is
    // unchanged.
    private const int TpkGoldDivisor = 10;

    /// <summary>
    /// Computes the victory reward payout (T3.3, spec §9 resolution /
    /// §12.3 scaling): the xp pool <c>XpBase + XpPerLevel·dungeonLevel</c>
    /// (the TOTAL — D9's equal split is the caller's job, T3.4), the gold
    /// (seeded base 12–48 × <see cref="LevelScaling.StatMultiplier"/>(dungeonLevel),
    /// rounded via <c>(int)Math.Round</c> — the documented literal formula,
    /// no jitter) and 0–2 seeded picks from the theme's item pool, each a
    /// single stack (qty 1). The caller's <paramref name="rng"/> stream is
    /// consumed in the documented fixed draw order (file header), so the
    /// same seed always yields an equal <see cref="BattleRewards"/> triple.
    /// </summary>
    /// <param name="themeId">The dungeon theme id (crypt / ember / frost) — the loot comes from its item pool.</param>
    /// <param name="dungeonLevel">The dungeon level the xp and the gold scale with (§12.3); must be ≥ 1.</param>
    /// <param name="rng">The caller's seeded stream (never null) — the determinism contract.</param>
    /// <returns>The total payout: the xp pool, the gold and the loot stacks.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rng"/> is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dungeonLevel"/> is &lt; 1 — the xp pool must stay positive (the MonsterStats party-size guard idiom).</exception>
    /// <exception cref="KeyNotFoundException">Unknown <paramref name="themeId"/> — <see cref="ThemeCatalog.ById"/>'s exception propagates (the MonsterStats idiom).</exception>
    public static BattleRewards ForVictory(string themeId, int dungeonLevel, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(rng);
        if (dungeonLevel < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(dungeonLevel), dungeonLevel,
                $"Dungeon level must be ≥ 1, got {dungeonLevel}.");
        }

        ThemeDef theme = ThemeCatalog.ById(themeId); // unknown theme ids throw KeyNotFoundException

        // FIXED draw order (file header): gold base → item count → item picks.
        int baseGold = rng.NextInt(GoldBaseMin, GoldBaseMaxExclusive); // 12–48
        double multiplier = LevelScaling.StatMultiplier(dungeonLevel);
        int gold = (int)Math.Round(baseGold * multiplier); // the documented formula — no jitter

        int itemCount = rng.NextInt(0, ItemCountMaxExclusive); // 0–2 items
        var items = new List<InventoryItem>(itemCount);
        for (int i = 0; i < itemCount; i++)
        {
            items.Add(new InventoryItem(rng.Pick(theme.ItemPool), ItemStackQty));
        }

        return new BattleRewards(XpBase + XpPerLevel * dungeonLevel, gold, items);
    }

    /// <summary>
    /// Computes a BOSS victory reward payout (M7 T2.3; spec §15.3 loot +
    /// §10 shards): the <see cref="ForVictory"/> curve for the same theme +
    /// level + seed (xp pool, gold, 0–2 theme-pool picks) PLUS the boss's
    /// T1.2 catalog loot table — every <see cref="BossDef.LootItemIds"/>
    /// entry appended as one stack of <see cref="ItemStackQty"/> in catalog
    /// order, and <see cref="BattleRewards.Shards"/> =
    /// <see cref="BossDef.LootShards"/>. Consumes the caller's
    /// <paramref name="rng"/> in exactly the same fixed order as
    /// <see cref="ForVictory"/> (gold base draw → item-count draw → item
    /// picks) — the boss table is deterministic and draws NO extra rng
    /// values — so the base-curve portion is identical to
    /// <see cref="ForVictory"/> for the same seed and the whole payout is
    /// deterministic.
    /// </summary>
    /// <param name="themeId">The dungeon theme id (crypt / ember / frost) — the base-curve loot pool and the boss's theme.</param>
    /// <param name="bossId">The <see cref="BossCatalog"/> boss id (the boss combatant's id — M5 strips "boss_" before ForBoss).</param>
    /// <param name="dungeonLevel">The dungeon level the xp and the gold scale with (§12.3); must be ≥ 1.</param>
    /// <param name="rng">The caller's seeded stream (never null) — the determinism contract (same order as <see cref="ForVictory"/>).</param>
    /// <returns>The total boss payout: the base curve plus the boss loot stacks and shards.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rng"/> is null (the ThrowIfNull idiom).</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="bossId"/> is unknown, or the boss belongs to another
    /// theme — the message names the id (the <see cref="MonsterStats.ForBoss"/> idiom).
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="dungeonLevel"/> is &lt; 1 — <see cref="ForVictory"/>'s guard.</exception>
    /// <exception cref="KeyNotFoundException">Unknown <paramref name="themeId"/> — <see cref="ThemeCatalog.ById"/>'s exception propagates.</exception>
    public static BattleRewards ForBossVictory(string themeId, string bossId, int dungeonLevel, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(rng);

        ThemeDef theme = ThemeCatalog.ById(themeId); // unknown theme ids throw KeyNotFoundException
        BossDef boss = BossCatalog.All.FirstOrDefault(b => b.Id == bossId)
            ?? throw new ArgumentException($"Unknown boss id '{bossId}'.", nameof(bossId));
        if (boss.ThemeId != theme.Id)
        {
            throw new ArgumentException(
                $"Boss '{bossId}' belongs to theme '{boss.ThemeId}', not '{theme.Id}'.", nameof(bossId));
        }

        // The base curve runs FIRST and consumes the rng in ForVictory's
        // fixed order (gold base → item count → item picks).
        BattleRewards baseRewards = ForVictory(themeId, dungeonLevel, rng);

        // Deterministic boss loot table append — NO rng draws. Each
        // LootItemIds entry is one stack in catalog order (repeated ids, if
        // any, merge in InventoryOps.AddItems); LootShards is the §10 shard
        // drop.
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

    /// <summary>
    /// Extends a victory payout with the §15.9 affix bonus loot (M7 T2.4):
    /// when <paramref name="affixCount"/> &gt; 0, consumes the caller's
    /// <paramref name="rng"/> stream AFTER the base payout draws in the
    /// documented extended fixed order — <see cref="Affixes.RollBonusLoot"/>
    /// (bonus item count draw → shard gate draw) then one
    /// <c>rng.Pick(theme.ItemPool)</c> per extra item — appending
    /// <see cref="BonusLootRoll.ExtraItemCount"/> stacks (qty
    /// <see cref="ItemStackQty"/>) after the base/boss stacks and adding
    /// <see cref="BonusLootRoll.BonusShards"/> to
    /// <see cref="BattleRewards.Shards"/>. An <paramref name="affixCount"/>
    /// of 0 draws NOTHING and returns <paramref name="rewards"/> unchanged
    /// (zero-affix battles stay byte-identical).
    /// </summary>
    /// <param name="themeId">The dungeon theme id — bonus picks come from its item pool.</param>
    /// <param name="rewards">The base (or boss) victory payout to extend (never null).</param>
    /// <param name="rng">The caller's seeded stream, positioned after the base payout draws (never null).</param>
    /// <param name="affixCount">The total affixes carried by the defeated enemies (≥ 0; 0 = no bonus loot, no draws).</param>
    /// <returns>The extended payout (or <paramref name="rewards"/> unchanged for affixCount 0).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rewards"/> or <paramref name="rng"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="affixCount"/> is negative.</exception>
    /// <exception cref="KeyNotFoundException">Unknown <paramref name="themeId"/> when bonus loot is rolled.</exception>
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
            return rewards; // §15.9 — no affix carried, no bonus loot, no draws
        }

        ThemeDef theme = ThemeCatalog.ById(themeId); // unknown theme ids throw KeyNotFoundException
        BonusLootRoll bonus = Affixes.RollBonusLoot(rng, affixCount); // extra-item count → shard gate

        var items = new List<InventoryItem>(rewards.Items.Count + bonus.ExtraItemCount);
        items.AddRange(rewards.Items);
        for (int i = 0; i < bonus.ExtraItemCount; i++)
        {
            items.Add(new InventoryItem(rng.Pick(theme.ItemPool), ItemStackQty));
        }

        return rewards with { Items = items, Shards = rewards.Shards + bonus.BonusShards };
    }

    /// <summary>
    /// The total-party-wipe gold penalty (spec §9 "lose 10% gold"; D8):
    /// INTEGER division by <see cref="TpkGoldDivisor"/> — 1000→100, 99→9,
    /// 0→0. The engine only returns <see cref="BattleOutcome.Defeat"/>;
    /// the CALLER applies the penalty via
    /// <see cref="InventoryOps.SpendGold"/> (the Cathedral revive flow is
    /// M2 and the dungeon state persists).
    /// </summary>
    /// <param name="partyGold">The party's held gold; must be ≥ 0.</param>
    /// <returns>The gold to lose — <paramref name="partyGold"/> / 10 (integer division).</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="partyGold"/> is negative (the InventoryOps negative-amount idiom).</exception>
    public static int TpkPenaltyGold(int partyGold)
    {
        if (partyGold < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(partyGold), partyGold,
                $"Party gold must be ≥ 0, got {partyGold}.");
        }

        return partyGold / TpkGoldDivisor; // integer division — 10% loss (§9 / D8)
    }
}
