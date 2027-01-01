using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Combat;

/// <summary>One combat participant of a battle (spec §9): a player character (projected from the persisted Character by FromCharacter) or a monster/boss (built by MonsterStats).</summary>
public record Combatant(
    string Id,
    string Name,
    bool IsPlayer,
    bool IsBoss,
    int Hp,
    int Tp,
    int MaxHp,
    int MaxTp,
    int Agi,
    int Atk,
    int Def,
    int MDef,
    int Hit,
    int Eva,
    int Crt,
    CharacterResistances Resistances,
    string? ClassId = null,
    int Level = 0,
    string? AffixId1 = null,
    string? AffixId2 = null)
{
    /// <summary>Projects a persisted Character into its battle projection: Progression.Attributes supplies AGI (initiative, §9) and Progression.Derive the derived combat parameters and the max pools; the current Hp/Tp are clamped to the derived maxes (a character never enters battle above its pools); Id/Name/ClassId/Level/Resistances carry over as-is. Deterministic — the same character always yields an equal combatant (records compare by value).</summary>
    /// <exception cref="ArgumentNullException">c is null.</exception>
    /// <exception cref="KeyNotFoundException">Unknown class/equipment id — Progression's catalog exceptions propagate.</exception>
    public static Combatant FromCharacter(Character c)
    {
        ArgumentNullException.ThrowIfNull(c);

        CharacterAttributes attributes = Progression.Attributes(c);
        DerivedStats derived = Progression.Derive(c);

        return new Combatant(
            Id: c.Id,
            Name: c.Name,
            IsPlayer: true,
            IsBoss: false,
            Hp: Math.Min(c.Hp, derived.MaxHp),
            Tp: Math.Min(c.Tp, derived.MaxTp),
            MaxHp: derived.MaxHp,
            MaxTp: derived.MaxTp,
            Agi: attributes.Agi,
            Atk: derived.Atk,
            Def: derived.Def,
            MDef: derived.MDef,
            Hit: derived.Hit,
            Eva: derived.Eva,
            Crt: derived.Crt,
            Resistances: c.Resistances,
            ClassId: c.ClassId,
            Level: c.Level);
    }
}
