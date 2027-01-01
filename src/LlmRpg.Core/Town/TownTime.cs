namespace LlmRpg.Core.Town;

/// <summary>The town time-of-day: morning / afternoon / evening / night.</summary>
public enum TimeOfDay
{
    /// <summary>Fresh-campaign default and the state after every rest.</summary>
    Morning,
    Afternoon,
    Evening,
    Night,
}

/// <summary>
/// Town clock helpers: <see cref="ToJson"/>/<see cref="FromJson"/> map
/// <see cref="TimeOfDay"/> to snake_case JSON strings; <see cref="AfterRest"/>
/// advances to the next morning; <see cref="AfterDungeonTrip"/> advances
/// one phase per completed dive.
/// </summary>
public static class TownTime
{
    // Clock rules: rest advances one day to Morning; a completed dungeon
    // trip (exit or TPK) advances one phase, wrapping past Night.
    private const int RestDayAdvance = 1;
    private const int DungeonTripPhaseStep = 1;
    private const int PhasesPerDay = 4; // Morning → Afternoon → Evening → Night

    /// <summary>Maps <paramref name="time"/> to its snake_case JSON string.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="time"/> is not a <see cref="TimeOfDay"/> member.</exception>
    public static string ToJson(TimeOfDay time) => time switch
    {
        TimeOfDay.Morning => "morning",
        TimeOfDay.Afternoon => "afternoon",
        TimeOfDay.Evening => "evening",
        TimeOfDay.Night => "night",
        _ => throw new ArgumentOutOfRangeException(nameof(time), time,
            $"Unknown {nameof(TimeOfDay)} value {(int)time} — expected Morning, Afternoon, Evening or Night."),
    };

    /// <summary>
    /// Parses a snake_case JSON string back to a <see cref="TimeOfDay"/>.
    /// Casing-insensitive; surrounding whitespace is NOT trimmed.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty or unknown.</exception>
    public static TimeOfDay FromJson(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        return value.ToLowerInvariant() switch
        {
            "morning" => TimeOfDay.Morning,
            "afternoon" => TimeOfDay.Afternoon,
            "evening" => TimeOfDay.Evening,
            "night" => TimeOfDay.Night,
            _ => throw new ArgumentException(
                $"Unknown time-of-day value \"{value}\" — expected \"morning\", \"afternoon\", \"evening\" or \"night\".",
                nameof(value)),
        };
    }

    /// <summary>Rest advances to the next morning: <c>(day + 1, Morning)</c>.</summary>
    /// <param name="day">The current day counter (fresh campaigns start at 1).</param>
    /// <returns>The new day and time.</returns>
    public static (int Day, TimeOfDay Time) AfterRest(int day) =>
        (day + RestDayAdvance, TimeOfDay.Morning);

    /// <summary>
    /// A completed dungeon trip (exit or TPK) advances one phase; Night
    /// wraps to <c>(day + 1, Morning)</c>. Pure and deterministic.
    /// </summary>
    /// <param name="day">The current day counter (fresh campaigns start at 1).</param>
    /// <param name="time">The current time-of-day.</param>
    /// <returns>The new day and time — one phase later.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="time"/> is not a <see cref="TimeOfDay"/> member.</exception>
    public static (int Day, TimeOfDay Time) AfterDungeonTrip(int day, TimeOfDay time)
    {
        int current = time switch
        {
            TimeOfDay.Morning => 0,
            TimeOfDay.Afternoon => 1,
            TimeOfDay.Evening => 2,
            TimeOfDay.Night => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(time), time,
                $"Unknown {nameof(TimeOfDay)} value {(int)time} — expected Morning, Afternoon, Evening or Night."),
        };

        int advanced = current + DungeonTripPhaseStep;
        int extraDays = advanced / PhasesPerDay;
        return (day + extraDays, (TimeOfDay)(advanced % PhasesPerDay));
    }
}
