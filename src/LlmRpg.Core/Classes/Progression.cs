using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Classes;

// Progression formulas (T1.4): everything design decision D6 keeps OUT of
// the persisted Character record — the six attributes, the derived combat
// parameters, the max HP/TP pools, the XP curve and level-ups — computed
// as PURE functions of the record (no stat drift on level-up). Attributes
// are class Base + Growth·(level−1) + race delta + equipment ItemBonus
// sums (spec §8.3); the derived combat parameters come from the ONE
// tunable constants block below (D7 — the combat design pass retunes
// them; M1 derivation consumes an item's six attribute mods, its Atk/Def
// mods stay placeholders for that pass). XP curve round(40·level^2.2)
// with the §8.3 anchor (Lv 24 → ~44k) and the level-100 hard cap (§6.3).
// T1.5's rolls and the T3.x combat engine consume these formulas.

/// <summary>
/// The six attributes (STR/VIT/INT/WIS/AGI/LUC, spec §8.3) of a character —
/// computed by <see cref="Progression.Attributes"/> from class base +
/// growth·(level−1) + race + equipment; never persisted (D6).
/// </summary>
public record CharacterAttributes(int Str, int Vit, int Int, int Wis, int Agi, int Luc);

/// <summary>
/// The derived combat parameters and pools (spec §8.3) — ATK, DEF, M.DEF,
/// HIT, EVA, CRT plus the max HP/TP pools — computed by
/// <see cref="Progression.Derive"/> from the attributes and the level;
/// never persisted (D6). Every coefficient is a tunable placeholder (D7).
/// </summary>
public record DerivedStats(int Atk, int Def, int MDef, int Hit, int Eva, int Crt,
    int MaxHp, int MaxTp);

/// <summary>
/// The progression formulas (T1.4; spec §8.3 / §6.3): race stat modifiers,
/// attribute derivation, derived combat parameters, the XP curve and
/// level-ups — all pure functions of the persisted <see cref="Character"/>
/// record (D6: nothing computed here is stored on the character). T1.5's
/// rolls and the T3.x combat engine consume them; every coefficient is a
/// tunable placeholder (D7), collected in the constants block below.
/// </summary>
public static class Progression
{
    // ═══ Tunable placeholder constants (D7) ═══════════════════════════════
    // ONE block for the combat design pass (docs/design/combat.md, before
    // M5) to retune: every coefficient of the Derive formulas and the XP
    // curve lives here — no magic number appears anywhere else in the file.

    // Atk = Str·AtkStrWeight + Level·AtkLevelWeight.
    private const int AtkStrWeight = 2;    // STR contribution to ATK
    private const int AtkLevelWeight = 1;  // level contribution to ATK

    // Def = Vit·DefVitWeight + Level / DefLevelDivisor (integer division).
    private const int DefVitWeight = 1;    // VIT contribution to DEF
    private const int DefLevelDivisor = 2; // level contribution (divisor)

    // MDef = Int·MDefIntWeight + Wis·MDefWisWeight.
    private const int MDefIntWeight = 1;   // INT contribution to M.DEF
    private const int MDefWisWeight = 1;   // WIS contribution to M.DEF

    // Hit = HitBase + Agi·HitAgiWeight.
    private const int HitBase = 50;        // flat hit base
    private const int HitAgiWeight = 1;    // AGI contribution to HIT

    // Eva = Agi·EvaAgiWeight + Luc·EvaLucWeight.
    private const int EvaAgiWeight = 1;    // AGI contribution to EVA
    private const int EvaLucWeight = 1;    // LUC contribution to EVA

    // Crt = Luc·CrtLucWeight.
    private const int CrtLucWeight = 2;    // LUC contribution to CRT

    // MaxHp = MaxHpBase + Vit·MaxHpVitWeight + Level·MaxHpLevelWeight.
    private const int MaxHpBase = 10;        // flat HP base
    private const int MaxHpVitWeight = 4;    // VIT contribution to max HP
    private const int MaxHpLevelWeight = 2;  // level contribution to max HP

    // MaxTp = MaxTpBase + Int·MaxTpIntWeight + Wis·MaxTpWisWeight.
    private const int MaxTpBase = 4;        // flat TP base
    private const int MaxTpIntWeight = 1;   // INT contribution to max TP
    private const int MaxTpWisWeight = 1;   // WIS contribution to max TP

    // XP curve: ExpToNext(level) = round(ExpBase·level^ExpExponent) for
    // 1 ≤ level < LevelCap — matches the §8.3 anchor (Lv 24 → ~43.5k, the
    // prototype's 44,000). LevelCap is the hard character cap (§6.3); at
    // or above it ExpToNext is 0 (no further levels to buy).
    private const double ExpBase = 40.0;     // curve coefficient
    private const double ExpExponent = 2.2;  // curve exponent
    private const int LevelCap = 100;        // hard character cap

    /// <summary>
    /// The §8.1 race stat modifiers, shaped as a <see cref="ClassGrowth"/>
    /// delta: human all-zero (the balanced baseline), elf INT+2/AGI+1,
    /// dwarf VIT+2, halfling AGI+2/LUC+1 (tunable, D7).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="race"/> is not one of human/elf/dwarf/halfling — the
    /// message names it (same convention as <c>StartingRoster.BaseStats</c>).
    /// </exception>
    public static ClassGrowth RaceModifiers(string race)
    {
        ThemePack pack = ThemePackRegistry.Current;
        if (pack.RacesById.TryGetValue(race, out RaceDef? def))
        {
            return def.Modifiers;
        }

        throw new ArgumentException($"Unknown race '{race}'.", nameof(race));
    }

    /// <summary>
    /// The six attributes (spec §8.3): <c>ClassDef.Base + Growth·(level−1) +
    /// race delta + equipment ItemBonus sums</c> over the five slots (a null
    /// slot is empty and contributes nothing; a non-equipment item's null
    /// Bonus likewise adds nothing). Pure function of the record (D6) — no
    /// stat drift on level-up.
    /// </summary>
    /// <exception cref="KeyNotFoundException">
    /// Unknown <c>ClassId</c> (<see cref="ClassTree.ById"/>) or unknown
    /// equipment id (<see cref="ItemCatalog.ById"/>) — the catalog's own
    /// exception propagates.
    /// </exception>
    public static CharacterAttributes Attributes(Character c)
    {
        ClassDef def = ClassTree.ById(c.ClassId);
        ClassGrowth race = RaceModifiers(c.Race);
        ClassGrowth gear = EquipmentAttributeBonus(c.Equipment);
        CharacterStatBonus allocated = c.StatBonus ?? CharacterStatBonus.Zero;
        int grown = c.Level - 1; // growth applies from level 2 onward

        return new CharacterAttributes(
            Str: def.Base.Str + def.Growth.Str * grown + race.Str + gear.Str + allocated.Str,
            Vit: def.Base.Vit + def.Growth.Vit * grown + race.Vit + gear.Vit + allocated.Vit,
            Int: def.Base.Int + def.Growth.Int * grown + race.Int + gear.Int + allocated.Int,
            Wis: def.Base.Wis + def.Growth.Wis * grown + race.Wis + gear.Wis + allocated.Wis,
            Agi: def.Base.Agi + def.Growth.Agi * grown + race.Agi + gear.Agi + allocated.Agi,
            Luc: def.Base.Luc + def.Growth.Luc * grown + race.Luc + gear.Luc + allocated.Luc);
    }

    /// <summary>
    /// The derived combat parameters and pools (spec §8.3): placeholder
    /// formulas fed by the ONE tunable constants block above (D7 — the
    /// combat design pass retunes them). T3.1's <c>Combatant.FromCharacter</c>
    /// consumes these.
    /// </summary>
    /// <exception cref="KeyNotFoundException">
    /// Unknown class/equipment id — <see cref="Attributes"/>' catalog
    /// exceptions propagate.
    /// </exception>
    public static DerivedStats Derive(Character c)
    {
        CharacterAttributes a = Attributes(c);
        int level = c.Level;

        return new DerivedStats(
            Atk: a.Str * AtkStrWeight + level * AtkLevelWeight,
            Def: a.Vit * DefVitWeight + level / DefLevelDivisor,
            MDef: a.Int * MDefIntWeight + a.Wis * MDefWisWeight,
            Hit: HitBase + a.Agi * HitAgiWeight,
            Eva: a.Agi * EvaAgiWeight + a.Luc * EvaLucWeight,
            Crt: a.Luc * CrtLucWeight,
            MaxHp: MaxHpBase + a.Vit * MaxHpVitWeight + level * MaxHpLevelWeight,
            MaxTp: MaxTpBase + a.Int * MaxTpIntWeight + a.Wis * MaxTpWisWeight);
    }

    /// <summary>
    /// XP needed to advance FROM <paramref name="level"/>:
    /// <c>round(40·level^2.2)</c> (spec §8.3 — fits the prototype's
    /// Lv 24 → 44,000 anchor), or 0 at/above the level-100 hard cap
    /// (§6.3 — no further levels to buy).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="level"/> &lt; 1.</exception>
    public static long ExpToNext(int level)
    {
        if (level < 1)
        {
            throw new ArgumentException($"Level must be ≥ 1, got {level}.", nameof(level));
        }

        return level >= LevelCap
            ? 0 // hard cap: nothing more to earn (§6.3)
            : (int)Math.Round(ExpBase * Math.Pow(level, ExpExponent));
    }

    /// <summary>
    /// Adds <paramref name="amount"/> XP and resolves level-ups: while
    /// <c>Exp ≥ ExpToNext(Level) &amp;&amp; Level &lt; 100</c>, level++ and
    /// subtract the threshold (multi-level safe). At the cap (level 100) the
    /// character is unchanged — exp frozen (§6.3). Returns a NEW
    /// <see cref="Character"/>; Hp/Tp are untouched (pool management is M2).
    /// A zero amount returns an equal character.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="amount"/> is negative — XP is never subtracted here
    /// (penalties belong to the reward side, D8/D9).
    /// </exception>
    public static Character GrantExp(Character c, long amount)
    {
        if (amount < 0)
        {
            throw new ArgumentException($"Exp amount must be ≥ 0, got {amount}.", nameof(amount));
        }

        int level = c.Level;
        long exp = c.Exp;

        // At (or above) the hard cap exp is frozen — the record comes back
        // unchanged. Below it, accumulate and resolve level-ups. The cap
        // guard comes first: ExpToNext(100) is 0, so an unguarded comparison
        // against it would loop forever.
        if (level < LevelCap)
        {
            exp += amount;
            while (level < LevelCap)
            {
                long threshold = ExpToNext(level);
                if (exp < threshold)
                {
                    break;
                }

                exp -= threshold;
                level++;
            }
        }

        return c with { Level = level, Exp = exp };
    }

    /// <summary>
    /// Sums the six attribute mods of every equipped item (the five §8.3
    /// slots). A null (empty) slot and a non-equipment item (null Bonus)
    /// contribute nothing; an unknown id throws <see cref="ItemCatalog.ById"/>'s
    /// <see cref="KeyNotFoundException"/>.
    /// </summary>
    private static ClassGrowth EquipmentAttributeBonus(CharacterEquipment equipment)
    {
        string?[] slots =
        [
            equipment.Weapon, equipment.Shield, equipment.Head,
            equipment.Armor, equipment.Accessory,
        ];

        List<ItemBonus> bonuses = [];
        foreach (string? slot in slots)
        {
            if (slot is null)
            {
                continue; // empty slot — no bonus
            }

            ItemDef item = ItemCatalog.ById(slot); // unknown ids throw KeyNotFoundException
            ItemBonus? bonus = item.Bonus;
            if (bonus is not null)
            {
                bonuses.Add(bonus); // non-equipment items carry no stat mods
            }
        }

        return new ClassGrowth(
            Str: bonuses.Sum(b => b.Str),
            Vit: bonuses.Sum(b => b.Vit),
            Int: bonuses.Sum(b => b.Int),
            Wis: bonuses.Sum(b => b.Wis),
            Agi: bonuses.Sum(b => b.Agi),
            Luc: bonuses.Sum(b => b.Luc));
    }
}
