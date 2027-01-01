using LlmRpg.Core.Rng;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Models;

// Pure party ops: each returns a NEW PartyFile (inputs untouched, all
// throws before any list is built). Hire ids use $"char_{n:00}" — C#
// ":00" zero-pads to at least two digits and widens past 99 ("char_100");
// ":02" would emit a literal trailing "2". Hire names draw without the
// starting roster's uniqueness deck, so a hire may share a name.

// Unknown ids throw ArgumentException naming the id; the active cap and
// the ≥1 last-active guard throw InvalidOperationException. Lookup runs
// before state rules, so a typo'd id is reported even on a full party.

/// <summary>Pure party rules: recruit / swap / dismiss / hire on a <see cref="PartyFile"/>.</summary>
public static class PartyOps
{
    private const int MaxActivePartySize = 6;

    /// <summary>
    /// Recruits a reserve into the active party. Throws
    /// <see cref="InvalidOperationException"/> when the party is full.
    /// </summary>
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

        List<Character> active = new(party.Active) { party.Reserves[reserveIndex] };
        List<Character> reserves = new(party.Reserves);
        reserves.RemoveAt(reserveIndex);
        return new PartyFile(active, reserves);
    }

    /// <summary>Exchanges an active member with a reserve; both counts hold.</summary>
    public static PartyFile Swap(PartyFile party, string activeId, string reserveId)
    {
        ArgumentNullException.ThrowIfNull(party);

        int activeIndex = IndexOfId(party.Active, activeId, nameof(activeId));
        int reserveIndex = IndexOfId(party.Reserves, reserveId, nameof(reserveId));

        List<Character> active = new(party.Active);
        List<Character> reserves = new(party.Reserves);

        // Capture both records before overwriting either slot.
        Character swappedIn = reserves[reserveIndex];
        Character swappedOut = active[activeIndex];
        active[activeIndex] = swappedIn;
        reserves[reserveIndex] = swappedOut;
        return new PartyFile(active, reserves);
    }

    /// <summary>
    /// Dismisses an active member to the end of the reserves. At least one
    /// active member must remain.
    /// </summary>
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

        List<Character> active = new(party.Active);
        List<Character> reserves = new(party.Reserves);
        Character dismissed = active[activeIndex];
        active.RemoveAt(activeIndex);
        reserves.Add(dismissed);
        return new PartyFile(active, reserves);
    }

    /// <summary>
    /// Hires a fresh level-1 character into the reserves with the next free
    /// <c>char_{n:00}</c> id over active+reserves.
    /// </summary>
    /// <remarks>
    /// Draw order (determinism contract): first name, surname, then the
    /// four <see cref="CharacterRoll.Roll"/> draws (race, base class, Duty,
    /// Faith). Two equal-seed streams yield equal characters.
    /// </remarks>
    public static PartyFile Hire(PartyFile party, SeededRng rng)
    {
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(rng);

        string id = NextFreeId(party);
        string name = $"{rng.Pick(StartingRoster.FirstNames)} {rng.Pick(StartingRoster.Surnames)}";
        Character hiree = CharacterRoll.Roll(rng, id, name);

        List<Character> reserves = new(party.Reserves) { hiree };
        return new PartyFile(new List<Character>(party.Active), reserves);
    }

    /// <summary>
    /// Appends a character to the active party when there is an open slot,
    /// otherwise to the reserves. Throws on a blank or duplicate id.
    /// </summary>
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
    /// First <c>$"char_{n:00}"</c> (n = 1, 2, …) absent from active+reserves;
    /// non-matching ids never collide with the scan.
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
