using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Combat;

// Status effects and the skill/spell ability table. Statuses are
// engine-internal per-combatant state — never on Combatant, never
// persisted, cleared at battle end and on death. Ability rows mirror
// ClassTree SkillDefs; arcane spells carry Element = null.

/// <summary>Status vocabulary: Stun/Freeze skip the next turn (Freeze also zeros Eva), Burn/Poison tick at turn start, Curse reduces Atk/Def/MDef. Enum order is the report order.</summary>
public enum StatusEffectKind
{
    /// <summary>Skips the next turn; resist axis Volt.</summary>
    Stun,

    /// <summary>Skips the next turn and treats Eva as 0 while active; resist axis Ice.</summary>
    Freeze,

    /// <summary>Turn-start tick: 5% MaxHp (min 1) for 3 turns; resist axis Fire.</summary>
    Burn,

    /// <summary>Turn-start tick: 4% MaxHp (min 1) for 4 turns; no resist axis.</summary>
    Poison,

    /// <summary>Effective Atk/Def/MDef × 0.75 for 3 turns; resist axis Dark.</summary>
    Curse,
}

/// <summary>One active status: its kind and remaining turns of the afflicted actor (<= 0 means expired). Engine-internal, never persisted.</summary>
public record ActiveStatus(StatusEffectKind Kind, int RemainingTurns);

/// <summary>Status durations, DoT percentages, Curse multiplier, resist cap, and the pure helpers the engine consumes.</summary>
public static class StatusEffects
{
    /// <summary>Stun lasts 1 turn of the afflicted actor.</summary>
    public const int StunDuration = 1;

    /// <summary>Freeze lasts 1 turn of the afflicted actor.</summary>
    public const int FreezeDuration = 1;

    /// <summary>Burn lasts 3 turns of the afflicted actor.</summary>
    public const int BurnDuration = 3;

    /// <summary>Poison lasts 4 turns of the afflicted actor.</summary>
    public const int PoisonDuration = 4;

    /// <summary>Curse lasts 3 turns of the afflicted actor.</summary>
    public const int CurseDuration = 3;

    /// <summary>Burn tick: 5% of MaxHp (rounded away from zero, min 1).</summary>
    public const int BurnTickPercent = 5;

    /// <summary>Poison tick: 4% of MaxHp (rounded away from zero, min 1).</summary>
    public const int PoisonTickPercent = 4;

    /// <summary>Curse multiplies effective Atk/Def/MDef by 0.75 (rounded away from zero).</summary>
    public const double CurseStatMultiplier = 0.75;

    /// <summary>Status-resistance mitigation caps at 90% (chance can never fall below 10% of base).</summary>
    public const int StatusResistCapPercent = 90;

    /// <summary>Duration in turns of the afflicted actor.</summary>
    public static int Duration(StatusEffectKind kind) => kind switch
    {
        StatusEffectKind.Stun => StunDuration,
        StatusEffectKind.Freeze => FreezeDuration,
        StatusEffectKind.Burn => BurnDuration,
        StatusEffectKind.Poison => PoisonDuration,
        StatusEffectKind.Curse => CurseDuration,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), $"Unknown status effect kind '{kind}'."),
    };

    /// <summary>Turn-start tick damage for Burn/Poison: max(1, percent of MaxHp, away from zero); 0 for other kinds.</summary>
    public static int TickDamage(int maxHp, StatusEffectKind kind)
    {
        double percent = kind switch
        {
            StatusEffectKind.Burn => BurnTickPercent,
            StatusEffectKind.Poison => PoisonTickPercent,
            _ => 0,
        };

        if (percent <= 0)
        {
            return 0;
        }

        return Math.Max(1, (int)Math.Round(maxHp * percent / 100.0, MidpointRounding.AwayFromZero));
    }

    /// <summary>Application chance: baseChance reduced by clamped axis resist (capped at 90%), clamped to [0, 1].</summary>
    public static double ApplicationChance(double baseChance, int axisResist)
    {
        double clampedResist = Math.Clamp(axisResist, 0, StatusResistCapPercent);
        double chance = baseChance * (1.0 - clampedResist / 100.0);
        return Math.Clamp(chance, 0.0, 1.0);
    }

    /// <summary>Effective stat under Curse: stat x 0.75, away from zero.</summary>
    public static int CurseModifier(int stat) =>
        (int)Math.Round(stat * CurseStatMultiplier, MidpointRounding.AwayFromZero);

    /// <summary>Resistance on the status's axis (Volt/Ice/Fire/Dark); Poison has none (0).</summary>
    public static int ResistAxis(StatusEffectKind kind, CharacterResistances resistances)
    {
        ArgumentNullException.ThrowIfNull(resistances);
        return kind switch
        {
            StatusEffectKind.Stun => resistances.Volt,
            StatusEffectKind.Freeze => resistances.Ice,
            StatusEffectKind.Burn => resistances.Fire,
            StatusEffectKind.Poison => 0,
            StatusEffectKind.Curse => resistances.Dark,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), $"Unknown status effect kind '{kind}'."),
        };
    }
}

/// <summary>Whether an ability is a martial Skill or a Spell (docs/design/combat.md §5).</summary>
public enum AbilityKind
{
    /// <summary>A martial skill — physical damage pipeline.</summary>
    Skill,

    /// <summary>A spell — magical damage pipeline (MDef power) or heal.</summary>
    Spell,
}

/// <summary>The targeting mode of an ability (docs/design/combat.md §5).</summary>
public enum AbilityTarget
{
    /// <summary>One living enemy (TargetId, or seeded re-pick fallback).</summary>
    Enemy,

    /// <summary>One living party member (TargetId, or the actor itself with no RNG draw).</summary>
    Ally,

    /// <summary>The acting combatant itself.</summary>
    Self,

    /// <summary>Every living enemy at action start, in input order.</summary>
    AllEnemies,

    /// <summary>Every living party member at action start, in input order.</summary>
    AllAllies,
}

/// <summary>The primary effect of an ability (docs/design/combat.md §5).</summary>
public enum AbilityEffect
{
    /// <summary>Damaging strike(s) through the physical or magical pipeline.</summary>
    Damage,

    /// <summary>Healing spell (MDef-scaled, never draws RNG).</summary>
    Heal,

    /// <summary>Support only (statuses/guards/cleanse — no direct damage or heal).</summary>
    Support,
}

/// <summary>One status application: kind and base chance before resist.</summary>
public record StatusApplication(StatusEffectKind Kind, double BaseChance);

/// <summary>One ability definition, mirroring the matching SkillDef's Id/Name/MinLevel/TpCost.</summary>
public record AbilityDef(
    string Id,
    string Name,
    AbilityKind Kind,
    int MinLevel,
    int TpCost,
    AbilityTarget Target,
    AbilityEffect Effect,
    int PowerPercent,
    string? Element,
    int Hits = 1,
    int CritBonusPoints = 0,
    IReadOnlyList<StatusApplication>? Statuses = null,
    bool GrantGuard = false,
    bool SelfGuard = false,
    bool Cleanse = false);

/// <summary>The active theme pack's ability table. ForClass returns the class's abilities whose MinLevel is met, in SkillDef order.</summary>
public static class CombatAbilities
{
    /// <summary>All ability definitions of the active pack, in pack order.</summary>
    public static IReadOnlyList<AbilityDef> All => LlmRpg.Core.Themes.ThemePackRegistry.Current.Abilities;

    /// <summary>Looks up an ability by id (null/unknown → null).</summary>
    public static AbilityDef? Find(string? id)
    {
        LlmRpg.Core.Themes.ThemePack pack = LlmRpg.Core.Themes.ThemePackRegistry.Current;
        return id is not null && pack.AbilitiesById.TryGetValue(id, out AbilityDef? ability) ? ability : null;
    }

    /// <summary>The abilities of <paramref name="classId"/> whose MinLevel ≤ level.</summary>
    public static IReadOnlyList<AbilityDef> ForClass(string classId, int level)
    {
        ClassDef classDef = ClassTree.ById(classId);
        List<AbilityDef> abilities = [];
        foreach (SkillDef skill in classDef.Skills)
        {
            if (skill.MinLevel > level)
            {
                continue;
            }

            AbilityDef? ability = Find(skill.Id);
            if (ability is null)
            {
                throw new InvalidOperationException(
                    $"Class skill '{skill.Id}' of class '{classId}' has no ability definition.");
            }

            abilities.Add(ability);
        }

        return abilities;
    }
}
