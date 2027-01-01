using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

// Starting roster: 8 seeded level-1 recruits — first 6 active, last 2 guild
// reserves. Every recruit is rolled from the same campaign-seed stream, so
// the roster is deterministic and replayable.

/// <summary>Generates the starting roster of recruits for a new campaign (6 active, 2 reserves).</summary>
public static class StartingRoster
{
    private const int RosterSize = 8;

    private const int ActivePartySize = 6;

    internal static string[] Races => ThemePackRegistry.Current.Races.Select(r => r.Id).ToArray();

    internal static string[] BaseClasses =>
        ThemePackRegistry.Current.Classes.Where(c => c.Tier == "base").Select(c => c.Id).ToArray();

    internal static string[] FirstNames => [.. ThemePackRegistry.Current.Story.FirstNames];
    internal static string[] Surnames => [.. ThemePackRegistry.Current.Story.Surnames];

    /// <summary>
    /// Generates the deterministic starting roster for the given campaign seed: 8 recruits (ids <c>char_01</c>..<c>char_08</c>), first 6 active, last 2 reserves.
    /// Draw order (part of the determinism contract): shuffle the full-name deck (all first × surname combinations, fixed order), then per recruit in id order one <see cref="CharacterRoll.Roll"/> with the i-th shuffled name — race → base class → Duty → Faith.
    /// </summary>
    /// <param name="seed">The campaign seed.</param>
    /// <returns>The starting <see cref="PartyFile"/> — 6 active, 2 reserves.</returns>
    public static PartyFile Generate(long seed)
    {
        SeededRng rng = new(seed);

        // Every first × surname combination in fixed order, shuffled — first 8 entries are unique names.
        List<string> deck = new(FirstNames.Length * Surnames.Length);
        foreach (string first in FirstNames)
        {
            foreach (string surname in Surnames)
            {
                deck.Add($"{first} {surname}");
            }
        }

        rng.Shuffle(deck);

        // Each recruit rolled from the same rng stream after the name-deck shuffle: race → base class → Duty → Faith, id char_NN in draw order.
        List<Character> recruits = new(RosterSize);
        for (int i = 0; i < RosterSize; i++)
        {
            recruits.Add(CharacterRoll.Roll(
                rng, $"char_{i + 1:00}", deck[i]));
        }

        return new PartyFile(
            Active: recruits.Take(ActivePartySize).ToList(),
            Reserves: recruits.Skip(ActivePartySize).ToList());
    }

    /// <summary>Level-1 base HP/TP per base class from the active theme pack; throws for unknown or non-base classes.</summary>
    internal static (int Hp, int Tp) BaseStats(string baseClass)
    {
        ThemePack pack = ThemePackRegistry.Current;
        if (pack.ClassesById.TryGetValue(baseClass, out ClassDef? def)
            && def.Tier == "base" && def.BaseHp > 0)
        {
            return (def.BaseHp, def.BaseTp);
        }

        throw new ArgumentException($"Unknown base class '{baseClass}'.", nameof(baseClass));
    }
}