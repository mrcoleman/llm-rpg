using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

/// <summary>
/// T1.4 suite — progression formulas (spec §8.3 / §6.3): race modifiers,
/// attribute derivation (class base + growth·(level−1) + race + equipment),
/// derived combat parameters, the XP curve (Lv 24 anchor, level-100 cap)
/// and GrantExp level-ups. Per D7 the assertions are invariants, bounds
/// and determinism — the one exception is the hand-computed Attributes
/// case, which pins the FORMULA by recomputing it from the catalog tables.
/// </summary>
public static class ProgressionTests
{
    public static void Run()
    {
        RaceModifiersMatchTheRaceTable();
        AttributesMatchHandComputedCase();
        AttributesApplyRaceDeltasAndPropagateCatalogErrors();
        DeriveIsMonotone();
        EquipmentBonusRaisesAtk();
        ExpCurveShape();
        GrantExpLevelsUp();
        GrantExpFreezesAtCap();
        OutputsAreDeterministic();
    }

    private static void RaceModifiersMatchTheRaceTable()
    {
        // human: the balanced baseline — all-zero delta (§8.1).
        ClassGrowth human = Progression.RaceModifiers("human");
        Checks.Equal(0, human.Str, "human Str delta is 0");
        Checks.Equal(0, human.Vit, "human Vit delta is 0");
        Checks.Equal(0, human.Int, "human Int delta is 0");
        Checks.Equal(0, human.Wis, "human Wis delta is 0");
        Checks.Equal(0, human.Agi, "human Agi delta is 0");
        Checks.Equal(0, human.Luc, "human Luc delta is 0");

        // elf: INT+2 / AGI+1 (§8.1 "Elf (INT/AGI)"; tunable, D7).
        ClassGrowth elf = Progression.RaceModifiers("elf");
        Checks.Equal(2, elf.Int, "elf Int delta");
        Checks.Equal(1, elf.Agi, "elf Agi delta");
        Checks.Equal(0, elf.Str + elf.Vit + elf.Wis + elf.Luc, "elf delta stays on INT/AGI");

        // dwarf: VIT+2 (§8.1 "Dwarf (VIT)").
        ClassGrowth dwarf = Progression.RaceModifiers("dwarf");
        Checks.Equal(2, dwarf.Vit, "dwarf Vit delta");
        Checks.Equal(0, dwarf.Str + dwarf.Int + dwarf.Wis + dwarf.Agi + dwarf.Luc,
            "dwarf delta stays on VIT");

        // halfling: AGI+2 / LUC+1 (§8.1 "Halfling (AGI/LUC)").
        ClassGrowth halfling = Progression.RaceModifiers("halfling");
        Checks.Equal(2, halfling.Agi, "halfling Agi delta");
        Checks.Equal(1, halfling.Luc, "halfling Luc delta");
        Checks.Equal(0, halfling.Str + halfling.Vit + halfling.Int + halfling.Wis,
            "halfling delta stays on AGI/LUC");

        // Unknown race throws ArgumentException naming the race (repo throw
        // style — StartingRoster.BaseStats convention).
        ArgumentException? ex = Catch<ArgumentException>(() => Progression.RaceModifiers("goblin"));
        Checks.NotNull(ex, "unknown race throws ArgumentException");
        Checks.True(ex!.Message.Contains("goblin", StringComparison.Ordinal),
            "the ArgumentException message names the race");
    }

    private static void AttributesMatchHandComputedCase()
    {
        // The one exact-value case (D7): it pins the FORMULA — every term is
        // recomputed here from the catalog tables, never hardcoded. Case:
        // level-3 human fighter with leather_cap (head slot) equipped. With
        // the current tables that is Str 8+3·2=14, Vit 7+2·2=11, Int 3,
        // Wis 3, Agi 4+1·2=6, Luc 3+1·2=5 — leather_cap's only mod is +1
        // Def, which is not one of the six attributes.
        Character c = MakeCharacter(
            race: "human",
            classId: "fighter",
            level: 3,
            equipment: new CharacterEquipment(null, null, "leather_cap", null, null));

        ClassDef fighter = ClassTree.ById("fighter");
        ItemDef cap = ItemCatalog.ById("leather_cap");
        ClassGrowth human = Progression.RaceModifiers("human");
        Checks.NotNull(cap.Bonus, "leather_cap carries a bonus");

        CharacterAttributes expected = new(
            Str: fighter.Base.Str + fighter.Growth.Str * (3 - 1) + human.Str + cap.Bonus!.Str,
            Vit: fighter.Base.Vit + fighter.Growth.Vit * (3 - 1) + human.Vit + cap.Bonus!.Vit,
            Int: fighter.Base.Int + fighter.Growth.Int * (3 - 1) + human.Int + cap.Bonus!.Int,
            Wis: fighter.Base.Wis + fighter.Growth.Wis * (3 - 1) + human.Wis + cap.Bonus!.Wis,
            Agi: fighter.Base.Agi + fighter.Growth.Agi * (3 - 1) + human.Agi + cap.Bonus!.Agi,
            Luc: fighter.Base.Luc + fighter.Growth.Luc * (3 - 1) + human.Luc + cap.Bonus!.Luc);

        Checks.Equal(expected, Progression.Attributes(c),
            "Attributes = base + growth·(level−1) + race + equipment");

        // leather_cap has no attribute mods (its +1 Def is a derived-
        // parameter mod), so equipping it must not change the attribute
        // vector — and a null slot must contribute nothing either.
        Character bare = c with { Equipment = new CharacterEquipment(null, null, null, null, null) };
        Checks.Equal(Progression.Attributes(bare), Progression.Attributes(c),
            "an item with no attribute mods does not change Attributes");
    }

    private static void AttributesApplyRaceDeltasAndPropagateCatalogErrors()
    {
        // Same class/level/equipment, only the race varies: the §8.1 delta
        // shows up in the attribute vector.
        Character baseline = MakeCharacter(race: "human", classId: "mage", level: 5);
        CharacterAttributes h = Progression.Attributes(baseline);

        CharacterAttributes elf = Progression.Attributes(baseline with { Race = "elf" });
        Checks.True(elf.Int > h.Int, "elf Int > human Int at the same class/level");
        Checks.True(elf.Agi > h.Agi, "elf Agi > human Agi at the same class/level");
        Checks.Equal(h.Str, elf.Str, "elf does not change Str");

        CharacterAttributes dwarf = Progression.Attributes(baseline with { Race = "dwarf" });
        Checks.True(dwarf.Vit > h.Vit, "dwarf Vit > human Vit at the same class/level");
        Checks.Equal(h.Int, dwarf.Int, "dwarf does not change Int");

        CharacterAttributes halfling = Progression.Attributes(baseline with { Race = "halfling" });
        Checks.True(halfling.Agi > h.Agi, "halfling Agi > human Agi at the same class/level");
        Checks.True(halfling.Luc > h.Luc, "halfling Luc > human Luc at the same class/level");
        Checks.Equal(h.Wis, halfling.Wis, "halfling does not change Wis");

        // Unknown ClassId → ClassTree.ById's KeyNotFoundException.
        Checks.NotNull(Catch<KeyNotFoundException>(
            () => Progression.Attributes(baseline with { ClassId = "no_such_class" })),
            "unknown ClassId throws KeyNotFoundException");

        // Unknown equipment id → ItemCatalog.ById's KeyNotFoundException.
        Checks.NotNull(Catch<KeyNotFoundException>(
            () => Progression.Attributes(baseline with
                { Equipment = new CharacterEquipment("no_such_item", null, null, null, null) })),
            "unknown equipment id throws KeyNotFoundException");
    }

    private static void DeriveIsMonotone()
    {
        // Str→Atk: training_sword adds Str+1 (nothing else that feeds Atk)
        // — all else equal, Atk rises and Def (Vit/level-driven) stays put.
        Character bare = MakeCharacter(classId: "fighter", level: 3);
        Character sword = bare with
        {
            Equipment = new CharacterEquipment("training_sword", null, null, null, null),
        };
        DerivedStats bareStats = Progression.Derive(bare);
        DerivedStats swordStats = Progression.Derive(sword);
        Checks.True(swordStats.Atk > bareStats.Atk, "Atk rises with Str (training_sword equipped)");
        Checks.Equal(bareStats.Def, swordStats.Def, "a Str-only change leaves Def alone");

        // Vit→MaxHp: leather_armor adds Vit+1 (its +Def mod feeds nothing
        // in Attributes) — all else equal, MaxHp rises and Atk stays put.
        Character armor = bare with
        {
            Equipment = new CharacterEquipment(null, null, null, "leather_armor", null),
        };
        DerivedStats armorStats = Progression.Derive(armor);
        Checks.True(armorStats.MaxHp > bareStats.MaxHp, "MaxHp rises with Vit (leather_armor equipped)");
        Checks.Equal(bareStats.Atk, armorStats.Atk, "a Vit-only change leaves Atk alone");

        // Int→MDef: elf vs human at the same class/level/equipment — the elf
        // delta adds Int+2 (and Agi+1, which feeds neither MDef nor MaxHp),
        // so MDef isolates the Int term.
        Character mageHuman = MakeCharacter(race: "human", classId: "mage", level: 5);
        Character mageElf = mageHuman with { Race = "elf" };
        DerivedStats mh = Progression.Derive(mageHuman);
        DerivedStats me = Progression.Derive(mageElf);
        Checks.True(me.MDef > mh.MDef, "MDef rises with Int (elf vs human, same class/level)");
        Checks.Equal(mh.MaxHp, me.MaxHp, "an Int change leaves MaxHp alone");

        // Sanity sweep: every class at levels 1 and 50 yields positive pools
        // and non-negative combat parameters (invariant, no magic numbers).
        foreach (ClassDef def in ClassTree.All)
        {
            foreach (int level in new[] { 1, 50 })
            {
                DerivedStats d = Progression.Derive(MakeCharacter(classId: def.Id, level: level));
                string where = $"{def.Id}@{level}";
                Checks.True(d.Atk > 0, $"{where}: Atk > 0");
                Checks.True(d.Def >= 0, $"{where}: Def >= 0");
                Checks.True(d.MDef >= 0, $"{where}: MDef >= 0");
                Checks.True(d.Hit > 0, $"{where}: Hit > 0");
                Checks.True(d.Eva >= 0, $"{where}: Eva >= 0");
                Checks.True(d.Crt >= 0, $"{where}: Crt >= 0");
                Checks.True(d.MaxHp > 0, $"{where}: MaxHp > 0");
                Checks.True(d.MaxTp > 0, $"{where}: MaxTp > 0");
            }
        }
    }

    private static void EquipmentBonusRaisesAtk()
    {
        // training_sword (weapon slot): +Str/+Atk mods — equipping it must
        // raise both the attribute and the derived Atk (D6: equipment
        // enters the derivation through its attribute mods).
        Character bare = MakeCharacter(classId: "rogue", level: 4);
        Character armed = bare with
        {
            Equipment = new CharacterEquipment("training_sword", null, null, null, null),
        };

        CharacterAttributes bareAttrs = Progression.Attributes(bare);
        CharacterAttributes armedAttrs = Progression.Attributes(armed);
        DerivedStats bareStats = Progression.Derive(bare);
        DerivedStats armedStats = Progression.Derive(armed);

        Checks.True(armedAttrs.Str > bareAttrs.Str, "training_sword raises Str");
        Checks.True(armedStats.Atk > bareStats.Atk, "equipping training_sword raises Atk");
        Checks.Equal(bareStats.MaxHp, armedStats.MaxHp, "an Atk-only change leaves MaxHp alone");
    }

    private static void ExpCurveShape()
    {
        // Strictly increasing for levels 1..99 (round(40·level^2.2)).
        long previous = Progression.ExpToNext(1);
        Checks.True(previous > 0, "ExpToNext(1) > 0");
        for (int level = 2; level <= 99; level++)
        {
            long current = Progression.ExpToNext(level);
            Checks.True(current > previous, $"ExpToNext is strictly increasing at level {level}");
            previous = current;
        }

        // §8.3 anchor: Lv 24 → ~44,000 (the prototype's value); a bound,
        // never the exact rounded output (D7).
        Checks.Between(Progression.ExpToNext(24), 43000, 45000,
            "ExpToNext(24) anchor lies in [43000, 45000]");

        // Hard cap (§6.3): level ≥ 100 → 0.
        Checks.Equal(0L, Progression.ExpToNext(100), "ExpToNext(100) == 0 (hard cap)");
        Checks.Equal(0L, Progression.ExpToNext(250), "ExpToNext above the cap is 0");

        // Level < 1 throws ArgumentException.
        Checks.NotNull(Catch<ArgumentException>(() => Progression.ExpToNext(0)),
            "ExpToNext(0) throws ArgumentException");
        Checks.NotNull(Catch<ArgumentException>(() => Progression.ExpToNext(-3)),
            "ExpToNext(-3) throws ArgumentException");
    }

    private static void GrantExpLevelsUp()
    {
        long t1 = Progression.ExpToNext(1);
        long t2 = Progression.ExpToNext(2);
        long t3 = Progression.ExpToNext(3);
        Checks.True(50 < t3, "precondition: a 50-exp remainder stays below ExpToNext(3)");

        Character c = MakeCharacter(level: 1);

        // Just below the first threshold: no level-up, exp accumulates.
        Character almost = Progression.GrantExp(c, t1 - 1);
        Checks.Equal(1, almost.Level, "granting threshold−1 does not level up");
        Checks.Equal(t1 - 1, almost.Exp, "granting threshold−1 accumulates exp");

        // Exactly the threshold: one level, exp resets by the threshold.
        Character one = Progression.GrantExp(c, t1);
        Checks.Equal(2, one.Level, "granting the threshold levels up once");
        Checks.Equal(0L, one.Exp, "the threshold is subtracted on level-up");

        // Two levels in one grant, with a remainder.
        Character two = Progression.GrantExp(c, t1 + t2 + 50);
        Checks.Equal(3, two.Level, "a single grant crosses two levels");
        Checks.Equal(50L, two.Exp, "the remainder after two level-ups is kept");

        // The same state via sequential grants (accumulation across calls).
        Character stepped = Progression.GrantExp(Progression.GrantExp(c, t1), t2 + 10);
        Checks.Equal(3, stepped.Level, "sequential grants accumulate to level 3");
        Checks.Equal(10L, stepped.Exp, "sequential grants keep the remainder");

        // Hp/Tp untouched (pool management is M2) and the input record is
        // unchanged — GrantExp returns a NEW character.
        Character withPools = c with { Hp = 27, Tp = 6 };
        Character leveled = Progression.GrantExp(withPools, t1 + t2 + 50);
        Checks.Equal(27, leveled.Hp, "Hp untouched by GrantExp");
        Checks.Equal(6, leveled.Tp, "Tp untouched by GrantExp");
        Checks.Equal(1, c.Level, "the input character is unchanged (level)");
        Checks.Equal(0L, c.Exp, "the input character is unchanged (exp)");

        // Zero amount returns an equal character; negative amount throws.
        Checks.Equal(c, Progression.GrantExp(c, 0), "a zero amount returns an equal character");
        Checks.NotNull(Catch<ArgumentException>(() => Progression.GrantExp(c, -1)),
            "a negative amount throws ArgumentException");
    }

    private static void GrantExpFreezesAtCap()
    {
        // A character already at the cap is unchanged by any grant (§6.3):
        // level stays 100, exp frozen.
        Character capped = MakeCharacter(level: 100, exp: 12345);
        Character granted = Progression.GrantExp(capped, 5000);
        Checks.Equal(100, granted.Level, "a level-100 character stays at 100");
        Checks.Equal(12345L, granted.Exp, "exp is frozen at the cap");
        Checks.Equal(capped, granted, "the whole record is unchanged at the cap");

        // Crossing INTO the cap: level 99 + ExpToNext(99) + 7 → level 100
        // with the 7 kept; further grants stay frozen there.
        Character nearly = MakeCharacter(level: 99);
        Character atCap = Progression.GrantExp(nearly, Progression.ExpToNext(99) + 7);
        Checks.Equal(100, atCap.Level, "level 99 reaches the cap with one threshold");
        Checks.Equal(7L, atCap.Exp, "the overflow past the cap threshold is kept");
        Checks.Equal(atCap, Progression.GrantExp(atCap, 999),
            "grants after reaching the cap are frozen");
    }

    private static void OutputsAreDeterministic()
    {
        // Same input → equal output, run twice (records compare by value).
        Character c = MakeCharacter(
            race: "halfling",
            classId: "thief",
            level: 12,
            exp: 300,
            equipment: new CharacterEquipment(null, null, "leather_cap", "leather_armor", "copper_ring"));

        Checks.Equal(Progression.RaceModifiers("elf"), Progression.RaceModifiers("elf"),
            "RaceModifiers is deterministic");
        Checks.Equal(Progression.Attributes(c), Progression.Attributes(c),
            "Attributes is deterministic");
        Checks.Equal(Progression.Derive(c), Progression.Derive(c),
            "Derive is deterministic");
        Checks.Equal(Progression.GrantExp(c, 1000), Progression.GrantExp(c, 1000),
            "GrantExp is deterministic");

        // Independent but equal inputs give equal outputs.
        Character twin = MakeCharacter(
            race: "halfling",
            classId: "thief",
            level: 12,
            exp: 300,
            equipment: new CharacterEquipment(null, null, "leather_cap", "leather_armor", "copper_ring"));
        Checks.Equal(Progression.Attributes(c), Progression.Attributes(twin),
            "equal characters give equal Attributes");
        Checks.Equal(Progression.Derive(c), Progression.Derive(twin),
            "equal characters give equal Derive");

        // GrantExp never mutates its input (immutability under repeated use).
        Progression.GrantExp(c, 100000);
        Checks.Equal(12, c.Level, "GrantExp does not mutate the input (level)");
        Checks.Equal(300L, c.Exp, "GrantExp does not mutate the input (exp)");
    }

    /// <summary>
    /// A level-<paramref name="level"/> character with sane defaults for the
    /// formula tests (empty equipment unless given).
    /// </summary>
    private static Character MakeCharacter(
        string race = "human",
        string classId = "fighter",
        int level = 1,
        long exp = 0,
        CharacterEquipment? equipment = null) => new(
        Id: "char_test",
        Name: "Tester",
        Race: race,
        ClassId: classId,
        Level: level,
        Exp: exp,
        Hp: 20,
        Tp: 5,
        Equipment: equipment ?? new CharacterEquipment(null, null, null, null, null),
        Resistances: CharacterResistances.None,
        Duty: "neutral",
        Faith: "neutral");

    /// <summary>
    /// Runs <paramref name="action"/> and returns the caught
    /// <typeparamref name="T"/>, or null if nothing (or something else) was
    /// thrown — the caller's <see cref="Checks.NotNull"/> check fails with a
    /// useful message in that case.
    /// </summary>
    private static T? Catch<T>(Action action)
        where T : Exception
    {
        try
        {
            action();
            return null;
        }
        catch (T ex)
        {
            return ex;
        }
        catch
        {
            return null;
        }
    }
}
