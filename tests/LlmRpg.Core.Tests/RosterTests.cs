using System.Text.Json;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Suite for <see cref="StartingRoster"/> (T4.2, spec §8.1 / Appendix A.8,
/// D6): determinism per seed, the 8-recruit shape across many seeds (exact
/// char_01..char_08 ids, unique names, D9 race/base-class sets, level 1,
/// per-class base HP/TP, 6/2 active/reserves split), and a weak
/// different-seeds-differ check. Also covers <see cref="CharacterRoll"/>
/// (T1.5): equal-seed roll determinism, the §8.1 race/class/duty/faith
/// vocabularies across 50 seeds, and Rename preserving everything but the
/// name (null/blank names throw). T2.1 upgrades the roster to full
/// <see cref="Character"/> records (D2): the appended shape check verifies
/// every recruit is a fresh roll — level 1, exp 0, empty equipment, None
/// resistances, duty/faith in the §8.1 vocabularies.
/// </summary>
public static class RosterTests
{
    // The contract values, pinned independently of the implementation:
    // the D9 allowed sets, the §8.1 alignment vocabularies and the tunable
    // per-class base HP/TP table.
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
        DeterministicPerSeed();
        RosterShapeAcrossSeeds();
        DifferentSeedsProduceDifferentRosters();
        RollIsDeterministic();
        RollStaysInVocabulary();
        RenamePreservesEverythingButName();
        RenameRejectsBlankNames();
        RosterHoldsFullCharacterRecruits(); // T2.1 — full-character shape
    }

    private static void DeterministicPerSeed()
    {
        // Same seed twice → identical roster. PartyFile holds lists, so
        // whole-record equality is not usable (see the CampaignModelsTests
        // note) — compare re-serialized JSON instead, which covers every
        // value. Includes the extreme seeds.
        foreach (long seed in new[] { 0L, 1L, 918273L, long.MinValue, long.MaxValue })
        {
            string first = JsonSerializer.Serialize(StartingRoster.Generate(seed));
            string second = JsonSerializer.Serialize(StartingRoster.Generate(seed));
            Checks.Equal(first, second, $"seed {seed}: same seed twice yields the same roster");
        }
    }

    private static void RosterShapeAcrossSeeds()
    {
        // 30 small seeds plus the two extremes.
        long[] seeds = new long[32];
        for (int i = 0; i < 30; i++)
        {
            seeds[i] = i;
        }

        seeds[30] = long.MinValue;
        seeds[31] = long.MaxValue;

        foreach (long seed in seeds)
        {
            PartyFile roster = StartingRoster.Generate(seed);
            string at = $"seed {seed}";

            // 6 active (char_01..char_06), 2 reserves
            // (char_07..char_08), 8 recruits total.
            Checks.Equal(6, roster.Active.Count, $"{at}: Active.Count");
            Checks.Equal(2, roster.Reserves.Count, $"{at}: Reserves.Count");
            Checks.Equal(8, roster.Active.Count + roster.Reserves.Count, $"{at}: roster size");

            // Ids are exactly char_01..char_08 in draw order (also unique).
            for (int j = 0; j < roster.Active.Count; j++)
            {
                Checks.Equal($"char_{j + 1:00}", roster.Active[j].Id, $"{at}: Active[{j}] id");
            }

            for (int j = 0; j < roster.Reserves.Count; j++)
            {
                Checks.Equal($"char_{j + 7:00}", roster.Reserves[j].Id, $"{at}: Reserves[{j}] id");
            }

            // Unique full names across the whole roster.
            List<Character> all = [.. roster.Active, .. roster.Reserves];
            HashSet<string> names = new(all.Select(c => c.Name));
            Checks.Equal(8, names.Count, $"{at}: unique names");

            foreach (Character recruit in all)
            {
                Checks.True(AllowedRaces.Contains(recruit.Race),
                    $"{at}: {recruit.Id} race \"{recruit.Race}\" is in the D9 set");
                Checks.True(AllowedBaseClasses.Contains(recruit.ClassId),
                    $"{at}: {recruit.Id} class_id \"{recruit.ClassId}\" is in the D9 set");
                Checks.Equal(1, recruit.Level, $"{at}: {recruit.Id} level");

                // HP/TP are positive and match the per-class base table.
                (int hp, int tp) = ExpectedBaseStats[recruit.ClassId];
                Checks.True(recruit.Hp > 0, $"{at}: {recruit.Id} hp > 0");
                Checks.True(recruit.Tp > 0, $"{at}: {recruit.Id} tp > 0");
                Checks.Equal(hp, recruit.Hp, $"{at}: {recruit.Id} hp matches {recruit.ClassId} table");
                Checks.Equal(tp, recruit.Tp, $"{at}: {recruit.Id} tp matches {recruit.ClassId} table");
            }
        }
    }

    private static void DifferentSeedsProduceDifferentRosters()
    {
        // Weak divergence check (not a strong assertion — the card only asks
        // that rosters differ across seeds, and collision is astronomically
        // unlikely): different seeds must not produce byte-identical
        // rosters, which would mean the seed is being ignored.
        foreach ((long a, long b) in new[] { (1L, 2L), (918273L, 42L), (long.MinValue, long.MaxValue) })
        {
            string rosterA = JsonSerializer.Serialize(StartingRoster.Generate(a));
            string rosterB = JsonSerializer.Serialize(StartingRoster.Generate(b));
            Checks.True(rosterA != rosterB, $"seeds {a} and {b} produce different rosters");
        }
    }

    // ═══ T1.5 — CharacterRoll: seeded rolls + rename ═══════════════════════

    private static void RollIsDeterministic()
    {
        // Two INDEPENDENT equal-seed SeededRngs fed to two Roll calls must
        // produce equal records. Character is a record, so value equality
        // compares EVERY persisted field — including the nested Equipment
        // and Resistances records — covering the same-seed contract.
        foreach (long seed in new[] { 0L, 1L, 918273L, long.MinValue, long.MaxValue })
        {
            Character first = CharacterRoll.Roll(new SeededRng(seed), "char_test", "Tester");
            Character second = CharacterRoll.Roll(new SeededRng(seed), "char_test", "Tester");
            Checks.Equal(first, second, $"seed {seed}: equal-seed rolls produce equal characters");
        }
    }

    private static void RollStaysInVocabulary()
    {
        // Across 50 seeds: every rolled value stays in its vocabulary, the
        // roll is a fresh level-1 recruit (id/name passed through, exp 0,
        // empty equipment, no resistances), and Hp/Tp match the rolled
        // class's base table. Invariants/bounds only (D7 — no magic draws).
        for (int seed = 0; seed < 50; seed++)
        {
            Character c = CharacterRoll.Roll(new SeededRng(seed), "char_test", "Tester");
            string at = $"seed {seed}";

            Checks.Equal("char_test", c.Id, $"{at}: id is passed through");
            Checks.Equal("Tester", c.Name, $"{at}: name is passed through");
            Checks.True(AllowedRaces.Contains(c.Race), $"{at}: race \"{c.Race}\" is in the D9 set");
            Checks.True(AllowedBaseClasses.Contains(c.ClassId), $"{at}: class \"{c.ClassId}\" is in the D9 base-class set");
            Checks.True(AllowedDuties.Contains(c.Duty), $"{at}: duty \"{c.Duty}\" is in the §8.1 set");
            Checks.True(AllowedFaiths.Contains(c.Faith), $"{at}: faith \"{c.Faith}\" is in the §8.1 set");

            // Fresh level-1 recruit.
            Checks.Equal(1, c.Level, $"{at}: level is 1");
            Checks.Equal(0L, c.Exp, $"{at}: exp is 0");
            Checks.Equal(new CharacterEquipment(null, null, null, null, null), c.Equipment, $"{at}: equipment is empty");
            Checks.Equal(CharacterResistances.None, c.Resistances, $"{at}: resistances are None");

            // Hp/Tp match the rolled class's base table.
            (int hp, int tp) = ExpectedBaseStats[c.ClassId];
            Checks.True(c.Hp > 0, $"{at}: hp > 0");
            Checks.True(c.Tp > 0, $"{at}: tp > 0");
            Checks.Equal(hp, c.Hp, $"{at}: hp matches the {c.ClassId} table");
            Checks.Equal(tp, c.Tp, $"{at}: tp matches the {c.ClassId} table");
        }
    }

    private static void RenamePreservesEverythingButName()
    {
        Character c = CharacterRoll.Roll(new SeededRng(42), "char_07", "Old Name");
        Character renamed = CharacterRoll.Rename(c, "New Name");

        // Every persisted field survives except the name.
        Checks.Equal("New Name", renamed.Name, "Rename applies the new name");
        Checks.Equal(c.Id, renamed.Id, "Rename preserves the id");
        Checks.Equal(c.Race, renamed.Race, "Rename preserves the race");
        Checks.Equal(c.ClassId, renamed.ClassId, "Rename preserves the class");
        Checks.Equal(c.Level, renamed.Level, "Rename preserves the level");
        Checks.Equal(c.Exp, renamed.Exp, "Rename preserves the exp");
        Checks.Equal(c.Hp, renamed.Hp, "Rename preserves the hp");
        Checks.Equal(c.Tp, renamed.Tp, "Rename preserves the tp");
        Checks.Equal(c.Equipment, renamed.Equipment, "Rename preserves the equipment");
        Checks.Equal(c.Resistances, renamed.Resistances, "Rename preserves the resistances");
        Checks.Equal(c.Duty, renamed.Duty, "Rename preserves the duty");
        Checks.Equal(c.Faith, renamed.Faith, "Rename preserves the faith");

        // The input character is not mutated (records are immutable).
        Checks.Equal("Old Name", c.Name, "Rename does not mutate the input character");
    }

    private static void RenameRejectsBlankNames()
    {
        Character c = CharacterRoll.Roll(new SeededRng(42), "char_07", "Old Name");

        // Null, empty and whitespace-only names all throw ArgumentException
        // (the documented Rename failure mode); the input is untouched.
        Checks.True(ThrowsArgumentException(() => CharacterRoll.Rename(c, null!)),
            "Rename(null) throws ArgumentException");
        Checks.True(ThrowsArgumentException(() => CharacterRoll.Rename(c, "")),
            "Rename(\"\") throws ArgumentException");
        Checks.True(ThrowsArgumentException(() => CharacterRoll.Rename(c, "   ")),
            "Rename(spaces) throws ArgumentException");
        Checks.True(ThrowsArgumentException(() => CharacterRoll.Rename(c, "\t\n ")),
            "Rename(whitespace) throws ArgumentException");
        Checks.Equal("Old Name", c.Name, "a rejected rename leaves the input unchanged");
    }

    // ═══ T2.1 — full-character roster shape ═══════════════════════════════

    /// <summary>
    /// T2.1 (D2/D6): the roster holds FULL <see cref="Character"/> records —
    /// 8 characters in a 6/2 active/reserves split with ids char_01..
    /// char_08, each a fresh <see cref="CharacterRoll.Roll"/>: level 1, exp
    /// 0, all-empty equipment, <see cref="CharacterResistances.None"/>,
    /// duty/faith in the §8.1 vocabularies and hp/tp from the rolled
    /// class's base table. Invariants only (D7 — no magic draws); checked
    /// across a small seed set including the extremes.
    /// </summary>
    private static void RosterHoldsFullCharacterRecruits()
    {
        foreach (long seed in new[] { 0L, 1L, 7L, 918273L, long.MinValue, long.MaxValue })
        {
            PartyFile roster = StartingRoster.Generate(seed);
            string at = $"seed {seed}";

            // 6 active (char_01..char_06) + 2 reserves
            // (char_07..char_08) = 8 full characters.
            Checks.Equal(6, roster.Active.Count, $"{at}: Active.Count");
            Checks.Equal(2, roster.Reserves.Count, $"{at}: Reserves.Count");

            List<Character> all = [.. roster.Active, .. roster.Reserves];
            Checks.Equal(8, all.Count, $"{at}: 8 full characters");
            for (int j = 0; j < all.Count; j++)
            {
                Checks.Equal($"char_{j + 1:00}", all[j].Id, $"{at}: [{j}] id char_{j + 1:00}");
            }

            foreach (Character recruit in all)
            {
                string ctx = $"{at}: {recruit.Id}";
                Checks.Equal(1, recruit.Level, $"{ctx}: level 1");
                Checks.Equal(0L, recruit.Exp, $"{ctx}: exp 0");
                Checks.Equal(new CharacterEquipment(null, null, null, null, null),
                    recruit.Equipment, $"{ctx}: equipment all-empty");
                Checks.Equal(CharacterResistances.None, recruit.Resistances,
                    $"{ctx}: resistances are None");
                Checks.True(AllowedDuties.Contains(recruit.Duty),
                    $"{ctx}: duty \"{recruit.Duty}\" is in the §8.1 set");
                Checks.True(AllowedFaiths.Contains(recruit.Faith),
                    $"{ctx}: faith \"{recruit.Faith}\" is in the §8.1 set");

                // HP/TP match the rolled class's base table.
                (int hp, int tp) = ExpectedBaseStats[recruit.ClassId];
                Checks.Equal(hp, recruit.Hp, $"{ctx}: hp matches the {recruit.ClassId} table");
                Checks.Equal(tp, recruit.Tp, $"{ctx}: tp matches the {recruit.ClassId} table");
            }
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> and returns true iff it threw an
    /// <see cref="ArgumentException"/> (or a subclass such as
    /// <see cref="ArgumentNullException"/>).
    /// </summary>
    private static bool ThrowsArgumentException(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}