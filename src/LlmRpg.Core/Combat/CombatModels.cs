using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Combat;

// Combatants (T3.1, spec §9 / design decisions D1/D6/D7): the data and
// combatant layer under the M1 combat skeleton. A Combatant is ONE battle
// participant — a player character projected from the persisted Character
// record (Progression T1.4 supplies the derived combat parameters; the
// current pools are clamped to the derived maxes) or a monster/boss built
// by MonsterStats from the theme band archetype vectors (D3). M1 ships the
// engine STRUCTURE (initiative, action resolution, outcomes, rewards — D1)
// with placeholder formulas; the detailed mechanics (damage formulas,
// status effects, skill/spell tables, the TP economy) are deferred to the
// combat design pass before M5 (§9 note). Nothing here is persisted (D6):
// combatants are ephemeral battle projections of the party roster and the
// catalogs.

/// <summary>
/// One combat participant of a battle (spec §9, T3.1): a player character
/// (projected from the persisted <see cref="Character"/> by
/// <see cref="FromCharacter"/>) or a monster/boss (built by
/// <see cref="MonsterStats"/>). <see cref="IsPlayer"/> marks party members
/// and <see cref="IsBoss"/> the single-elite boss combatant (D3);
/// <see cref="Hp"/>/<see cref="Tp"/> are the current pools (characters are
/// clamped to the derived maxes; monsters spawn full),
/// <see cref="MaxHp"/>/<see cref="MaxTp"/> the pools themselves;
/// <see cref="Agi"/> nudges the initiative turn order (§9), and
/// Atk/Def/MDef/Hit/Eva/Crt are the derived combat parameters;
/// <see cref="Resistances"/> the eight §8.3 axes; <see cref="ClassId"/>/
/// <see cref="Level"/> the class identity the ability table gates on (M5
/// T2.1 — monsters/bosses leave them at their defaults null / 0). Every
/// field is raw combat state for the T3.2 engine skeleton (D1) — the
/// detailed mechanics live in <see cref="CombatEngine"/>/
/// <see cref="StatusEffects"/>, and every number is a tunable placeholder
/// downstream (D7). Records compare by value, so combatant projections are
/// deterministic.
/// </summary>
/// <param name="ClassId">The <see cref="ClassTree"/> class id for players; null for monsters/bosses.</param>
/// <param name="Level">The character level (ability MinLevel gate); 0 for monsters/bosses.</param>
/// <param name="AffixId1">
/// The first carried affix's snake_case id (M7 T2.4; spec §15.9), or null
/// for an unmodified combatant. The battle-prep roll stores the rolled ids
/// here (max stack 2 — <see cref="Affixes"/>'s stacking cap) so the engine
/// can consume the behavioral/passive descriptors; the ids are a
/// value-comparable carrier (strings compare by value, so two same-seed
/// runs compare equal) and are never persisted.
/// </param>
/// <param name="AffixId2">The second carried affix's id when the stack carries two distinct affixes, else null.</param>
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
    /// <summary>
    /// Projects a persisted <see cref="Character"/> into its battle
    /// projection: <see cref="Progression.Attributes"/> supplies AGI
    /// (initiative, §9) and <see cref="Progression.Derive"/> the derived
    /// combat parameters and the max pools; the current Hp/Tp are clamped
    /// to the derived maxes (a character never enters battle above its
    /// pools); Id/Name/ClassId/Level/Resistances carry over as-is.
    /// Deterministic — the same character always yields an equal combatant
    /// (records compare by value).
    /// </summary>
    /// <param name="c">The persisted character to project.</param>
    /// <returns>The player combatant (<see cref="IsPlayer"/> = true, <see cref="IsBoss"/> = false).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="c"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">
    /// Unknown class/equipment id — <see cref="Progression"/>'s catalog
    /// exceptions propagate.
    /// </exception>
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