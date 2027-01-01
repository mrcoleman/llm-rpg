using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

/// <summary>Seeded level-1 character generation. <see cref="Roll"/> draws race / base class / Duty / Faith in a fixed order; <see cref="Rename"/> replaces a name on a copy.</summary>
public static class CharacterRoll
{
    private static readonly string[] Duties = ["lawful", "neutral", "chaotic"];

    private static readonly string[] Faiths = ["holy", "neutral", "dark"];

    public static IReadOnlyList<string> Genders { get; } = ["male", "female"];

    public const int StatPointBudget = 10;

    public const int MaxStatPointsPerStat = 5;

    /// <summary>
    /// Rolls a fresh level-1 character: race, base class, Duty and Faith are drawn from <paramref name="rng"/> in a fixed order (part of the determinism contract), then Id/Name as passed, with base-class HP/TP and empty equipment. The caller owns the RNG stream and id assignment.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="rng"/> is null.</exception>
    public static Character Roll(SeededRng rng, string id, string name)
    {
        ArgumentNullException.ThrowIfNull(rng);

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
    /// Creates a player-designed level-1 character from explicit choices (name, race, base class, gender, portrait and a valid stat allocation). Duty/Faith default to neutral; HP/TP come from the base-class table.
    /// </summary>
    /// <exception cref="ArgumentException">Any argument is blank/invalid, not in the active pack's vocabulary, not a base class, or the stat allocation breaks the budget rules.</exception>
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

    /// <summary>Validates a creation stat allocation: each attribute 0..<see cref="MaxStatPointsPerStat"/>, total exactly <see cref="StatPointBudget"/>.</summary>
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

    /// <summary>Returns a new character identical to <paramref name="c"/> except for the name; the input is not mutated.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="c"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="newName"/> is null, empty or whitespace-only.</exception>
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
