using LlmRpg.Core.Models;

namespace LlmRpg.Core.Classes;

// Class change (T2.2, M2 Phase 2 — plan docs/plans/m2.md §6, decision D11):
// the §8.2 class swap, validated via ClassTree.CanChangeTo at the
// character's CURRENT level (the branch-10 / elite-20 thresholds of §8.2 —
// they live in ClassTree, not here), returning a NEW Character carrying the
// new ClassId. Everything else is preserved (D11): Level/Exp, Equipment,
// Resistances, Duty/Faith — and Hp/Tp are clamped to the NEW class's
// MaxHp/MaxTp pools via Progression.Derive (D6: the pools are computed,
// never persisted). The clamp direction is min(old, newMax): a level-up-
// free change never HEALS (pools below the new max stay as-is), and a
// healthy character is capped DOWN when the new class's max is lower. PURE
// op: the input record survives untouched, and every throw fires BEFORE
// any result is built (the TownServices all-or-nothing convention).
//
// THROW CONVENTIONS (TownServices/InventoryOps precedent):
//   * null arguments throw ArgumentNullException (the codebase idiom).
//   * an unknown class id — current OR target — throws
//     KeyNotFoundException: ClassTree.CanChangeTo resolves BOTH ids via
//     ClassTree.ById, so the catalog's own exception propagates unchanged.
//   * a rejected transition (CanChangeTo false: below threshold, wrong
//     parent, cross-line or same class) throws InvalidOperationException —
//     the codebase's state-violation type — naming both ids and the level.
//   * Progression.Derive's catalog exceptions (unknown equipment id)
//     propagate unchanged — the same gear rides into the new class (D11),
//     so its ids must be valid ItemCatalog entries.

/// <summary>
/// The pure class-change op (T2.2; spec §8.2 thresholds, decision D11):
/// swaps a character's class id, validated by <see cref="ClassTree.CanChangeTo"/>
/// at the character's current level. Returns a NEW <see cref="Character"/>
/// with the new class and Level/Exp/Equipment/Resistances/Duty/Faith
/// preserved, Hp/Tp clamped to the new class's derived pools — never healed
/// above them. See the file header for the throw conventions.
/// </summary>
public static class ClassChange
{
    /// <summary>
    /// Changes <paramref name="c"/>'s class to <paramref name="targetClassId"/>
    /// (D11): returns a NEW character — same Id/Name/Race/Level/Exp/
    /// Equipment/Resistances/Duty/Faith, the new ClassId, and Hp/Tp clamped
    /// to the new class's MaxHp/MaxTp from <see cref="Progression.Derive"/>
    /// (min(old, newMax): the change never heals, and a lower new max caps
    /// down). The input record is untouched.
    /// </summary>
    /// <param name="c">The character whose class changes.</param>
    /// <param name="targetClassId">
    /// The target class id — must be a direct child of <c>c.ClassId</c> in
    /// the §8.2 tree, reached at <c>c.Level</c>.
    /// </param>
    /// <returns>
    /// A new character with the target class and the clamped pools.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="c"/> or <paramref name="targetClassId"/> is null.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// Unknown current or target class id (<see cref="ClassTree.ById"/>) or
    /// unknown equipment id (<see cref="Progression.Derive"/>) — the
    /// catalog's own exception propagates.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The transition is rejected (<see cref="ClassTree.CanChangeTo"/>
    /// false: below threshold, wrong parent, cross-line or same class) — the
    /// message names both ids and the level.
    /// </exception>
    public static Character Change(Character c, string targetClassId)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(targetClassId);

        // Validate FIRST (all-or-nothing): CanChangeTo resolves both ids
        // through ClassTree.ById — an unknown id throws KeyNotFoundException
        // before anything is built — and gates the transition on the
        // character's current level against the target's §8.2 threshold.
        if (!ClassTree.CanChangeTo(c.ClassId, targetClassId, c.Level))
        {
            throw new InvalidOperationException(
                $"Cannot change class '{c.ClassId}' -> '{targetClassId}' at level {c.Level}.");
        }

        // Everything but the class id and the pools is preserved (D11); the
        // pools clamp to the NEW class's derived maxima — min(old, newMax):
        // never heals, caps down when the new max is lower. Derive runs on
        // the post-change state: the same equipment rides along (D11).
        Character changed = c with { ClassId = targetClassId };
        DerivedStats stats = Progression.Derive(changed);
        return changed with
        {
            Hp = Math.Min(changed.Hp, stats.MaxHp),
            Tp = Math.Min(changed.Tp, stats.MaxTp),
        };
    }
}
