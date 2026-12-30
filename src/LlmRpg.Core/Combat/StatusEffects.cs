using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Combat;

// Status effects + the skill/spell ability table (M5 T2.1; docs/design/
// combat.md §3/§5). Statuses are ENGINE-INTERNAL per-combatant state (the
// engine/session keeps an ActiveStatus list per working index — never on
// Combatant, never persisted, cleared at battle end and when a combatant
// dies). The vocabulary is fixed (Stun / Freeze / Burn / Poison / Curse)
// with the durations, DoT percentages, Curse multiplier and resist cap in
// the ONE constants block below. The 27 AbilityDef rows mirror the 27
// ClassTree SkillDefs exactly (same Id/Name/MinLevel/TpCost) and are the
// single resolution table the engine and BattleSession share; arcane
// spells carry Element = null (no elemental resistance axis — §2).

/// <summary>
/// The fixed status-effect vocabulary (M5 T2.1; docs/design/combat.md §3):
/// <see cref="Stun"/> and <see cref="Freeze"/> skip the afflicted actor's
/// next turn (Freeze also zeros its Eva in hit rolls), <see cref="Burn"/>
/// and <see cref="Poison"/> deal turn-start damage-over-time ticks, and
/// <see cref="Curse"/> reduces the afflicted actor's effective Atk/Def/MDef
/// by <see cref="StatusEffects.CurseStatMultiplier"/>. The enum order is the
/// order <see cref="BattleSession.StatusesOf"/> reports active statuses in.
/// </summary>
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

/// <summary>
/// One active status on a combatant (M5 T2.1; docs/design/combat.md §3):
/// the <see cref="Kind"/> and the number of the afflicted actor's turns it
/// remains active. Engine-internal battle state — never stored on
/// <see cref="Combatant"/>, never persisted.
/// </summary>
/// <param name="Kind">The status effect kind.</param>
/// <param name="RemainingTurns">Turns of the afflicted actor remaining (≤ 0 means expired).</param>
public record ActiveStatus(StatusEffectKind Kind, int RemainingTurns);

/// <summary>
/// The status-effect rules and constants block (M5 T2.1; docs/design/
/// combat.md §3): the single source of durations, DoT percentages, the
/// Curse multiplier and the status-resistance cap, plus the pure helpers
/// the engine consumes (<see cref="TickDamage"/>,
/// <see cref="ApplicationChance"/>, <see cref="CurseModifier"/>,
/// <see cref="ResistAxis"/>, <see cref="Duration"/>).
/// </summary>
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

    /// <summary>
    /// The duration (turns of the afflicted actor) of <paramref name="kind"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The kind is not one of the five vocabulary members.</exception>
    public static int Duration(StatusEffectKind kind) => kind switch
    {
        StatusEffectKind.Stun => StunDuration,
        StatusEffectKind.Freeze => FreezeDuration,
        StatusEffectKind.Burn => BurnDuration,
        StatusEffectKind.Poison => PoisonDuration,
        StatusEffectKind.Curse => CurseDuration,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), $"Unknown status effect kind '{kind}'."),
    };

    /// <summary>
    /// The turn-start damage of a Burn/Poison tick: <c>max(1, round(MaxHp ×
    /// percent / 100, AwayFromZero))</c>. Non-tick kinds return 0.
    /// </summary>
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

    /// <summary>
    /// The application chance of a status: <c>baseChance × (1 −
    /// clamp(axisResist, 0, StatusResistCapPercent) / 100)</c>, clamped to
    /// [0, 1]. 100% base at 0 resist always applies; 90 resist caps at 10%
    /// of the base chance.
    /// </summary>
    public static double ApplicationChance(double baseChance, int axisResist)
    {
        double clampedResist = Math.Clamp(axisResist, 0, StatusResistCapPercent);
        double chance = baseChance * (1.0 - clampedResist / 100.0);
        return Math.Clamp(chance, 0.0, 1.0);
    }

    /// <summary>
    /// The effective stat under Curse: <c>round(stat × 0.75,
    /// AwayFromZero)</c>.
    /// </summary>
    public static int CurseModifier(int stat) =>
        (int)Math.Round(stat * CurseStatMultiplier, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The resistance value on the status's resist axis: Volt (Stun), Ice
    /// (Freeze), Fire (Burn), Dark (Curse); Poison has no axis (0). Negative
    /// values are allowed and clamped by <see cref="ApplicationChance"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="resistances"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The kind is not one of the five vocabulary members.</exception>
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

/// <summary>
/// One status application of an ability (docs/design/combat.md §3/§5): the
/// status <see cref="Kind"/> and its <see cref="BaseChance"/> (0..1) before
/// the target's axis resistance is applied.
/// </summary>
/// <param name="Kind">The status to apply.</param>
/// <param name="BaseChance">The base application chance (0..1) before resist mitigation.</param>
public record StatusApplication(StatusEffectKind Kind, double BaseChance);

/// <summary>
/// One row of the combat ability table (M5 T2.1; docs/design/combat.md §5):
/// the single resolution definition an ability id maps to, mirroring the
/// matching <see cref="SkillDef"/>'s Id/Name/MinLevel/TpCost.
/// </summary>
/// <param name="Id">Stable snake_case id (matches the <see cref="SkillDef"/> id).</param>
/// <param name="Name">Display name (matches the <see cref="SkillDef"/> name).</param>
/// <param name="Kind">Skill (physical) or Spell (magical/heal).</param>
/// <param name="MinLevel">Level gate (matches the <see cref="SkillDef"/> MinLevel).</param>
/// <param name="TpCost">TP deducted on use (matches the <see cref="SkillDef"/> TpCost).</param>
/// <param name="Target">Targeting mode.</param>
/// <param name="Effect">Primary effect.</param>
/// <param name="PowerPercent">Power as a percent (100 = full stat; 0 for Support).</param>
/// <param name="Element">Elemental axis ("fire"/"ice"/"volt"/"holy"/"dark") or null (arcane/physical/none).</param>
/// <param name="Hits">Sequential hit resolutions vs the same target (stop if it falls).</param>
/// <param name="CritBonusPoints">Crit chance bonus in percentage points (+25 = 0.25), capped at CritChanceCeil.</param>
/// <param name="Statuses">Status applications in list order (null = none).</param>
/// <param name="GrantGuard">Listed targets gain guard state (no TP gain).</param>
/// <param name="SelfGuard">The actor gains guard state (no TP gain).</param>
/// <param name="Cleanse">Removes all active statuses on each target.</param>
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

/// <summary>
/// The active theme pack's combat ability table (M5 T2.1; data-driven since
/// theme packs): every class skill maps to exactly one ability definition with
/// equal MinLevel and TpCost. <see cref="ForClass"/> returns the class's
/// abilities whose MinLevel is met, in <see cref="ClassDef.Skills"/> order.
/// </summary>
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
