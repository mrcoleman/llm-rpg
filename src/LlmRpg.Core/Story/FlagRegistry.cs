using System.Text.RegularExpressions;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

// Flag rules + FlagRegistry (M4 T1.1, spec D4 — §11.2/§13.2/§13.7/§6.2):
// the snake_case name rule, the reserved castle_variant flag, and the
// declared/lore/uniqueness derivations over the campaign records.
//
// DERIVED VIEW ONLY — the registry persists NOTHING (D4): declared flag
// names derive from story/arc.json's quests (Quest.Flags), fired names from
// world.json's flags (WorldState.Flags); lore = fired − declared. §14's
// "FlagRegistry (declared + lore flags)" is satisfied by derivation with
// one source of truth, not storage.
//
// Name rule (D4 / §13.7 "snake_case flags" / §11.2 free-form lore flags):
// ^[a-z0-9]+(_[a-z0-9]+)*$ — lowercase letters and digits grouped by single
// underscores; empty, uppercase, leading/trailing underscore and doubled
// underscores are all rejected. (M3's protocol-layer ActionValidator checks
// a looser ^[a-z][a-z0-9_]*$ wire shape; the registry rule is the domain's
// authoritative one.)
//
// Reserved (D4 / §6.2): castle_variant ONLY — the Chronicler-mode castle
// pick. M4 rejects it everywhere outside Chronicler mode: the dialog-mode
// set_flag rejection already ships in M3's ActionValidator; IsReserved is
// the registry rule the M4 quest-domain ops (QuestOps.SetFlag/AddQuest)
// consume. M6 owns the legal Chronicler path.
//
// Uniqueness (D4): within-quest (the shipped stub's precedent) AND
// campaign-wide on add_quest — stricter than §13.7's literal "quest flags
// unique": a cross-quest duplicate would let one firing tick two
// checklists. DuplicateNames is the collision check; the residual stub
// cross-quest duplicate risk at creation is documented in D4 (M6's
// Chronicler avoids them).
//
// PURE (the M1 InventoryOps pattern): inputs are never mutated; every
// method returns a NEW list. Null reference inputs throw
// ArgumentNullException (the ThrowIfNull idiom) — a null flag name cannot
// reach these ops from deserialized records (STJ fails on the non-nullable
// string first).

/// <summary>
/// The campaign flag rules and the declared/lore derivation (M4 T1.1,
/// spec D4): the snake_case name rule, the reserved <c>castle_variant</c>
/// flag, the declared-union / lore-fired-minus-declared views over
/// <see cref="StoryArcFile"/> + <see cref="WorldState"/>, and the
/// campaign-wide uniqueness check. DERIVED VIEW ONLY — nothing persisted
/// (declared from arc.json quests, fired from world.json flags). PURE:
/// inputs are never mutated; every method returns a new list.
/// </summary>
public static class FlagRegistry
{
    /// <summary>
    /// The snake_case flag-name rule (D4 / §13.7): groups of lowercase
    /// letters/digits joined by single underscores — compiled, the
    /// ActionValidator precedent.
    /// </summary>
    private static readonly Regex SnakeCaseName = new("^[a-z0-9]+(_[a-z0-9]+)*$", RegexOptions.Compiled);

    /// <summary>
    /// The reserved flag name — <c>castle_variant</c> (§6.2: the
    /// Chronicler-mode castle pick). M4 rejects it everywhere outside
    /// Chronicler mode (D4); M6 owns the legal path.
    /// </summary>
    public const string ReservedCastleVariant = "castle_variant";

    /// <summary>
    /// Whether <paramref name="name"/> satisfies the snake_case flag-name
    /// rule <c>^[a-z0-9]+(_[a-z0-9]+)*$</c> (D4 / §13.7): empty, uppercase,
    /// spaces, leading/trailing underscores and doubled underscores are all
    /// rejected. Note <see cref="ReservedCastleVariant"/> IS a valid name —
    /// reservedness is a separate rule (<see cref="IsReserved"/>).
    /// </summary>
    /// <param name="name">The flag name to check.</param>
    /// <returns>true when the name is snake_case; false otherwise.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    public static bool IsValidName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return SnakeCaseName.IsMatch(name);
    }

    /// <summary>
    /// Whether <paramref name="name"/> is the reserved <c>castle_variant</c>
    /// flag (§6.2 — Chronicler-mode only; M4 rejects it everywhere else,
    /// D4). Exact match (ordinal) — near-misses like
    /// <c>castle_variant_x</c> are NOT reserved.
    /// </summary>
    /// <param name="name">The flag name to check.</param>
    /// <returns>true when the name is the reserved <c>castle_variant</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    public static bool IsReserved(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name == ReservedCastleVariant;
    }

    /// <summary>
    /// The DECLARED flag names — the union of <c>quest.Flags[].Name</c>
    /// over <paramref name="arc"/>'s quests, in declaration order (quest
    /// order, then flag order), deduped ordinal (the stub's documented
    /// cross-quest duplicate residual, D4, collapses here). Derived from
    /// arc.json — nothing persisted; the input is never mutated.
    /// </summary>
    /// <param name="arc">The campaign's story arc.</param>
    /// <returns>A new list of the unique declared flag names.</returns>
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

    /// <summary>
    /// The LORE flag names — <paramref name="world"/>'s fired flags minus
    /// the declared ones (<see cref="Declared"/>): the free-form
    /// narrative/lore flags (§11.2 — "heard the crypt rumor"), which feed
    /// dialog context only, never geometry. Firing order preserved; deduped
    /// ordinal (defensive — the D12 merge is union-idempotent, so real
    /// world.json data carries no repeats). Derived from world.json —
    /// nothing persisted; the inputs are never mutated.
    /// </summary>
    /// <param name="world">The campaign world state (the fired flags).</param>
    /// <param name="arc">The campaign's story arc (the declared names).</param>
    /// <returns>A new list of the fired names that no quest declares.</returns>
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

    /// <summary>
    /// Whether <paramref name="name"/> is declared by any quest of
    /// <paramref name="arc"/> (ordinal exact match). Declared names fire
    /// legitimately via set_flag (§11.2's door row — "or set the flag in
    /// dialog"; D4); an undeclared snake_case name is a lore candidate.
    /// </summary>
    /// <param name="arc">The campaign's story arc.</param>
    /// <param name="name">The flag name to look up.</param>
    /// <returns>true when some quest declares the name.</returns>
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

    /// <summary>
    /// The campaign-wide uniqueness check (D4 — stricter than §13.7's
    /// literal "quest flags unique"): the names in
    /// <paramref name="candidates"/> that collide with a declared name
    /// (<see cref="Declared"/>) OR repeat an earlier candidate — a
    /// cross-quest duplicate would let one firing tick two checklists.
    /// Returned in the order the collisions occur in
    /// <paramref name="candidates"/>, deduped ordinal; empty when every
    /// candidate is clean. Name VALIDITY (snake_case + not reserved) is
    /// <see cref="IsValidName"/>/<see cref="IsReserved"/>'s job — this
    /// method checks collisions only. The inputs are never mutated.
    /// </summary>
    /// <param name="arc">The campaign's story arc (the declared names).</param>
    /// <param name="candidates">The flag names to check (e.g. a new quest's declarations).</param>
    /// <returns>A new list of the colliding/repeated names.</returns>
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
