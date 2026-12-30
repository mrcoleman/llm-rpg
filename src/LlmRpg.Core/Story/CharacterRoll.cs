using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

// Character rolls (T1.5): the seeded level-1 character generator shared by
// the starting roster (T2.1) and the Guild Hall hire (T2.2 — spec §8.1:
// hires are "rolled like the starting roster"). A roll consumes four
// SeededRng.Pick draws in a FIXED order — race, base class, Duty, Faith —
// so two equal-seed streams yield equal characters. The caller owns the
// RNG stream and the id (T2.2's PartyOps.Hire assigns char_NN). Only the
// D9 base classes are rolled: branch/elite classes come from class
// changes, a later milestone (§8.2). Alignment vocabularies are the §8.1
// light axes (Duty: Lawful/Neutral/Chaotic; Faith: Holy/Neutral/Dark).

/// <summary>
/// Seeded level-1 character generation (spec §8.1, T1.5):
/// <see cref="Roll"/> draws race / base class / Duty / Faith from the
/// caller's <see cref="SeededRng"/> in a fixed order and returns a fresh
/// <see cref="Character"/>; <see cref="Rename"/> swaps a character's name
/// preserving everything else (§8.1 "every player character — seed or
/// hire — can be renamed").
/// </summary>
public static class CharacterRoll
{
    /// <summary>The Duty alignment vocabulary (§8.1: Lawful/Neutral/Chaotic).</summary>
    private static readonly string[] Duties = ["lawful", "neutral", "chaotic"];

    /// <summary>The Faith alignment vocabulary (§8.1: Holy/Neutral/Dark).</summary>
    private static readonly string[] Faiths = ["holy", "neutral", "dark"];

    /// <summary>The selectable character gender vocabulary ("male" / "female").</summary>
    public static IReadOnlyList<string> Genders { get; } = ["male", "female"];

    /// <summary>Total attribute points a player distributes during character creation.</summary>
    public const int StatPointBudget = 10;

    /// <summary>Maximum points a player may put into any single attribute during creation.</summary>
    public const int MaxStatPointsPerStat = 5;

    /// <summary>
    /// Rolls a fresh level-1 <see cref="Character"/> from
    /// <paramref name="rng"/>: four seeded <see cref="SeededRng.Pick{T}"/>
    /// draws in a FIXED order — race (<see cref="StartingRoster.Races"/>),
    /// base class (<see cref="StartingRoster.BaseClasses"/>; branch/elite
    /// classes come from class changes, a later milestone), Duty, Faith —
    /// then Id/Name as passed, Level 1, Exp 0, the per-class level-1 base
    /// HP/TP (<see cref="StartingRoster.BaseStats"/>), all-empty equipment
    /// and <see cref="CharacterResistances.None"/> resistances.
    /// </summary>
    /// <remarks>
    /// The same roll drives the starting roster (T2.1) and the Guild Hall
    /// hire (T2.2 — §8.1 "rolled like the starting roster"); id assignment
    /// is the CALLER's job. The draw order is part of the determinism
    /// contract: two equal-seed <see cref="SeededRng"/> streams fed to
    /// <see cref="Roll"/> in the same order yield equal characters.
    /// </remarks>
    /// <param name="rng">The caller-owned random stream (campaign seed per Appendix A.1 rule 6).</param>
    /// <param name="id">The character id, carried through as-is (T2.2 assigns <c>char_NN</c> for hires).</param>
    /// <param name="name">The character name, carried through as-is.</param>
    /// <returns>A new level-1 <see cref="Character"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rng"/> is null.</exception>
    public static Character Roll(SeededRng rng, string id, string name)
    {
        ArgumentNullException.ThrowIfNull(rng);

        // Fixed draw order: race → base class → Duty → Faith.
        string race = rng.Pick(StartingRoster.Races);
        string baseClass = rng.Pick(StartingRoster.BaseClasses);
        string duty = rng.Pick(Duties);
        string faith = rng.Pick(Faiths);
        (int hp, int tp) = StartingRoster.BaseStats(baseClass);

        return new Character(
            Id: id,
            Name: name,
            Race: race,
            ClassId: baseClass,
            Level: 1,
            Exp: 0,
            Hp: hp,
            Tp: tp,
            Equipment: new CharacterEquipment(null, null, null, null, null),
            Resistances: CharacterResistances.None,
            Duty: duty,
            Faith: faith);
    }

    /// <summary>
    /// Creates a player-designed level-1 character from explicit choices
    /// (the Guild Hall create-character flow): name, race, base class,
    /// gender, portrait path and a valid 10-point stat allocation. The
    /// character's Duty/Faith default to neutral (rolls use <see cref="Roll"/>
    /// for the seeded alignment draw). Level-1 HP/TP come from the base
    /// class table (<see cref="StartingRoster.BaseStats"/>).
    /// </summary>
    /// <param name="id">The character id (the guild assigns the next free char_NN).</param>
    /// <param name="name">The non-blank display name (stored trimmed).</param>
    /// <param name="race">One of the active theme pack's race ids.</param>
    /// <param name="classId">One of the active theme pack's base-class ids.</param>
    /// <param name="gender">One of <see cref="Genders"/> ("male"/"female").</param>
    /// <param name="statBonus">
    /// The allocated attribute bonus — each stat 0..<see cref="MaxStatPointsPerStat"/>,
    /// total exactly <see cref="StatPointBudget"/>.
    /// </param>
    /// <param name="portrait">
    /// The chosen character portrait path relative to the pack assets root,
    /// or null/empty to fall back to the race × class portrait.
    /// </param>
    /// <param name="duty">The Duty alignment (one of lawful/neutral/chaotic).</param>
    /// <param name="faith">The Faith alignment (one of holy/neutral/dark).</param>
    /// <exception cref="ArgumentException">
    /// Any argument is blank/invalid, the race/class/gender/alignment is not
    /// in the active pack's vocabulary, the class is not a base class, or the
    /// stat allocation does not match the 10-point / 5-per-stat rules.
    /// </exception>
    public static Character Create(
        string id,
        string name,
        string race,
        string classId,
        string gender,
        CharacterStatBonus statBonus,
        string? portrait = null,
        string duty = "neutral",
        string faith = "neutral")
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("Character id must not be blank.", nameof(id));
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Character name must not be blank.", nameof(name));
        }

        ThemePack pack = ThemePackRegistry.Current;
        if (!pack.RacesById.ContainsKey(race))
        {
            throw new ArgumentException(
                $"Unknown race '{race}' — races must be one of the active theme pack's vocabulary "
                + $"({string.Join(", ", pack.Races.Select(r => r.Id))}).", nameof(race));
        }

        if (!pack.ClassesById.TryGetValue(classId, out ClassDef? classDef))
        {
            throw new ArgumentException(
                $"Unknown class '{classId}' — classes must be one of the active theme pack's vocabulary "
                + $"({string.Join(", ", pack.Classes.Select(c => c.Id))}).", nameof(classId));
        }

        if (classDef.Tier != "base")
        {
            throw new ArgumentException(
                $"Class '{classId}' is not a base class — character creation starts at a base class.",
                nameof(classId));
        }

        if (!Genders.Contains(gender, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Unknown gender '{gender}' — genders must be one of ({string.Join(", ", Genders)}).",
                nameof(gender));
        }

        ValidateStatBonus(statBonus);

        if (!Duties.Contains(duty, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Unknown duty '{duty}' — duties must be one of ({string.Join(", ", Duties)}).", nameof(duty));
        }

        if (!Faiths.Contains(faith, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Unknown faith '{faith}' — faiths must be one of ({string.Join(", ", Faiths)}).", nameof(faith));
        }

        (int hp, int tp) = StartingRoster.BaseStats(classId);

        return new Character(
            Id: id,
            Name: name.Trim(),
            Race: race,
            ClassId: classId,
            Level: 1,
            Exp: 0,
            Hp: hp,
            Tp: tp,
            Equipment: new CharacterEquipment(null, null, null, null, null),
            Resistances: CharacterResistances.None,
            Duty: duty,
            Faith: faith,
            Gender: gender,
            Portrait: string.IsNullOrWhiteSpace(portrait) ? null : portrait.Trim(),
            StatBonus: statBonus);
    }

    /// <summary>
    /// Validates a creation stat allocation: each of the six attributes
    /// 0..<see cref="MaxStatPointsPerStat"/>, total exactly
    /// <see cref="StatPointBudget"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="statBonus"/> is null.</exception>
    /// <exception cref="ArgumentException">The allocation breaks a rule.</exception>
    public static void ValidateStatBonus(CharacterStatBonus statBonus)
    {
        ArgumentNullException.ThrowIfNull(statBonus);

        int[] values = [statBonus.Str, statBonus.Vit, statBonus.Int, statBonus.Wis, statBonus.Agi, statBonus.Luc];
        string[] names = ["str", "vit", "int", "wis", "agi", "luc"];
        for (int i = 0; i < values.Length; i++)
        {
            if (values[i] < 0 || values[i] > MaxStatPointsPerStat)
            {
                throw new ArgumentException(
                    $"Stat '{names[i]}' allocation {values[i]} is out of range 0..{MaxStatPointsPerStat}.",
                    nameof(statBonus));
            }
        }

        if (statBonus.Total != StatPointBudget)
        {
            throw new ArgumentException(
                $"Stat allocation total is {statBonus.Total}; exactly {StatPointBudget} points must be spent.",
                nameof(statBonus));
        }
    }

    /// <summary>
    /// Returns a NEW <see cref="Character"/> identical to
    /// <paramref name="c"/> but with <see cref="Character.Name"/> set to
    /// <paramref name="newName"/> — every other persisted field is
    /// preserved (§8.1: every player character, seed or hire, can be
    /// renamed). The input record is not mutated.
    /// </summary>
    /// <param name="c">The character to rename.</param>
    /// <param name="newName">The new name — must not be null, empty or whitespace-only.</param>
    /// <returns>A new <see cref="Character"/> with the new name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="c"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="newName"/> is null, empty or whitespace-only.
    /// </exception>
    public static Character Rename(Character c, string newName)
    {
        ArgumentNullException.ThrowIfNull(c);
        if (string.IsNullOrWhiteSpace(newName))
        {
            throw new ArgumentException("New name must not be null, empty or whitespace.", nameof(newName));
        }

        return c with { Name = newName };
    }
}
