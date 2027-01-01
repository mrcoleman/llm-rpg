using LlmRpg.Core.Models;

namespace LlmRpg.Core.Classes;

/// <summary>
/// Pure class-change op: returns a new <see cref="Character"/> with the new
/// class, everything else preserved, and Hp/Tp clamped (never healed) to the
/// new class's derived pools.
/// </summary>
public static class ClassChange
{
    /// <summary>
    /// Changes <paramref name="c"/>'s class to <paramref name="targetClassId"/>,
    /// which must be a direct child of <c>c.ClassId</c> reached at
    /// <c>c.Level</c>. Hp/Tp clamp to the new class's pools (min(old, newMax)).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="c"/> or <paramref name="targetClassId"/> is null.</exception>
    /// <exception cref="KeyNotFoundException">Unknown current/target class id or equipment id.</exception>
    /// <exception cref="InvalidOperationException">Transition rejected (threshold, parent, cross-line, or same class).</exception>
    public static Character Change(Character c, string targetClassId)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(targetClassId);

        // Validate first so unknown ids / rejected transitions throw before building a result.
        if (!ClassTree.CanChangeTo(c.ClassId, targetClassId, c.Level))
        {
            throw new InvalidOperationException(
                $"Cannot change class '{c.ClassId}' -> '{targetClassId}' at level {c.Level}.");
        }

        // Clamp to the new class's maxima (min(old, newMax): never heals).
        Character changed = c with { ClassId = targetClassId };
        DerivedStats stats = Progression.Derive(changed);
        return changed with
        {
            Hp = Math.Min(changed.Hp, stats.MaxHp),
            Tp = Math.Min(changed.Tp, stats.MaxTp),
        };
    }
}
