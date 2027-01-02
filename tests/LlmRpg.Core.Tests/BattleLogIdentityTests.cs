using LlmRpg.Core.Combat;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

// Suite for issue #1 (adversarial combat review): floating numbers and
// turn-order tokens must anchor by combatant IDENTITY (BattleLogEntry
// ActorIndex / TargetIndexes), never by name — monster names repeat
// routinely (MonsterStats.ForParty("crypt", "crypt_band0_vermin", 3, 3)
// yields giant_rat, cave_bat, giant_rat). Covers the pure BattleLogSlots
// resolution, entry sequence equality, and engine production of identity
// for single-target attacks, status ticks, AoE multi-target abilities,
// all-allies heals and item heals on the SECOND duplicate.

/// <summary>
/// Suite for identity-based battle-log presentation: <see cref="BattleLogSlots"/>
/// resolution (duplicate names stay distinct, legacy entries resolve to
/// nothing), <see cref="BattleLogEntry"/> sequence equality, and
/// <see cref="CombatEngine"/>/<see cref="BattleSession"/> stamping
/// ActorIndex / TargetIndexes on the second duplicate for every floater
/// source (Attack, Status tick, Skill/Spell multi-target, Item).
/// </summary>
public static class BattleLogIdentityTests
{
    public static void Run()
    {
        HelperDistinguishesDuplicateNames();
        ActedSlotsMarksSecondDuplicate();
        LegacyEntryWithoutIdentityResolvesToNothing();
        EntryEqualityComparesTargetSequences();
        AttackTargetsSecondDuplicate();
        StatusTickTargetsSecondDuplicate();
        AoETargetIndexesPreserveSegmentOrder();
        AllAlliesHealTargetsEveryDuplicateSlot();
        ItemHealTargetsSecondDuplicatePartyMember();
    }

    private static void HelperDistinguishesDuplicateNames()
    {
        // The issue's own fixture: crypt band-0 vermin, size 3.
        IReadOnlyList<Combatant> vermin = MonsterStats.ForParty("crypt", "crypt_band0_vermin", 3, 3);
        Checks.Equal("giant_rat,cave_bat,giant_rat", string.Join(",", vermin.Select(c => c.Name)),
            "the crypt vermin party repeats giant_rat at slots 0 and 2");
        Checks.Equal("crypt_band0_vermin_0,crypt_band0_vermin_1,crypt_band0_vermin_2",
            string.Join(",", vermin.Select(c => c.Id)), "duplicate-named monsters carry distinct ids");

        // Snapshot order for these checks: 0 Hero, 1 giant_rat, 2 cave_bat, 3 giant_rat.
        const int slotCount = 4;
        var attackSecond = new BattleLogEntry(1, "Hero", "Attack",
            "Hero attacks giant_rat: 5 damage", ActorIndex: 0, TargetIndexes: [3]);
        Checks.Equal(3, BattleLogSlots.FirstTargetSlot(attackSecond, slotCount),
            "an attack on the second giant_rat resolves to slot 3, not the first match (slot 1)");
        Checks.Equal(0, BattleLogSlots.ActorSlot(attackSecond, slotCount), "the actor slot is the hero");

        var tickSecond = new BattleLogEntry(1, "giant_rat", "Status",
            "giant_rat suffers 12 poison damage", ActorIndex: 3, TargetIndexes: [3]);
        Checks.Equal(3, BattleLogSlots.ActorSlot(tickSecond, slotCount),
            "a status tick on the second giant_rat resolves to slot 3");
        Checks.Equal(3, BattleLogSlots.FirstTargetSlot(tickSecond, slotCount),
            "the tick's target slot is the actor itself (slot 3)");

        Checks.Equal(-1, BattleLogSlots.ActorSlot(
            new BattleLogEntry(1, "Hero", "Attack", "x", ActorIndex: slotCount), slotCount),
            "an out-of-range actor index resolves to -1, never to a same-named combatant");
        Checks.Equal("3,2", string.Join(",", BattleLogSlots.TargetSlots(
            new BattleLogEntry(1, "Hero", "Attack", "x", TargetIndexes: [3, 99, 2]), slotCount)),
            "TargetSlots preserves order and drops out-of-range indices");
        Checks.Equal(3, BattleLogSlots.TargetSlotForSegment(
            new BattleLogEntry(1, "Hero", "Skill", "x", TargetIndexes: [3, 2]), 0, slotCount),
            "multi-target segment 0 pairs with TargetIndexes[0]");
        Checks.Equal(2, BattleLogSlots.TargetSlotForSegment(
            new BattleLogEntry(1, "Hero", "Skill", "x", TargetIndexes: [3, 2]), 1, slotCount),
            "multi-target segment 1 pairs with TargetIndexes[1] (the second duplicate)");
        Checks.Equal(-1, BattleLogSlots.TargetSlotForSegment(
            new BattleLogEntry(1, "Hero", "Skill", "x", TargetIndexes: [3, 2]), 2, slotCount),
            "a segment past the target list resolves to -1");
    }

    private static void ActedSlotsMarksSecondDuplicate()
    {
        // Snapshot: 0 Hero, 1 giant_rat, 2 cave_bat, 3 giant_rat.
        BattleLogEntry[] entries =
        [
            new(1, "giant_rat", "Attack", "giant_rat attacks Hero: 4 damage", ActorIndex: 3, TargetIndexes: [0]),
            new(1, "cave_bat", "Attack", "cave_bat attacks Hero: 3 damage", ActorIndex: 2, TargetIndexes: [0]),
            new(1, "giant_rat", "Attack", "giant_rat attacks Hero: 2 damage", ActorIndex: 3, TargetIndexes: [0]),
            new(2, "giant_rat", "Attack", "giant_rat attacks Hero: 1 damage", ActorIndex: 1, TargetIndexes: [0]),
            new(1, "Hero", "Guard", "Hero guards: incoming damage halved, Tp +2"),
        ];

        Checks.Equal("3,2", string.Join(",", BattleLogSlots.ActedSlots(entries, 1, 4)),
            "round 1: the second giant_rat (slot 3) and the bat acted — de-duplicated, first-appearance order; the legacy entry without identity is skipped");
        Checks.Equal("1", string.Join(",", BattleLogSlots.ActedSlots(entries, 2, 4)),
            "round 2: the first giant_rat (slot 1) is a distinct acted slot from slot 3");
    }

    private static void LegacyEntryWithoutIdentityResolvesToNothing()
    {
        var legacy = new BattleLogEntry(1, "giant_rat", "Attack", "giant_rat attacks Hero: 4 damage");
        Checks.Equal(-1, BattleLogSlots.ActorSlot(legacy, 4), "a legacy entry has no actor identity");
        Checks.Equal(-1, BattleLogSlots.FirstTargetSlot(legacy, 4), "a legacy entry has no target identity");
        Checks.Equal(0, BattleLogSlots.TargetSlots(legacy, 4).Count, "a legacy entry has no target slots");
        Checks.Equal(0, BattleLogSlots.ActedSlots([legacy], 1, 4).Count,
            "a legacy entry never marks a same-named combatant as acted");
    }

    private static void EntryEqualityComparesTargetSequences()
    {
        var first = new BattleLogEntry(1, "Hero", "Skill", "Hero uses Volley: x", ActorIndex: 0, TargetIndexes: [1, 2]);
        var second = new BattleLogEntry(1, "Hero", "Skill", "Hero uses Volley: x", ActorIndex: 0, TargetIndexes: [1, 2]);
        var reversed = new BattleLogEntry(1, "Hero", "Skill", "Hero uses Volley: x", ActorIndex: 0, TargetIndexes: [2, 1]);
        Checks.Equal(first, second, "entries with equal target sequences are equal (separate list instances)");
        Checks.Equal(first.GetHashCode(), second.GetHashCode(), "equal entries hash equally");
        Checks.True(first != reversed, "entries with reversed target order are not equal");
        Checks.Equal(
            new BattleLogEntry(1, "Hero", "Guard", "Hero guards", ActorIndex: 0),
            new BattleLogEntry(1, "Hero", "Guard", "Hero guards", ActorIndex: 0, TargetIndexes: []),
            "null and empty TargetIndexes are equivalent");
    }

    private static void AttackTargetsSecondDuplicate()
    {
        Combatant hero = MakeCombatant("p1", "Hero", true, agi: 30, hp: 100, atk: 50, hit: 100);
        Combatant first = MakeCombatant("e1", "giant_rat", false, agi: 5, hp: 1000, atk: 1, hit: 0, def: 100);
        Combatant second = MakeCombatant("e2", "giant_rat", false, agi: 4, hp: 1000, atk: 1, hit: 0, def: 100);

        bool landed = false;
        for (long seed = 1; seed <= 20 && !landed; seed++)
        {
            BattleSession session = new(new BattleRequest(seed, [hero], [first, second], MaxRounds: 5));
            Checks.True(session.AwaitingPlayerInput, $"seed {seed}: the hero is prompted first");
            session.Submit(new BattleAction(BattleActionKind.Attack, "e2"));
            BattleLogEntry entry = session.DrainNewEntries()
                .First(e => e.Action == "Attack" && e.ActorIndex == 0);
            Checks.Equal(0, entry.ActorIndex, $"seed {seed}: the attack's actor is the hero (slot 0)");
            Checks.Equal("2", string.Join(",", entry.TargetIndexes ?? []),
                $"seed {seed}: the attack targets the SECOND giant_rat (slot 2), not the first match");
            Checks.True(entry.Detail.Contains("attacks giant_rat:", StringComparison.Ordinal),
                $"seed {seed}: the detail still names the target in text");
            landed = entry.Detail.Contains(" damage", StringComparison.Ordinal);
            if (landed)
            {
                Checks.Equal(1000, session.FinalState[1].Hp, "the first giant_rat is untouched by a hit on the second");
                Checks.True(session.FinalState[2].Hp < 1000, "the second giant_rat took the hit");
            }
        }

        Checks.True(landed, "a landed attack on the second giant_rat occurred within 20 seeds");
    }

    private static void StatusTickTargetsSecondDuplicate()
    {
        Combatant warlock = MakeAbilityCombatant("p_w", "Warlock", true, classId: "warlock", level: 9,
            agi: 30, hp: 100, tp: 60, maxTp: 60, mdef: 10, atk: 5, hit: 100);
        Combatant first = MakeAbilityCombatant("e1", "giant_rat", false, agi: 5, hp: 1000, maxHp: 1000, atk: 1, hit: 0);
        Combatant second = MakeAbilityCombatant("e2", "giant_rat", false, agi: 4, hp: 1000, maxHp: 1000, atk: 1, hit: 0);

        bool ticked = false;
        for (long seed = 1; seed <= 50 && !ticked; seed++)
        {
            BattleSession session = new(new BattleRequest(seed, [warlock], [first, second], MaxRounds: 5));
            session.Submit(new BattleAction(BattleActionKind.Spell, "e2", "plague_touch"));
            BattleLogEntry? tick = session.DrainNewEntries().FirstOrDefault(e =>
                e.Action == "Status" && e.Detail.Contains("giant_rat suffers", StringComparison.Ordinal)
                && e.Detail.Contains("poison damage", StringComparison.Ordinal));
            if (tick is null)
            {
                continue; // miss or resisted roll — scan on
            }

            ticked = true;
            Checks.Equal(2, tick.ActorIndex, $"seed {seed}: the poison tick's actor is the second giant_rat (slot 2)");
            Checks.Equal("2", string.Join(",", tick.TargetIndexes ?? []),
                $"seed {seed}: the poison tick's target is the second giant_rat (slot 2)");
        }

        Checks.True(ticked, "a poison tick on the second giant_rat occurred within 50 seeds");
    }

    private static void AoETargetIndexesPreserveSegmentOrder()
    {
        Combatant marksman = MakeAbilityCombatant("p_m", "Marksman", true, classId: "marksman", level: 9,
            agi: 30, hp: 100, tp: 10, maxTp: 10, atk: 20, hit: 100);
        Combatant first = MakeAbilityCombatant("e1", "giant_rat", false, agi: 5, hp: 1000, maxHp: 1000, atk: 1, hit: 0);
        Combatant second = MakeAbilityCombatant("e2", "giant_rat", false, agi: 4, hp: 1000, maxHp: 1000, atk: 1, hit: 0);
        Combatant bat = MakeAbilityCombatant("e3", "cave_bat", false, agi: 3, hp: 1000, maxHp: 1000, atk: 1, hit: 0);

        BattleSession session = new(new BattleRequest(1, [marksman], [first, second, bat], MaxRounds: 5));
        session.Submit(new BattleAction(BattleActionKind.Skill, null, "volley"));
        BattleLogEntry entry = session.DrainNewEntries()
            .First(e => e.Action == "Skill" && e.Detail.Contains("uses Volley:", StringComparison.Ordinal));
        Checks.Equal(0, entry.ActorIndex, "the volley actor is the marksman (slot 0)");
        Checks.Equal("1,2,3", string.Join(",", entry.TargetIndexes ?? []),
            "volley's TargetIndexes are the living enemies in input order — segment 1 is the second giant_rat (slot 2)");
        Checks.Equal("1,2,3", string.Join(",",
            Enumerable.Range(0, 3).Select(k => BattleLogSlots.TargetSlotForSegment(entry, k, 4))),
            "each Detail segment pairs with its own slot, duplicate names included");
    }

    private static void AllAlliesHealTargetsEveryDuplicateSlot()
    {
        Combatant bishop = MakeAbilityCombatant("p1", "Twin", true, classId: "bishop", level: 13,
            agi: 30, hp: 50, maxHp: 100, tp: 10, maxTp: 10, mdef: 20, atk: 5, hit: 100);
        Combatant twin = MakeAbilityCombatant("p2", "Twin", true, classId: "fighter", level: 1,
            agi: 10, hp: 50, maxHp: 100, atk: 5, hit: 100);
        Combatant foe = MakeAbilityCombatant("e1", "Foe", false, agi: 1, hp: 1000, maxHp: 1000, atk: 1, hit: 0);

        BattleSession session = new(new BattleRequest(1, [bishop, twin], [foe], MaxRounds: 5));
        session.Submit(new BattleAction(BattleActionKind.Spell, null, "mass_heal"));
        BattleLogEntry entry = session.DrainNewEntries()
            .First(e => e.Action == "Spell" && e.Detail.Contains("uses Mass Heal:", StringComparison.Ordinal));
        Checks.Equal(0, entry.ActorIndex, "the mass heal actor is the bishop (slot 0)");
        Checks.Equal("0,1", string.Join(",", entry.TargetIndexes ?? []),
            "mass heal targets BOTH same-named party members, in input order");
        Checks.True(session.FinalState[0].Hp > 50 && session.FinalState[1].Hp > 50,
            "both same-named party members were healed");
    }

    private static void ItemHealTargetsSecondDuplicatePartyMember()
    {
        Combatant actor = MakeCombatant("p1", "Hero", true, agi: 20, hp: 100, maxHp: 100);
        Combatant wounded = MakeCombatant("p2", "Hero", true, agi: 12, hp: 50, maxHp: 100);
        Combatant foe = MakeCombatant("e1", "Foe", false, agi: 5, hp: 1000, atk: 1, hit: 0);

        BattleSession session = new(new BattleRequest(
            17, [actor, wounded], [foe], Items: [new InventoryItem("minor_healing_herb", 1)]));
        session.Submit(new BattleAction(BattleActionKind.Item, "p2", ItemId: "minor_healing_herb"));
        BattleLogEntry entry = session.DrainNewEntries().First(e => e.Action == "Item");
        Checks.Equal(0, entry.ActorIndex, "the item actor is the first Hero (slot 0)");
        Checks.Equal("1", string.Join(",", entry.TargetIndexes ?? []),
            "the herb targets the SECOND same-named party member (slot 1)");
        Checks.Equal(100, session.FinalState[0].Hp, "the acting Hero is untouched");
        Checks.True(session.FinalState[1].Hp > 50, "the second Hero was healed");
    }

    private static Combatant MakeCombatant(
        string id,
        string name,
        bool isPlayer,
        int agi = 10,
        int hp = 100,
        int maxHp = 0,
        int tp = 0,
        int maxTp = 10,
        int atk = 10,
        int def = 0,
        int mdef = 0,
        int hit = 50,
        int eva = 0,
        int crt = 0) => new(
        Id: id,
        Name: name,
        IsPlayer: isPlayer,
        IsBoss: false,
        Hp: hp,
        Tp: tp,
        MaxHp: maxHp > 0 ? maxHp : hp,
        MaxTp: maxTp,
        Agi: agi,
        Atk: atk,
        Def: def,
        MDef: mdef,
        Hit: hit,
        Eva: eva,
        Crt: crt,
        Resistances: CharacterResistances.None);

    private static Combatant MakeAbilityCombatant(
        string id,
        string name,
        bool isPlayer,
        string? classId = null,
        int level = 1,
        int agi = 10,
        int hp = 100,
        int maxHp = 0,
        int tp = 0,
        int maxTp = 10,
        int atk = 10,
        int def = 0,
        int mdef = 0,
        int hit = 100,
        int eva = 0,
        int crt = 0) => new(
        Id: id,
        Name: name,
        IsPlayer: isPlayer,
        IsBoss: false,
        Hp: hp,
        Tp: tp,
        MaxHp: maxHp > 0 ? maxHp : hp,
        MaxTp: maxTp,
        Agi: agi,
        Atk: atk,
        Def: def,
        MDef: mdef,
        Hit: hit,
        Eva: eva,
        Crt: crt,
        Resistances: CharacterResistances.None,
        ClassId: classId,
        Level: level);
}
