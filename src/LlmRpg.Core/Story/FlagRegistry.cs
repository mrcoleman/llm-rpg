using System.Text.RegularExpressions;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

// Derived view only — persists nothing: declared names derive from the
// arc's quests, fired names from world state; lore = fired − declared.
// Name rule: ^[a-z0-9]+(_[a-z0-9]+)*$ — stricter than the protocol
// layer's looser wire shape. castle_variant is reserved for the
// Chronicler-mode castle pick. Uniqueness is campaign-wide, not just
// within a quest: a cross-quest duplicate would let one firing tick
// two checklists. Pure: inputs are never mutated.

/// <summary>Flag rules and the declared/lore derivation over <see cref="StoryArcFile"/> + <see cref="WorldState"/>: snake_case names, the reserved <c>castle_variant</c>, and campaign-wide uniqueness. Derived only — nothing persisted; inputs are never mutated.</summary>
public static class FlagRegistry
{
    /// <summary>Snake_case flag-name rule: lowercase/digit groups joined by single underscores.</summary>
    private static readonly Regex SnakeCaseName = new("^[a-z0-9]+(_[a-z0-9]+)*$", RegexOptions.Compiled);

    /// <summary>Reserved flag name — <c>castle_variant</c>, the Chronicler-mode castle pick.</summary>
    public const string ReservedCastleVariant = "castle_variant";

    /// <summary>Whether <paramref name="name"/> is snake_case (<c>^[a-z0-9]+(_[a-z0-9]+)*$</c>). Reservedness is a separate rule (<see cref="IsReserved"/>).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    public static bool IsValidName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return SnakeCaseName.IsMatch(name);
    }

    /// <summary>Whether <paramref name="name"/> is the reserved <c>castle_variant</c> (exact match only).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    public static bool IsReserved(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name == ReservedCastleVariant;
    }

    /// <summary>Declared flag names: the union of quest flag names in declaration order, deduped.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="arc"/> is null.</exception>
    public static IReadOnlyList<string> Declared(StoryArcFile arc)
    {
        ArgumentNullException.ThrowIfNull(arc);

        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Quest quest in arc.Quests)
        {
            foreach (FlagDecl flag in quest.Flags)
            {
                if (seen.Add(flag.Name))
                {
                    names.Add(flag.Name);
                }
            }
        }

        return names;
    }

    /// <summary>Lore flag names: fired flags minus the declared ones, in firing order, deduped.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> or <paramref name="arc"/> is null.</exception>
    public static IReadOnlyList<string> Lore(WorldState world, StoryArcFile arc)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(arc);

        HashSet<string> declared = new(Declared(arc), StringComparer.Ordinal);
        var lore = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string fired in world.Flags)
        {
            if (!declared.Contains(fired) && seen.Add(fired))
            {
                lore.Add(fired);
            }
        }

        return lore;
    }

    /// <summary>Whether any quest in <paramref name="arc"/> declares <paramref name="name"/>.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="arc"/> or <paramref name="name"/> is null.</exception>
    public static bool IsDeclared(StoryArcFile arc, string name)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(name);

        foreach (Quest quest in arc.Quests)
        {
            foreach (FlagDecl flag in quest.Flags)
            {
                if (flag.Name == name)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Candidates colliding with a declared name or repeating an earlier candidate (a cross-quest duplicate would let one firing tick two checklists). Validity is <see cref="IsValidName"/>/<see cref="IsReserved"/>'s job.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="arc"/> or <paramref name="candidates"/> is null.</exception>
    public static IReadOnlyList<string> DuplicateNames(StoryArcFile arc, IReadOnlyList<string> candidates)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(candidates);

        HashSet<string> declared = new(Declared(arc), StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new List<string>();
        foreach (string candidate in candidates)
        {
            bool collides = declared.Contains(candidate) || !seen.Add(candidate);
            if (collides && reported.Add(candidate))
            {
                duplicates.Add(candidate);
            }
        }

        return duplicates;
    }
}
