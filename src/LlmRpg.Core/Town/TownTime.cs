namespace LlmRpg.Core.Town;

// TownTime (T1.1, M2 Phase 1 — plan docs/plans/m2.md §6): the town clock —
// the time-of-day enum (§7 intro, Appendix A.4: "Day counter + time-of-day
// (morning / afternoon / evening / night)") with its snake_case JSON
// vocabulary, and the ONE M2 advance rule (design decision D13): an inn
// rest advances to the NEXT morning (Day + 1 — §7 "advance to next
// morning"). NO other advance rule exists in M2: dungeon trips were reserved
// for M5 (D13) and now exist as AfterDungeonTrip (M5 T1.6, D8: one phase
// forward per completed dive, Night wraps to next morning — §7 L221–223);
// the §7 "some services" advance has no chosen service yet (tunable — it
// joins the constants block below when picked). Time-of-day therefore stayed
// "morning" throughout M2; the evening/night phase-gated flavor (the tavern
// drunk only at night — §7) is M3 (D13).
//
// The JSON names are the plain snake_case strings of §7 — "morning",
// "afternoon", "evening", "night" — mapped by hand (no converter attribute:
// TimeOfDay is the presentation vocabulary; campaign.json stores the string
// directly as CampaignMeta.Time per D3).

/// <summary>
/// The town time-of-day (§7 intro, Appendix A.4): morning / afternoon /
/// evening / night. M2 keeps the clock at <see cref="Morning"/> throughout
/// (D13 — the only advance rule is rest → next morning); the evening/night
/// phase-gated flavor is M3.
/// </summary>
public enum TimeOfDay
{
    /// <summary>Morning — the fresh-campaign default and the state after every rest (D13).</summary>
    Morning,

    /// <summary>Afternoon — no M2 rule produces it yet (D13; M3 flavor).</summary>
    Afternoon,

    /// <summary>Evening — no M2 rule produces it yet (D13; M3 phase-gated flavor).</summary>
    Evening,

    /// <summary>Night — no M2 rule produces it yet (D13; the tavern-drunk flavor gates here in M3).</summary>
    Night,
}

/// <summary>
/// The town clock helpers (T1.1; spec §7 intro / Appendix A.4, D3/D13):
/// <see cref="ToJson"/> and <see cref="FromJson"/> map the
/// <see cref="TimeOfDay"/> vocabulary to the snake_case JSON strings,
/// <see cref="AfterRest"/> is the ONE M2 advance rule — rest → next morning
/// (Day + 1) — and <see cref="AfterDungeonTrip"/> is the M5 dungeon-trip
/// rule (one phase forward per completed dive).
/// </summary>
public static class TownTime
{
    // ═══ Clock-rule constants (D13 / D8) ══════════════════════════════════
    // ONE block for the clock rules. RestDayAdvance is FIXED by §7
    // ("advance to next morning") — not a tunable; DungeonTripPhaseStep is
    // the D8 tunable (owner may retune — e.g. a full day per dive); the §7
    // "some services" advance has no chosen service yet (tunable when
    // picked — it joins this block when its rule lands).

    // Days one rest advances the counter (§7: rest → next morning; D13).
    private const int RestDayAdvance = 1;

    // Phases one completed dungeon trip advances the clock (exit OR TPK —
    // §7 L221–223 "time advances on dungeon trips"; D8 tunable: the
    // phase-step is the retune point).
    private const int DungeonTripPhaseStep = 1;

    // The four TimeOfDay phases in one day (Morning → Afternoon → Evening →
    // Night); a step past Night wraps to Morning on the next day (D8).
    private const int PhasesPerDay = 4;

    /// <summary>
    /// Maps <paramref name="time"/> to its snake_case JSON string —
    /// "morning" / "afternoon" / "evening" / "night" (§7 vocabulary).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="time"/> is not one of the four <see cref="TimeOfDay"/>
    /// members (an out-of-range cast).
    /// </exception>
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
    /// Parses a snake_case JSON string ("morning" / "afternoon" / "evening" /
    /// "night") back to a <see cref="TimeOfDay"/>. Casing-insensitive (the
    /// SnakeCaseEnumConverter precedent — casing variants are accepted);
    /// surrounding whitespace is NOT trimmed (a padded value is unknown).
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// <paramref name="value"/> is empty or unknown — the message names the
    /// offending value.
    /// </exception>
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

    /// <summary>
    /// The ONE M2 clock advance (§7 intro: a rest advances to the next
    /// morning; D13): the day counter plus
    /// <see cref="RestDayAdvance"/>, at <see cref="TimeOfDay.Morning"/>. No
    /// other rule existed in M2 — the M5 dungeon-trip rule is
    /// <see cref="AfterDungeonTrip"/>; the "some services" advance has no
    /// chosen service yet.
    /// </summary>
    /// <param name="day">The current day counter (fresh campaigns start at 1).</param>
    /// <returns>The new day and time — <c>(day + 1, Morning)</c>.</returns>
    public static (int Day, TimeOfDay Time) AfterRest(int day) =>
        (day + RestDayAdvance, TimeOfDay.Morning);

    /// <summary>
    /// The M5 dungeon-trip clock rule (D8; spec §7 intro L221–223: "time
    /// advances on dungeon trips"; mandated for both a completed dive's exit
    /// AND a TPK — D7/D8): one completed trip advances ONE phase —
    /// Morning → Afternoon → Evening → Night — and Night wraps to
    /// <c>(day + 1, Morning)</c>. The day counter is untouched except at the
    /// Night wrap. Pure and deterministic (no clock, no RNG). The phase-step
    /// (<see cref="DungeonTripPhaseStep"/>) is the D8 tunable — the owner may
    /// retune (e.g. a full day per dive); the constants block is the single
    /// retune point.
    /// </summary>
    /// <param name="day">The current day counter (fresh campaigns start at 1).</param>
    /// <param name="time">The current time-of-day.</param>
    /// <returns>
    /// The new day and time — one phase later; <c>(day + 1, Morning)</c>
    /// after Night.
    /// </returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="time"/> is not one of the four <see cref="TimeOfDay"/>
    /// members (an out-of-range cast).
    /// </exception>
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
