using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Tests;

/// <summary>
/// T2.2 suite — class change (spec §8.2 thresholds, decision D11). Checks:
/// fighter→knight at level 10 succeeds (class id swapped, level/exp
/// preserved, Hp ≤ the new MaxHp); below-threshold (9), wrong-parent
/// (fencer→knight) and same-class transitions throw InvalidOperationException
/// naming both ids and the level; branch→elite at 20 succeeds; equipment,
/// resistances and the duty/faith alignments survive the change; the input
/// Character is unchanged; Hp/Tp clamp to min(old, newMax) via
/// Progression.Derive — a damaged character stays damaged, a healthy one is
/// capped down (swept over every base→branch and branch→elite transition of
/// the §8.2 tree); unknown class ids (current or target) propagate
/// KeyNotFoundException; null arguments throw ArgumentNullException; the op
/// is deterministic (same input → equal output).
/// </summary>
public static class ClassChangeTests
{
    /// <summary>
    /// The four §8.2 base lines with their two branches (table order) — the
    /// skeleton of the clamp sweep.
    /// </summary>
    private static readonly (string BaseId, string Branch1, string Branch2)[] Lines =
    [
        ("fighter", "fencer", "knight"),
        ("mage", "runemaster", "warlock"),
        ("acolyte", "cleric", "inquisitor"),
        ("rogue", "marksman", "thief"),
    ];

    public static void Run()
    {
        FighterToKnightAtTenSucceeds();
        BelowThresholdThrows();
        WrongParentThrows();
        BranchToEliteAtTwentySucceeds();
        PreservesEverythingButClassAndPools();
        InputIsUnchanged();
        ClampNeverHealsAndCapsDown();
        ClampSweepOverTheWholeTree();
        UnknownClassIdsThrow();
        SameClassThrows();
        NullArgumentsThrow();
        OutputsAreDeterministic();
    }

    private static void FighterToKnightAtTenSucceeds()
    {
        Character c = MakeCharacter(classId: "fighter", level: 10, exp: 1234, hp: 60, tp: 4);

        Character knight = ClassChange.Change(c, "knight");

        Checks.Equal("knight", knight.ClassId, "fighter→knight: class_id changed");
        Checks.Equal(10, knight.Level, "fighter→knight: level preserved");
        Checks.Equal(1234L, knight.Exp, "fighter→knight: exp preserved");
        Checks.True(
            knight.Hp <= Progression.Derive(knight).MaxHp,
            "fighter→knight: Hp ≤ the new class's MaxHp");
        Checks.True(
            knight.Tp <= Progression.Derive(knight).MaxTp,
            "fighter→knight: Tp ≤ the new class's MaxTp");
    }

    private static void BelowThresholdThrows()
    {
        // Branch threshold (§8.2): level 9 is below knight's MinLevel 10.
        Character tooYoung = MakeCharacter(classId: "fighter", level: 9);
        InvalidOperationException? ex = Catch<InvalidOperationException>(
            () => ClassChange.Change(tooYoung, "knight"));
        Checks.NotNull(ex, "fighter→knight at level 9 throws InvalidOperationException");
        Checks.True(ex!.Message.Contains("fighter", StringComparison.Ordinal),
            "the rejection message names the from id");
        Checks.True(ex.Message.Contains("knight", StringComparison.Ordinal),
            "the rejection message names the target id");
        Checks.True(ex.Message.Contains("9", StringComparison.Ordinal),
            "the rejection message names the level");

        // Elite threshold: level 19 is below duelist_sovereign's MinLevel 20.
        Checks.NotNull(
            Catch<InvalidOperationException>(() =>
                ClassChange.Change(MakeCharacter(classId: "fencer", level: 19), "duelist_sovereign")),
            "fencer→duelist_sovereign at level 19 throws InvalidOperationException");
    }

    private static void WrongParentThrows()
    {
        // fencer→knight: sibling branches — the target's ParentId is the
        // from id's PARENT, not the from id itself (CanChangeTo false at any
        // level ≥ 10).
        Character fencer = MakeCharacter(classId: "fencer", level: 15);
        InvalidOperationException? ex = Catch<InvalidOperationException>(
            () => ClassChange.Change(fencer, "knight"));
        Checks.NotNull(ex, "fencer→knight (wrong parent) throws InvalidOperationException");
        Checks.True(ex!.Message.Contains("fencer", StringComparison.Ordinal),
            "the wrong-parent message names the from id");
        Checks.True(ex.Message.Contains("knight", StringComparison.Ordinal),
            "the wrong-parent message names the target id");

        // Cross-line: mage→cleric is rejected the same way.
        Checks.NotNull(
            Catch<InvalidOperationException>(() =>
                ClassChange.Change(MakeCharacter(classId: "mage", level: 12), "cleric")),
            "mage→cleric (cross-line) throws InvalidOperationException");
    }

    private static void BranchToEliteAtTwentySucceeds()
    {
        Character c = MakeCharacter(classId: "knight", level: 20, exp: 5678, hp: 90, tp: 7);

        Character paladin = ClassChange.Change(c, "paladin");

        Checks.Equal("paladin", paladin.ClassId, "knight→paladin at 20: class_id changed");
        Checks.Equal(20, paladin.Level, "knight→paladin: level preserved");
        Checks.Equal(5678L, paladin.Exp, "knight→paladin: exp preserved");
        Checks.True(
            paladin.Hp <= Progression.Derive(paladin).MaxHp,
            "knight→paladin: Hp ≤ the new class's MaxHp");
    }

    private static void PreservesEverythingButClassAndPools()
    {
        // Real ItemCatalog ids in every slot (Progression.Derive resolves
        // them), a non-trivial resistance vector and both alignment axes.
        Character c = MakeCharacter(
            race: "elf",
            classId: "fighter",
            level: 10,
            exp: 4321,
            hp: 50,
            tp: 3,
            equipment: new CharacterEquipment(
                "training_sword", "wooden_shield", "leather_cap", "leather_armor", "copper_ring"),
            resistances: new CharacterResistances(1, 2, 3, 4, 5, 6, 7, 8),
            duty: "chaotic",
            faith: "dark");

        Character knight = ClassChange.Change(c, "knight");

        Checks.Equal("knight", knight.ClassId, "only the class id changes");
        Checks.Equal(c.Id, knight.Id, "Id preserved");
        Checks.Equal(c.Name, knight.Name, "Name preserved");
        Checks.Equal(c.Race, knight.Race, "Race preserved");
        Checks.Equal(c.Level, knight.Level, "Level preserved");
        Checks.Equal(c.Exp, knight.Exp, "Exp preserved");
        Checks.Equal(c.Equipment, knight.Equipment, "Equipment preserved (slots keep their ids)");
        Checks.Equal(c.Resistances, knight.Resistances, "Resistances preserved");
        Checks.Equal(c.Duty, knight.Duty, "Duty (alignment) preserved");
        Checks.Equal(c.Faith, knight.Faith, "Faith (alignment) preserved");
    }

    private static void InputIsUnchanged()
    {
        Character c = MakeCharacter(classId: "fighter", level: 10, exp: 1234, hp: 200, tp: 9);

        ClassChange.Change(c, "knight");

        // The op is pure: the input record survives untouched (records are
        // immutable, but the suite pins the no-mutation contract).
        Checks.Equal("fighter", c.ClassId, "the input ClassId is unchanged");
        Checks.Equal(10, c.Level, "the input level is unchanged");
        Checks.Equal(1234L, c.Exp, "the input exp is unchanged");
        Checks.Equal(200, c.Hp, "the input Hp is unchanged");
        Checks.Equal(9, c.Tp, "the input Tp is unchanged");
    }

    private static void ClampNeverHealsAndCapsDown()
    {
        // Never heals: a damaged character stays damaged — Hp/Tp below the
        // new max ride through unchanged, even though knight's pools are the
        // bigger ones.
        Character damaged = MakeCharacter(classId: "fighter", level: 10, exp: 500, hp: 1, tp: 0);
        Character knight = ClassChange.Change(damaged, "knight");
        Checks.Equal(1, knight.Hp, "a damaged Hp stays damaged (no heal on class change)");
        Checks.Equal(0, knight.Tp, "a drained Tp stays drained (no heal on class change)");
        Checks.True(
            knight.Hp <= Progression.Derive(knight).MaxHp,
            "the stayed-damaged Hp is still ≤ the new MaxHp");

        // Caps down: fighter (Vit-leaning) → fencer (AGI-leaning) — the new
        // class's MaxHp is LOWER, so a full-Hp fighter is capped to it. The
        // precondition pins the table SHAPE (both maxima computed from the
        // catalog via Derive — never a magic output).
        Character fighter = MakeCharacter(classId: "fighter", level: 10);
        int fighterMaxHp = Progression.Derive(fighter).MaxHp;
        Character fullFighter = fighter with { Hp = fighterMaxHp };

        Character fencer = ClassChange.Change(fullFighter, "fencer");
        int fencerMaxHp = Progression.Derive(fencer).MaxHp;
        Checks.True(fighterMaxHp > fencerMaxHp,
            "precondition: fencer's MaxHp < fighter's (Vit vs AGI lean)");
        Checks.Equal(fencerMaxHp, fencer.Hp, "a full Hp is capped down to the new max");
    }

    private static void ClampSweepOverTheWholeTree()
    {
        // Every base→branch (at 10) and branch→elite (at 20) transition of
        // the §8.2 tree: pools clamp to min(old, newMax) — the invariant,
        // recomputed from the catalog via Derive on the RESULT (never magic
        // outputs). Two pool profiles per transition: low (below both
        // maxima — stays) and high (above any max — caps down).
        foreach ((string baseId, string branch1, string branch2) in Lines)
        {
            foreach (string branchId in new[] { branch1, branch2 })
            {
                CheckClampInvariant(baseId, branchId, 10);

                ClassDef? elite = ClassTree.EliteOf(branchId);
                Checks.NotNull(elite, $"{branchId}: EliteOf returns its elite");
                if (elite is not null)
                {
                    CheckClampInvariant(branchId, elite.Id, 20);
                }
            }
        }
    }

    private static void CheckClampInvariant(string fromId, string toId, int level)
    {
        foreach ((int hp, int tp) in new[] { (1, 1), (9999, 9999) })
        {
            Character c = MakeCharacter(classId: fromId, level: level, exp: 777, hp: hp, tp: tp);

            Character changed = ClassChange.Change(c, toId);
            DerivedStats stats = Progression.Derive(changed);
            string where = $"{fromId}→{toId}@{level} (in Hp {hp}/Tp {tp})";

            Checks.Equal(toId, changed.ClassId, $"{where}: class_id changed");
            Checks.Equal(level, changed.Level, $"{where}: level preserved");
            Checks.Equal(777L, changed.Exp, $"{where}: exp preserved");
            Checks.Equal(
                Math.Min(hp, stats.MaxHp),
                changed.Hp,
                $"{where}: Hp == min(old, new MaxHp) — never heals, never exceeds");
            Checks.Equal(
                Math.Min(tp, stats.MaxTp),
                changed.Tp,
                $"{where}: Tp == min(old, new MaxTp) — never heals, never exceeds");
        }
    }

    private static void UnknownClassIdsThrow()
    {
        // Unknown TARGET id → ClassTree.ById's KeyNotFoundException.
        Character fighter = MakeCharacter(classId: "fighter", level: 10);
        Checks.NotNull(
            Catch<KeyNotFoundException>(() => ClassChange.Change(fighter, "no_such_class")),
            "an unknown target id throws KeyNotFoundException");

        // Unknown CURRENT id propagates too (CanChangeTo resolves both ids
        // via ById).
        Character bogus = MakeCharacter(classId: "no_such_class", level: 10);
        Checks.NotNull(
            Catch<KeyNotFoundException>(() => ClassChange.Change(bogus, "knight")),
            "an unknown current class id throws KeyNotFoundException");
    }

    private static void SameClassThrows()
    {
        // CanChangeTo rejects self-to-self (a class is not its own child),
        // so Change to the SAME id throws — the rejection message names both
        // ids and the level.
        Character fighter = MakeCharacter(classId: "fighter", level: 10);
        InvalidOperationException? ex = Catch<InvalidOperationException>(
            () => ClassChange.Change(fighter, "fighter"));
        Checks.NotNull(ex, "fighter→fighter (same class) throws InvalidOperationException");
        Checks.True(ex!.Message.Contains("fighter", StringComparison.Ordinal),
            "the same-class message names the id");
        Checks.True(ex.Message.Contains("10", StringComparison.Ordinal),
            "the same-class message names the level");
    }

    private static void NullArgumentsThrow()
    {
        Character fighter = MakeCharacter(classId: "fighter", level: 10);
        Checks.NotNull(
            Catch<ArgumentNullException>(() => ClassChange.Change(null!, "knight")),
            "a null character throws ArgumentNullException");
        Checks.NotNull(
            Catch<ArgumentNullException>(() => ClassChange.Change(fighter, null!)),
            "a null target id throws ArgumentNullException");
    }

    private static void OutputsAreDeterministic()
    {
        // Same input → equal output, run twice (records compare by value).
        Character c = MakeCharacter(
            classId: "rogue",
            level: 20,
            exp: 300,
            equipment: new CharacterEquipment(null, null, "leather_cap", "leather_armor", "copper_ring"));

        Character once = ClassChange.Change(c, "thief");
        Character twice = ClassChange.Change(c, "thief");
        Checks.Equal(once, twice, "Change is deterministic (same input → equal output)");

        // Independent but equal inputs give equal outputs.
        Character twin = MakeCharacter(
            classId: "rogue",
            level: 20,
            exp: 300,
            equipment: new CharacterEquipment(null, null, "leather_cap", "leather_armor", "copper_ring"));
        Checks.Equal(once, ClassChange.Change(twin, "thief"),
            "equal characters give equal Change outputs");
    }

    /// <summary>
    /// A level-<paramref name="level"/> character with sane defaults for the
    /// op tests (empty equipment unless given).
    /// </summary>
    private static Character MakeCharacter(
        string race = "human",
        string classId = "fighter",
        int level = 1,
        long exp = 0,
        int hp = 20,
        int tp = 5,
        CharacterEquipment? equipment = null,
        CharacterResistances? resistances = null,
        string duty = "neutral",
        string faith = "neutral") => new(
        Id: "char_test",
        Name: "Tester",
        Race: race,
        ClassId: classId,
        Level: level,
        Exp: exp,
        Hp: hp,
        Tp: tp,
        Equipment: equipment ?? new CharacterEquipment(null, null, null, null, null),
        Resistances: resistances ?? CharacterResistances.None,
        Duty: duty,
        Faith: faith);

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
