using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for the party rules (T2.2, spec §8.1): the pure PartyOps — recruit
// up to 6 active (§8.1 "up to 6"; the 7th recruit attempt throws), swap
// exchanges an active and a reserve across both lists, dismiss moves active
// → reserves and refuses to empty the party (the ≥1 rule — tunable
// placeholder), and hire appends a fresh level-1 character to reserves (id =
// next free char_NN over active+reserves — the §8.1 roster convention,
// ":00" zero-padding, widening past 99) deterministically (same rng seed →
// same character). Unknown ids throw ArgumentException NAMING the id; every
// op leaves the INPUT PartyFile untouched (the immutability contract —
// checked after every op, including the throwing paths). Fixtures: the
// seeded StartingRoster (char_01..char_08, 6/2) plus hand-built Characters
// in the SaveRepositoryTests SampleCharacter style. Values are pinned
// independently of the implementation (§9/D7 — invariants and bounds, no
// magic draws); the hire name is a placeholder pool draw, so only
// non-blankness is asserted, never the concrete name.

/// <summary>
/// Suite for <see cref="PartyOps"/> (T2.2, spec §8.1): the active cap
/// (recruit up to 6, 7th throws), the swap exchange, the dismiss move +
/// last-active guard, the hire append + per-seed determinism + the
/// next-free-char_NN id rule, the unknown-id throws (naming the id), and
/// the input-unchanged contract after every op.
/// </summary>
public static class PartyTests
{
    // The contract values, pinned independently of the implementation (same
    // approach as RosterTests): the §8.1 active cap, the D9 race/base-class
    // sets, the §8.1 alignment vocabularies and the tunable per-class base
    // HP/TP table.
    private const int MaxActiveParty = 6; // §8.1 "up to 6".

    private static readonly string[] AllowedRaces = ["human", "elf", "dwarf", "halfling"];
    private static readonly string[] AllowedBaseClasses = ["fighter", "mage", "acolyte", "rogue"];
    private static readonly string[] AllowedDuties = ["lawful", "neutral", "chaotic"];
    private static readonly string[] AllowedFaiths = ["holy", "neutral", "dark"];

    private static readonly Dictionary<string, (int Hp, int Tp)> ExpectedBaseStats = new(StringComparer.Ordinal)
    {
        ["fighter"] = (24, 6),
        ["mage"] = (18, 10),
        ["acolyte"] = (20, 8),
        ["rogue"] = (20, 6),
    };

    public static void Run()
    {
        RecruitFillsActiveUpToSixThenThrows();
        SwapExchangesAnActiveAndAReserve();
        DismissMovesActiveToReservesAndGuardsTheLastMember();
        HireAppendsAFreshLevelOneCharacterToReserves();
        HireIsDeterministicPerSeed();
        HireIdsFollowTheNextFreeCharNNRule();
        UnknownIdsThrowNamingTheId();
        EveryOpLeavesTheInputPartyFileUntouched();
    }

    /// <summary>
    /// §8.1 "up to 6": the 6/2 starting roster is already AT the cap, so a
    /// recruit attempt throws InvalidOperationException right away and
    /// leaves the input untouched (the cap is enforced from the start);
    /// dismissing one active member and recruiting it back then fills the
    /// party to exactly <see cref="MaxActiveParty"/> (the record moves over
    /// whole); a final recruit attempt at the cap throws again.
    /// </summary>
    private static void RecruitFillsActiveUpToSixThenThrows()
    {
        foreach (long seed in new[] { 0L, 7L, 918273L, long.MinValue, long.MaxValue })
        {
            PartyFile roster = StartingRoster.Generate(seed);
            string at = $"seed {seed}";

            Checks.Equal(6, roster.Active.Count, $"{at}: starting Active count (6/2 split)");
            Checks.Equal(2, roster.Reserves.Count, $"{at}: starting Reserves count (6/2 split)");

            // (a) The party starts AT the §8.1 cap — a recruit attempt throws
            // right away and the input survives the throw.
            Character blocked = roster.Reserves[0];
            PartyFile beforeBlocked = Snapshot(roster);
            Checks.True(Throws<InvalidOperationException>(
                () => PartyOps.RecruitToActive(roster, blocked.Id)),
                $"{at}: recruiting with {MaxActiveParty} active members throws InvalidOperationException");
            CheckUnchanged(beforeBlocked, roster, $"{at}: the rejected recruit left the input untouched");
            Checks.Equal(MaxActiveParty, roster.Active.Count, $"{at}: the rejected recruit changed nothing");

            // (b) Dismiss one active member (→ 5 active / 3 reserves), then
            // recruit it back — the fill path: the record moves over whole
            // and the party reaches the cap again.
            Character displaced = roster.Active[0];
            PartyFile beforeDismiss = Snapshot(roster);
            PartyFile dismissed = PartyOps.Dismiss(roster, displaced.Id);
            CheckUnchanged(beforeDismiss, roster, $"{at}: the dismiss left the input untouched");
            Checks.Equal(MaxActiveParty - 1, dismissed.Active.Count, $"{at}: dismiss → Active count");
            Checks.Equal(3, dismissed.Reserves.Count, $"{at}: dismiss → Reserves count");

            PartyFile beforeRecruit = Snapshot(dismissed);
            PartyFile current = PartyOps.RecruitToActive(dismissed, displaced.Id);
            Checks.Equal(MaxActiveParty, current.Active.Count, $"{at}: the active party is at the §8.1 cap");
            Checks.Equal(2, current.Reserves.Count, $"{at}: recruit → Reserves count");
            Checks.Equal(displaced, FindById(current.Active, displaced.Id),
                $"{at}: the recruited record moved over whole (record equality)");
            Checks.True(FindById(current.Reserves, displaced.Id) is null,
                $"{at}: the recruited member left the reserves");
            CheckUnchanged(beforeRecruit, dismissed, $"{at}: the recruit left the input untouched");

            // (c) At the cap again — a final recruit attempt throws.
            Character blockedAgain = current.Reserves[0];
            PartyFile beforeBlockedAgain = Snapshot(current);
            Checks.True(Throws<InvalidOperationException>(
                () => PartyOps.RecruitToActive(current, blockedAgain.Id)),
                $"{at}: recruiting with {MaxActiveParty} active members throws InvalidOperationException");
            CheckUnchanged(beforeBlockedAgain, current, $"{at}: the rejected recruit left the input untouched");
            Checks.Equal(MaxActiveParty, current.Active.Count, $"{at}: the rejected recruit changed nothing");
        }
    }

    /// <summary>
    /// Swap exchanges an active and a reserve: the reserve takes the active
    /// slot, the active takes the reserve slot, both counts hold, every
    /// other member keeps its place, and the input is untouched.
    /// </summary>
    private static void SwapExchangesAnActiveAndAReserve()
    {
        foreach (long seed in new[] { 0L, 7L, 918273L })
        {
            PartyFile roster = StartingRoster.Generate(seed);
            string at = $"seed {seed}";

            Character activeMember = roster.Active[1];   // char_02
            Character reserveMember = roster.Reserves[1]; // char_08
            PartyFile before = Snapshot(roster);

            PartyFile swapped = PartyOps.Swap(roster, activeMember.Id, reserveMember.Id);

            Checks.Equal(6, swapped.Active.Count, $"{at}: swap keeps the Active count");
            Checks.Equal(2, swapped.Reserves.Count, $"{at}: swap keeps the Reserves count");
            Checks.Equal(reserveMember, swapped.Active[1], $"{at}: the reserve took the active slot");
            Checks.Equal(activeMember, swapped.Reserves[1], $"{at}: the active took the reserve slot");

            // Every other member keeps its place in both lists.
            for (int i = 0; i < roster.Active.Count; i++)
            {
                if (i == 1)
                {
                    continue;
                }

                Checks.Equal(roster.Active[i], swapped.Active[i], $"{at}: Active[{i}] keeps its member");
            }

            for (int i = 0; i < roster.Reserves.Count; i++)
            {
                if (i == 1)
                {
                    continue;
                }

                Checks.Equal(roster.Reserves[i], swapped.Reserves[i], $"{at}: Reserves[{i}] keeps its member");
            }

            CheckUnchanged(before, roster, $"{at}: swap left the input untouched");
        }
    }

    /// <summary>
    /// Dismiss moves an active member to the reserves (the record survives
    /// whole, the remaining actives keep their order); the ≥1 guard refuses
    /// to dismiss the last active member (throwing, input untouched) while
    /// dismissing down to exactly one is allowed.
    /// </summary>
    private static void DismissMovesActiveToReservesAndGuardsTheLastMember()
    {
        foreach (long seed in new[] { 0L, 7L, 918273L })
        {
            PartyFile roster = StartingRoster.Generate(seed);
            string at = $"seed {seed}";

            Character first = roster.Active[0];
            PartyFile before = Snapshot(roster);

            PartyFile dismissed = PartyOps.Dismiss(roster, first.Id);

            Checks.Equal(5, dismissed.Active.Count, $"{at}: dismiss → Active count");
            Checks.Equal(3, dismissed.Reserves.Count, $"{at}: dismiss → Reserves count");
            Checks.True(FindById(dismissed.Active, first.Id) is null,
                $"{at}: the dismissed member left the active party");
            Checks.Equal(first, FindById(dismissed.Reserves, first.Id),
                $"{at}: the dismissed record survived whole in the reserves");
            for (int i = 1; i < roster.Active.Count; i++)
            {
                Checks.Equal(roster.Active[i], dismissed.Active[i - 1],
                    $"{at}: Active[{i - 1}] keeps its member (order preserved)");
            }

            CheckUnchanged(before, roster, $"{at}: dismiss left the input untouched");
        }

        // The ≥1 guard: a one-member party cannot be dismissed empty.
        PartyFile lastMan = new(
            Active: [SampleCharacter("pc_hero", "Hero", "human", "fighter", 4, 120, 27, 6)],
            Reserves: [SampleCharacter("npc_mira", "Mira", "elf", "mage", 3, 60, 18, 9)]);
        PartyFile lastBefore = Snapshot(lastMan);
        Checks.True(Throws<InvalidOperationException>(
            () => PartyOps.Dismiss(lastMan, "pc_hero")),
            "dismiss of the last active member throws InvalidOperationException");
        CheckUnchanged(lastBefore, lastMan, "the rejected dismiss left the input untouched");

        // …but down to exactly one active member is allowed.
        PartyFile pair = new(
            Active:
            [
                SampleCharacter("pc_hero", "Hero", "human", "fighter", 4, 120, 27, 6),
                SampleCharacter("pc_lyra", "Lyra", "elf", "mage", 3, 60, 18, 9),
            ],
            Reserves: []);
        PartyFile pairBefore = Snapshot(pair);
        PartyFile afterPair = PartyOps.Dismiss(pair, "pc_hero");
        Checks.Equal(1, afterPair.Active.Count, "dismissing down to one active member is allowed");
        Checks.Equal("pc_lyra", afterPair.Active[0].Id, "the remaining member stays active");
        Checks.Equal("pc_hero", afterPair.Reserves[0].Id, "the dismissed member joined the reserves");
        CheckUnchanged(pairBefore, pair, "the second dismiss left the input untouched");
    }

    /// <summary>
    /// Hire appends a fresh level-1 character to the reserves (§8.1 "rolled
    /// like the starting roster"): on the seeded roster the id is the next
    /// free char_NN (char_09 after char_01..char_08), the character is a
    /// fresh roll (level 1, exp 0, empty equipment, None resistances, D9/
    /// §8.1 vocabularies, per-class base HP/TP, non-blank name), the active
    /// party and the pre-existing reserves survive, and the input is
    /// untouched.
    /// </summary>
    private static void HireAppendsAFreshLevelOneCharacterToReserves()
    {
        foreach (long seed in new[] { 0L, 1L, 7L, 918273L, long.MinValue, long.MaxValue })
        {
            PartyFile roster = StartingRoster.Generate(seed);
            string at = $"seed {seed}";
            PartyFile before = Snapshot(roster);

            PartyFile hired = PartyOps.Hire(roster, new SeededRng(seed));

            // The active party is untouched; the hire appends to reserves.
            Checks.True(hired.Active.SequenceEqual(before.Active),
                $"{at}: hire leaves the active party untouched");
            Checks.Equal(3, hired.Reserves.Count, $"{at}: hire appends to the reserves");

            Character hiree = hired.Reserves[hired.Reserves.Count - 1];
            Checks.Equal("char_09", hiree.Id,
                $"{at}: the hire takes the next free id char_09 (after char_01..char_08)");
            Checks.Equal(1, hiree.Level, $"{at}: the hire is level 1");
            Checks.Equal(0L, hiree.Exp, $"{at}: the hire has exp 0");
            Checks.Equal(new CharacterEquipment(null, null, null, null, null), hiree.Equipment,
                $"{at}: the hire's equipment is empty");
            Checks.Equal(CharacterResistances.None, hiree.Resistances,
                $"{at}: the hire's resistances are None");
            Checks.True(!string.IsNullOrWhiteSpace(hiree.Name), $"{at}: the hire has a name");
            Checks.True(AllowedRaces.Contains(hiree.Race),
                $"{at}: race \"{hiree.Race}\" is in the D9 set");
            Checks.True(AllowedBaseClasses.Contains(hiree.ClassId),
                $"{at}: class \"{hiree.ClassId}\" is in the D9 base-class set");
            Checks.True(AllowedDuties.Contains(hiree.Duty),
                $"{at}: duty \"{hiree.Duty}\" is in the §8.1 set");
            Checks.True(AllowedFaiths.Contains(hiree.Faith),
                $"{at}: faith \"{hiree.Faith}\" is in the §8.1 set");

            // HP/TP match the rolled class's base table.
            (int hp, int tp) = ExpectedBaseStats[hiree.ClassId];
            Checks.True(hiree.Hp > 0, $"{at}: hp > 0");
            Checks.True(hiree.Tp > 0, $"{at}: tp > 0");
            Checks.Equal(hp, hiree.Hp, $"{at}: hp matches the {hiree.ClassId} table");
            Checks.Equal(tp, hiree.Tp, $"{at}: tp matches the {hiree.ClassId} table");

            // Every pre-existing reserve survives the hire; the input is untouched.
            foreach (Character reserve in before.Reserves)
            {
                Checks.True(FindById(hired.Reserves, reserve.Id) is not null,
                    $"{at}: reserve {reserve.Id} survives the hire");
            }

            CheckUnchanged(before, roster, $"{at}: hire left the input untouched");
        }
    }

    /// <summary>
    /// Same rng seed → same hire: two INDEPENDENT equal-seed
    /// <see cref="SeededRng"/> streams fed to two <see cref="PartyOps.Hire"/>
    /// calls of the same roster produce equal Characters (record equality
    /// covers every persisted field, including the nested equipment and
    /// resistance records).
    /// </summary>
    private static void HireIsDeterministicPerSeed()
    {
        foreach (long seed in new[] { 0L, 1L, 918273L, long.MinValue, long.MaxValue })
        {
            PartyFile roster = StartingRoster.Generate(seed);
            string at = $"seed {seed}";

            Character first = PartyOps.Hire(roster, new SeededRng(seed)).Reserves[^1];
            Character second = PartyOps.Hire(roster, new SeededRng(seed)).Reserves[^1];

            Checks.Equal(first, second, $"{at}: equal-seed hires produce equal characters");
        }
    }

    /// <summary>
    /// The next-free-id rule: scan n = 1, 2, 3, … over active+reserves and
    /// take the first absent <c>char_{n:00}</c> — non-pattern ids never
    /// collide, gaps are filled first-free, consecutive hires from one
    /// stream advance the scan, and past 99 the format widens naturally
    /// ("char_101"). (The ":00" form zero-pads to two digits; the ":02"
    /// form would emit a literal trailing "2" — this suite guards against
    /// reintroducing that bug.)
    /// </summary>
    private static void HireIdsFollowTheNextFreeCharNNRule()
    {
        // (a) Non-pattern ids (fixture-style) never collide → char_01.
        PartyFile oddIds = new(
            Active: [SampleCharacter("pc_hero", "Hero", "human", "fighter", 4, 120, 27, 6)],
            Reserves: [SampleCharacter("npc_mira", "Mira", "elf", "mage", 3, 60, 18, 9)]);
        Checks.Equal("char_01", PartyOps.Hire(oddIds, new SeededRng(42)).Reserves[^1].Id,
            "non-pattern ids never collide → the first hire is char_01");

        // (b) char_01..char_03 taken + a non-pattern id → char_04.
        PartyFile partial = new(
            Active: [SampleCharacter("char_01", "A", "human", "fighter", 1, 0, 24, 6)],
            Reserves:
            [
                SampleCharacter("char_02", "B", "elf", "mage", 1, 0, 18, 10),
                SampleCharacter("char_03", "C", "dwarf", "acolyte", 1, 0, 20, 8),
                SampleCharacter("pc_x", "X", "halfling", "rogue", 1, 0, 20, 6),
            ]);
        Checks.Equal("char_04", PartyOps.Hire(partial, new SeededRng(42)).Reserves[^1].Id,
            "char_04 is the first free id after char_01..char_03");

        // (c) Gaps are filled first-free: char_01 + char_03 → char_02.
        PartyFile gap = new(
            Active: [SampleCharacter("char_01", "A", "human", "fighter", 1, 0, 24, 6)],
            Reserves: [SampleCharacter("char_03", "C", "dwarf", "acolyte", 1, 0, 20, 8)]);
        Checks.Equal("char_02", PartyOps.Hire(gap, new SeededRng(42)).Reserves[^1].Id,
            "a gap is filled first-free (char_02, not char_04)");

        // (d) Past 99 the format widens naturally: char_01..char_100 taken → char_101.
        var members = new List<Character>(100);
        for (int n = 1; n <= 100; n++)
        {
            members.Add(SampleCharacter($"char_{n:00}", $"Member {n}", "human", "fighter", 1, 0, 24, 6));
        }

        PartyFile beyond = new(members.Take(6).ToList(), members.Skip(6).ToList());
        Checks.Equal("char_101", PartyOps.Hire(beyond, new SeededRng(42)).Reserves[^1].Id,
            "past 99 the char_NN format widens naturally (char_101)");

        // (e) Consecutive hires from ONE stream advance the scan: char_09 then char_10.
        PartyFile roster = StartingRoster.Generate(42);
        SeededRng rng = new(42);
        PartyFile first = PartyOps.Hire(roster, rng);
        PartyFile second = PartyOps.Hire(first, rng);
        Checks.Equal("char_09", first.Reserves[^1].Id,
            "the first hire on the seeded roster is char_09");
        Checks.Equal("char_10", second.Reserves[^1].Id,
            "the second hire sees the first hire's id and takes char_10");
    }

    /// <summary>
    /// Unknown ids throw ArgumentException NAMING the id (the
    /// StartingRoster.BaseStats idiom) on every op — recruit, swap (both
    /// sides) and dismiss — and the input survives the throws.
    /// </summary>
    private static void UnknownIdsThrowNamingTheId()
    {
        PartyFile roster = StartingRoster.Generate(42);
        const string missing = "no_such_char";
        PartyFile before = Snapshot(roster);

        ThrowsNaming<ArgumentException>(
            () => PartyOps.RecruitToActive(roster, missing), missing,
            "RecruitToActive(unknown reserve id)");
        ThrowsNaming<ArgumentException>(
            () => PartyOps.Swap(roster, missing, roster.Reserves[0].Id), missing,
            "Swap(unknown active id)");
        ThrowsNaming<ArgumentException>(
            () => PartyOps.Swap(roster, roster.Active[0].Id, missing), missing,
            "Swap(unknown reserve id)");
        ThrowsNaming<ArgumentException>(
            () => PartyOps.Dismiss(roster, missing), missing,
            "Dismiss(unknown active id)");

        CheckUnchanged(before, roster, "the rejected ops left the input untouched");
    }

    /// <summary>
    /// The immutability contract end to end: recruit, swap, dismiss and hire
    /// each return a new PartyFile and leave the INPUT PartyFile (lists
    /// included) exactly as it was.
    /// </summary>
    private static void EveryOpLeavesTheInputPartyFileUntouched()
    {
        PartyFile roster = StartingRoster.Generate(42);

        // The party starts AT the §8.1 cap — dismiss first to open a
        // recruit slot, then recruit the dismissed member back.
        PartyFile beforeDismissFirst = Snapshot(roster);
        PartyFile dismissedFirst = PartyOps.Dismiss(roster, "char_04");
        CheckUnchanged(beforeDismissFirst, roster, "the first dismiss left the input untouched");

        PartyFile beforeRecruit = Snapshot(dismissedFirst);
        PartyFile current = PartyOps.RecruitToActive(dismissedFirst, "char_04");
        CheckUnchanged(beforeRecruit, dismissedFirst, "recruit left the input untouched");

        PartyFile beforeSwap = Snapshot(current);
        PartyFile swapped = PartyOps.Swap(current, "char_01", "char_07");
        CheckUnchanged(beforeSwap, current, "swap left the input untouched");

        PartyFile beforeDismiss = Snapshot(swapped);
        PartyFile dismissed = PartyOps.Dismiss(swapped, "char_06");
        CheckUnchanged(beforeDismiss, swapped, "dismiss left the input untouched");

        PartyFile beforeHire = Snapshot(dismissed);
        PartyOps.Hire(dismissed, new SeededRng(42));
        CheckUnchanged(beforeHire, dismissed, "hire left the input untouched");
    }

    // ---- Fixtures & helpers ----

    /// <summary>
    /// A full-character fixture (the SaveRepositoryTests SampleCharacter
    /// pattern): the given raw scalars, all-empty equipment,
    /// <see cref="CharacterResistances.None"/> resistances and lawful/holy
    /// alignments (the vocabularies live elsewhere — the model stays dumb).
    /// </summary>
    private static Character SampleCharacter(
        string id, string name, string race, string classId, int level, int exp, int hp, int tp) =>
        new(id, name, race, classId, level, exp, hp, tp,
            new CharacterEquipment(null, null, null, null, null),
            CharacterResistances.None, "lawful", "holy");

    /// <summary>
    /// A copy of <paramref name="party"/> for the unchanged checks: NEW
    /// lists holding the same (immutable) Character records — an op that
    /// mutated the input's lists in place would diverge from this snapshot.
    /// </summary>
    private static PartyFile Snapshot(PartyFile party) => new(
        Active: party.Active.ToList(),
        Reserves: party.Reserves.ToList());

    /// <summary>
    /// Asserts <paramref name="actual"/> still holds exactly the members of
    /// <paramref name="expected"/> (counts + element-wise record equality —
    /// Character holds only scalar and nested scalar records, so whole-
    /// record equality covers every persisted field).
    /// </summary>
    private static void CheckUnchanged(PartyFile expected, PartyFile actual, string what)
    {
        Checks.Equal(expected.Active.Count, actual.Active.Count, $"{what}: Active count");
        Checks.Equal(expected.Reserves.Count, actual.Reserves.Count, $"{what}: Reserves count");
        for (int i = 0; i < expected.Active.Count && i < actual.Active.Count; i++)
        {
            Checks.Equal(expected.Active[i], actual.Active[i], $"{what}: Active[{i}]");
        }

        for (int i = 0; i < expected.Reserves.Count && i < actual.Reserves.Count; i++)
        {
            Checks.Equal(expected.Reserves[i], actual.Reserves[i], $"{what}: Reserves[{i}]");
        }
    }

    /// <summary>The character with <paramref name="id"/> in <paramref name="list"/>, or null.</summary>
    private static Character? FindById(IReadOnlyList<Character> list, string id) =>
        list.FirstOrDefault(c => c.Id == id);

    /// <summary>True when <paramref name="action"/> throws <typeparamref name="TException"/>.</summary>
    private static bool Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (TException)
        {
            return true;
        }
    }

    /// <summary>
    /// Asserts <paramref name="action"/> throws <typeparamref name="TException"/>
    /// whose message contains <paramref name="id"/>; a missing throw or a
    /// different exception type is recorded as a failure (never crashes the
    /// suite run).
    /// </summary>
    private static void ThrowsNaming<TException>(Action action, string id, string what)
        where TException : Exception
    {
        try
        {
            action();
            Checks.Fail(what, $"expected {typeof(TException).Name}, nothing was thrown");
        }
        catch (TException ex)
        {
            Checks.True(ex.Message.Contains(id, StringComparison.Ordinal),
                $"{what}: the message names \"{id}\" (got: {ex.Message})");
        }
        catch (Exception ex)
        {
            Checks.Fail(what, $"expected {typeof(TException).Name}, got {ex.GetType().Name}: {ex.Message}");
        }
    }
}
