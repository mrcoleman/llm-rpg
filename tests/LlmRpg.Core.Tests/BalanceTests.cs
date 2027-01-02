using System.Globalization;
using System.Reflection;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

/// <summary>
/// M7 T2.1 suite — balance-pass invariants only (D4; no simulation
/// harness, no magic outputs): the three monster band archetypes stay
/// strictly ordered weak → strong on every field at equal level, a boss
/// stays ≥ a same-level band-0 party member on every field across the whole
/// level range, <see cref="LevelScaling.StatMultiplier"/> is monotone
/// non-decreasing and clamped outside [1, 100], the
/// <see cref="LevelScaling.StoryLevel"/> curve is monotone and clamped to
/// [3, 100], scaled monster Hp/Atk/Def grow with the dungeon level while
/// the flat fields stay put, and the theme-hook resistance magnitude stays
/// sane against the §8.3 resistance axes (positive on-axis, 0 off-axis,
/// below half mitigation). The existing suites' pinned expectations
/// (MonsterStatsTests / ScalingTests) remain the hard constraints.
/// </summary>
public static class BalanceTests
{
    public static void Run()
    {
        BandOrderingHoldsPerField();
        BossOutclassesSameLevelBand0Member();
        StatMultiplierIsMonotoneNonDecreasing();
        StoryCurveIsMonotoneAndClamped();
        MonsterThreatGrowsWithLevel();
        HookResistancesStaySane();
        EquipmentTierPricesAreNonDecreasing();
        SellPriceStaysBelowBuyPrice();
        GoldDropBandsAreMonotoneAcrossLevelRanges();
        XpCurveIsPositiveAndStrictlyIncreasing();
        ShardEarnsCoverShardSinks();
        RewardDeterminismAndDrawOrderHold();
        BossLootPayoutSupersetOfBaseCurve();
        BossLootPayoutIsDeterministic();
        EncounterIntervalStaysInDocumentedBand();
        AffixRollAndApplyInvariantsHold();
        AffixWiringAppliesStatusHooksWithinChanceBounds();
        AffixWiringEnrageFirstStrikeAndMitigationHold();
        AffixBonusLootPayoutInvariantsHold();
        AffixBattlePrepSeamIsDeterministicAndUnique();
        AffixBonusLootPayoutWiringHolds();
    }

    /// <summary>
    /// band0 &lt; band1 &lt; band2 strictly on every combatant field (Hp,
    /// Atk, Def, MDef, Hit, Eva, Crt, Agi) at equal level, across all three
    /// themes and the whole 1..100 level range plus the out-of-range clamps
    /// — the §15.8 weak-trope → elite ordering invariant.
    /// </summary>
    private static void BandOrderingHoldsPerField()
    {
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            PartyDef weak = theme.Bands[0].Parties[0];
            PartyDef mid = theme.Bands[1].Parties[0];
            PartyDef strong = theme.Bands[2].Parties[0];

            for (int level = -5; level <= 105; level++)
            {
                Combatant a = MonsterStats.ForParty(theme.Id, weak.Id, level, 1)[0];
                Combatant b = MonsterStats.ForParty(theme.Id, mid.Id, level, 1)[0];
                Combatant c = MonsterStats.ForParty(theme.Id, strong.Id, level, 1)[0];
                string where = $"{theme.Id}@{level}";

                Checks.True(a.Hp < b.Hp && b.Hp < c.Hp, $"{where}: Hp band0 < band1 < band2");
                Checks.True(a.Atk < b.Atk && b.Atk < c.Atk, $"{where}: Atk band0 < band1 < band2");
                Checks.True(a.Def < b.Def && b.Def < c.Def, $"{where}: Def band0 < band1 < band2");
                Checks.True(a.MDef < b.MDef && b.MDef < c.MDef, $"{where}: MDef band0 < band1 < band2");
                Checks.True(a.Hit < b.Hit && b.Hit < c.Hit, $"{where}: Hit band0 < band1 < band2");
                Checks.True(a.Eva < b.Eva && b.Eva < c.Eva, $"{where}: Eva band0 < band1 < band2");
                Checks.True(a.Crt < b.Crt && b.Crt < c.Crt, $"{where}: Crt band0 < band1 < band2");
                Checks.True(a.Agi < b.Agi && b.Agi < c.Agi, $"{where}: Agi band0 < band1 < band2");
            }
        }
    }

    /// <summary>
    /// The single elite boss stays ≥ a same-level band-0 party member on
    /// every combatant field at EVERY dungeon level 1..100 (the scaled
    /// boss-bonus invariant; the existing MonsterStatsTests pins the
    /// Hp/Atk/Def subset at levels 5/15/30/60).
    /// </summary>
    private static void BossOutclassesSameLevelBand0Member()
    {
        foreach (BossDef boss in BossCatalog.All)
        {
            ThemeDef theme = ThemeCatalog.ById(boss.ThemeId);
            PartyDef band0 = theme.Bands[0].Parties[0];

            for (int level = 1; level <= 100; level++)
            {
                Combatant member = MonsterStats.ForParty(theme.Id, band0.Id, level, 1)[0];
                Combatant b = MonsterStats.ForBoss(boss.ThemeId, boss.Id, level)[0];
                string where = $"{boss.Id}@{level} vs {band0.Id}@{level}";

                Checks.True(b.Hp >= member.Hp, $"{where}: boss Hp ≥ band-0 member");
                Checks.True(b.Atk >= member.Atk, $"{where}: boss Atk ≥ band-0 member");
                Checks.True(b.Def >= member.Def, $"{where}: boss Def ≥ band-0 member");
                Checks.True(b.MDef >= member.MDef, $"{where}: boss MDef ≥ band-0 member");
                Checks.True(b.Hit >= member.Hit, $"{where}: boss Hit ≥ band-0 member");
                Checks.True(b.Eva >= member.Eva, $"{where}: boss Eva ≥ band-0 member");
                Checks.True(b.Crt >= member.Crt, $"{where}: boss Crt ≥ band-0 member");
                Checks.True(b.Agi >= member.Agi, $"{where}: boss Agi ≥ band-0 member");
            }
        }
    }

    /// <summary>
    /// The §12.3 stat multiplier is positive, finite and monotone
    /// non-decreasing across the level range, with the out-of-range clamps
    /// matching the endpoint bands (levels ≤ 0 equal the Lv-1 value, levels
    /// ≥ 100 equal the Lv-100 value).
    /// </summary>
    private static void StatMultiplierIsMonotoneNonDecreasing()
    {
        double previous = LevelScaling.StatMultiplier(-1000);
        Checks.True(IsPositiveFinite(previous), "StatMultiplier(-1000) is positive and finite");

        for (int level = -999; level <= 200; level++)
        {
            double current = LevelScaling.StatMultiplier(level);
            Checks.True(IsPositiveFinite(current), $"StatMultiplier({level}) is positive and finite");
            Checks.True(current >= previous,
                $"StatMultiplier is monotone non-decreasing at {level} ({current} ≥ {previous})");
            previous = current;
        }

        Checks.Equal(LevelScaling.StatMultiplier(1), LevelScaling.StatMultiplier(int.MinValue),
            "levels below the range clamp to the base band (Lv-1 value)");
        Checks.Equal(LevelScaling.StatMultiplier(1), LevelScaling.StatMultiplier(0),
            "level 0 clamps to the base band");
        Checks.Equal(LevelScaling.StatMultiplier(100), LevelScaling.StatMultiplier(int.MaxValue),
            "levels above the range clamp to the top band (Lv-100 value)");
    }

    /// <summary>
    /// The story dungeon level curve is monotone non-decreasing in the quest
    /// index (including the overflow-guarded extremes) and always lands in
    /// the [3, 100] level band.
    /// </summary>
    private static void StoryCurveIsMonotoneAndClamped()
    {
        int previous = LevelScaling.StoryLevel(-1000);
        Checks.Between(previous, 3, 100, "StoryLevel(-1000) is clamped to [3, 100]");

        for (int questIndex = -999; questIndex <= 200; questIndex++)
        {
            int current = LevelScaling.StoryLevel(questIndex);
            Checks.Between(current, 3, 100, $"StoryLevel({questIndex}) is clamped to [3, 100]");
            Checks.True(current >= previous,
                $"StoryLevel is monotone non-decreasing at {questIndex} ({current} ≥ {previous})");
            previous = current;
        }

        Checks.Equal(3, LevelScaling.StoryLevel(int.MinValue),
            "StoryLevel(int.MinValue) is clamped to the lower bound 3");
        Checks.Equal(100, LevelScaling.StoryLevel(int.MaxValue),
            "StoryLevel(int.MaxValue) is clamped to the upper bound 100");
        Checks.True(LevelScaling.StoryLevel(int.MinValue) <= LevelScaling.StoryLevel(int.MaxValue),
            "the overflow extremes respect the monotone direction");
    }

    /// <summary>
    /// Effective monster threat scales with the dungeon level: for every
    /// party, Hp/Atk/Def are positive, never decrease as the level rises
    /// 1..100, and strictly increase at every multiplier band boundary
    /// (9→10, 19→20, 29→30, 49→50, 74→75), while the flat fields
    /// (MDef/Hit/Eva/Crt/Agi) stay constant across levels.
    /// </summary>
    private static void MonsterThreatGrowsWithLevel()
    {
        int[] boundaries = [9, 19, 29, 49, 74];

        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    Combatant previous = MonsterStats.ForParty(theme.Id, party.Id, 1, 1)[0];
                    Checks.True(previous.Hp > 0 && previous.Atk > 0 && previous.Def > 0,
                        $"{theme.Id}/{party.Id}@1: positive Hp/Atk/Def");

                    for (int level = 2; level <= 100; level++)
                    {
                        Combatant current = MonsterStats.ForParty(theme.Id, party.Id, level, 1)[0];
                        string where = $"{theme.Id}/{party.Id}@{level}";

                        Checks.True(current.Hp >= previous.Hp, $"{where}: Hp never decreases with level");
                        Checks.True(current.Atk >= previous.Atk, $"{where}: Atk never decreases with level");
                        Checks.True(current.Def >= previous.Def, $"{where}: Def never decreases with level");

                        Checks.Equal(previous.MDef, current.MDef, $"{where}: MDef is flat across levels");
                        Checks.Equal(previous.Hit, current.Hit, $"{where}: Hit is flat across levels");
                        Checks.Equal(previous.Eva, current.Eva, $"{where}: Eva is flat across levels");
                        Checks.Equal(previous.Crt, current.Crt, $"{where}: Crt is flat across levels");
                        Checks.Equal(previous.Agi, current.Agi, $"{where}: Agi is flat across levels");

                        if (boundaries.Contains(level - 1))
                        {
                            Checks.True(current.Hp > previous.Hp, $"{where}: Hp strictly rises across the band boundary");
                            Checks.True(current.Atk > previous.Atk, $"{where}: Atk strictly rises across the band boundary");
                            Checks.True(current.Def > previous.Def, $"{where}: Def strictly rises across the band boundary");
                        }

                        previous = current;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The theme-hook elemental resistances stay sane against the §8.3
    /// eight-axis vocabulary (Appendix A.7): every axis lies in [0, 50]
    /// (a single placeholder hook never reaches half mitigation, let alone
    /// the 90% combat cap), at least one hook axis is positive, and every
    /// off-hook axis (including all three physical axes) stays 0.
    /// </summary>
    private static void HookResistancesStaySane()
    {
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            PartyDef party = theme.Bands[0].Parties[0];
            CharacterResistances r = MonsterStats.ForParty(theme.Id, party.Id, 10, 1)[0].Resistances;
            string where = $"{theme.Id} ({theme.ElementalHook})";

            CheckAxis(r.Slash, expectPositive: false, where, "Slash");
            CheckAxis(r.Blunt, expectPositive: false, where, "Blunt");
            CheckAxis(r.Pierce, expectPositive: false, where, "Pierce");

            bool holyOnHook = theme.ElementalHook == "holy_dark";
            bool fireOnHook = theme.ElementalHook == "fire";
            bool iceOnHook = theme.ElementalHook == "ice";

            CheckAxis(r.Fire, fireOnHook, where, "Fire");
            CheckAxis(r.Ice, iceOnHook, where, "Ice");
            CheckAxis(r.Volt, expectPositive: false, where, "Volt");
            CheckAxis(r.Holy, holyOnHook, where, "Holy");
            CheckAxis(r.Dark, holyOnHook, where, "Dark");
        }
    }

    /// <summary>
    /// One resistance axis: 0 off-hook, and in [1, 50] when the axis is on
    /// the theme's hook (positive yet below half mitigation).
    /// </summary>
    private static void CheckAxis(int value, bool expectPositive, string where, string axis)
    {
        if (expectPositive)
        {
            Checks.Between(value, 1, 50, $"{where}: {axis} on-hook resistance is in [1, 50]");
        }
        else
        {
            Checks.Equal(0, value, $"{where}: {axis} off-hook resistance is 0");
        }
    }

    /// <summary>True when <paramref name="v"/> is strictly positive and finite.</summary>
    private static bool IsPositiveFinite(double v) => v > 0 && !double.IsNaN(v) && !double.IsInfinity(v);

    // ---- M7 T2.2 appends: economy pricing + reward bands ----

    /// <summary>
    /// Equipment prices are tier-monotone (T1 ≤ T2 ≤ …): within every
    /// equipment slot, items ordered by tier have non-decreasing Value, and
    /// across the whole equipment catalog each successive tier's min and max
    /// Values are non-decreasing (the M7 T2.2 tier-price invariant).
    /// </summary>
    private static void EquipmentTierPricesAreNonDecreasing()
    {
        string[] equipmentSlots = ["weapon", "shield", "head", "armor", "accessory"];
        var equipment = ItemCatalog.All
            .Where(i => equipmentSlots.Contains(i.Type, StringComparer.Ordinal))
            .ToList();
        Checks.True(equipment.Count > 0, "the catalog holds equipment items");

        foreach (ItemDef item in equipment)
        {
            Checks.True(TierNumber(item.Tier) >= 1,
                $"equipment '{item.Id}' has a parseable tier (got '{item.Tier}')");
        }

        foreach (string slot in equipmentSlots)
        {
            var slotItems = equipment
                .Where(i => i.Type == slot)
                .OrderBy(i => TierNumber(i.Tier))
                .ToList();
            for (int i = 1; i < slotItems.Count; i++)
            {
                Checks.True(slotItems[i].Value >= slotItems[i - 1].Value,
                    $"{slot}: {slotItems[i].Id} ({slotItems[i].Tier}, {slotItems[i].Value}) value ≥ " +
                    $"{slotItems[i - 1].Id} ({slotItems[i - 1].Tier}, {slotItems[i - 1].Value})");
            }
        }

        var tiers = equipment
            .GroupBy(i => TierNumber(i.Tier))
            .OrderBy(g => g.Key)
            .ToList();
        for (int i = 1; i < tiers.Count; i++)
        {
            int previousMin = tiers[i - 1].Min(item => item.Value);
            int previousMax = tiers[i - 1].Max(item => item.Value);
            int currentMin = tiers[i].Min(item => item.Value);
            int currentMax = tiers[i].Max(item => item.Value);
            Checks.True(currentMin >= previousMin,
                $"T{tiers[i].Key} min value {currentMin} ≥ T{tiers[i - 1].Key} min value {previousMin}");
            Checks.True(currentMax >= previousMax,
                $"T{tiers[i].Key} max value {currentMax} ≥ T{tiers[i - 1].Key} max value {previousMax}");
        }
    }

    /// <summary>
    /// Every catalog item has sell &lt; buy (no zero-margin arbitrage), a
    /// positive gold buy price and a non-negative sell price; the rare gate is
    /// a clean threshold (every non-rare Value below every rare Value), every
    /// rare item's shard price is ≥ 1 and every non-rare item's is 0.
    /// </summary>
    private static void SellPriceStaysBelowBuyPrice()
    {
        bool anyRare = false;
        bool anyNonRare = false;
        int minRareValue = int.MaxValue;
        int maxNonRareValue = int.MinValue;

        foreach (ItemDef item in ItemCatalog.All)
        {
            string where = $"item '{item.Id}'";
            int buy = ShopCatalog.BuyPriceGold(item);
            int sell = ShopCatalog.SellPriceGold(item);

            Checks.True(buy > 0, $"{where}: gold buy price is positive");
            Checks.True(sell >= 0, $"{where}: gold sell price is non-negative");
            Checks.True(sell < buy, $"{where}: sell price {sell} < buy price {buy}");

            bool rare = ShopCatalog.IsRare(item);
            int shards = ShopCatalog.BuyPriceShards(item);
            if (rare)
            {
                anyRare = true;
                minRareValue = Math.Min(minRareValue, item.Value);
                Checks.True(shards >= 1, $"{where}: rare shard price ≥ 1 (got {shards})");
            }
            else
            {
                anyNonRare = true;
                // Equipment is gold-priced at any Value; the clean rare
                // threshold applies to non-equipment (treasure) items.
                if (item.Type != "weapon" && item.Type != "shield" && item.Type != "head"
                    && item.Type != "armor" && item.Type != "accessory")
                {
                    maxNonRareValue = Math.Max(maxNonRareValue, item.Value);
                }
                Checks.Equal(0, shards, $"{where}: non-rare shard price is 0");
            }
        }

        Checks.True(anyRare && anyNonRare, "the catalog holds both rare and non-rare items");
        Checks.True(minRareValue > maxNonRareValue,
            $"the rare threshold separates tiers cleanly (min rare Value {minRareValue} > max non-rare non-equipment Value {maxNonRareValue})");
        foreach (ItemDef item in ItemCatalog.All)
        {
            if (item.Type == "treasure" && item.Value >= minRareValue)
            {
                Checks.True(ShopCatalog.IsRare(item),
                    $"treasure '{item.Id}' with Value {item.Value} ≥ min rare Value {minRareValue} is rare");
            }
        }
    }

    /// <summary>
    /// Gold-drop expectation bounds are monotone non-decreasing across the
    /// §12.3 stat-multiplier level bands (derived live from
    /// <see cref="LevelScaling.StatMultiplier"/>): for the same seed scan,
    /// each successive level band's observed min, mean and max gold are
    /// non-decreasing, and every payout is positive.
    /// </summary>
    private static void GoldDropBandsAreMonotoneAcrossLevelRanges()
    {
        var ranges = new List<(int First, int Last)>();
        int start = 1;
        while (start <= 100)
        {
            double multiplier = LevelScaling.StatMultiplier(start);
            int end = start;
            while (end + 1 <= 100 && LevelScaling.StatMultiplier(end + 1) == multiplier)
            {
                end++;
            }

            ranges.Add((start, end));
            start = end + 1;
        }

        Checks.True(ranges.Count >= 2, "the level curve has multiple stat-multiplier bands");

        const int SeedCount = 40;
        var bandMins = new List<int>(ranges.Count);
        var bandMeans = new List<double>(ranges.Count);
        var bandMaxs = new List<int>(ranges.Count);

        foreach ((int first, int last) in ranges)
        {
            int min = int.MaxValue;
            int max = int.MinValue;
            long sum = 0;
            for (long seed = 1; seed <= SeedCount; seed++)
            {
                int gold = CombatRewards.ForVictory("crypt", first, new SeededRng(seed)).Gold;
                Checks.True(gold > 0, $"levels {first}-{last}, seed {seed}: gold is positive");
                min = Math.Min(min, gold);
                max = Math.Max(max, gold);
                sum += gold;
            }

            bandMins.Add(min);
            bandMeans.Add((double)sum / SeedCount);
            bandMaxs.Add(max);
        }

        for (int i = 1; i < ranges.Count; i++)
        {
            Checks.True(bandMins[i] >= bandMins[i - 1],
                $"levels {ranges[i].First}-{ranges[i].Last}: min gold {bandMins[i]} ≥ prior band {bandMins[i - 1]}");
            Checks.True(bandMeans[i] >= bandMeans[i - 1],
                $"levels {ranges[i].First}-{ranges[i].Last}: mean gold {bandMeans[i]:F2} ≥ prior band {bandMeans[i - 1]:F2}");
            Checks.True(bandMaxs[i] >= bandMaxs[i - 1],
                $"levels {ranges[i].First}-{ranges[i].Last}: max gold {bandMaxs[i]} ≥ prior band {bandMaxs[i - 1]}");
        }
    }

    /// <summary>
    /// The xp pool is positive at every dungeon level 1..100 and strictly
    /// increasing from level to level (the reward-curve monotonicity
    /// invariant; exact outputs are never pinned).
    /// </summary>
    private static void XpCurveIsPositiveAndStrictlyIncreasing()
    {
        int previous = 0;
        for (int level = 1; level <= 100; level++)
        {
            int xp = CombatRewards.ForVictory("crypt", level, new SeededRng(1)).Xp;
            Checks.True(xp > 0, $"level {level}: xp pool is positive");
            if (level > 1)
            {
                Checks.True(xp > previous,
                    $"level {level}: xp {xp} strictly exceeds level {level - 1} xp {previous}");
            }

            previous = xp;
        }
    }

    /// <summary>
    /// Shard-sink coverage (§10): shards earnable from the campaign's nine
    /// boss drops (T1.2 <see cref="BossDef.LootShards"/>) cover one of each
    /// shard sink kind — every apothecary rare-stock item once, the cheapest
    /// blacksmith shard-costed upgrade, and one Cathedral revive — and every
    /// individual sink price is itself within the earnable budget.
    /// </summary>
    private static void ShardEarnsCoverShardSinks()
    {
        int earnable = BossCatalog.All.Sum(boss => boss.LootShards);
        Checks.True(earnable > 0, "the boss catalog earns amber shards");
        foreach (BossDef boss in BossCatalog.All)
        {
            Checks.True(boss.LootShards > 0, $"boss '{boss.Id}': LootShards is positive");
        }

        var rareStock = ShopCatalog.Stock("apothecary").Where(ShopCatalog.IsRare).ToList();
        Checks.True(rareStock.Count > 0, "the apothecary rare stock is non-empty");
        int rareOneEach = 0;
        foreach (ItemDef item in rareStock)
        {
            int price = ShopCatalog.BuyPriceShards(item);
            Checks.True(price >= 1, $"rare item '{item.Id}': shard price ≥ 1");
            Checks.True(price <= earnable,
                $"rare item '{item.Id}': price {price} is within earnable shards {earnable}");
            rareOneEach += price;
        }

        var shardRecipes = BlacksmithOps.Recipes.Where(r => r.ShardCost > 0).ToList();
        Checks.True(shardRecipes.Count > 0, "the blacksmith has a shard-costed high-tier upgrade");
        int cheapestUpgrade = shardRecipes.Min(r => r.ShardCost);
        Checks.True(cheapestUpgrade > 0 && cheapestUpgrade <= earnable,
            $"cheapest shard upgrade cost {cheapestUpgrade} is within earnable shards {earnable}");

        int revive = TownServices.ReviveShardCost;
        Checks.True(revive > 0 && revive <= earnable,
            $"Cathedral revive cost {revive} is within earnable shards {earnable}");

        int sinks = rareOneEach + cheapestUpgrade + revive;
        Checks.True(earnable >= sinks,
            $"earnable boss shards ({earnable}) cover one of each shard sink kind ({sinks} = " +
            $"rare {rareOneEach} + upgrade {cheapestUpgrade} + revive {revive})");
    }

    /// <summary>
    /// Determinism + fixed draw-order regression: the same theme + level +
    /// seed yields an equal reward triple, and replaying the documented order
    /// on a fresh <see cref="SeededRng"/> — gold base draw, then item-count
    /// draw, then one theme-pool pick per item — reproduces the triple and
    /// leaves the stream at exactly the same state (no extra or reordered
    /// draws).
    /// </summary>
    private static void RewardDeterminismAndDrawOrderHold()
    {
        int goldMin = PrivateConstInt(typeof(CombatRewards), "GoldBaseMin");
        int goldMaxExclusive = PrivateConstInt(typeof(CombatRewards), "GoldBaseMaxExclusive");
        int itemCountMaxExclusive = PrivateConstInt(typeof(CombatRewards), "ItemCountMaxExclusive");
        Checks.True(goldMin > 0 && goldMaxExclusive > goldMin,
            "the gold base range is non-empty and positive");
        Checks.True(itemCountMaxExclusive >= 2,
            "the item-count range allows at least 0–1 items");

        const int level = 12;
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            for (long seed = 1; seed <= 10; seed++)
            {
                SeededRng observedRng = new(seed);
                BattleRewards observed = CombatRewards.ForVictory(theme.Id, level, observedRng);
                BattleRewards repeated = CombatRewards.ForVictory(theme.Id, level, new SeededRng(seed));

                string where = $"{theme.Id}/{seed}";
                Checks.Equal(observed.Xp, repeated.Xp, $"{where}: same seed → equal xp");
                Checks.Equal(observed.Gold, repeated.Gold, $"{where}: same seed → equal gold");
                Checks.True(observed.Items.SequenceEqual(repeated.Items),
                    $"{where}: same seed → equal loot triple");

                SeededRng replay = new(seed);
                int expectedBase = replay.NextInt(goldMin, goldMaxExclusive);
                int expectedGold = (int)Math.Round(expectedBase * LevelScaling.StatMultiplier(level));
                int expectedCount = replay.NextInt(0, itemCountMaxExclusive);
                var expectedItems = new List<InventoryItem>(expectedCount);
                for (int i = 0; i < expectedCount; i++)
                {
                    expectedItems.Add(new InventoryItem(replay.Pick(theme.ItemPool), 1));
                }

                Checks.Equal(expectedGold, observed.Gold,
                    $"{where}: gold is the first draw scaled by StatMultiplier");
                Checks.Equal(expectedCount, observed.Items.Count,
                    $"{where}: item count is the second draw");
                Checks.True(expectedItems.SequenceEqual(observed.Items),
                    $"{where}: item picks follow the item-count draw in theme-pool order");
                Checks.Equal(replay.NextDouble(), observedRng.NextDouble(),
                    $"{where}: the stream is consumed in exactly gold base → item count → picks order");
            }
        }
    }

    // ---- M7 T2.3 appends: boss loot payout + encounter band ----

    /// <summary>
    /// M7 T2.3 boss loot payout: for every catalog boss and several
    /// levels/seeds the <see cref="CombatRewards.ForBossVictory"/> payout is
    /// a SUPERSET of the <see cref="CombatRewards.ForVictory"/> base curve
    /// for the same seed — equal xp + gold, the base loot items preserved
    /// in order, then every <see cref="BossDef.LootItemIds"/> entry appended
    /// as a stack (qty ≥ 1) in catalog order, plus
    /// <see cref="BattleRewards.Shards"/> = <see cref="BossDef.LootShards"/>
    /// (≥ 1, non-negative; regular victory shards stay 0). Every boss loot
    /// id must be valid and drawn from the boss theme's item pool (§15.3 /
    /// combat.md §7 "loot from theme pool").
    /// </summary>
    private static void BossLootPayoutSupersetOfBaseCurve()
    {
        int[] levels = [3, 12, 45];
        foreach (BossDef boss in BossCatalog.All)
        {
            ThemeDef theme = ThemeCatalog.ById(boss.ThemeId);
            Checks.NotNull(boss.LootItemIds, $"boss '{boss.Id}': LootItemIds present");
            IReadOnlyList<string> lootIds = boss.LootItemIds!;
            Checks.True(lootIds.Count > 0, $"boss '{boss.Id}': loot table is non-empty");
            Checks.True(boss.LootShards > 0, $"boss '{boss.Id}': LootShards is positive");
            foreach (string itemId in lootIds)
            {
                Checks.NotNull(ItemCatalog.ById(itemId), $"boss '{boss.Id}': loot item '{itemId}' is in the catalog");
                Checks.True(theme.ItemPool.Contains(itemId, StringComparer.Ordinal),
                    $"boss '{boss.Id}': loot item '{itemId}' comes from the '{theme.Id}' item pool");
            }

            foreach (int level in levels)
            {
                for (long seed = 1; seed <= 5; seed++)
                {
                    string where = $"{boss.Id}@{level}/{seed}";
                    BattleRewards baseRewards = CombatRewards.ForVictory(
                        boss.ThemeId, level, new SeededRng(seed));
                    BattleRewards bossRewards = CombatRewards.ForBossVictory(
                        boss.ThemeId, boss.Id, level, new SeededRng(seed));

                    Checks.Equal(baseRewards.Xp, bossRewards.Xp, $"{where}: boss payout keeps the base xp pool");
                    Checks.Equal(baseRewards.Gold, bossRewards.Gold, $"{where}: boss payout keeps the base gold");
                    Checks.Equal(0, baseRewards.Shards, $"{where}: a regular victory pays 0 shards");
                    Checks.True(bossRewards.Shards >= 0, $"{where}: boss shards are non-negative");
                    Checks.Equal(boss.LootShards, bossRewards.Shards,
                        $"{where}: boss shards equal BossDef.LootShards");

                    Checks.True(bossRewards.Items.Count >= baseRewards.Items.Count,
                        $"{where}: boss loot ⊇ base-curve loot count");
                    Checks.Equal(baseRewards.Items.Count + lootIds.Count, bossRewards.Items.Count,
                        $"{where}: boss payout appends every loot-table stack");
                    for (int i = 0; i < baseRewards.Items.Count; i++)
                    {
                        Checks.Equal(baseRewards.Items[i], bossRewards.Items[i],
                            $"{where}: base-curve loot stack {i} is preserved as a prefix");
                    }

                    for (int i = 0; i < lootIds.Count; i++)
                    {
                        InventoryItem stack = bossRewards.Items[baseRewards.Items.Count + i];
                        Checks.Equal(lootIds[i], stack.ItemId,
                            $"{where}: boss loot stack {i} follows catalog order");
                        Checks.True(stack.Qty >= 1, $"{where}: boss loot stack '{stack.ItemId}' qty ≥ 1");
                    }

                    Checks.True(bossRewards.Items.All(i => i.Qty >= 1),
                        $"{where}: every boss payout stack has positive qty");
                }
            }
        }
    }

    /// <summary>
    /// M7 T2.3 determinism + fixed draw order for boss payouts: the same
    /// theme + boss + level + seed yields equal xp, gold, shards and loot
    /// stacks, the boss loot table adds NO rng draws (the stream ends in the
    /// exact state <see cref="CombatRewards.ForVictory"/> leaves it), and
    /// the helper rejects null rng / unknown boss / cross-theme boss.
    /// </summary>
    private static void BossLootPayoutIsDeterministic()
    {
        const int level = 12;
        foreach (BossDef boss in BossCatalog.All)
        {
            for (long seed = 1; seed <= 5; seed++)
            {
                string where = $"{boss.Id}/{seed}";
                SeededRng observedStream = new(seed);
                BattleRewards observed = CombatRewards.ForBossVictory(
                    boss.ThemeId, boss.Id, level, observedStream);
                BattleRewards repeated = CombatRewards.ForBossVictory(
                    boss.ThemeId, boss.Id, level, new SeededRng(seed));

                Checks.Equal(observed.Xp, repeated.Xp, $"{where}: same seed → equal xp");
                Checks.Equal(observed.Gold, repeated.Gold, $"{where}: same seed → equal gold");
                Checks.Equal(observed.Shards, repeated.Shards, $"{where}: same seed → equal shards");
                Checks.True(observed.Items.SequenceEqual(repeated.Items),
                    $"{where}: same seed → equal boss loot stacks");

                SeededRng baseStream = new(seed);
                CombatRewards.ForVictory(boss.ThemeId, level, baseStream);
                Checks.Equal(baseStream.NextDouble(), observedStream.NextDouble(),
                    $"{where}: boss loot table draws no extra rng (ForVictory draw order preserved)");
            }
        }

        Checks.True(Throws<ArgumentNullException>(() =>
                CombatRewards.ForBossVictory("crypt", "skeleton_warlord", level, null!)),
            "ForBossVictory rejects a null rng");
        Checks.True(Throws<ArgumentException>(() =>
                CombatRewards.ForBossVictory("crypt", "no_such_boss", level, new SeededRng(1))),
            "ForBossVictory rejects an unknown boss id");
        Checks.True(Throws<ArgumentException>(() =>
                CombatRewards.ForBossVictory("crypt", "ember_titan", level, new SeededRng(1))),
            "ForBossVictory rejects a boss from another theme");
    }

    /// <summary>
    /// M7 T2.3 encounter band: the §12.8 entry-rolled interval stays within
    /// the documented dive-loop band [<see cref="DungeonEncounters.IntervalMin"/>,
    /// the §12.1 default encounter_rate] — live lower bound 4 (the literal
    /// randInt(4, rate) floor), live default ceiling 12 from
    /// <see cref="DungeonRequest"/> — across themes, dungeon seeds and
    /// campaign seeds, varies within the band, and hits both endpoints
    /// (deterministic per campaign + dungeon seed).
    /// </summary>
    private static void EncounterIntervalStaysInDocumentedBand()
    {
        int bandMin = DungeonEncounters.IntervalMin;
        int bandMax = new DungeonRequest("dg_band", "crypt", 1, 3, 1).EncounterRate;
        Checks.Equal(4, bandMin, "documented encounter band lower bound is the §12.8 floor 4");
        Checks.Equal(12, bandMax, "documented encounter band upper bound is the §12.1 default rate 12");

        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            for (long dungeonSeed = 1; dungeonSeed <= 5; dungeonSeed++)
            {
                DungeonFile dungeon = new(
                    Id: $"dg_band_{dungeonSeed}",
                    Name: "Band Fixture",
                    ThemeId: theme.Id,
                    Level: 3,
                    Seed: dungeonSeed,
                    EncounterRate: bandMax,
                    CreatedDay: 1,
                    Status: "accessible",
                    Floors: [],
                    Flags: []);

                bool sawMin = false;
                bool sawMax = false;
                var seen = new HashSet<int>();
                for (long campaignSeed = 1; campaignSeed <= 100; campaignSeed++)
                {
                    int interval = DungeonEncounters.RollInterval(campaignSeed, dungeon);
                    string where = $"{theme.Id}/d{dungeonSeed}/c{campaignSeed}";
                    Checks.Between(interval, bandMin, bandMax,
                        $"{where}: encounter interval lies in the documented band [{bandMin}, {bandMax}]");
                    Checks.Equal(interval, DungeonEncounters.RollInterval(campaignSeed, dungeon),
                        $"{where}: RollInterval is deterministic per campaign + dungeon seed");
                    sawMin |= interval == bandMin;
                    sawMax |= interval == bandMax;
                    seen.Add(interval);
                }

                Checks.True(sawMin, $"{theme.Id}/d{dungeonSeed}: the band's lower bound {bandMin} is reachable");
                Checks.True(sawMax, $"{theme.Id}/d{dungeonSeed}: the band's upper bound {bandMax} is reachable");
                Checks.True(seen.Count > 1,
                    $"{theme.Id}/d{dungeonSeed}: the interval varies within the band");
            }
        }
    }

    /// <summary>True when <paramref name="action"/> throws exactly <typeparamref name="TException"/>.</summary>
    private static bool Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    /// <summary>The numeric part of a "T&lt;n&gt;" tier ("T3" → 3; -1 when unparseable).</summary>
    private static int TierNumber(string tier) =>
        tier.Length >= 2 && int.TryParse(tier[1..], out int n) ? n : -1;

    /// <summary>
    /// Reads a private static integer constant off <paramref name="type"/> —
    /// the live tunable value, never a duplicated magic number.
    /// </summary>
    private static int PrivateConstInt(Type type, string name)
    {
        FieldInfo field = type.GetField(name, BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException($"{type.Name}.{name} not found.");
        return Convert.ToInt32(field.GetValue(null), CultureInfo.InvariantCulture);
    }

    // ---- M7 T2.4 appends: affix combat wiring ----

    /// <summary>
    /// M7 T2.4 affix stat-application invariants: over a seed sweep the
    /// observed carry rate orders Normal &lt; Elite/Boss (the tier bias),
    /// and every <see cref="Affixes.Apply"/> result keeps base stats ≥
    /// (stat bonuses only raise/leave them) while resistance deltas land
    /// exactly on the carried affixes' own axis and leave off-axis values
    /// untouched.
    /// </summary>
    private static void AffixRollAndApplyInvariantsHold()
    {
        const long campaignSeed = 20261225L;
        const int sample = 400;
        int normalCarried = 0, eliteCarried = 0, bossCarried = 0;
        for (int index = 0; index < sample; index++)
        {
            normalCarried += Affixes.Roll("crypt", campaignSeed, index, AffixSpawnClass.Normal).Count > 0 ? 1 : 0;
            eliteCarried += Affixes.Roll("crypt", campaignSeed, index, AffixSpawnClass.Elite).Count > 0 ? 1 : 0;
            bossCarried += Affixes.Roll("crypt", campaignSeed, index, AffixSpawnClass.Boss).Count > 0 ? 1 : 0;
        }

        Checks.True(normalCarried > 0 && bossCarried > normalCarried,
            $"carry rate tiers: Normal {normalCarried}/{sample} < Boss {bossCarried}/{sample}");
        Checks.True(eliteCarried > normalCarried,
            $"carry rate tiers: Normal {normalCarried}/{sample} < Elite {eliteCarried}/{sample}");

        Combatant baseMonster = MonsterStats.ForParty("crypt", "crypt_band0_vermin", 12, 1)[0];
        bool sawAffixed = false;
        for (int index = 0; index < 200; index++)
        {
            IReadOnlyList<AffixDef> rolled = Affixes.Roll(
                "ember", campaignSeed, index, AffixSpawnClass.Boss);
            if (rolled.Count == 0)
            {
                continue;
            }

            sawAffixed = true;
            Combatant applied = Affixes.Apply(baseMonster, rolled);
            Checks.True(applied.Hp >= baseMonster.Hp && applied.MaxHp >= baseMonster.MaxHp,
                $"index {index}: applied Hp/MaxHp ≥ base");
            Checks.True(applied.Atk >= baseMonster.Atk && applied.Def >= baseMonster.Def,
                $"index {index}: applied Atk/Def ≥ base");
            Checks.True(applied.Crt >= baseMonster.Crt && applied.Eva >= baseMonster.Eva
                    && applied.Agi >= baseMonster.Agi && applied.MDef == baseMonster.MDef,
                $"index {index}: applied flat points ≥ base and MDef unchanged");

            int fire = baseMonster.Resistances.Fire;
            int ice = baseMonster.Resistances.Ice;
            int volt = baseMonster.Resistances.Volt;
            int holy = baseMonster.Resistances.Holy;
            int dark = baseMonster.Resistances.Dark;
            foreach (AffixDef affix in rolled)
            {
                switch (affix.ResistanceAxis)
                {
                    case "fire": fire += affix.ResistanceMagnitude; break;
                    case "ice": ice += affix.ResistanceMagnitude; break;
                    case "volt": volt += affix.ResistanceMagnitude; break;
                    case "holy": holy += affix.ResistanceMagnitude; break;
                    case "dark": dark += affix.ResistanceMagnitude; break;
                }
            }

            Checks.Equal(fire, applied.Resistances.Fire, $"index {index}: fire resistance on-axis delta");
            Checks.Equal(ice, applied.Resistances.Ice, $"index {index}: ice resistance on-axis delta");
            Checks.Equal(volt, applied.Resistances.Volt, $"index {index}: volt resistance on-axis delta");
            Checks.Equal(holy, applied.Resistances.Holy, $"index {index}: holy resistance on-axis delta");
            Checks.Equal(dark, applied.Resistances.Dark, $"index {index}: dark resistance on-axis delta");
            Checks.Equal(baseMonster.Resistances.Slash, applied.Resistances.Slash,
                $"index {index}: physical resistance axes untouched");
            Checks.Equal(baseMonster.Resistances.Blunt, applied.Resistances.Blunt,
                $"index {index}: physical resistance axes untouched");
            Checks.Equal(baseMonster.Resistances.Pierce, applied.Resistances.Pierce,
                $"index {index}: physical resistance axes untouched");
        }

        Checks.True(sawAffixed, "the affix stat sweep observes carried spawns");
    }

    /// <summary>
    /// M7 T2.4 status-hook wiring: an affixed attacker's on-hit StatusHooks
    /// apply through the M5 StatusEffects vocabulary — a guaranteed hook
    /// (Venomous Poison, BaseChance 1.0, no resist axis) applies on every
    /// landed hit, a resisted hook (Infernal Burn 1.0 vs Fire resist 90 →
    /// ApplicationChance 0.1) applies on some landed hits and not others
    /// (never on a miss, never without the landed hit), and an un-affixed
    /// attacker never applies a status.
    /// </summary>
    private static void AffixWiringAppliesStatusHooksWithinChanceBounds()
    {
        Combatant enemyPlain = AffixTestCombatant("enemy", isPlayer: false, hp: 200, maxHp: 200,
            agi: 100, atk: 5, def: 0, hit: 100, eva: 0, resistances: CharacterResistances.None);
        Combatant partyPlain = AffixTestCombatant("party", isPlayer: true, hp: 1000, maxHp: 1000,
            agi: 0, atk: 1, def: 0, hit: 100, eva: 0, resistances: CharacterResistances.None);

        // Guaranteed hook: Poison 1.0, no resist axis — every landed hit applies.
        bool sawPoisonHit = false;
        for (long seed = 1; seed <= 100 && !sawPoisonHit; seed++)
        {
            Combatant venomous = enemyPlain with { AffixId1 = "venomous" };
            var session = new BattleSession(new BattleRequest(seed, [partyPlain], [venomous]));
            IReadOnlyList<BattleLogEntry> turn = session.DrainNewEntries();
            bool landed = turn.Any(e => e.ActorName == "enemy" && e.Detail.Contains("damage", StringComparison.Ordinal));
            if (!landed)
            {
                Checks.True(session.StatusesOf("party").Count == 0,
                    $"seed {seed}: a missed Venomous attack applies no status");
                continue;
            }

            sawPoisonHit = true;
            Checks.True(session.StatusesOf("party").Any(s => s.Kind == StatusEffectKind.Poison),
                $"seed {seed}: a landed Venomous hit applies Poison (ApplicationChance 1.0)");
        }

        Checks.True(sawPoisonHit, "the Venomous hook scan observed a landed hit");

        // Resisted hook: Infernal Burn 1.0 vs Fire 90 → chance 0.1 (clamped
        // [0, 1]); across seeds it applies on some landed hits and not others.
        CharacterResistances fireResistant = new(0, 0, 0, 90, 0, 0, 0, 0);
        Combatant partyFire = partyPlain with { Resistances = fireResistant };
        int landedCount = 0, burnedCount = 0;
        for (long seed = 1; seed <= 200; seed++)
        {
            Combatant infernal = enemyPlain with { AffixId1 = "infernal" };
            var session = new BattleSession(new BattleRequest(seed, [partyFire], [infernal]));
            IReadOnlyList<BattleLogEntry> turn = session.DrainNewEntries();
            bool landed = turn.Any(e => e.ActorName == "enemy" && e.Detail.Contains("damage", StringComparison.Ordinal));
            if (!landed)
            {
                Checks.True(session.StatusesOf("party").Count == 0,
                    $"seed {seed}: a missed Infernal attack applies no status");
                continue;
            }

            landedCount++;
            bool burned = session.StatusesOf("party").Any(s => s.Kind == StatusEffectKind.Burn);
            if (burned)
            {
                burnedCount++;
            }
        }

        double chance = StatusEffects.ApplicationChance(1.0, fireResistant.Fire);
        Checks.True(landedCount > 0, "the Infernal resist scan observed landed hits");
        Checks.True(burnedCount > 0 && burnedCount < landedCount,
            $"Fire-90 resist gates Burn (chance {chance:F2}): {burnedCount}/{landedCount} landed hits burned");
        Checks.True(burnedCount <= landedCount * 0.5,
            $"Fire-90 Burn applications {burnedCount}/{landedCount} stay well below 1.0 (chance {chance:F2})");

        // Un-affixed control: no status can ever appear.
        bool sawPlainHit = false;
        for (long seed = 1; seed <= 100 && !sawPlainHit; seed++)
        {
            var session = new BattleSession(new BattleRequest(seed, [partyPlain], [enemyPlain]));
            IReadOnlyList<BattleLogEntry> turn = session.DrainNewEntries();
            bool landed = turn.Any(e => e.ActorName == "enemy" && e.Detail.Contains("damage", StringComparison.Ordinal));
            if (!landed)
            {
                continue;
            }

            sawPlainHit = true;
            Checks.Equal(0, session.StatusesOf("party").Count,
                $"seed {seed}: an un-affixed attacker applies no status");
        }

        Checks.True(sawPlainHit, "the un-affixed status control observed a landed hit");
    }

    /// <summary>
    /// M7 T2.4 engine-wiring invariants for the non-status descriptors:
    /// Enraged raises attack damage below 50% Hp (and not above), Swift's
    /// FirstStrike nudges initiative ahead of a slightly faster combatant,
    /// Armored's DamageReductionPercent lowers incoming damage, and an
    /// elemental affix adds an elemental damage component mitigated by the
    /// target's matching resistance axis. A descriptor-less carrier
    /// ("vicious", whose stats only <see cref="Affixes.Apply"/> folds in)
    /// produces a byte-identical battle result to an un-affixed combatant —
    /// zero extra engine draws.
    /// </summary>
    private static void AffixWiringEnrageFirstStrikeAndMitigationHold()
    {
        Combatant tankParty = AffixTestCombatant("party", isPlayer: true, hp: 1000, maxHp: 1000,
            agi: 0, atk: 1, def: 0, hit: 0, eva: 0, resistances: CharacterResistances.None);
        Combatant enemyBase = AffixTestCombatant("enemy", isPlayer: false, hp: 100, maxHp: 100,
            agi: 100, atk: 20, def: 0, hit: 100, eva: 0, resistances: CharacterResistances.None);

        // Enraged: below 50% Hp the outgoing damage is strictly higher.
        bool sawEnrageHit = false;
        for (long seed = 1; seed <= 100 && !sawEnrageHit; seed++)
        {
            Combatant full = enemyBase with { AffixId1 = "enraged" };
            Combatant low = enemyBase with { AffixId1 = "enraged", Hp = 40 };
            var fullSession = new BattleSession(new BattleRequest(seed, [tankParty], [full]));
            var lowSession = new BattleSession(new BattleRequest(seed, [tankParty], [low]));
            int fullDamage = fullSession.CurrentActor is null ? 0 : 1000 - fullSession.CurrentActor.Hp;
            int lowDamage = lowSession.CurrentActor is null ? 0 : 1000 - lowSession.CurrentActor.Hp;
            if (fullDamage <= 0)
            {
                continue;
            }

            sawEnrageHit = true;
            Checks.True(lowDamage > fullDamage,
                $"seed {seed}: Enraged below 50% Hp deals more damage ({lowDamage} > {fullDamage})");
        }

        Checks.True(sawEnrageHit, "the Enraged scan observed a landed hit");

        // FirstStrike: enemy Agi 10 beats a party Agi 12 only with Swift's
        // deterministic nudge; a non-Swift affix keeps the raw Agi order.
        Combatant partyAgi12 = tankParty with { Agi = 12 };
        Combatant swiftEnemy = enemyBase with { Agi = 10, AffixId1 = "swift" };
        var swiftSession = new BattleSession(new BattleRequest(1, [partyAgi12], [swiftEnemy]));
        Checks.True(swiftSession.DrainNewEntries().Any(e => e.ActorName == "enemy"),
            "FirstStrike nudges the Swift enemy's initiative ahead of an Agi-12 party member");
        Combatant nonSwiftEnemy = enemyBase with { Agi = 10, AffixId1 = "vicious" };
        var plainSession = new BattleSession(new BattleRequest(1, [partyAgi12], [nonSwiftEnemy]));
        Checks.Equal(0, plainSession.DrainNewEntries().Count,
            "a non-FirstStrike carrier keeps raw Agi order (party Agi 12 acts first)");

        // DamageReductionPercent: Armored lowers incoming attack damage.
        Combatant attackerParty = AffixTestCombatant("party", isPlayer: true, hp: 1000, maxHp: 1000,
            agi: 100, atk: 100, def: 0, hit: 100, eva: 0, resistances: CharacterResistances.None);
        Combatant passiveEnemy = enemyBase with { Agi = 10, Hp = 1000, MaxHp = 1000, Atk = 1 };
        bool sawReductionHit = false;
        for (long seed = 1; seed <= 100 && !sawReductionHit; seed++)
        {
            int plainDamage = MeasurePartyAttackDamage(seed, attackerParty, passiveEnemy);
            if (plainDamage <= 0)
            {
                continue;
            }

            int armoredDamage = MeasurePartyAttackDamage(seed, attackerParty, passiveEnemy with { AffixId1 = "armored" });
            sawReductionHit = true;
            Checks.True(armoredDamage > 0 && armoredDamage < plainDamage,
                $"seed {seed}: Armored reduces incoming damage ({armoredDamage} < {plainDamage})");
        }

        Checks.True(sawReductionHit, "the Armored scan observed a landed hit");

        // Elemental bonus: Infernal adds a fire component mitigated by the
        // target's fire resistance axis (Fire 0 > Fire 90, both > plain).
        CharacterResistances fire90 = new(0, 0, 0, 90, 0, 0, 0, 0);
        Combatant partyFire90 = tankParty with { Resistances = fire90 };
        bool sawElementHit = false;
        for (long seed = 1; seed <= 100 && !sawElementHit; seed++)
        {
            int plainDamage = MeasureEnemyAttackDamage(seed, tankParty, enemyBase);
            if (plainDamage <= 0)
            {
                continue;
            }

            int infernalDamage = MeasureEnemyAttackDamage(seed, tankParty, enemyBase with { AffixId1 = "infernal" });
            int resistedDamage = MeasureEnemyAttackDamage(seed, partyFire90, enemyBase with { AffixId1 = "infernal" });
            sawElementHit = true;
            Checks.True(infernalDamage > plainDamage,
                $"seed {seed}: Infernal adds fire damage ({infernalDamage} > {plainDamage})");
            Checks.True(resistedDamage < infernalDamage && resistedDamage >= plainDamage,
                $"seed {seed}: fire resistance mitigates the Infernal component ({resistedDamage} < {infernalDamage})");
        }

        Checks.True(sawElementHit, "the elemental bonus scan observed a landed hit");

        // Descriptor-less carrier consumes zero extra draws: identical
        // outcome, rounds, log and final combatant state (ignoring the
        // carrier fields themselves) to the un-affixed combatant.
        BattleRequest requestPlain = new(4242, [attackerParty], [passiveEnemy]);
        BattleRequest requestCarrier = new(4242, [attackerParty], [passiveEnemy with { AffixId1 = "vicious" }]);
        BattleResult plainResult = CombatEngine.Simulate(
            requestPlain, _ => new BattleAction(BattleActionKind.Attack, "enemy"));
        BattleResult carrierResult = CombatEngine.Simulate(
            requestCarrier, _ => new BattleAction(BattleActionKind.Attack, "enemy"));
        Checks.Equal(plainResult.Outcome, carrierResult.Outcome,
            "descriptor-less carrier: same outcome as an un-affixed battle");
        Checks.Equal(plainResult.Rounds, carrierResult.Rounds,
            "descriptor-less carrier: same round count as an un-affixed battle");
        Checks.True(plainResult.Log.SequenceEqual(carrierResult.Log),
            "descriptor-less carrier: same log as an un-affixed battle (zero extra draws)");
        for (int i = 0; i < plainResult.FinalState.Count; i++)
        {
            Checks.Equal(
                plainResult.FinalState[i] with { AffixId1 = null, AffixId2 = null },
                carrierResult.FinalState[i] with { AffixId1 = null, AffixId2 = null },
                $"descriptor-less carrier: final state[{i}] identical to an un-affixed battle");
        }
    }

    /// <summary>
    /// M7 T2.4 bonus-loot helper invariants: affixCount 0 returns the payout
    /// unchanged and draws nothing; affixCount &gt; 0 extends the payout on
    /// the same stream in the documented order (bonus item count → shard
    /// gate → theme-pool picks), keeps xp/gold/base items intact, picks
    /// every extra item from the theme pool, keeps Shards ≥ 0, and is
    /// deterministic per seed.
    /// </summary>
    private static void AffixBonusLootPayoutInvariantsHold()
    {
        const int level = 12;
        bool sawExtraItem = false;
        bool sawBonusShard = false;
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            for (long seed = 1; seed <= 10; seed++)
            {
                // affixCount 0: unchanged payout, stream untouched.
                SeededRng untouched = new(seed);
                BattleRewards baseZero = CombatRewards.ForVictory(theme.Id, level, untouched);
                BattleRewards same = CombatRewards.ApplyAffixBonusLoot(theme.Id, baseZero, untouched, 0);
                Checks.Equal(baseZero.Xp, same.Xp, $"{theme.Id}/{seed}: affix 0 keeps xp");
                Checks.Equal(baseZero.Gold, same.Gold, $"{theme.Id}/{seed}: affix 0 keeps gold");
                Checks.Equal(baseZero.Shards, same.Shards, $"{theme.Id}/{seed}: affix 0 keeps shards");
                Checks.True(baseZero.Items.SequenceEqual(same.Items), $"{theme.Id}/{seed}: affix 0 keeps items");

                SeededRng replayZero = new(seed);
                CombatRewards.ForVictory(theme.Id, level, replayZero);
                Checks.Equal(replayZero.NextDouble(), untouched.NextDouble(),
                    $"{theme.Id}/{seed}: affix 0 draws no extra rng");

                for (int affixCount = 1; affixCount <= 3; affixCount++)
                {
                    string where = $"{theme.Id}/{seed}/affix{affixCount}";
                    SeededRng stream = new(seed);
                    BattleRewards baseRewards = CombatRewards.ForVictory(theme.Id, level, stream);
                    BattleRewards extended = CombatRewards.ApplyAffixBonusLoot(theme.Id, baseRewards, stream, affixCount);

                    SeededRng replay = new(seed);
                    BattleRewards expectedBase = CombatRewards.ForVictory(theme.Id, level, replay);
                    BonusLootRoll roll = Affixes.RollBonusLoot(replay, affixCount);
                    var expectedItems = new List<InventoryItem>(expectedBase.Items);
                    for (int i = 0; i < roll.ExtraItemCount; i++)
                    {
                        expectedItems.Add(new InventoryItem(replay.Pick(theme.ItemPool), 1));
                    }

                    Checks.Equal(expectedBase.Xp, extended.Xp, $"{where}: bonus loot keeps xp");
                    Checks.Equal(expectedBase.Gold, extended.Gold, $"{where}: bonus loot keeps gold");
                    Checks.Equal(expectedBase.Items.Count + roll.ExtraItemCount, extended.Items.Count,
                        $"{where}: bonus loot appends exactly ExtraItemCount stacks");
                    Checks.True(expectedItems.SequenceEqual(extended.Items),
                        $"{where}: extended fixed draw order reproduces the payout");
                    Checks.True(extended.Items.Take(baseRewards.Items.Count).SequenceEqual(baseRewards.Items),
                        $"{where}: base loot is preserved as a prefix");
                    Checks.True(extended.Items.Skip(baseRewards.Items.Count).All(i =>
                            i.Qty == 1 && theme.ItemPool.Contains(i.ItemId, StringComparer.Ordinal)),
                        $"{where}: every bonus item comes from the theme pool");
                    Checks.Equal(baseRewards.Shards + roll.BonusShards, extended.Shards,
                        $"{where}: Shards = base shards + BonusShards");
                    Checks.True(extended.Shards >= baseRewards.Shards && extended.Shards >= 0,
                        $"{where}: shards non-negative and never reduced");
                    Checks.Equal(replay.NextDouble(), stream.NextDouble(),
                        $"{where}: stream consumed in bonus count → shard gate → picks order");

                    SeededRng repeatedStream = new(seed);
                    BattleRewards repeatedBase = CombatRewards.ForVictory(theme.Id, level, repeatedStream);
                    BattleRewards repeated = CombatRewards.ApplyAffixBonusLoot(
                        theme.Id, repeatedBase, repeatedStream, affixCount);
                    Checks.Equal(extended.Xp, repeated.Xp, $"{where}: same seed → equal xp");
                    Checks.Equal(extended.Gold, repeated.Gold, $"{where}: same seed → equal gold");
                    Checks.Equal(extended.Shards, repeated.Shards, $"{where}: same seed → equal shards");
                    Checks.True(extended.Items.SequenceEqual(repeated.Items), $"{where}: same seed → equal items");

                    sawExtraItem |= roll.ExtraItemCount > 0;
                    sawBonusShard |= roll.BonusShards > 0;
                }
            }
        }

        Checks.True(sawExtraItem, "the bonus-loot sweep observed extra items");
        Checks.True(sawBonusShard, "the bonus-loot sweep observed bonus shards");
        Checks.True(Throws<ArgumentOutOfRangeException>(() =>
                CombatRewards.ApplyAffixBonusLoot("crypt", new BattleRewards(1, 1, [], 0), new SeededRng(1), -1)),
            "ApplyAffixBonusLoot rejects a negative affix count");
        Checks.True(Throws<ArgumentNullException>(() =>
                CombatRewards.ApplyAffixBonusLoot("crypt", null!, new SeededRng(1), 1)),
            "ApplyAffixBonusLoot rejects a null reward");
        Checks.True(Throws<ArgumentNullException>(() =>
                CombatRewards.ApplyAffixBonusLoot("crypt", new BattleRewards(1, 1, [], 0), null!, 1)),
            "ApplyAffixBonusLoot rejects a null rng");
    }

    /// <summary>
    /// Phase 4 battle-prep seam: roster battles resolve the
    /// pre-rolled stored AffixIds (no battle-time roll, no campaign
    /// seed — identical across battleSeed and StepsTaken, carriers
    /// exactly the stored ids), while roster-less legacy battles
    /// roll affixes deterministically keyed on dungeon.Seed + the
    /// cell hash (also identical across battleSeed/StepsTaken, with
    /// resolvable carriers and non-negative bonuses over the base
    /// ForParty/ForBoss combatants). The legacy roll still observes
    /// carried spawns across dungeon seeds, for both a band party
    /// and the elite boss.
    /// </summary>
    private static void AffixBattlePrepSeamIsDeterministicAndUnique()
    {
        string root = Path.Combine(Path.GetTempPath(), "opencode",
            "llm-rpg-balance-affix-" + Guid.NewGuid().ToString("N"));
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Balance Affix Campaign", "The roads are quiet.", 12345, repo, null));

            const long battleSeed = 4242;

            // Stored-affix path: a generated dungeon's roster battles
            // apply exactly the stored ids.
            DungeonFile generated = DungeonGenerator.Generate(
                new DungeonRequest("dg_balance_stored", "crypt", 1, 12, 4242));
            FeatureEntry feature = generated.Floors[0].Features.First(f => f.Kind == "monster_party");
            PartyRoster roster = feature.Roster!;
            IReadOnlyList<Combatant> baseEnemies = MonsterStats.ForRoster("crypt", roster, generated.Level);
            DungeonBattlePlan storedA = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id,
                new DungeonRunner(generated, DungeonState.Spawn(generated) with { X = feature.X, Y = feature.Y, StepsTaken = 3 }),
                battleSeed);
            DungeonBattlePlan storedB = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id,
                new DungeonRunner(generated, DungeonState.Spawn(generated) with { X = feature.X, Y = feature.Y, StepsTaken = 99 }),
                123456);
            Checks.Equal(baseEnemies.Count, storedA.Enemies.Count, "stored prep: one enemy per roster member");
            for (int i = 0; i < storedA.Enemies.Count; i++)
            {
                Checks.Equal(Affixes.ApplyByIds(baseEnemies[i], roster.Members[i].AffixIds),
                    storedA.Enemies[i],
                    $"stored prep enemy[{i}]: ApplyByIds(base, stored AffixIds)");
                Checks.Equal(storedA.Enemies[i], storedB.Enemies[i],
                    $"stored prep enemy[{i}]: identical across battleSeed and StepsTaken");
            }

            // Legacy path: roster-less tile battles are deterministic
            // across battleSeed/StepsTaken, base-shaped over ForParty,
            // with resolvable carriers.
            DungeonFile legacy = MakeAffixTileDungeon("crypt", 3, "crypt_band0_vermin");
            DungeonBattlePlan first = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, AffixRunnerAt(legacy, 2, 1, 3), battleSeed);
            DungeonBattlePlan second = DungeonBattleFlow.PrepareTileBattle(
                repo, summary.Id, AffixRunnerAt(legacy, 2, 1, 99), 123456);
            for (int i = 0; i < first.Enemies.Count; i++)
            {
                Combatant baseEnemy = MonsterStats.ForParty("crypt", "crypt_band0_vermin", 3, first.Enemies.Count)[i];
                Checks.Equal(baseEnemy.Id, first.Enemies[i].Id, $"legacy enemy[{i}]: id is the base party id");
                Checks.Equal(baseEnemy.Name, first.Enemies[i].Name, $"legacy enemy[{i}]: name is the base party name");
                Checks.True(first.Enemies[i].Hp >= baseEnemy.Hp && first.Enemies[i].Atk >= baseEnemy.Atk
                        && first.Enemies[i].Def >= baseEnemy.Def && first.Enemies[i].Crt >= baseEnemy.Crt
                        && first.Enemies[i].Eva >= baseEnemy.Eva && first.Enemies[i].Agi >= baseEnemy.Agi,
                    $"legacy enemy[{i}]: affix bonuses are non-negative over base");
                if (first.Enemies[i].AffixId1 is not null)
                {
                    Checks.NotNull(Affixes.Find(first.Enemies[i].AffixId1),
                        $"legacy enemy[{i}]: AffixId1 resolves");
                }
                if (first.Enemies[i].AffixId2 is not null)
                {
                    Checks.NotNull(Affixes.Find(first.Enemies[i].AffixId2),
                        $"legacy enemy[{i}]: AffixId2 resolves");
                }
                Checks.Equal(first.Enemies[i], second.Enemies[i],
                    $"legacy enemy[{i}]: identical across battleSeed and StepsTaken (dungeon.Seed + cell hash)");
            }

            bool sawAffixedAcrossInstances = first.Enemies.Any(e => e.AffixId1 is not null);
            for (long dungeonSeed = 1; dungeonSeed <= 20 && !sawAffixedAcrossInstances; dungeonSeed++)
            {
                DungeonFile swept = MakeAffixTileDungeon("crypt", 3, "crypt_band0_vermin")
                    with { Seed = dungeonSeed };
                DungeonBattlePlan sweptPlan = DungeonBattleFlow.PrepareTileBattle(
                    repo, summary.Id, AffixRunnerAt(swept, 2, 1, 0), battleSeed);
                sawAffixedAcrossInstances |= sweptPlan.Enemies.Any(e => e.AffixId1 is not null);
            }
            Checks.True(sawAffixedAcrossInstances,
                "the legacy affix prep observes carried spawns across dungeon seeds");

            // Legacy boss: one elite, base-shaped over ForBoss, affixes
            // observed across dungeon seeds.
            DungeonFile bossDungeon = MakeAffixBossDungeon("crypt", 15);
            bool sawBossAffixed = false;
            for (long dungeonSeed = 1; dungeonSeed <= 20 && !sawBossAffixed; dungeonSeed++)
            {
                DungeonFile seededBoss = bossDungeon with { Seed = dungeonSeed };
                DungeonBattlePlan bossPlan = DungeonBattleFlow.PrepareTileBattle(
                    repo, summary.Id, AffixRunnerAt(seededBoss, 3, 1, 0), battleSeed);
                Checks.Equal(1, bossPlan.Enemies.Count,
                    $"legacy boss dungeon seed {dungeonSeed}: ONE elite combatant");
                Combatant rawBoss = MonsterStats.ForBoss("crypt", "skeleton_warlord", 15)[0];
                Checks.True(bossPlan.Enemies[0].IsBoss, "legacy boss: IsBoss");
                Checks.True(bossPlan.Enemies[0].Hp >= rawBoss.Hp && bossPlan.Enemies[0].Atk >= rawBoss.Atk
                        && bossPlan.Enemies[0].Def >= rawBoss.Def,
                    "legacy boss: affix bonuses are non-negative over ForBoss");
                sawBossAffixed |= bossPlan.Enemies[0].AffixId1 is not null;
            }
            Checks.True(sawBossAffixed, "the legacy boss prep observes a carried boss affix");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>
    /// M7 T2.4 bonus-loot payout wiring through
    /// <see cref="CombatFlow.ResolveOutcome"/>: a victory whose defeated
    /// enemy carries an affix pays the base payout followed by the affix
    /// bonus loot on the SAME reward stream (extra theme-pool items +
    /// bonus shards), zero-affix victories are unchanged, and an enemy that
    /// is not defeated (Hp &gt; 0) contributes no bonus loot.
    /// </summary>
    private static void AffixBonusLootPayoutWiringHolds()
    {
        string root = Path.Combine(Path.GetTempPath(), "opencode",
            "llm-rpg-balance-affixloot-" + Guid.NewGuid().ToString("N"));
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Balance Affix Loot Campaign", "The roads are quiet.", 12345, repo, null));
            const string theme = "ember";
            const int level = 12;
            const long battleSeed = 777;
            PartyFile partyBefore = repo.ReadParty(summary.Id);
            InventoryFile inventoryBefore = repo.ReadInventory(summary.Id);
            List<Combatant> partyCombatants = partyBefore.Active.Select(Combatant.FromCharacter).ToList();

            BattleResult MakeResult(bool deadEnemy, string? affixId) => new(
                BattleOutcome.Victory,
                1,
                [],
                [
                    .. partyCombatants,
                    new Combatant(
                        Id: "enemy",
                        Name: "Goblin",
                        IsPlayer: false,
                        IsBoss: false,
                        Hp: deadEnemy ? 0 : 5,
                        Tp: 0,
                        MaxHp: 10,
                        MaxTp: 0,
                        Agi: 1,
                        Atk: 1,
                        Def: 0,
                        MDef: 0,
                        Hit: 1,
                        Eva: 0,
                        Crt: 0,
                        Resistances: CharacterResistances.None,
                        AffixId1: affixId),
                ]);

            CombatFlowResult zero = CombatFlow.ResolveOutcome(
                repo, summary.Id, theme, level, MakeResult(deadEnemy: true, affixId: null), battleSeed);
            repo.WriteParty(summary.Id, partyBefore);
            repo.WriteInventory(summary.Id, inventoryBefore);

            CombatFlowResult livingAffixed = CombatFlow.ResolveOutcome(
                repo, summary.Id, theme, level, MakeResult(deadEnemy: false, affixId: "infernal"), battleSeed);
            Checks.True(zero.Rewards is not null && livingAffixed.Rewards is not null,
                "victory resolution returns rewards");
            BattleRewards zeroRewards = zero.Rewards!;
            BattleRewards livingRewards = livingAffixed.Rewards!;
            Checks.Equal(zeroRewards.Xp, livingRewards.Xp, "a living affixed enemy pays no bonus xp");
            Checks.Equal(zeroRewards.Gold, livingRewards.Gold, "a living affixed enemy pays no bonus gold");
            Checks.Equal(zeroRewards.Shards, livingRewards.Shards, "a living affixed enemy pays no bonus shards");
            Checks.True(zeroRewards.Items.SequenceEqual(livingRewards.Items),
                "a living affixed enemy pays no bonus items");

            repo.WriteParty(summary.Id, partyBefore);
            repo.WriteInventory(summary.Id, inventoryBefore);
            CombatFlowResult affixed = CombatFlow.ResolveOutcome(
                repo, summary.Id, theme, level, MakeResult(deadEnemy: true, affixId: "infernal"), battleSeed);
            BattleRewards affixedRewards = affixed.Rewards!;

            SeededRng replay = new(battleSeed);
            BattleRewards expectedBase = CombatRewards.ForVictory(theme, level, replay);
            BattleRewards expected = CombatRewards.ApplyAffixBonusLoot(theme, expectedBase, replay, 1);
            Checks.Equal(expected.Xp, affixedRewards.Xp, "dead affixed enemy: xp matches the base curve");
            Checks.Equal(expected.Gold, affixedRewards.Gold, "dead affixed enemy: gold matches the base curve");
            Checks.Equal(expected.Shards, affixedRewards.Shards, "dead affixed enemy: shards include BonusShards");
            Checks.True(expected.Items.SequenceEqual(affixedRewards.Items),
                "dead affixed enemy: items append the theme-pool bonus picks after the base draws");
            Checks.True(affixedRewards.Items.Count >= zeroRewards.Items.Count,
                "dead affixed enemy: loot ⊇ zero-affix loot count");
            Checks.True(affixedRewards.Shards >= zeroRewards.Shards,
                "dead affixed enemy: shards ≥ zero-affix shards");
            Checks.True(affixedRewards.Items.Skip(expectedBase.Items.Count).All(i =>
                    ThemeCatalog.ById(theme).ItemPool.Contains(i.ItemId, StringComparer.Ordinal)),
                "dead affixed enemy: bonus items come from the theme pool");
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    // ---- M7 T2.4 test helpers ----

    /// <summary>Builds a minimal combatant for the affix-wiring tests.</summary>
    private static Combatant AffixTestCombatant(
        string id, bool isPlayer, int hp, int maxHp, int agi, int atk, int def,
        int hit, int eva, CharacterResistances resistances) =>
        new(
            Id: id,
            Name: id,
            IsPlayer: isPlayer,
            IsBoss: false,
            Hp: hp,
            Tp: 0,
            MaxHp: maxHp,
            MaxTp: 0,
            Agi: agi,
            Atk: atk,
            Def: def,
            MDef: 0,
            Hit: hit,
            Eva: eva,
            Crt: 0,
            Resistances: resistances);

    /// <summary>Runs one enemy-first round and returns the damage the enemy dealt to the party (0 on a miss).</summary>
    private static int MeasureEnemyAttackDamage(long seed, Combatant party, Combatant enemy)
    {
        var session = new BattleSession(new BattleRequest(seed, [party], [enemy]));
        Combatant? actor = session.CurrentActor;
        return actor is null ? 0 : party.Hp - actor.Hp;
    }

    /// <summary>Submits one party Attack and returns the damage dealt to the enemy (0 on a miss).</summary>
    private static int MeasurePartyAttackDamage(long seed, Combatant party, Combatant enemy)
    {
        var session = new BattleSession(new BattleRequest(seed, [party], [enemy]));
        if (!session.AwaitingPlayerInput)
        {
            return 0;
        }

        session.Submit(new BattleAction(BattleActionKind.Attack, enemy.Id));
        Combatant? finalEnemy = session.FinalState.LastOrDefault(c => c.Id == enemy.Id);
        return finalEnemy is null ? 0 : enemy.Hp - finalEnemy.Hp;
    }

    /// <summary>Minimal 6×3 crypt tile floor with a monster_party feature at (2,1).</summary>
    private static DungeonFile MakeAffixTileDungeon(string themeId, int level, string partyId) =>
        new(
            Id: "dg_balance_affix_tile",
            Name: "Balance Affix Tile",
            ThemeId: themeId,
            Level: level,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 6, 3, "######\n#EM..#\n######", [
                    new FeatureEntry("monster_party", 2, 1, level, partyId, null),
                ]),
            ],
            Flags: []);

    /// <summary>Minimal crypt boss floor with a "boss_skeleton_warlord" feature at (3,1).</summary>
    private static DungeonFile MakeAffixBossDungeon(string themeId, int level) =>
        new(
            Id: "dg_balance_affix_boss",
            Name: "Balance Affix Boss",
            ThemeId: themeId,
            Level: level,
            Seed: 4242,
            EncounterRate: 12,
            CreatedDay: 1,
            Status: "accessible",
            Floors:
            [
                new FloorFile(0, 8, 3, "########\n#E.M.Q.#\n########", [
                    new FeatureEntry("monster_party", 3, 1, level, "boss_skeleton_warlord", null),
                ]),
            ],
            Flags: []);

    /// <summary>A runner at (<paramref name="x"/>, <paramref name="y"/>) with the given trigger step.</summary>
    private static DungeonRunner AffixRunnerAt(DungeonFile dungeon, int x, int y, int stepsTaken) =>
        new(dungeon, DungeonState.Spawn(dungeon) with { X = x, Y = y, StepsTaken = stepsTaken });
}
