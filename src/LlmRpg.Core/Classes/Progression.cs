using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Classes;

/// <summary>The six attributes (STR/VIT/INT/WIS/AGI/LUC) of a character; computed, never persisted.</summary>
public record CharacterAttributes(int Str, int Vit, int Int, int Wis, int Agi, int Luc);

/// <summary>Derived combat parameters and max HP/TP pools; computed, never persisted.</summary>
public record DerivedStats(int Atk, int Def, int MDef, int Hit, int Eva, int Crt,
    int MaxHp, int MaxTp);

/// <summary>
/// Progression formulas as pure functions of the persisted
/// <see cref="Character"/> record — nothing computed here is stored.
/// </summary>
public static class Progression
{
    // All Derive / XP-curve coefficients live in this one tunable block.
    private const int AtkStrWeight = 2;
    private const int AtkLevelWeight = 1;

    private const int DefVitWeight = 1;
    private const int DefLevelDivisor = 2;

    private const int MDefIntWeight = 1;
    private const int MDefWisWeight = 1;

    private const int HitBase = 50;
    private const int HitAgiWeight = 1;

    private const int EvaAgiWeight = 1;
    private const int EvaLucWeight = 1;

    private const int CrtLucWeight = 2;

    private const int MaxHpBase = 10;
    private const int MaxHpVitWeight = 4;
    private const int MaxHpLevelWeight = 2;

    private const int MaxTpBase = 4;
    private const int MaxTpIntWeight = 1;
    private const int MaxTpWisWeight = 1;

    // ExpToNext(level) = round(ExpBase·level^ExpExponent) below LevelCap; 0 at/above it.
    private const double ExpBase = 40.0;
    private const double ExpExponent = 2.2;
    private const int LevelCap = 100;

    /// <summary>Race stat modifiers from the active pack, as a <see cref="ClassGrowth"/> delta.</summary>
    /// <exception cref="ArgumentException">Unknown <paramref name="race"/>.</exception>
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
    /// Class base + growth·(level−1) + race delta + equipment bonuses.
    /// Empty slots / null bonuses contribute nothing.
    /// </summary>
    /// <exception cref="KeyNotFoundException">Unknown class or equipment id.</exception>
    public static CharacterAttributes Attributes(Character c)
    {
        ClassDef def = ClassTree.ById(c.ClassId);
        ClassGrowth race = RaceModifiers(c.Race);
        ClassGrowth gear = EquipmentAttributeBonus(c.Equipment);
        CharacterStatBonus allocated = c.StatBonus ?? CharacterStatBonus.Zero;
        int grown = c.Level - 1;

        return new CharacterAttributes(
            Str: def.Base.Str + def.Growth.Str * grown + race.Str + gear.Str + allocated.Str,
            Vit: def.Base.Vit + def.Growth.Vit * grown + race.Vit + gear.Vit + allocated.Vit,
            Int: def.Base.Int + def.Growth.Int * grown + race.Int + gear.Int + allocated.Int,
            Wis: def.Base.Wis + def.Growth.Wis * grown + race.Wis + gear.Wis + allocated.Wis,
            Agi: def.Base.Agi + def.Growth.Agi * grown + race.Agi + gear.Agi + allocated.Agi,
            Luc: def.Base.Luc + def.Growth.Luc * grown + race.Luc + gear.Luc + allocated.Luc);
    }

    /// <summary>Derived combat parameters and pools from the tunable constants above.</summary>
    /// <exception cref="KeyNotFoundException">Unknown class/equipment id.</exception>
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

    /// <summary>XP needed to advance FROM <paramref name="level"/>; 0 at/above the level cap.</summary>
    /// <exception cref="ArgumentException"><paramref name="level"/> &lt; 1.</exception>
    public static long ExpToNext(int level)
    {
        if (level < 1)
        {
            throw new ArgumentException($"Level must be ≥ 1, got {level}.", nameof(level));
        }

        return level >= LevelCap
            ? 0
            : (int)Math.Round(ExpBase * Math.Pow(level, ExpExponent));
    }

    /// <summary>
    /// Adds XP and resolves (multi-level) level-ups, returning a new
    /// <see cref="Character"/> with Hp/Tp untouched. At the cap, exp is frozen.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="amount"/> is negative.</exception>
    public static Character GrantExp(Character c, long amount)
    {
        if (amount < 0)
        {
            throw new ArgumentException($"Exp amount must be ≥ 0, got {amount}.", nameof(amount));
        }

        int level = c.Level;
        long exp = c.Exp;

        // Cap guard first: ExpToNext(LevelCap) is 0, so an unguarded
        // comparison would loop forever; at the cap exp is frozen.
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

    /// <summary>Sums attribute mods of equipped items; empty slots and null bonuses contribute nothing.</summary>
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
                continue;
            }

            ItemDef item = ItemCatalog.ById(slot);
            ItemBonus? bonus = item.Bonus;
            if (bonus is not null)
            {
                bonuses.Add(bonus);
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
