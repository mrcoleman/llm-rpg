using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

// Suite for the town services (T2.1, M2 Phase 2 — plan docs/plans/m2.md §6):
// the pure Sunlit Inn / Holy Cathedral ops (spec A.4 §7 table, D6/D7/D8/D13).
// Rest: a damaged active member AND a fallen reserve heal to their
// Progression.Derive maxima, the clock advances Day+1 at morning (from a
// non-morning input too — D13's ONE rule), an empty active list is fine, the
// inputs survive. Eat: the gold drops by TownServices.EatGoldCost, every
// active member gets the floor EatRestorePercent restore capped at the
// maxima (a member one point below max lands exactly on max), the reserves
// are untouched, an unaffordable meal throws (naming the held gold) without
// touching anything, gold exactly equal to the cost is affordable, and the
// inputs survive. Revive: a hand-set Hp-0 (and Hp<0) active member restores
// to ceil(MaxHp / ReviveHealDivisor) with Tp untouched and the shards drop
// by TownServices.ReviveShardCost (boundary: exactly-enough shards are
// affordable); a healthy member throws naming the id (the state guard), an
// unknown id and a reserve id throw naming the id (KeyNotFoundException —
// the id lookup runs first), insufficient shards throw naming the held
// amount, and the state throw wins over the balance throw (guard order id →
// state → balance); every op leaves its inputs untouched — including on the
// throwing paths — and is deterministic.
//
// Fixtures are hand-built records (no temp roots, no files — the ops are
// pure). Costs/percentages are read from TownServices' public constants —
// no magic outputs.

/// <summary>
/// Suite for <see cref="TownServices"/> (T2.1): the inn rest (full heal +
/// the D13 next-morning advance), the D6 eat placeholder (gold cost + capped
/// floor restore) and the D7 cathedral revive (shard cost + half-MaxHp
/// round-up heal) — guards, throw conventions, input-unchanged contract and
/// determinism.
/// </summary>
public static class TownServicesTests
{
    public static void Run()
    {
        CheckRest();
        CheckEat();
        CheckRevive();
        CheckDeterminism();
    }

    /// <summary>
    /// Rest (§7 "full HP/TP heal, advance to next morning", D8/D13): a
    /// damaged active member AND a fallen reserve heal to their Derive
    /// maxima; Day 1 → 2 at "morning"; a non-morning clock input (Day 14,
    /// "night") also lands on (15, "morning") — the ONE D13 rule; an empty
    /// active list is fine (the reserves still heal); the meta and party
    /// inputs survive untouched.
    /// </summary>
    private static void CheckRest()
    {
        const string at = "TownServices.Rest";

        // Fixture: one damaged active fighter, one fallen reserve mage.
        Character active = MakeCharacter("char_rest_a", "human", "fighter", 1, hp: 3, tp: 1);
        Character reserve = MakeCharacter("char_rest_b", "elf", "mage", 1, hp: 0, tp: 0);
        PartyFile party = new([active], [reserve]);
        CampaignMeta meta = new("Town Services Test", null, "ramparts"); // Day 1, "morning"

        DerivedStats aMax = Progression.Derive(active);
        DerivedStats bMax = Progression.Derive(reserve);

        PartyFile partyBefore = Snapshot(party);

        (CampaignMeta restedMeta, PartyFile restedParty) = TownServices.Rest(meta, party);

        // The D13 advance: Day 1 → 2 at morning; the other meta fields survive.
        Checks.Equal(2, restedMeta.Day, $"{at}: the day advances by one");
        Checks.Equal("morning", restedMeta.Time, $"{at}: the clock lands on morning");
        Checks.Equal(meta.Name, restedMeta.Name, $"{at}: the name survives");
        Checks.Equal(meta.Premise, restedMeta.Premise, $"{at}: the premise survives");
        Checks.Equal(meta.CastleVariant, restedMeta.CastleVariant, $"{at}: the castle_variant survives");
        Checks.Equal(meta.Status, restedMeta.Status, $"{at}: the status survives");

        // Full heal — active AND reserves, at the Derive maxima.
        Checks.Equal(aMax.MaxHp, restedParty.Active[0].Hp, $"{at}: the damaged active member heals to MaxHp");
        Checks.Equal(aMax.MaxTp, restedParty.Active[0].Tp, $"{at}: the active member heals to MaxTp");
        Checks.Equal(bMax.MaxHp, restedParty.Reserves[0].Hp, $"{at}: the fallen reserve heals to MaxHp");
        Checks.Equal(bMax.MaxTp, restedParty.Reserves[0].Tp, $"{at}: the reserve heals to MaxTp");

        // The inputs survive untouched (the caller still sees its values).
        Checks.Equal(1, meta.Day, $"{at}: the input meta day is untouched");
        Checks.Equal("morning", meta.Time, $"{at}: the input meta time is untouched");
        CheckPartyUnchanged(partyBefore, party, $"{at}: Rest left the input party untouched");

        // The ONE D13 rule applies from ANY clock state: Day 14 / "night"
        // still lands on (15, "morning").
        CampaignMeta nightMeta = new("Night Rest", null, "ramparts", Day: 14, Time: "night");
        (CampaignMeta afterNight, PartyFile _) = TownServices.Rest(nightMeta, party);
        Checks.Equal(15, afterNight.Day, $"{at}: a non-morning input still advances Day+1");
        Checks.Equal("morning", afterNight.Time, $"{at}: a non-morning input still lands on morning");

        // An empty active list is fine (D8 — the reserves still heal).
        Character loneReserve = MakeCharacter("char_rest_c", "dwarf", "fighter", 1, hp: 1, tp: 0);
        PartyFile reservesOnly = new([], [loneReserve]);
        (CampaignMeta _, PartyFile restedReservesOnly) = TownServices.Rest(meta, reservesOnly);
        Checks.Equal(0, restedReservesOnly.Active.Count, $"{at}: the empty active list stays empty");
        DerivedStats cMax = Progression.Derive(loneReserve);
        Checks.Equal(cMax.MaxHp, restedReservesOnly.Reserves[0].Hp, $"{at}: the lone reserve heals");
        Checks.Equal(cMax.MaxTp, restedReservesOnly.Reserves[0].Tp, $"{at}: the lone reserve heals to MaxTp");
    }

    /// <summary>
    /// Eat (D6/D8 — gold cost + the small capped restore): the gold drops by
    /// TownServices.EatGoldCost, every ACTIVE member gets the floor
    /// EatRestorePercent restore capped at the Derive maxima (a member one
    /// point below max lands exactly on max — the cap), the reserves are
    /// untouched, the shards and item stacks survive, gold exactly equal to
    /// the cost is affordable (boundary), an unaffordable meal throws
    /// (naming the held gold) without touching anything, and the inputs
    /// survive.
    /// </summary>
    private static void CheckEat()
    {
        const string at = "TownServices.Eat";

        // Fixture: one far-below-max active fighter, one acolyte exactly one
        // point below both maxima (the cap case), one untouched reserve.
        Character damaged = MakeCharacter("char_eat_a", "human", "fighter", 1, hp: 5, tp: 1);
        Character nearMaxBase = MakeCharacter("char_eat_b", "human", "acolyte", 1, hp: 0, tp: 0);
        DerivedStats nearMaxStats = Progression.Derive(nearMaxBase);
        Character nearMax = nearMaxBase with
        {
            Hp = nearMaxStats.MaxHp - 1,
            Tp = nearMaxStats.MaxTp - 1,
        };
        Character reserve = MakeCharacter("char_eat_c", "dwarf", "rogue", 1, hp: 9, tp: 2);
        PartyFile party = new([damaged, nearMax], [reserve]);

        // Enough gold for two meals plus slack; a treasure stack and shards
        // that must survive the meal.
        InventoryFile inv = new(
            Gold: TownServices.EatGoldCost * 2 + 3,
            AmberShards: 4,
            Items: [new InventoryItem("bone_dust", 2)]);

        PartyFile partyBefore = Snapshot(party);
        InventoryFile invBefore = Snapshot(inv);

        (PartyFile fed, InventoryFile paid) = TownServices.Eat(party, inv);

        // The gold cost — the constant, read not pinned; shards/items survive.
        Checks.Equal(TownServices.EatGoldCost * 2 + 3 - TownServices.EatGoldCost, paid.Gold,
            $"{at}: the gold drops by EatGoldCost");
        Checks.Equal(inv.AmberShards, paid.AmberShards, $"{at}: the amber shards survive");
        Checks.Equal(inv.Items.Count, paid.Items.Count, $"{at}: the item stacks survive");
        Checks.Equal(inv.Items[0], paid.Items[0], $"{at}: the item stack survives");

        // The restore — the exact floor formula over the Derive pools, per
        // active member (the invariant the chosen floor rounding pins), and
        // the cap bound (never past the maxima).
        foreach (Character member in party.Active)
        {
            Character? after = fed.Active.FirstOrDefault(c => c.Id == member.Id);
            Checks.NotNull(after, $"{at}: the active member is present after the meal");
            if (after is null)
            {
                continue;
            }

            DerivedStats max = Progression.Derive(member);
            int expectedHp = Math.Min(max.MaxHp, member.Hp + max.MaxHp * TownServices.EatRestorePercent / 100);
            int expectedTp = Math.Min(max.MaxTp, member.Tp + max.MaxTp * TownServices.EatRestorePercent / 100);
            Checks.Equal(expectedHp, after.Hp, $"{at}: '{member.Id}' Hp = min(MaxHp, Hp + floor(MaxHp·percent))");
            Checks.Equal(expectedTp, after.Tp, $"{at}: '{member.Id}' Tp = min(MaxTp, Tp + floor(MaxTp·percent))");
            Checks.True(after.Hp <= max.MaxHp, $"{at}: '{member.Id}' Hp stays capped at MaxHp");
            Checks.True(after.Tp <= max.MaxTp, $"{at}: '{member.Id}' Tp stays capped at MaxTp");
        }

        // The restore actually applies to a member far below max...
        Checks.True(fed.Active[0].Hp > damaged.Hp, $"{at}: the small restore applies");

        // ...the cap pins a member one point below max exactly on max...
        Checks.Equal(nearMaxStats.MaxHp, fed.Active[1].Hp, $"{at}: the restore caps at MaxHp");
        Checks.Equal(nearMaxStats.MaxTp, fed.Active[1].Tp, $"{at}: the restore caps at MaxTp");

        // The reserves are untouched (D6 — only the active members eat).
        Checks.Equal(reserve, fed.Reserves[0], $"{at}: the reserve is untouched");

        // The inputs survive untouched.
        CheckPartyUnchanged(partyBefore, party, $"{at}: Eat left the input party untouched");
        CheckInventoryUnchanged(invBefore, inv, $"{at}: Eat left the input inventory untouched");

        // The boundary: gold exactly equal to the cost is affordable
        // (gold → 0)...
        InventoryFile exact = new(Gold: TownServices.EatGoldCost, AmberShards: 0, Items: []);
        (PartyFile _, InventoryFile exactPaid) = TownServices.Eat(party, exact);
        Checks.Equal(0, exactPaid.Gold, $"{at}: gold equal to the cost is affordable");

        // ...one less is not — the throw names the held gold (the
        // SpendGold convention) and nothing is charged or healed.
        InventoryFile broke = new(
            Gold: Math.Max(0, TownServices.EatGoldCost - 1),
            AmberShards: 0,
            Items: []);
        PartyFile brokeBefore = Snapshot(party);
        InventoryFile brokeBeforeInv = Snapshot(broke);
        ThrowsNaming<InvalidOperationException>(
            () => TownServices.Eat(party, broke),
            broke.Gold.ToString(),
            $"{at}: an unaffordable meal throws, naming the held gold");
        CheckPartyUnchanged(brokeBefore, party, $"{at}: the rejected meal left the input party untouched");
        CheckInventoryUnchanged(brokeBeforeInv, broke, $"{at}: the rejected meal left the input inventory untouched");
    }

    /// <summary>
    /// Revive (§7 "Revive fallen members", D7): a hand-set Hp-0 active
    /// member restores to ceil(MaxHp / ReviveHealDivisor) with Tp untouched
    /// and the shards drop by TownServices.ReviveShardCost (boundary:
    /// exactly-enough shards are affordable); a negative-Hp member is fallen
    /// too (Hp ≤ 0); a healthy member throws naming the id (the state
    /// guard), an unknown id and a reserve id throw naming the id
    /// (KeyNotFoundException — the id lookup runs first), insufficient
    /// shards throw naming the held amount — and the state throw wins over
    /// the balance throw (guard order id → state → balance); every rejected
    /// path leaves the inputs untouched.
    /// </summary>
    private static void CheckRevive()
    {
        const string at = "TownServices.Revive";

        // Fixture: one fallen active fighter (the card's hand-set Hp-0
        // case), one healthy active acolyte, one reserve mage.
        Character fallen = MakeCharacter("char_rev_a", "human", "fighter", 1, hp: 0, tp: 3);
        Character healthy = MakeCharacter("char_rev_b", "human", "acolyte", 1, hp: 7, tp: 2);
        Character reserve = MakeCharacter("char_rev_c", "elf", "mage", 1, hp: 2, tp: 0);
        PartyFile party = new([fallen, healthy], [reserve]);

        DerivedStats fallenMax = Progression.Derive(fallen);
        // The card-pinned round-UP (integer ceil — exact for the positive
        // pools Derive produces; the formula keeps the test honest against
        // a retune that could make MaxHp odd).
        int expectedHeal = (fallenMax.MaxHp + TownServices.ReviveHealDivisor - 1) / TownServices.ReviveHealDivisor;

        PartyFile partyBefore = Snapshot(party);
        InventoryFile inv = new(Gold: 50, AmberShards: TownServices.ReviveShardCost, Items: []);
        InventoryFile invBefore = Snapshot(inv);

        // (a) The card-pinned case: the hand-set Hp-0 active member → half
        // MaxHp rounded up; Tp untouched; the shards drop by the constant;
        // the gold and the other members survive.
        (PartyFile revived, InventoryFile paid) = TownServices.Revive(party, inv, fallen.Id);
        Checks.Equal(expectedHeal, revived.Active[0].Hp, $"{at}: the fallen member heals to ceil(MaxHp / divisor)");
        Checks.Equal(fallen.Tp, revived.Active[0].Tp, $"{at}: Tp is untouched");
        Checks.Equal(inv.AmberShards - TownServices.ReviveShardCost, paid.AmberShards,
            $"{at}: the shards drop by ReviveShardCost");
        Checks.Equal(inv.Gold, paid.Gold, $"{at}: the gold is untouched");
        Checks.Equal(fallen with { Hp = expectedHeal }, revived.Active[0],
            $"{at}: the revived member is a full-record match (only Hp changed)");
        Checks.Equal(healthy, revived.Active[1], $"{at}: the healthy active member is untouched");
        Checks.Equal(reserve, revived.Reserves[0], $"{at}: the reserve is untouched");

        // The inputs survive the successful revive too.
        CheckPartyUnchanged(partyBefore, party, $"{at}: Revive left the input party untouched");
        CheckInventoryUnchanged(invBefore, inv, $"{at}: Revive left the input inventory untouched");

        // (b) A negative-Hp member is fallen too (D7 — Hp ≤ 0), and the
        // exactly-enough shard boundary is affordable.
        Character down = MakeCharacter("char_rev_d", "dwarf", "fighter", 1, hp: -5, tp: 0);
        PartyFile downParty = new([down], []);
        InventoryFile downInv = new(Gold: 0, AmberShards: TownServices.ReviveShardCost, Items: []);
        DerivedStats downMax = Progression.Derive(down);
        (PartyFile revivedDown, InventoryFile downPaid) = TownServices.Revive(downParty, downInv, down.Id);
        Checks.Equal((downMax.MaxHp + TownServices.ReviveHealDivisor - 1) / TownServices.ReviveHealDivisor,
            revivedDown.Active[0].Hp, $"{at}: a negative-Hp member is fallen too (Hp ≤ 0)");
        Checks.Equal(0, downPaid.AmberShards, $"{at}: the exactly-enough shard boundary is affordable");

        // (c) The guards — each throw names its subject; the inputs survive.
        // A healthy member: the state guard (InvalidOperationException —
        // the message names the id and its state).
        ThrowsNaming<InvalidOperationException>(
            () => TownServices.Revive(party, inv, healthy.Id),
            healthy.Id,
            $"{at}: reviving a healthy member throws, naming the id/state");

        // An unknown id: the id lookup runs first (KeyNotFoundException).
        ThrowsNaming<KeyNotFoundException>(
            () => TownServices.Revive(party, inv, "no_such_char"),
            "no_such_char",
            $"{at}: an unknown id throws, naming the id");

        // A reserve id is not an active member — reported as unknown.
        ThrowsNaming<KeyNotFoundException>(
            () => TownServices.Revive(party, inv, reserve.Id),
            reserve.Id,
            $"{at}: a reserve id throws (the id lookup — active list only)");

        // Insufficient shards: the balance rule (InvalidOperationException —
        // the message names the held amount).
        InventoryFile poor = new(
            Gold: 0,
            AmberShards: Math.Max(0, TownServices.ReviveShardCost - 1),
            Items: []);
        InventoryFile poorBefore = Snapshot(poor);
        ThrowsNaming<InvalidOperationException>(
            () => TownServices.Revive(party, poor, fallen.Id),
            poor.AmberShards.ToString(),
            $"{at}: insufficient shards throw, naming the held amount");

        // Guard order: the state guard wins over the balance rule — a
        // healthy member with insufficient shards names the ID (not the
        // held amount); an unknown id with insufficient shards names the ID.
        ThrowsNaming<InvalidOperationException>(
            () => TownServices.Revive(party, poor, healthy.Id),
            healthy.Id,
            $"{at}: the state guard fires before the balance rule");
        ThrowsNaming<KeyNotFoundException>(
            () => TownServices.Revive(party, poor, "no_such_char"),
            "no_such_char",
            $"{at}: the id lookup fires before everything");

        // Every rejected path left the inputs untouched.
        CheckPartyUnchanged(partyBefore, party, $"{at}: every rejected revive left the input party untouched");
        CheckInventoryUnchanged(invBefore, inv, $"{at}: every rejected revive left the shard-rich input untouched");
        CheckInventoryUnchanged(poorBefore, poor, $"{at}: every rejected revive left the shard-poor input untouched");
    }

    /// <summary>
    /// Determinism: running any op twice on equal inputs yields equal
    /// outputs (the ops are pure functions of their arguments — no hidden
    /// state, no clock reads beyond the passed meta).
    /// </summary>
    private static void CheckDeterminism()
    {
        const string at = "TownServices";

        Character a = MakeCharacter("char_det_a", "human", "fighter", 1, hp: 4, tp: 2);
        Character b = MakeCharacter("char_det_b", "elf", "mage", 1, hp: 0, tp: 0);
        Character reserve = MakeCharacter("char_det_c", "dwarf", "fighter", 1, hp: 1, tp: 0);
        PartyFile party = new([a, b], [reserve]);
        CampaignMeta meta = new("Determinism Test", null, "ramparts", Day: 7, Time: "morning");
        InventoryFile inv = new(
            Gold: TownServices.EatGoldCost * 2 + 1,
            AmberShards: TownServices.ReviveShardCost * 2,
            Items: []);

        // Rest twice → equal meta (whole-record equality — scalar record)
        // and equal parties (element-wise).
        (CampaignMeta meta1, PartyFile party1) = TownServices.Rest(meta, party);
        (CampaignMeta meta2, PartyFile party2) = TownServices.Rest(meta, party);
        Checks.Equal(meta1, meta2, $"{at}: Rest is deterministic (meta)");
        CheckPartyUnchanged(party1, party2, $"{at}: Rest is deterministic (party)");

        // Eat twice → equal parties + inventories.
        (PartyFile fed1, InventoryFile inv1) = TownServices.Eat(party, inv);
        (PartyFile fed2, InventoryFile inv2) = TownServices.Eat(party, inv);
        CheckPartyUnchanged(fed1, fed2, $"{at}: Eat is deterministic (party)");
        CheckInventoryUnchanged(inv1, inv2, $"{at}: Eat is deterministic (inv)");

        // Revive twice → equal parties + inventories.
        (PartyFile rev1, InventoryFile revInv1) = TownServices.Revive(party, inv, b.Id);
        (PartyFile rev2, InventoryFile revInv2) = TownServices.Revive(party, inv, b.Id);
        CheckPartyUnchanged(rev1, rev2, $"{at}: Revive is deterministic (party)");
        CheckInventoryUnchanged(revInv1, revInv2, $"{at}: Revive is deterministic (inv)");
    }

    // ---- Helpers ----

    /// <summary>
    /// A hand-built character (the CampaignModelsTests fixture shape): all
    /// equipment slots empty, no resistances — the Derive maxima come purely
    /// from race + class + level.
    /// </summary>
    private static Character MakeCharacter(string id, string race, string classId, int level, int hp, int tp) =>
        new(id, id, race, classId, level, 0L, hp, tp,
            new CharacterEquipment(null, null, null, null, null),
            CharacterResistances.None, "neutral", "neutral");

    /// <summary>
    /// A copy of <paramref name="party"/> for the unchanged checks: NEW
    /// lists holding the same (immutable) Character records.
    /// </summary>
    private static PartyFile Snapshot(PartyFile party) => new(
        party.Active.ToList(),
        party.Reserves.ToList());

    /// <summary>
    /// A copy of <paramref name="inv"/> for the unchanged checks: NEW list
    /// holding the same (immutable) InventoryItem records.
    /// </summary>
    private static InventoryFile Snapshot(InventoryFile inv) => new(
        inv.Gold, inv.AmberShards, inv.Items.ToList());

    /// <summary>
    /// Asserts <paramref name="actual"/> still holds exactly the members of
    /// <paramref name="expected"/> (counts + element-wise record equality —
    /// Character is a record, so the nested equipment/resistances compare
    /// by value too).
    /// </summary>
    private static void CheckPartyUnchanged(PartyFile expected, PartyFile actual, string what)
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
    /// Asserts <paramref name="actual"/> still holds exactly the gold,
    /// shards and item stacks of <paramref name="expected"/> (the
    /// ShopTests/InventoryOpsTests pattern).
    /// </summary>
    private static void CheckInventoryUnchanged(InventoryFile expected, InventoryFile actual, string what)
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
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message contains <paramref name="expectedInMessage"/> (the
    /// ShopTests pattern — a missing throw or a different type is recorded
    /// as a failure, never crashes the suite run).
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
