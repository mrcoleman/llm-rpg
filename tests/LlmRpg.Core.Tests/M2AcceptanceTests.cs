using System.Text.Json;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

// Suite encoding the M2 acceptance gate (T6.2 — the FINAL card of M2; spec
// §20 milestone row "Town hub: 8 locations, deterministic shops, guild
// recruit/party, status screen, title + campaign lifecycle (placeholder
// arc), saves — playable town loop with no LLM" + §18 Core testing): the
// HEADLESS SIGN-OFF EVIDENCE. Every check drives Core DIRECTLY — no CLI, no
// window — on Guid-named temp roots under Path.GetTempPath()/opencode
// (created/cleaned per section) — the real data dir is NEVER touched.
//
// The eight checks (the card's Do list, one private method per section):
//   1. Lifecycle — CampaignFactory.Create (stub arc) into a temp root → the
//      pointer set → ListCampaigns shows it (name/day/status) → a second
//      campaign + SetCurrentCampaign switch (the load-old flow — M2 adds no
//      loader) → the re-read files match the card's starter fixture facts
//      (6/2 roster, all level 1; 100 gold / 0 amber shards / no items).
//   2. ShopLoop — buy/sell across BOTH shops: gold/shards/items move per D4
//      (every delta derived from ShopCatalog's pricing rules), the stock
//      rules hold (out-of-stock / over-sell / qty ≤ 0 / unknown-id throws),
//      and the rare shard pricing is exercised end-to-end (the exactly-
//      enough shard boundary).
//   3. BlacksmithLoop — a craft recipe consumes materials + gold → gear; an
//      upgrade recipe consumes the base gear (the craft → upgrade chain is
//      DERIVED from the one recipe table — the first craft recipe and an
//      upgrade whose inputs include its output), every cost read from the
//      Recipes table; the inputs survive every op.
//   4. InnCathedralLoop — rest advances the day + full-heals active AND
//      reserves + lands on morning (D13); the cathedral revive restores a
//      hand-set fallen member for TownServices.ReviveShardCost (the
//      exactly-enough boundary); the rested/revived state persists.
//   5. GuildLoop — recruit/dismiss/hire/rename + ClassChange end-to-end
//      over the repository's PartyFile; the §8.1 cap of ≤ 6 active enforced
//      end-to-end via PartyOps (the 7th recruit throws).
//   6. Clock — TownTime round-trips + AfterRest; a campaign.json written by
//      the factory carries time: "morning"; a meta edit survives the repo
//      round-trip.
//   7. SaveRoundTrip — the FULL town-loop sequence (create → buy → sell →
//      craft → rest → eat → revive(hand-fallen) → guild ops (a dismiss
//      opens the recruit slot — the 6/2 party starts at the cap — then
//      recruit/dismiss/hire/rename/class-change) → write all four files):
//      every file re-read equals what was written; no .tmp lingers under
//      the root.
//   8. Determinism — the same fixed seed in two roots writes byte-identical
//      campaign files; every town op is pure (its inputs survive untouched).
//
// Per D7 the assertions are invariants, bounds and derived deltas — every
// price/cost comes from the LIVE constants (ShopCatalog's pricing rules,
// TownServices' public constants, BlacksmithOps.Recipes) or the API's own
// thresholds; the fixture amounts (the section-7 gold/shard top-up, the
// purity-sweep fixture stacks) are documented fixture parameters, never
// magic outputs. Fixed seeds only — no wall clock, no System.Random
// (CI-safe). The section-7 sequence tops up the deliberately thin M2
// starter economy (100 gold / 0 shards — D6) with a fixture grant so the
// round-trip proof survives a recipe-table retune (the BlacksmithTests
// fixture-grant precedent) — the sequence proves the FILE round-trip, not
// economy solvency. THIS GREEN RUN IS THE M2 HEADLESS SIGN-OFF EVIDENCE
// (suite count 35 → 36); the output tail is recorded in the phase-6 commit.

/// <summary>
/// Suite encoding the §20 M2 acceptance gate (T6.2 — the final card of M2,
/// the headless sign-off evidence): the campaign lifecycle, the shop /
/// blacksmith / inn / cathedral / guild loops, the town clock, the save
/// round-trip through the full town loop, and the determinism + purity
/// contracts — all driven headlessly through Core directly (no CLI, no
/// window).
/// </summary>
public static class M2AcceptanceTests
{
    // ═══ Fixture constants (the ONE block — the M1 acceptance suite's idiom) ═══

    /// <summary>The fixture campaign name (mirrors CampaignFactoryTests).</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise (mirrors CampaignFactoryTests).</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixture seed — 12345 = 0x3039, so the id is campaign_00003039.</summary>
    private const long FixtureSeed = 12345;

    /// <summary>The §8.1 active-party cap ("up to 6" — a structural rule, pinned independently of PartyOps).</summary>
    private const int MaxActiveParty = 6;

    /// <summary>
    /// The section-7 fixture gold top-up: the M2 starter economy is
    /// deliberately thin (100 gold — D6) and every recipe cost is a tunable
    /// placeholder (M7 retune), so the round-trip sequence tops up with a
    /// documented fixture amount instead of pinning the sequence to the
    /// current table (the BlacksmithTests fixture-grant precedent).
    /// </summary>
    private const int Section7GoldGrant = 300;

    public static void Run()
    {
        Lifecycle();           // 1 — create → list → pointer switch → re-read
        ShopLoop();            // 2 — buy/sell across both shops + stock rules + rare pricing
        BlacksmithLoop();      // 3 — craft + upgrade chain over the recipe table
        InnCathedralLoop();    // 4 — rest (day + full heal + morning) + revive (shards)
        GuildLoop();           // 5 — recruit/dismiss/hire/rename/class-change + ≤6 cap
        Clock();               // 6 — TownTime round-trip + AfterRest + factory time + meta edit
        SaveRoundTrip();       // 7 — the full town loop → every file re-reads equal; no .tmp
        Determinism();         // 8 — same seed → identical files; every op pure
    }
    // ═══ 1 — campaign lifecycle (§20: "title + campaign lifecycle"; §5.1
    // "load old campaign"; A.5 atomic writes) ═══

    /// <summary>
    /// The campaign lifecycle: <see cref="CampaignFactory.Create"/> (stub
    /// arc) into a temp root sets the current-campaign pointer; <see
    /// cref="SaveRepository.ListCampaigns"/> shows the campaign (the
    /// name/day/status the written meta carries); a SECOND campaign in the
    /// same root + <see cref="SaveRepository.SetCurrentCampaign"/> switches
    /// the pointer back (the load-old flow — M2 adds no loader); the re-read
    /// files match the card's starter fixture facts (6/2 roster, all level
    /// 1; 100 gold / 0 amber shards / no items).
    /// </summary>
    private static void Lifecycle()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);

            // The create: the pointer is set LAST (the factory's contract).
            CampaignSummary first = CreateCampaign(root, FixtureSeed);
            Checks.Equal($"campaign_{FixtureSeed:x8}", first.Id,
                "lifecycle: the campaign id is campaign_<seed:x8>");
            Checks.Equal(first.Id, repo.ReadCurrentCampaign(),
                "lifecycle: Create points the current-campaign pointer at the new campaign");

            // The listing: the row shows the name/day/status the meta carries.
            IReadOnlyList<CampaignInfo> listed = repo.ListCampaigns();
            Checks.Equal(1, listed.Count, "lifecycle: the fresh root lists exactly one campaign");
            if (listed.Count == 1)
            {
                CampaignInfo row = listed[0];
                Checks.Equal(first.Id, row.Id, "lifecycle: the row id");
                Checks.Equal(CampaignName, row.Name, "lifecycle: the row shows the campaign name");
                Checks.Equal(first.Meta.Day, row.Day, "lifecycle: the row shows the day");
                Checks.Equal(first.Meta.Status, row.Status, "lifecycle: the row shows the status");
                Checks.Equal(first.Meta.CastleVariant, row.CastleVariant,
                    "lifecycle: the row shows the castle variant");
            }

            // A second campaign (different seed, same root) — the pointer
            // follows the newest create.
            CampaignSummary second = CreateCampaign(root, FixtureSeed + 1);
            Checks.True(second.Id != first.Id,
                "lifecycle: a different seed produces a different campaign id");
            Checks.Equal(second.Id, repo.ReadCurrentCampaign(),
                "lifecycle: the pointer follows the newest campaign");
            Checks.Equal(2, repo.ListCampaigns().Count,
                "lifecycle: both campaigns list");

            // The switch — loading an old campaign is SetCurrentCampaign.
            repo.SetCurrentCampaign(first.Id);
            Checks.Equal(first.Id, repo.ReadCurrentCampaign(),
                "lifecycle: SetCurrentCampaign switches the pointer back");

            // The re-read: the meta round-trips whole (CampaignMeta is a
            // scalar record) and the starter fixture facts hold.
            Checks.Equal(first.Meta, repo.ReadCampaignMeta(first.Id),
                "lifecycle: campaign.json re-reads equal what the factory wrote");
            PartyFile party = repo.ReadParty(first.Id);
            Checks.Equal(6, party.Active.Count, "lifecycle: the starter roster holds 6 active members");
            Checks.Equal(2, party.Reserves.Count, "lifecycle: the starter roster holds 2 reserves");
            Checks.True(party.Active.Concat(party.Reserves).All(c => c.Level == 1),
                "lifecycle: every starter recruit is level 1");
            InventoryFile inv = repo.ReadInventory(first.Id);
            Checks.Equal(100, inv.Gold, "lifecycle: the starter inventory holds 100 gold");
            Checks.Equal(0, inv.AmberShards, "lifecycle: the starter inventory holds 0 amber shards");
            Checks.Equal(0, inv.Items.Count, "lifecycle: the starter inventory holds no items");

            // The list is unaffected by the pointer switch.
            Checks.Equal(2, repo.ListCampaigns().Count,
                "lifecycle: the listing is unaffected by the pointer switch");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 2 — shop loop (§20: "deterministic shops"; A.4 §7 shop table, D4) ═══

    /// <summary>
    /// The shop loop across BOTH §7 shops: a gold-priced apothecary buy
    /// (stack merge, D4 pricing), a blacksmith equipment buy, sells at both
    /// shops (the sell side has NO stock rule — the cross-shop sell), the
    /// rare shard pricing end-to-end (the exactly-enough shard boundary —
    /// the rare buy spends NO gold), the D4 price bounds (sell ≤ buy; rare
    /// ≥ 1 shard, non-rare 0; the blacksmith stocks no rare) and the stock
    /// rules (out-of-stock / over-sell / qty ≤ 0 / unknown shop / unknown
    /// item throws). Every delta is derived from ShopCatalog's pricing
    /// rules — no magic outputs; the per-op purity proof lives in section 8.
    /// </summary>
    private static void ShopLoop()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = CreateCampaign(root, FixtureSeed);
            InventoryFile inv = repo.ReadInventory(summary.Id);

            // The derived fixture picks (the stock rules ShopTests proves
            // guarantee a match for each).
            ItemDef goldItem = PickStock("apothecary", i => !ShopCatalog.IsRare(i),
                "shop loop: the apothecary stocks a non-rare item");
            ItemDef rareItem = PickStock("apothecary", ShopCatalog.IsRare,
                "shop loop: the apothecary stocks a rare item");
            ItemDef gearItem = PickStock("blacksmith", _ => true,
                "shop loop: the blacksmith stocks equipment");

            // The D4 price bounds (read from the rules, not pinned).
            Checks.True(ShopCatalog.SellPriceGold(goldItem) <= ShopCatalog.BuyPriceGold(goldItem),
                "shop loop: the sell price never exceeds the buy price");
            Checks.Equal(0, ShopCatalog.BuyPriceShards(goldItem),
                "shop loop: a non-rare item costs 0 shards");
            Checks.True(ShopCatalog.BuyPriceShards(rareItem) >= 1,
                "shop loop: a rare item costs ≥ 1 shard");
            Checks.True(!ShopCatalog.Stock("blacksmith").Any(ShopCatalog.IsRare),
                "shop loop: the blacksmith stocks no rare item");

            // (a) The apothecary buy — gold-priced, qty 2: the gold drops by
            // BuyPriceGold·2, the stack merges to 2, the shards survive.
            inv = ShopOps.Buy(inv, "apothecary", goldItem.Id, 2);
            Checks.Equal(100 - ShopCatalog.BuyPriceGold(goldItem) * 2, inv.Gold,
                "shop loop: two apothecary buys spend BuyPriceGold·2");
            Checks.Equal(2, HeldQty(inv, goldItem.Id),
                "shop loop: the bought stack merges to qty 2");
            Checks.Equal(0, inv.AmberShards,
                "shop loop: the gold buy leaves the shards untouched");

            // (b) The blacksmith buy — equipment, gold-priced. The section-7
            // fixture grant covers the scaled gear price (the starter 100
            // gold is documented as deliberately thin; this loop proves the
            // shop composition, not economy solvency).
            inv = InventoryOps.AddGold(inv, Section7GoldGrant);
            int goldBeforeGear = inv.Gold;
            inv = ShopOps.Buy(inv, "blacksmith", gearItem.Id, 1);
            Checks.Equal(goldBeforeGear - ShopCatalog.BuyPriceGold(gearItem), inv.Gold,
                "shop loop: the blacksmith buy spends BuyPriceGold");
            Checks.Equal(1, HeldQty(inv, gearItem.Id),
                "shop loop: the bought gear is added");

            // (c) The sells — BOTH shops buy ANY owned item (no stock rule):
            // the consumable sells cross-shop at the blacksmith, the rest at
            // its own shop; every sale pays SellPriceGold per unit.
            int goldBeforeSell = inv.Gold;
            inv = ShopOps.Sell(inv, "blacksmith", goldItem.Id, 1);
            Checks.Equal(goldBeforeSell + ShopCatalog.SellPriceGold(goldItem), inv.Gold,
                "shop loop: the cross-shop sell pays SellPriceGold");
            Checks.Equal(1, HeldQty(inv, goldItem.Id),
                "shop loop: the sold unit leaves the stack");
            inv = ShopOps.Sell(inv, "apothecary", goldItem.Id, 1);
            Checks.Equal(0, HeldQty(inv, goldItem.Id),
                "shop loop: the emptied stack is dropped");
            goldBeforeSell = inv.Gold;
            inv = ShopOps.Sell(inv, "blacksmith", gearItem.Id, 1);
            Checks.Equal(goldBeforeSell + ShopCatalog.SellPriceGold(gearItem), inv.Gold,
                "shop loop: the gear sale pays SellPriceGold");
            Checks.Equal(0, HeldQty(inv, gearItem.Id),
                "shop loop: the sold gear leaves the inventory");

            // (d) The rare shard pricing — the starter holds 0 shards, so
            // the fixture grants exactly the price·2 (the documented grant —
            // the M2 shard SOURCES are dungeon-side; the town loop only
            // SPENDS shards, §10); buying 2 lands the exactly-enough
            // boundary (0 left) and spends NO gold.
            int shardPrice = ShopCatalog.BuyPriceShards(rareItem);
            inv = InventoryOps.AddShards(inv, shardPrice * 2);
            int goldBeforeRare = inv.Gold;
            inv = ShopOps.Buy(inv, "apothecary", rareItem.Id, 2);
            Checks.Equal(goldBeforeRare, inv.Gold,
                "shop loop: the rare buy spends NO gold");
            Checks.Equal(0, inv.AmberShards,
                "shop loop: the exactly-enough shard boundary is affordable (→ 0)");
            Checks.Equal(2, HeldQty(inv, rareItem.Id),
                "shop loop: the rare stack is added");

            // (e) The stock rules hold — each guard throws naming its
            // subject, and the rejected paths touch nothing (the input
            // survives the whole guard block).
            InventoryFile before = Snapshot(inv);
            Checks.True(Throws<KeyNotFoundException>(
                () => ShopOps.Buy(inv, "apothecary", gearItem.Id, 1)),
                "shop loop: buying equipment at the apothecary throws KeyNotFoundException");
            Checks.True(Throws<KeyNotFoundException>(
                () => ShopOps.Buy(inv, "blacksmith", goldItem.Id, 1)),
                "shop loop: buying a non-equipment item at the blacksmith throws KeyNotFoundException");
            Checks.True(Throws<InvalidOperationException>(
                () => ShopOps.Sell(inv, "apothecary", rareItem.Id, HeldQty(inv, rareItem.Id) + 1)),
                "shop loop: selling more than held throws InvalidOperationException");
            Checks.True(Throws<ArgumentOutOfRangeException>(
                () => ShopOps.Buy(inv, "apothecary", goldItem.Id, 0)),
                "shop loop: a qty ≤ 0 buy throws ArgumentOutOfRangeException");
            Checks.True(Throws<KeyNotFoundException>(
                () => ShopOps.Buy(inv, "no_such_shop", goldItem.Id, 1)),
                "shop loop: an unknown shop throws KeyNotFoundException");
            Checks.True(Throws<KeyNotFoundException>(
                () => ShopOps.Buy(inv, "apothecary", "no_such_item", 1)),
                "shop loop: an unknown item throws KeyNotFoundException");
            CheckSameInventory(before, inv,
                "shop loop: every rejected op left the input untouched");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 3 — blacksmith loop (A.5 §10 "crafting = recipe table (materials +
    // gold → gear); upgrades = +tiers with rising cost"; D5 — ONE table) ═══

    /// <summary>
    /// The blacksmith loop over the ONE recipe table: a CRAFT recipe consumes
    /// its material stacks EXACTLY (a +1 extra unit survives the proof) +
    /// its GoldCost → the gear output; an UPGRADE recipe consumes the base
    /// gear (the chain's craft output — derived from the table) + its
    /// materials + its GoldCost/ShardCost → the tier-up variant. Every cost
    /// is read from the Recipes table; the inputs survive both ops; the
    /// wrong-kind and unknown-recipe guards throw.
    /// </summary>
    private static void BlacksmithLoop()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CreateCampaign(root, FixtureSeed);

            // The chain, DERIVED from the table: the first craft recipe and
            // an upgrade recipe whose inputs include its output.
            CraftRecipe? craft = BlacksmithOps.Recipes.FirstOrDefault(r => r.Kind == "craft");
            CraftRecipe? upgrade = craft is null ? null
                : BlacksmithOps.Recipes.FirstOrDefault(u => u.Kind == "upgrade"
                    && u.Inputs.Any(i => i.ItemId == craft.OutputItemId));
            Checks.NotNull(craft, "blacksmith loop: the table holds a craft recipe");
            Checks.NotNull(upgrade,
                "blacksmith loop: the table holds an upgrade consuming the crafted output");
            if (craft is null || upgrade is null || craft.Inputs.Count == 0)
            {
                return;
            }

            int gearInputQty = upgrade.Inputs.First(i => i.ItemId == craft.OutputItemId).Qty;
            Checks.True(gearInputQty <= 1,
                "blacksmith loop: the chain upgrade consumes at most one crafted output");

            // The fixture: the craft inputs (+1 extra on the first — the
            // exact consumption leaves it) merged with the upgrade's
            // non-gear inputs; the gold = both GoldCosts; the shards = both
            // ShardCosts (all read from the table — no magic numbers).
            var demands = new List<InventoryItem>
            {
                new(craft.Inputs[0].ItemId, craft.Inputs[0].Qty + 1),
            };
            foreach (InventoryItem input in craft.Inputs.Skip(1))
            {
                demands.Add(input);
            }

            foreach (InventoryItem input in upgrade.Inputs)
            {
                if (input.ItemId != craft.OutputItemId)
                {
                    demands.Add(input);
                }
            }

            InventoryFile inv = new InventoryFile(
                Gold: craft.GoldCost + upgrade.GoldCost,
                AmberShards: craft.ShardCost + upgrade.ShardCost,
                Items: DemandStacks(demands));
            InventoryFile invBefore = Snapshot(inv);

            // The craft: materials + gold → gear.
            InventoryFile crafted = BlacksmithOps.Craft(inv, craft.Id);
            Checks.Equal(upgrade.GoldCost, crafted.Gold,
                "blacksmith loop: the craft spends its GoldCost (the remainder is the upgrade's cost)");
            Checks.Equal(upgrade.ShardCost, crafted.AmberShards,
                "blacksmith loop: the craft spends its own ShardCost");
            Checks.Equal(1, HeldQty(crafted, craft.Inputs[0].ItemId),
                "blacksmith loop: the first input's extra unit survives (exact consumption)");
            foreach (InventoryItem input in craft.Inputs.Skip(1))
            {
                Checks.Equal(0, HeldQty(crafted, input.ItemId),
                    $"blacksmith loop: the craft input '{input.ItemId}' is consumed");
            }

            Checks.Equal(1, HeldQty(crafted, craft.OutputItemId),
                "blacksmith loop: the crafted gear is added");
            CheckSameInventory(invBefore, inv, "blacksmith loop: Craft left the input untouched");

            // The upgrade: the base gear (the crafted output) + materials +
            // gold (+ shards) → the tier-up variant.
            InventoryFile craftedBefore = Snapshot(crafted);
            InventoryFile upgraded = BlacksmithOps.Upgrade(crafted, upgrade.Id);
            Checks.Equal(0, upgraded.Gold,
                "blacksmith loop: the upgrade spends its GoldCost (→ 0)");
            Checks.Equal(0, upgraded.AmberShards,
                "blacksmith loop: the upgrade spends its ShardCost (→ 0)");
            Checks.Equal(0, HeldQty(upgraded, craft.OutputItemId),
                "blacksmith loop: the upgrade consumed the base gear");
            foreach (InventoryItem input in upgrade.Inputs)
            {
                if (input.ItemId != craft.OutputItemId)
                {
                    Checks.Equal(0, HeldQty(upgraded, input.ItemId),
                        $"blacksmith loop: the upgrade input '{input.ItemId}' is consumed");
                }
            }

            Checks.Equal(1, HeldQty(upgraded, upgrade.OutputItemId),
                "blacksmith loop: the tier-up gear is added");
            CheckSameInventory(craftedBefore, crafted,
                "blacksmith loop: Upgrade left the input untouched");

            // The guards: a wrong-kind recipe id and an unknown id throw,
            // the input untouched.
            Checks.True(Throws<InvalidOperationException>(
                () => BlacksmithOps.Upgrade(inv, craft.Id)),
                "blacksmith loop: passing a craft id to Upgrade throws InvalidOperationException");
            Checks.True(Throws<KeyNotFoundException>(
                () => BlacksmithOps.Craft(inv, "no_such_recipe")),
                "blacksmith loop: an unknown recipe id throws KeyNotFoundException");
            CheckSameInventory(invBefore, inv,
                "blacksmith loop: every rejected op left the input untouched");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 4 — inn/cathedral loop (A.4 §7 town table: "Rest (full HP/TP heal,
    // advance to next morning, save)", "eat (small buff)", "Revive fallen
    // members"; D6/D7/D8/D13) ═══

    /// <summary>
    /// The inn/cathedral loop over a real campaign: the inn rest advances the
    /// day by one at morning (D13) and full-heals the WHOLE roster (active +
    /// reserves — a damaged active member AND a fallen reserve) to its Derive
    /// maxima, free, with the other meta fields surviving; the cathedral
    /// revive restores a HAND-SET fallen active member to ceil(MaxHp /
    /// ReviveHealDivisor) with Tp untouched for exactly
    /// TownServices.ReviveShardCost (the exactly-enough boundary — the
    /// starter holds 0 shards); the rested meta + revived party + paid
    /// inventory persist and re-read equal.
    /// </summary>
    private static void InnCathedralLoop()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = CreateCampaign(root, FixtureSeed);

            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);
            PartyFile party = repo.ReadParty(summary.Id);

            // The damage fixture: one active member below both maxima, one
            // FALLEN reserve (the rest covers the whole roster, §7).
            party = new PartyFile(
                [.. party.Active.Select((c, i) => i == 0 ? c with { Hp = 1, Tp = 0 } : c)],
                [.. party.Reserves.Select((c, i) => i == 0 ? c with { Hp = 0, Tp = 0 } : c)]);

            // The rest: Day + 1 at morning; the whole roster at its Derive
            // maxima; the other meta fields survive; the input untouched.
            PartyFile partyBefore = Snapshot(party);
            (CampaignMeta restedMeta, PartyFile restedParty) = TownServices.Rest(meta, party);
            Checks.Equal(meta.Day + 1, restedMeta.Day,
                "inn loop: the rest advances the day by one");
            Checks.Equal("morning", restedMeta.Time,
                "inn loop: the rest lands on morning");
            Checks.Equal(TimeOfDay.Morning, TownTime.FromJson(restedMeta.Time),
                "inn loop: the morning string round-trips through the clock vocabulary");
            Checks.Equal(meta.Name, restedMeta.Name, "inn loop: the name survives");
            Checks.Equal(meta.Premise, restedMeta.Premise, "inn loop: the premise survives");
            Checks.Equal(meta.CastleVariant, restedMeta.CastleVariant,
                "inn loop: the castle variant survives");
            Checks.Equal(meta.Status, restedMeta.Status, "inn loop: the status survives");
            foreach (Character member in restedParty.Active.Concat(restedParty.Reserves))
            {
                DerivedStats max = Progression.Derive(member);
                Checks.Equal(max.MaxHp, member.Hp, "inn loop: every member heals to MaxHp");
                Checks.Equal(max.MaxTp, member.Tp, "inn loop: every member heals to MaxTp");
            }

            Checks.Equal(1, meta.Day, "inn loop: the input meta day is untouched");
            CheckSameParty(partyBefore, party, "inn loop: Rest left the input party untouched");

            // The cathedral: hand-set a FALLEN active member (the card's
            // hand-set case) and revive it for the shard cost — the
            // exactly-enough boundary (the fixture grants exactly
            // ReviveShardCost; the starter holds 0 shards).
            Character fallen = restedParty.Active[0] with { Hp = 0 };
            PartyFile fallenParty = new([fallen, .. restedParty.Active.Skip(1)], restedParty.Reserves);
            InventoryFile inv = InventoryOps.AddShards(
                repo.ReadInventory(summary.Id), TownServices.ReviveShardCost);
            PartyFile fallenBefore = Snapshot(fallenParty);
            InventoryFile invBefore = Snapshot(inv);

            (PartyFile revivedParty, InventoryFile paid) =
                TownServices.Revive(fallenParty, inv, fallen.Id);
            DerivedStats fallenMax = Progression.Derive(fallen);
            int healedHp = (fallenMax.MaxHp + TownServices.ReviveHealDivisor - 1)
                / TownServices.ReviveHealDivisor;
            Checks.Equal(healedHp, revivedParty.Active[0].Hp,
                "cathedral loop: the revived member heals to ceil(MaxHp / divisor)");
            Checks.Equal(fallen.Tp, revivedParty.Active[0].Tp,
                "cathedral loop: the revived member's Tp is untouched");
            Checks.Equal(0, paid.AmberShards,
                "cathedral loop: the exactly-enough shard boundary is affordable (→ 0)");
            Checks.Equal(inv.Gold, paid.Gold, "cathedral loop: the revive spends no gold");
            Checks.Equal(restedParty.Active[1], revivedParty.Active[1],
                "cathedral loop: the other active members are untouched");
            CheckSameParty(fallenBefore, fallenParty,
                "cathedral loop: Revive left the input party untouched");
            CheckSameInventory(invBefore, inv,
                "cathedral loop: Revive left the input inventory untouched");

            // The persistence: the rested meta + the revived party + the
            // paid inventory round-trip through the repository.
            repo.WriteCampaignMeta(summary.Id, restedMeta);
            repo.WriteParty(summary.Id, revivedParty);
            repo.WriteInventory(summary.Id, paid);
            Checks.Equal(restedMeta, repo.ReadCampaignMeta(summary.Id),
                "inn loop: the rested meta persists and re-reads equal");
            CheckSameParty(revivedParty, repo.ReadParty(summary.Id),
                "inn loop: the revived party persists and re-reads equal");
            CheckSameInventory(paid, repo.ReadInventory(summary.Id),
                "inn loop: the paid inventory persists and re-reads equal");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 5 — guild loop (§20: "guild recruit/party"; §8.1 "assign up to 6
    // to the active party", "new level-1 characters can be hired at the
    // Hall"; §8.2 class changes) ═══

    /// <summary>
    /// The guild loop end-to-end over the repository's PartyFile: recruit up
    /// to the §8.1 cap of 6 (the count never exceeds it), the 7th recruit
    /// throws InvalidOperationException (the cap enforced through PartyOps),
    /// dismiss returns a member to the reserves, hire appends a fresh
    /// level-1 character with the next free char_NN id, rename swaps the
    /// name preserving every other field, and ClassChange lands a level-10
    /// member on a branch class of its base line (Level/Exp/Id survive; Hp/Tp
    /// clamp to min(old, newMax) — never heals). The final party persists and
    /// reads back whole.
    /// </summary>
    private static void GuildLoop()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = CreateCampaign(root, FixtureSeed);

            PartyFile current = repo.ReadParty(summary.Id);
            Checks.Equal(6, current.Active.Count, "guild loop: the campaign starts 6 active");
            Checks.Equal(2, current.Reserves.Count, "guild loop: the campaign starts 2 reserves");

            // The campaign starts AT the cap, so this recruit loop is a
            // no-op — the count never exceeds it...
            while (current.Active.Count < MaxActiveParty)
            {
                current = PartyOps.RecruitToActive(current, current.Reserves[0].Id);
                Checks.True(current.Active.Count <= MaxActiveParty,
                    "guild loop: the active count never exceeds the cap");
            }

            Checks.Equal(MaxActiveParty, current.Active.Count,
                $"guild loop: the active party reaches the cap of {MaxActiveParty}");
            Checks.Equal(2, current.Reserves.Count,
                "guild loop: the party holds its 2 reserves");

            // ...and the 7th recruit is refused — the cap is enforced
            // end-to-end through PartyOps (a reserve id exists, so the cap
            // guard is what fires).
            Checks.True(Throws<InvalidOperationException>(
                () => PartyOps.RecruitToActive(current, current.Reserves[0].Id)),
                "guild loop: recruiting with 6 active members throws InvalidOperationException");

            // Dismiss returns the member to the reserves (the party keeps
            // MaxActiveParty - 1 active — the ≥1 rule aside).
            string dismissedId = current.Active[0].Id;
            current = PartyOps.Dismiss(current, dismissedId);
            Checks.Equal(MaxActiveParty - 1, current.Active.Count,
                "guild loop: the dismiss drops the active count by one");
            Checks.True(current.Reserves.Any(r => r.Id == dismissedId),
                "guild loop: the dismissed member returned to the reserves");

            // Hire appends a fresh level-1 character to the reserves with
            // the next free char_NN id (the roster's convention — derived,
            // not pinned).
            string expectedHireId = NextFreeRosterId(current);
            current = PartyOps.Hire(current, new SeededRng(FixtureSeed + 1));
            Character hiree = current.Reserves[^1];
            Checks.Equal(expectedHireId, hiree.Id,
                "guild loop: the hire takes the next free char_NN id");
            Checks.Equal(1, hiree.Level, "guild loop: the hire is level 1");
            Checks.Equal(0, hiree.Exp, "guild loop: the hire holds no exp");
            Checks.Equal(MaxActiveParty - 1, current.Active.Count,
                "guild loop: the hire leaves the active party alone");

            // Rename: every character renamable — the name swaps, every
            // other field is preserved (record equality).
            Character renamedMember = current.Active[0];
            Character renamed = CharacterRoll.Rename(renamedMember, "Renamed Hero");
            Checks.Equal("Renamed Hero", renamed.Name, "guild loop: the rename swaps the name");
            Checks.Equal(renamedMember, renamed with { Name = renamedMember.Name },
                "guild loop: the rename preserves every other field");
            current = new PartyFile([renamed, .. current.Active.Skip(1)], current.Reserves);

            // ClassChange end-to-end: level the member to ≥ 10 (the API's
            // own thresholds — the M1 idiom), then change to a branch class
            // of its base line.
            Character candidate = current.Active[0];
            Character leveled = Progression.GrantExp(candidate, ExpToLevel10());
            Checks.True(leveled.Level >= 10,
                "guild loop: the exp grant reaches the branch threshold (level ≥ 10)");
            ClassDef branch = ClassTree.BranchesOf(candidate.ClassId).First();
            Character changed = ClassChange.Change(leveled, branch.Id);
            Checks.Equal(branch.Id, changed.ClassId,
                "guild loop: the class change lands on the branch");
            Checks.Equal(leveled.Level, changed.Level, "guild loop: the level survives");
            Checks.Equal(leveled.Exp, changed.Exp, "guild loop: the exp survives");
            Checks.Equal(candidate.Id, changed.Id, "guild loop: the id survives");
            DerivedStats newMax = Progression.Derive(changed);
            Checks.Equal(Math.Min(leveled.Hp, newMax.MaxHp), changed.Hp,
                "guild loop: the Hp clamps to min(old, newMax) — the change never heals");
            Checks.Equal(Math.Min(leveled.Tp, newMax.MaxTp), changed.Tp,
                "guild loop: the Tp clamps to min(old, newMax)");
            current = new PartyFile([changed, .. current.Active.Skip(1)], current.Reserves);

            // End-to-end: the guild-ed party persists and reads back whole.
            repo.WriteParty(summary.Id, current);
            PartyFile readBack = repo.ReadParty(summary.Id);
            Checks.Equal(MaxActiveParty - 1, readBack.Active.Count,
                "guild loop: the persisted party holds 5 active members");
            Checks.Equal(4, readBack.Reserves.Count,
                "guild loop: the persisted party holds 4 reserves");
            CheckSameParty(current, readBack, "guild loop: the party persists whole");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 6 — clock (§7 intro / A.4: "Day counter + time-of-day (morning /
    // afternoon / evening / night)"; D3 — the day/time survive loads; D13) ═══

    /// <summary>
    /// The town clock: the four TimeOfDay values round-trip through
    /// TownTime.ToJson/FromJson (the exact §7 snake_case vocabulary — the
    /// strings ARE the JSON contract) and an unknown value throws;
    /// AfterRest is the ONE M2 advance rule — (day + 1, Morning) from any
    /// start day; a campaign.json written by the factory carries time:
    /// "morning" (parsed, not substring-matched); and a meta edit survives
    /// the repository round-trip (D3).
    /// </summary>
    private static void Clock()
    {
        // The §7 vocabulary round-trips (pinned verbatim — the strings are
        // the JSON contract, the TownTimeTests precedent).
        (string Json, TimeOfDay Time)[] vocabulary =
        [
            ("morning", TimeOfDay.Morning),
            ("afternoon", TimeOfDay.Afternoon),
            ("evening", TimeOfDay.Evening),
            ("night", TimeOfDay.Night),
        ];
        foreach ((string json, TimeOfDay time) in vocabulary)
        {
            Checks.Equal(json, TownTime.ToJson(time),
                $"clock: ToJson({time}) is the §7 snake_case string");
            Checks.Equal(time, TownTime.FromJson(json),
                $"clock: FromJson(\"{json}\") round-trips");
        }

        Checks.True(Throws<ArgumentException>(() => TownTime.FromJson("noon")),
            "clock: an unknown time value throws ArgumentException");

        // AfterRest — the ONE M2 advance rule (D13): (day + 1, Morning)
        // from ANY start day.
        foreach (int day in new[] { 1, 2, 13, 14, 365 })
        {
            (int d, TimeOfDay t) = TownTime.AfterRest(day);
            Checks.Equal(day + 1, d, $"clock: AfterRest({day}) advances the day by exactly one");
            Checks.Equal(TimeOfDay.Morning, t, $"clock: AfterRest({day}) lands on Morning");
        }

        // The factory-written campaign.json + the meta edit round-trip.
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = CreateCampaign(root, FixtureSeed);

            string json = File.ReadAllText(
                Path.Combine(root, "campaigns", summary.Id, "campaign.json"));
            using JsonDocument doc = JsonDocument.Parse(json);
            Checks.True(doc.RootElement.TryGetProperty("time", out JsonElement time),
                "clock: campaign.json carries the \"time\" key");
            Checks.Equal("morning", time.GetString(),
                "clock: the factory writes time \"morning\"");

            // A meta edit survives the repo round-trip (D3 — the day/time
            // must survive loads): edit, write, re-read — whole-record
            // equality (CampaignMeta is scalar-only).
            CampaignMeta edited = repo.ReadCampaignMeta(summary.Id) with
            {
                Day = 9,
                Time = "evening",
            };
            repo.WriteCampaignMeta(summary.Id, edited);
            CampaignMeta readBack = repo.ReadCampaignMeta(summary.Id);
            Checks.Equal(edited, readBack,
                "clock: the meta edit survives the repo round-trip");
            Checks.Equal(TimeOfDay.Evening, TownTime.FromJson(readBack.Time),
                "clock: the edited time string round-trips through the clock vocabulary");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 7 — save round-trip (§5.2 / A.5 atomic writes; §18 "save
    // round-trips") ═══

    /// <summary>
    /// The save round-trip through the FULL town-loop sequence (the card's):
    /// create → buy → sell → craft → rest → eat → revive (hand-fallen) →
    /// guild ops (a dismiss opens the recruit slot — the 6/2 party starts
    /// at the cap — then recruit/dismiss/hire/rename/class-change) → write
    /// all four files →
    /// every file re-read equals what was written (meta whole-record; party/
    /// inventory element-wise; world/arc by serialization) → no .tmp lingers
    /// under the root. The deliberately thin M2 starter economy is topped up
    /// with the documented fixture grant (<see cref="Section7GoldGrant"/> +
    /// exactly ReviveShardCost) so the round-trip proof survives a
    /// recipe-table retune — the sequence proves the FILE round-trip, not
    /// economy solvency.
    /// </summary>
    private static void SaveRoundTrip()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = CreateCampaign(root, FixtureSeed);

            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);
            PartyFile party = repo.ReadParty(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);

            // The fixture top-up (see the method doc — the documented
            // grant, derived shard amount).
            inv = InventoryOps.ApplyRewards(
                inv, Section7GoldGrant, TownServices.ReviveShardCost, []);

            // Buy → sell: one apothecary gold item, sold back cross-shop at
            // the blacksmith (the sell side has NO stock rule).
            ItemDef bought = ShopCatalog.Stock("apothecary").First(i => !ShopCatalog.IsRare(i));
            inv = ShopOps.Buy(inv, "apothecary", bought.Id, 1);
            inv = ShopOps.Sell(inv, "blacksmith", bought.Id, 1);

            // Craft: buy the first craft recipe's material inputs at the
            // apothecary (the table invariant: craft inputs are materials —
            // apothecary stock), then craft (the gold cost from the table).
            CraftRecipe? craft = BlacksmithOps.Recipes.FirstOrDefault(r => r.Kind == "craft");
            Checks.NotNull(craft, "town loop: the table holds a craft recipe");
            if (craft is null)
            {
                return;
            }

            foreach (InventoryItem input in craft.Inputs)
            {
                inv = ShopOps.Buy(inv, "apothecary", input.ItemId, input.Qty);
            }

            inv = BlacksmithOps.Craft(inv, craft.Id);

            // Rest (the D13 advance) → eat (the D6 meal) → hand-set a fallen
            // active member → revive (the shard spend).
            int dayBefore = meta.Day;
            (meta, party) = TownServices.Rest(meta, party);
            int goldBeforeEat = inv.Gold;
            (party, inv) = TownServices.Eat(party, inv);
            Checks.Equal(goldBeforeEat - TownServices.EatGoldCost, inv.Gold,
                "town loop: the eat spends EatGoldCost");
            Character fallen = party.Active[0] with { Hp = 0 };
            party = new PartyFile([fallen, .. party.Active.Skip(1)], party.Reserves);
            int shardsBeforeRevive = inv.AmberShards;
            (party, inv) = TownServices.Revive(party, inv, fallen.Id);
            Checks.Equal(shardsBeforeRevive - TownServices.ReviveShardCost, inv.AmberShards,
                "town loop: the revive spends ReviveShardCost");

            // Guild: a dismiss opens the recruit slot (the 6/2 party starts
            // at the cap), then recruit back / dismiss / hire / rename /
            // class-change.
            party = PartyOps.Dismiss(party, party.Active[0].Id);
            party = PartyOps.RecruitToActive(party, party.Reserves[^1].Id);
            party = PartyOps.Dismiss(party, party.Active[1].Id);
            party = PartyOps.Hire(party, new SeededRng(FixtureSeed + 2));
            Character renamed = CharacterRoll.Rename(party.Active[0], "Loop Hero");
            party = new PartyFile([renamed, .. party.Active.Skip(1)], party.Reserves);
            Character candidate = party.Active[1];
            Character changed = ClassChange.Change(
                Progression.GrantExp(candidate, ExpToLevel10()),
                ClassTree.BranchesOf(candidate.ClassId).First().Id);
            party = new PartyFile(
                [.. party.Active.Take(1), changed, .. party.Active.Skip(2)],
                party.Reserves);

            // Write all four files and re-read: every file equals what was
            // written (element-wise for the list-carrying records — a
            // record's synthesized equality compares its list fields by
            // reference; serialization-equality for world/arc).
            repo.WriteCampaignMeta(summary.Id, meta);
            repo.WriteParty(summary.Id, party);
            repo.WriteInventory(summary.Id, inv);
            repo.WriteWorld(summary.Id, world);

            Checks.Equal(meta, repo.ReadCampaignMeta(summary.Id),
                "town loop: campaign.json re-reads equal what was written");
            CheckSameParty(party, repo.ReadParty(summary.Id),
                "town loop: party.json re-reads equal what was written");
            CheckSameInventory(inv, repo.ReadInventory(summary.Id),
                "town loop: inventory.json re-reads equal what was written");
            CheckSameJson(world, repo.ReadWorld(summary.Id),
                "town loop: world.json re-reads equal what was written");
            CheckSameJson(summary.Arc, repo.ReadArc(summary.Id),
                "town loop: story/arc.json re-reads equal what the factory wrote");

            // The loop ran: the rest advanced the clock (derived), the
            // crafted gear is held, the revived member is above 0 Hp.
            Checks.Equal(dayBefore + 1, meta.Day,
                "town loop: the rest advanced the day");
            Checks.Equal("morning", meta.Time, "town loop: the rest landed on morning");
            Checks.Equal(1, HeldQty(inv, craft.OutputItemId),
                "town loop: the crafted gear is held");
            Checks.True(party.Active.All(m => m.Hp > 0),
                "town loop: the revived member is above 0 Hp");

            // No .tmp lingers anywhere under the root (the atomic tmp +
            // rename leaves none — the CampaignFactoryTests idiom).
            Checks.True(!RelativeFiles(root).Any(f => f.EndsWith(".tmp", StringComparison.Ordinal)),
                "town loop: no .tmp file lingers under the root");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 8 — determinism (§18: seeded generator invariants, save
    // round-trips; A.1 rule 6 — all randomness derives from the campaign
    // seed; the pure-op contract) ═══

    /// <summary>
    /// Determinism + purity: the SAME fixed seed in TWO temp roots writes
    /// byte-identical campaign files (campaign.json / party.json /
    /// inventory.json / world.json — the card's four; the dungeon files and
    /// the roster determinism are proven by M1AcceptanceTests); and every
    /// town op is PURE — run once on a snapshot of its inputs, the input
    /// survives untouched (the records are immutable; the ops build NEW
    /// lists — the TownServicesTests Snapshot pattern). The hire is
    /// additionally re-rolled on an equal-seed stream (the PartyOps
    /// contract: equal seeds → equal hires).
    /// </summary>
    private static void Determinism()
    {
        // (a) Same seed → byte-identical campaign files.
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        try
        {
            CampaignSummary a = CreateCampaign(rootA, FixtureSeed);
            CampaignSummary b = CreateCampaign(rootB, FixtureSeed);
            Checks.Equal(a.Id, b.Id,
                "determinism: the same seed produces the same campaign id");
            foreach (string fileName in new[] { "campaign.json", "party.json", "inventory.json", "world.json" })
            {
                string textA = File.ReadAllText(Path.Combine(rootA, "campaigns", a.Id, fileName));
                string textB = File.ReadAllText(Path.Combine(rootB, "campaigns", b.Id, fileName));
                Checks.True(textA == textB,
                    $"determinism: {fileName} is byte-identical across same-seed campaigns");
            }
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
        }

        // (b) The purity sweep: every town op runs on a snapshot of its
        // inputs; the inputs survive untouched. The fixture amounts are
        // pinned independently (the ShopTests/BlacksmithTests fixture
        // pattern) — big enough for every op below.
        const string at = "determinism";
        PartyFile party = StartingRoster.Generate(FixtureSeed);
        Character damaged = party.Active[0] with { Hp = 1, Tp = 0 };
        Character fallen = party.Active[1] with { Hp = 0, Tp = 2 };
        party = new PartyFile([damaged, fallen, .. party.Active.Skip(2)], party.Reserves);
        CampaignMeta meta = new("Purity Fixture", null, "ramparts");
        InventoryFile inv = new InventoryFile(Gold: 500, AmberShards: 50, Items: []);

        // ShopOps.Buy / ShopOps.Sell.
        ItemDef buyable = ShopCatalog.Stock("apothecary").First(i => !ShopCatalog.IsRare(i));
        InventoryFile invBefore = Snapshot(inv);
        InventoryFile bought = ShopOps.Buy(inv, "apothecary", buyable.Id, 1);
        CheckSameInventory(invBefore, inv, $"{at}: ShopOps.Buy left the input untouched");
        invBefore = Snapshot(bought);
        _ = ShopOps.Sell(bought, "blacksmith", buyable.Id, 1);
        CheckSameInventory(invBefore, bought, $"{at}: ShopOps.Sell left the input untouched");

        // BlacksmithOps.Craft / BlacksmithOps.Upgrade — each on a fixture
        // built from its OWN recipe (no chain needed here).
        CraftRecipe craft = BlacksmithOps.Recipes.First(r => r.Kind == "craft");
        CraftRecipe upgrade = BlacksmithOps.Recipes.First(r => r.Kind == "upgrade");
        InventoryFile craftInv = new InventoryFile(
            Gold: craft.GoldCost, AmberShards: craft.ShardCost, Items: DemandStacks(craft.Inputs));
        invBefore = Snapshot(craftInv);
        _ = BlacksmithOps.Craft(craftInv, craft.Id);
        CheckSameInventory(invBefore, craftInv, $"{at}: BlacksmithOps.Craft left the input untouched");
        InventoryFile upgradeInv = new InventoryFile(
            Gold: upgrade.GoldCost, AmberShards: upgrade.ShardCost, Items: DemandStacks(upgrade.Inputs));
        invBefore = Snapshot(upgradeInv);
        _ = BlacksmithOps.Upgrade(upgradeInv, upgrade.Id);
        CheckSameInventory(invBefore, upgradeInv, $"{at}: BlacksmithOps.Upgrade left the input untouched");

        // TownServices.Rest / Eat / Revive.
        PartyFile partyBefore = Snapshot(party);
        (CampaignMeta _, PartyFile _) = TownServices.Rest(meta, party);
        CheckSameParty(partyBefore, party, $"{at}: TownServices.Rest left the input party untouched");
        Checks.Equal(1, meta.Day, $"{at}: TownServices.Rest left the input meta untouched");
        partyBefore = Snapshot(party);
        invBefore = Snapshot(inv);
        (PartyFile _, InventoryFile _) = TownServices.Eat(party, inv);
        CheckSameParty(partyBefore, party, $"{at}: TownServices.Eat left the input party untouched");
        CheckSameInventory(invBefore, inv, $"{at}: TownServices.Eat left the input inventory untouched");
        partyBefore = Snapshot(party);
        invBefore = Snapshot(inv);
        (PartyFile _, InventoryFile _) = TownServices.Revive(party, inv, fallen.Id);
        CheckSameParty(partyBefore, party, $"{at}: TownServices.Revive left the input party untouched");
        CheckSameInventory(invBefore, inv, $"{at}: TownServices.Revive left the input inventory untouched");

        // PartyOps.RecruitToActive / Dismiss / Swap / Hire — the fixture
        // party starts at the §8.1 cap, so a dismiss opens the recruit
        // slot first.
        partyBefore = Snapshot(party);
        PartyFile slotOpened = PartyOps.Dismiss(party, party.Active[0].Id);
        CheckSameParty(partyBefore, party, $"{at}: PartyOps.Dismiss left the input untouched");
        partyBefore = Snapshot(slotOpened);
        PartyFile recruited = PartyOps.RecruitToActive(slotOpened, slotOpened.Reserves[^1].Id);
        CheckSameParty(partyBefore, slotOpened, $"{at}: PartyOps.RecruitToActive left the input untouched");
        partyBefore = Snapshot(recruited);
        PartyFile dismissed = PartyOps.Dismiss(recruited, recruited.Active[0].Id);
        CheckSameParty(partyBefore, recruited, $"{at}: PartyOps.Dismiss left the input untouched");
        partyBefore = Snapshot(dismissed);
        PartyFile swapped = PartyOps.Swap(dismissed, dismissed.Active[0].Id, dismissed.Reserves[0].Id);
        CheckSameParty(partyBefore, dismissed, $"{at}: PartyOps.Swap left the input untouched");
        Checks.Equal(dismissed.Active.Count, swapped.Active.Count,
            $"{at}: the swap holds both counts");
        Checks.Equal(dismissed.Reserves.Count, swapped.Reserves.Count,
            $"{at}: the swap holds both counts");
        partyBefore = Snapshot(dismissed);
        PartyFile hired = PartyOps.Hire(dismissed, new SeededRng(FixtureSeed));
        CheckSameParty(partyBefore, dismissed, $"{at}: PartyOps.Hire left the input untouched");

        // The hire determinism: two equal-seed streams → equal hires (the
        // PartyOps contract — the caller owns the stream).
        PartyFile hiredAgain = PartyOps.Hire(dismissed, new SeededRng(FixtureSeed));
        Checks.Equal(hired.Reserves[^1], hiredAgain.Reserves[^1],
            $"{at}: equal-seed streams yield equal hires");

        // CharacterRoll.Rename / ClassChange.Change — the record inputs are
        // immutable (the ops return NEW records); the preservation is the
        // proof.
        Character renameInput = party.Active[0];
        Character renamed = CharacterRoll.Rename(renameInput, "Purity Hero");
        Checks.Equal(renameInput, renamed with { Name = renameInput.Name },
            $"{at}: Rename preserves every other field (the input record untouched)");
        Character candidate = Progression.GrantExp(party.Active[0], ExpToLevel10());
        Character changed = ClassChange.Change(
            candidate, ClassTree.BranchesOf(candidate.ClassId).First().Id);
        Checks.Equal(candidate.Level, changed.Level, $"{at}: the class change preserves Level");
        Checks.Equal(candidate.Exp, changed.Exp, $"{at}: the class change preserves Exp");
    }

    // ---- Helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-m2acceptance-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Creates a campaign on a fresh repository over <paramref name="root"/>
    /// (the CampaignFactoryTests fixture idiom — the stub arc, the seeded
    /// roster + inventory).
    /// </summary>
    private static CampaignSummary CreateCampaign(string root, long seed) =>
        new CampaignFactory().Create(new CampaignOptions(
            CampaignName, Premise, seed, new SaveRepository(root), null));

    /// <summary>
    /// Every file under <paramref name="root"/> recursively, as sorted
    /// ordinal '/'-separated relative paths (the CampaignFactoryTests
    /// idiom — empty when the root does not exist).
    /// </summary>
    private static string[] RelativeFiles(string root)
    {
        var files = new List<string>();
        if (Directory.Exists(root))
        {
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                files.Add(Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/'));
            }
        }

        files.Sort(StringComparer.Ordinal);
        return [.. files];
    }

    /// <summary>
    /// A copy of <paramref name="inv"/> for the unchanged checks: NEW list
    /// holding the same (immutable) InventoryItem records (the
    /// TownServicesTests Snapshot pattern).
    /// </summary>
    private static InventoryFile Snapshot(InventoryFile inv) => new(
        inv.Gold, inv.AmberShards, inv.Items.ToList());

    /// <summary>
    /// A copy of <paramref name="party"/> for the unchanged checks: NEW
    /// lists holding the same (immutable) Character records.
    /// </summary>
    private static PartyFile Snapshot(PartyFile party) => new(
        party.Active.ToList(), party.Reserves.ToList());

    /// <summary>
    /// Asserts <paramref name="actual"/> holds exactly the members of
    /// <paramref name="expected"/> — counts first, then the characters
    /// element by element (Character is a record — value equality; the
    /// element-wise shape is mandatory because a record's synthesized
    /// equality compares its list fields by reference). Used for both the
    /// input-unchanged and the round-trip-equals checks.
    /// </summary>
    private static void CheckSameParty(PartyFile expected, PartyFile actual, string what)
    {
        Checks.Equal(expected.Active.Count, actual.Active.Count, $"{what}: active count");
        for (int i = 0; i < expected.Active.Count && i < actual.Active.Count; i++)
        {
            Checks.Equal(expected.Active[i], actual.Active[i], $"{what}: active [{i}]");
        }

        Checks.Equal(expected.Reserves.Count, actual.Reserves.Count, $"{what}: reserve count");
        for (int i = 0; i < expected.Reserves.Count && i < actual.Reserves.Count; i++)
        {
            Checks.Equal(expected.Reserves[i], actual.Reserves[i], $"{what}: reserve [{i}]");
        }
    }

    /// <summary>
    /// Asserts <paramref name="actual"/> holds exactly the gold, shards and
    /// item stacks of <paramref name="expected"/> (the
    /// ShopTests/InventoryOpsTests pattern — element-wise for the same
    /// list-reference reason).
    /// </summary>
    private static void CheckSameInventory(InventoryFile expected, InventoryFile actual, string what)
    {
        Checks.Equal(expected.Gold, actual.Gold, $"{what}: gold");
        Checks.Equal(expected.AmberShards, actual.AmberShards, $"{what}: amber shards");
        Checks.Equal(expected.Items.Count, actual.Items.Count, $"{what}: item stack count");
        for (int i = 0; i < expected.Items.Count && i < actual.Items.Count; i++)
        {
            Checks.Equal(expected.Items[i], actual.Items[i], $"{what}: item stack [{i}]");
        }
    }

    /// <summary>
    /// Asserts two records serialize identically (the M1 SaveRoundTrip
    /// world.json idiom — for list-carrying records whose element-wise
    /// comparison would be noise).
    /// </summary>
    private static void CheckSameJson<T>(T expected, T actual, string what) =>
        Checks.True(JsonSerializer.Serialize(expected) == JsonSerializer.Serialize(actual), what);

    /// <summary>The held qty of <paramref name="itemId"/> (0 when no stack carries it).</summary>
    private static int HeldQty(InventoryFile inv, string itemId)
    {
        InventoryItem? stack = inv.Items.FirstOrDefault(s => s.ItemId == itemId);
        return stack?.Qty ?? 0;
    }

    /// <summary>
    /// The first stock item of one shop matching <paramref name="predicate"/>
    /// (the fixture pick — the stock rules ShopTests proves guarantee a
    /// match; a miss records the failure and throws — the FindSeed idiom).
    /// </summary>
    private static ItemDef PickStock(string shopId, Func<ItemDef, bool> predicate, string what)
    {
        ItemDef? item = ShopCatalog.Stock(shopId).FirstOrDefault(predicate);
        Checks.NotNull(item, what);
        return item ?? throw new InvalidOperationException($"{what}: no stock item matched");
    }

    /// <summary>
    /// Merges fixture demands by item id (the AddItems merge rule) into the
    /// fixture stacks.
    /// </summary>
    private static List<InventoryItem> DemandStacks(IEnumerable<InventoryItem> demands)
    {
        var merged = new List<InventoryItem>();
        foreach (InventoryItem demand in demands)
        {
            int index = merged.FindIndex(s => s.ItemId == demand.ItemId);
            if (index >= 0)
            {
                merged[index] = new InventoryItem(demand.ItemId, merged[index].Qty + demand.Qty);
            }
            else
            {
                merged.Add(new InventoryItem(demand.ItemId, demand.Qty));
            }
        }

        return merged;
    }

    /// <summary>
    /// The total exp a level-1 character needs to reach level 10 — the sum
    /// of the API's own marginal thresholds 1..9 (the M1
    /// ProgressionInvariants idiom — no magic numbers).
    /// </summary>
    private static long ExpToLevel10()
    {
        long total = 0;
        for (int level = 1; level < 10; level++)
        {
            total += Progression.ExpToNext(level);
        }

        return total;
    }

    /// <summary>
    /// The next free roster id — the PartyOps.NextFreeId mirror (scan n = 1,
    /// 2, 3, … for the first <c>char_{n:00}</c> absent from
    /// active+reserves).
    /// </summary>
    private static string NextFreeRosterId(PartyFile party)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (Character member in party.Active)
        {
            taken.Add(member.Id);
        }

        foreach (Character member in party.Reserves)
        {
            taken.Add(member.Id);
        }

        for (int n = 1; ; n++)
        {
            string id = $"char_{n:00}";
            if (!taken.Contains(id))
            {
                return id;
            }
        }
    }

    /// <summary>True when <paramref name="action"/> throws <typeparamref name="TException"/>.</summary>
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
}
