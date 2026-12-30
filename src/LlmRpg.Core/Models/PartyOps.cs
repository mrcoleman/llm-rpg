using LlmRpg.Core.Rng;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Models;

// Party rules (T2.2, spec §8.1): the pure Guild Hall operations on a
// PartyFile — recruit a reserve into the active party (up to 6), swap an
// active member with a reserve, dismiss an active member back to the
// reserves, and hire a fresh level-1 character at the Hall. PURE FUNCTIONS:
// every op returns a NEW PartyFile built from NEW lists — the input
// PartyFile and its lists survive untouched (all throws fire BEFORE any
// list is built, so even the rejected paths touch nothing). Characters are
// immutable records (D6), so the ops only move whole records between the
// two lists — no field is ever rewritten here (renaming lives in
// CharacterRoll.Rename).
//
// ID CONVENTION (§8.1 / T2.1 roster): hire ids follow the roster's char_NN
// shape. NOTE the C# custom numeric format is NOT printf-style:
// $"char_{n:00}" zero-pads to AT LEAST two digits ("char_01".."char_99")
// and widens naturally past 99 ("char_100"); the ":02" form would emit a
// LITERAL trailing "2" ("char_12", "char_22", …) — do not reintroduce it.
// NextFreeId scans n = 1, 2, 3, … and takes the first id absent from
// active+reserves; ids that don't match the pattern (fixture ids like
// "pc_hero") simply never collide. Placeholder behavior (spec §9): hire
// names are drawn from the §8.1 fantasy pools WITHOUT the starting
// roster's uniqueness deck — a hire may share a name with an existing
// member (tunable).
//
// THROW CONVENTIONS: an unknown id throws ArgumentException NAMING the id
// (the StartingRoster.BaseStats idiom); the §8.1 active cap ("up to 6")
// and the ≥1 last-active guard throw InvalidOperationException — the
// codebase's state-violation type (DungeonState.Spawn, QuestBinder).
// Argument validation (the id lookup) runs before the state rules, so a
// typo'd id is reported as such even on a full party.

/// <summary>
/// The pure party rules (spec §8.1, T2.2): recruit / swap / dismiss / hire
/// on a <see cref="PartyFile"/>. Every op returns a NEW <see cref="PartyFile"/>
/// built from NEW lists — the input is never mutated, including on the
/// throwing paths.
/// </summary>
public static class PartyOps
{
    /// <summary>
    /// The maximum active party size — §8.1 "assign up to 6 to the active
    /// party". Tunable placeholder (spec §9); the tests pin it independently.
    /// </summary>
    private const int MaxActivePartySize = 6;

    /// <summary>
    /// Recruits a guild reserve into the active party (§8.1): the reserve
    /// moves — whole — from <see cref="PartyFile.Reserves"/> to
    /// <see cref="PartyFile.Active"/>. The input <paramref name="party"/>
    /// is not mutated.
    /// </summary>
    /// <param name="party">The current party file.</param>
    /// <param name="reserveId">The id of the reserve to recruit.</param>
    /// <returns>A new <see cref="PartyFile"/> with the member moved to the active party.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// No reserve with id <paramref name="reserveId"/> exists — the message
    /// names the id.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The active party is already full (<see cref="MaxActivePartySize"/>
    /// members — §8.1 "up to 6").
    /// </exception>
    public static PartyFile RecruitToActive(PartyFile party, string reserveId)
    {
        ArgumentNullException.ThrowIfNull(party);

        int reserveIndex = IndexOfId(party.Reserves, reserveId, nameof(reserveId));
        if (party.Active.Count >= MaxActivePartySize)
        {
            throw new InvalidOperationException(
                $"The active party is full ({MaxActivePartySize} members — §8.1 \"up to 6\"); "
                + $"dismiss or swap a member out before recruiting '{reserveId}'.");
        }

        // New lists everywhere — the input survives untouched.
        List<Character> active = new(party.Active) { party.Reserves[reserveIndex] };
        List<Character> reserves = new(party.Reserves);
        reserves.RemoveAt(reserveIndex);
        return new PartyFile(active, reserves);
    }

    /// <summary>
    /// Exchanges an active member with a reserve (§8.1 "reserves can be
    /// swapped any time at the Hall"): the reserve takes the active slot,
    /// the active takes the reserve slot; both counts hold and every other
    /// member keeps its place. The input <paramref name="party"/> is not
    /// mutated.
    /// </summary>
    /// <param name="party">The current party file.</param>
    /// <param name="activeId">The id of the active member to swap out.</param>
    /// <param name="reserveId">The id of the reserve to swap in.</param>
    /// <returns>A new <see cref="PartyFile"/> with the two members exchanged.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// No active member with id <paramref name="activeId"/>, or no reserve
    /// with id <paramref name="reserveId"/> — the message names the id.
    /// </exception>
    public static PartyFile Swap(PartyFile party, string activeId, string reserveId)
    {
        ArgumentNullException.ThrowIfNull(party);

        int activeIndex = IndexOfId(party.Active, activeId, nameof(activeId));
        int reserveIndex = IndexOfId(party.Reserves, reserveId, nameof(reserveId));

        List<Character> active = new(party.Active);
        List<Character> reserves = new(party.Reserves);

        // Capture both records BEFORE overwriting either slot.
        Character swappedIn = reserves[reserveIndex];
        Character swappedOut = active[activeIndex];
        active[activeIndex] = swappedIn;
        reserves[reserveIndex] = swappedOut;
        return new PartyFile(active, reserves);
    }

    /// <summary>
    /// Dismisses an active member back to the reserves (§8.1 "dismissal
    /// returns them to the roster pool"): the member moves — whole — from
    /// <see cref="PartyFile.Active"/> to the end of
    /// <see cref="PartyFile.Reserves"/>. The ≥1 rule (tunable placeholder):
    /// at least one active member must remain. The input
    /// <paramref name="party"/> is not mutated.
    /// </summary>
    /// <param name="party">The current party file.</param>
    /// <param name="activeId">The id of the active member to dismiss.</param>
    /// <returns>A new <see cref="PartyFile"/> with the member moved to the reserves.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// No active member with id <paramref name="activeId"/> exists — the
    /// message names the id.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="activeId"/> is the last active member (the ≥1 rule —
    /// dismissing it would empty the party).
    /// </exception>
    public static PartyFile Dismiss(PartyFile party, string activeId)
    {
        ArgumentNullException.ThrowIfNull(party);

        int activeIndex = IndexOfId(party.Active, activeId, nameof(activeId));
        if (party.Active.Count <= 1)
        {
            throw new InvalidOperationException(
                $"Cannot dismiss '{activeId}': the active party must keep at least one member "
                + "(the ≥1 rule — tunable placeholder, spec §9).");
        }

        // New lists everywhere — the input survives untouched.
        List<Character> active = new(party.Active);
        List<Character> reserves = new(party.Reserves);
        Character dismissed = active[activeIndex];
        active.RemoveAt(activeIndex);
        reserves.Add(dismissed);
        return new PartyFile(active, reserves);
    }

    /// <summary>
    /// Hires a fresh level-1 character at the Hall (§8.1 "new level-1
    /// characters can be hired at the Hall at any time — rolled like the
    /// starting roster") and appends it to
    /// <see cref="PartyFile.Reserves"/>. The id is the next free
    /// <c>char_{n:00}</c> over active+reserves (scan n = 1, 2, 3, … — see
    /// the file header for the format note); the input
    /// <paramref name="party"/> is not mutated.
    /// </summary>
    /// <remarks>
    /// Draw order (part of the determinism contract): the hire consumes the
    /// <paramref name="rng"/> stream as (1) a first-name pick and (2) a
    /// surname pick from the §8.1 placeholder name pools (the same pools
    /// the starting roster draws from), then (3–6) the four
    /// <see cref="CharacterRoll.Roll"/> draws — race → base class → Duty →
    /// Faith. Two equal-seed streams fed to two <see cref="Hire"/> calls
    /// yield equal characters. Placeholder caveat (spec §9): the name is
    /// drawn WITHOUT the starting roster's uniqueness deck, so a hire may
    /// share a name with an existing member.
    /// </remarks>
    /// <param name="party">The current party file.</param>
    /// <param name="rng">The caller-owned random stream (campaign seed per Appendix A.1 rule 6).</param>
    /// <returns>A new <see cref="PartyFile"/> with the hire appended to the reserves.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> or <paramref name="rng"/> is null.</exception>
    public static PartyFile Hire(PartyFile party, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(rng);

        string id = NextFreeId(party);
        string name = $"{rng.Pick(StartingRoster.FirstNames)} {rng.Pick(StartingRoster.Surnames)}";
        Character hiree = CharacterRoll.Roll(rng, id, name);

        // New lists everywhere — the input survives untouched.
        List<Character> reserves = new(party.Reserves) { hiree };
        return new PartyFile(new List<Character>(party.Active), reserves);
    }

    /// <summary>
    /// Appends a finished character to the roster: into
    /// <see cref="PartyFile.Active"/> when there is an open active slot
    /// (§8.1 "up to 6"), otherwise to the end of
    /// <see cref="PartyFile.Reserves"/>. The input <paramref name="party"/>
    /// is not mutated.
    /// </summary>
    /// <param name="party">The current party file.</param>
    /// <param name="character">The new character to add.</param>
    /// <returns>A new <see cref="PartyFile"/> with the character added.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> or <paramref name="character"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="character"/> has a blank id or an id already present
    /// in the roster.
    /// </exception>
    public static PartyFile AddCharacter(PartyFile party, Character character)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(character);

        if (string.IsNullOrWhiteSpace(character.Id))
        {
            throw new ArgumentException("Character id must not be blank.", nameof(character));
        }

        if (IndexOfIdOrMinusOne(party.Active, character.Id) >= 0
            || IndexOfIdOrMinusOne(party.Reserves, character.Id) >= 0)
        {
            throw new ArgumentException(
                $"Character id '{character.Id}' already exists in the roster.", nameof(character));
        }

        List<Character> active = new(party.Active);
        List<Character> reserves = new(party.Reserves);
        if (active.Count < MaxActivePartySize)
        {
            active.Add(character);
        }
        else
        {
            reserves.Add(character);
        }

        return new PartyFile(active, reserves);
    }

    /// <summary>
    /// Returns the index of <paramref name="id"/> in <paramref name="list"/>,
    /// or throws <see cref="ArgumentException"/> naming the id (the
    /// StartingRoster.BaseStats idiom).
    /// </summary>
    private static int IndexOfId(IReadOnlyList<Character> list, string id, string paramName)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Id == id)
            {
                return i;
            }
        }

        throw new ArgumentException($"Unknown character id '{id}'.", paramName);
    }

    /// <summary>
    /// The next free roster id: scans n = 1, 2, 3, … and returns the first
    /// <c>$"char_{n:00}"</c> absent from active+reserves (the §8.1/T2.1
    /// roster convention — ":00" zero-pads to at least two digits and
    /// widens naturally past 99, e.g. "char_100"; ids that don't match the
    /// pattern never collide with the scan). The scan always terminates:
    /// the taken set is finite.
    /// </summary>
    public static string NextFreeId(PartyFile party)
    {
        ArgumentNullException.ThrowIfNull(party);

        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (Character member in party.Active)
        {
            taken.Add(member.Id);
        }

        foreach (Character member in party.Reserves)
        {
            taken.Add(member.Id);
        }

        for (int n = 1; ; n++)
        {
            string id = $"char_{n:00}";
            if (!taken.Contains(id))
            {
                return id;
            }
        }
    }

    private static int IndexOfIdOrMinusOne(IReadOnlyList<Character> list, string id)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }
}
