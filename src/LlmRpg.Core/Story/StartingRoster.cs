using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

// Starting roster generator (spec §8.1 / Appendix A.8, design decision D6):
// at campaign start a seeded pool of 8 recruits is generated — each a full
// level-1 Character (T2.1/D2: name, race, base class, duty, faith and the
// per-class base HP/TP) — where the first 6 recruits form the starting
// active party and the remaining 2 wait as guild reserves. Names come from
// small placeholder fantasy pools (first × surname combinations); races and
// base classes are the D9 sets ("human"/"elf"/"dwarf"/"halfling" and
// "fighter"/"mage"/"acolyte"/"rogue"). Every recruit is rolled by
// CharacterRoll.Roll from the SAME seeded stream, so all randomness derives
// from the campaign seed via SeededRng (Appendix A.1 rule 6) and the roster
// is deterministic and replayable. HP/TP are fixed per-class base values
// (tunable POC constants — no jitter).

/// <summary>
/// Generates the starting roster of recruits for a new campaign (spec §8.1,
/// Appendix A.8; the 6/2 active/reserves split — owner decision 2026-12-26,
/// superseding D6's 4/4).
/// </summary>
public static class StartingRoster
{
    /// <summary>Number of recruits generated at campaign start (§8.1).</summary>
    private const int RosterSize = 8;

    /// <summary>
    /// Size of the starting active party; the remaining recruits become
    /// guild reserves (design decision D6).
    /// </summary>
    private const int ActivePartySize = 6;

    /// <summary>The active theme pack's race ids (§8.1).</summary>
    internal static string[] Races => ThemePackRegistry.Current.Races.Select(r => r.Id).ToArray();

    /// <summary>The active theme pack's base-class ids (§8.2).</summary>
    internal static string[] BaseClasses =>
        ThemePackRegistry.Current.Classes.Where(c => c.Tier == "base").Select(c => c.Id).ToArray();

    // Theme pack name pools for rolled recruits (package-owned content).
    internal static string[] FirstNames => [.. ThemePackRegistry.Current.Story.FirstNames];
    internal static string[] Surnames => [.. ThemePackRegistry.Current.Story.Surnames];

    /// <summary>
    /// Generates the deterministic starting roster for the given campaign
    /// seed: 8 recruits with ids <c>char_01</c>.._<c>char_08</c>, each a
    /// full <see cref="Character"/> rolled by <see cref="CharacterRoll.Roll"/>
    /// (T2.1/D2 — unique seeded name, seeded race and base class, duty and
    /// faith, per-class level-1 base HP/TP). The first
    /// <see cref="ActivePartySize"/> recruits (char_01..char_06) form
    /// <see cref="PartyFile.Active"/>; the remaining two (char_07..char_08)
    /// are <see cref="PartyFile.Reserves"/>.
    /// </summary>
    /// <remarks>
    /// Deterministic draw order — one <see cref="SeededRng"/> over the
    /// campaign seed consumes randomness as:
    /// <list type="number">
    /// <item>
    /// a Fisher–Yates <see cref="SeededRng.Shuffle{T}"/> of the full-name
    /// candidate deck (all first × surname combinations, fixed order); the
    /// first 8 deck entries are the recruits' unique names;
    /// </item>
    /// <item>
    /// per recruit <c>i</c> = 0..7, in id order char_01..char_08: one
    /// <see cref="CharacterRoll.Roll"/> with id <c>char_{i+1:00}</c> and the
    /// i-th shuffled deck entry as name — four seeded
    /// <see cref="SeededRng.Pick{T}"/> draws in the roll's fixed order:
    /// race → base class → Duty → Faith.
    /// </item>
    /// </list>
    /// </remarks>
    /// <param name="seed">The campaign-scoped seed (Appendix A.1 rule 6).</param>
    /// <returns>The starting <see cref="PartyFile"/> — 6 active, 2 reserves.</returns>
    public static PartyFile Generate(long seed)
    {
        SeededRng rng = new(seed);

        // Candidate full names: every first × surname combination, built in
        // fixed order, then shuffled — distinct combinations give distinct
        // full names, so the first 8 entries are unique.
        List<string> deck = new(FirstNames.Length * Surnames.Length);
        foreach (string first in FirstNames)
        {
            foreach (string surname in Surnames)
            {
                deck.Add($"{first} {surname}");
            }
        }

        rng.Shuffle(deck);

        // T2.1/D2: each recruit is a full Character rolled from the SAME rng
        // stream after the name-deck shuffle — fixed draw order race → base
        // class → Duty → Faith (CharacterRoll.Roll), id char_NN in draw
        // order, name from the shuffled deck.
        List<Character> recruits = new(RosterSize);
        for (int i = 0; i < RosterSize; i++)
        {
            recruits.Add(CharacterRoll.Roll(
                rng, $"char_{i + 1:00}", deck[i]));
        }

        // D6: the first ActivePartySize recruits start active; the rest are
        // guild reserves.
        return new PartyFile(
            Active: recruits.Take(ActivePartySize).ToList(),
            Reserves: recruits.Skip(ActivePartySize).ToList());
    }

    /// <summary>
    /// Level-1 base HP/TP per base class — tunable POC constants, no jitter
    /// (fighters tanky, mages frail but TP-rich, acolytes balanced, rogues
    /// middling; §8.2 class flavors). Keys are the D9 base-class ids.
    /// </summary>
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