using System.Text.Json;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

// Suite for the town clock (T1.1, M2 Phase 1 — plan docs/plans/m2.md §6):
// the four TimeOfDay values round-trip through TownTime.ToJson/FromJson (the
// exact §7 snake_case vocabulary — "morning"/"afternoon"/"evening"/"night"),
// FromJson rejects unknown/empty/null values (ArgumentException naming the
// value; null → ArgumentNullException — the documented guard), AfterRest is
// the ONE M2 advance rule (§7/D13 — (day + 1, Morning): 14 → 15 and 1 → 2
// pinned, plus the invariant that any day advances by exactly one at
// Morning), the CampaignMeta JSON round-trip preserves the new D3 "time"
// field (default AND non-default), a hand-written M1-era campaign.json
// WITHOUT a "time" key deserializes with Time == "morning" (JSON
// compatibility — D3: the primary-constructor parameter falls back to its
// default), and CampaignFactory.Create into a temp root still succeeds and
// writes time: "morning" (regression — the factory's named-argument
// construction keeps compiling and a fresh campaign starts in the morning).
// T1.6 APPEND (M5, D8): AfterDungeonTrip advances one phase per completed
// dive — all four transitions pinned (Night wraps to (day + 1, Morning)),
// the day untouched except the wrap, purity + determinism, and the
// out-of-range TimeOfDay guard; the existing AfterRest tests stay unchanged.
//
// Every test runs on a Guid-named temp root under
// Path.GetTempPath()/opencode (created/cleaned per test) — the real data
// dir is NEVER touched.

/// <summary>
/// Suite for <see cref="TownTime"/> (T1.1): the TimeOfDay JSON vocabulary
/// round-trip and rejection guards, the D13 rest rule (next morning), the
/// CampaignMeta "time" round-trip (D3), the legacy campaign.json
/// compatibility default, and the CampaignFactory fresh-campaign regression.
/// </summary>
public static class TownTimeTests
{
    public static void Run()
    {
        AllFourValuesRoundTrip();
        FromJsonRejectsUnknownAndEmpty();
        AfterRestIsNextMorning();
        AfterDungeonTripAdvancesOnePhase();
        AfterDungeonTripIsPureAndDeterministic();
        CampaignMetaJsonRoundTripPreservesTime();
        HandwrittenMetaWithoutTimeDefaultsToMorning();
        CampaignFactoryCreateWritesMorningTime();
    }

    /// <summary>
    /// All four values round-trip: <see cref="TownTime.ToJson"/> yields the
    /// exact §7 snake_case vocabulary (the strings ARE the JSON contract —
    /// pinned verbatim), and <see cref="TownTime.FromJson"/> maps each one
    /// back to its enum member.
    /// </summary>
    private static void AllFourValuesRoundTrip()
    {
        (string Json, TimeOfDay Time)[] vocabulary =
        [
            ("morning", TimeOfDay.Morning),
            ("afternoon", TimeOfDay.Afternoon),
            ("evening", TimeOfDay.Evening),
            ("night", TimeOfDay.Night),
        ];

        foreach ((string json, TimeOfDay time) in vocabulary)
        {
            Checks.Equal(json, TownTime.ToJson(time), $"ToJson({time}) is the §7 snake_case string");
            Checks.Equal(time, TownTime.FromJson(json), $"FromJson(\"{json}\") round-trips");
        }
    }

    /// <summary>
    /// <see cref="TownTime.FromJson"/> rejects bad input: unknown values
    /// ("dawn", "noon", "midnight", a padded variant) throw
    /// <see cref="ArgumentException"/> naming the value; the empty string
    /// throws <see cref="ArgumentException"/>; null throws
    /// <see cref="ArgumentNullException"/> (the documented guard — a
    /// subclass of ArgumentException).
    /// </summary>
    private static void FromJsonRejectsUnknownAndEmpty()
    {
        string[] unknown = ["dawn", "noon", "midnight", " morning", "morning!", "MORNINGx"];
        foreach (string value in unknown)
        {
            Checks.True(ThrowsExact<ArgumentException>(() => TownTime.FromJson(value)),
                $"FromJson(\"{value}\") throws ArgumentException");
        }

        Checks.True(ThrowsExact<ArgumentException>(() => TownTime.FromJson("")),
            "FromJson(\"\") throws ArgumentException");
        Checks.True(ThrowsExact<ArgumentNullException>(() => TownTime.FromJson(null!)),
            "FromJson(null) throws ArgumentNullException");
    }

    /// <summary>
    /// <see cref="TownTime.AfterRest"/> is the ONE M2 advance rule (§7/D13):
    /// rest → next morning. The card's pinned cases (14 → (15, Morning),
    /// 1 → (2, Morning)) plus the invariant sweep — every day in a small
    /// range advances by exactly one and resets to Morning.
    /// </summary>
    private static void AfterRestIsNextMorning()
    {
        (int Day, TimeOfDay Time) after14 = TownTime.AfterRest(14);
        Checks.Equal(15, after14.Day, "AfterRest(14) → day 15");
        Checks.Equal(TimeOfDay.Morning, after14.Time, "AfterRest(14) → Morning");

        (int Day, TimeOfDay Time) after1 = TownTime.AfterRest(1);
        Checks.Equal(2, after1.Day, "AfterRest(1) → day 2");
        Checks.Equal(TimeOfDay.Morning, after1.Time, "AfterRest(1) → Morning");

        // The invariant: the day advances by exactly one at Morning — for
        // every start day in the sweep (no other M2 rule touches the clock).
        foreach (int day in new[] { 1, 2, 13, 14, 365 })
        {
            (int d, TimeOfDay t) = TownTime.AfterRest(day);
            Checks.Equal(day + 1, d, $"AfterRest({day}) advances the day by exactly one");
            Checks.Equal(TimeOfDay.Morning, t, $"AfterRest({day}) lands on Morning");
        }
    }

    /// <summary>
    /// <see cref="TownTime.AfterDungeonTrip"/> (M5 T1.6, D8; §7 L221–223):
    /// one completed dive advances one phase —
    /// Morning→Afternoon→Evening→Night→(day + 1, Morning) — with the day
    /// counter untouched except at the Night wrap. All four transitions are
    /// pinned verbatim, plus a day sweep and an invalid-TimeOfDay guard.
    /// </summary>
    private static void AfterDungeonTripAdvancesOnePhase()
    {
        // All four transitions — the day is untouched except at the Night wrap.
        (int Day, TimeOfDay Time) fromMorning = TownTime.AfterDungeonTrip(3, TimeOfDay.Morning);
        Checks.Equal(3, fromMorning.Day, "Morning → Afternoon leaves the day untouched");
        Checks.Equal(TimeOfDay.Afternoon, fromMorning.Time, "AfterDungeonTrip(3, Morning) → Afternoon");

        (int Day, TimeOfDay Time) fromAfternoon = TownTime.AfterDungeonTrip(3, TimeOfDay.Afternoon);
        Checks.Equal(3, fromAfternoon.Day, "Afternoon → Evening leaves the day untouched");
        Checks.Equal(TimeOfDay.Evening, fromAfternoon.Time, "AfterDungeonTrip(3, Afternoon) → Evening");

        (int Day, TimeOfDay Time) fromEvening = TownTime.AfterDungeonTrip(3, TimeOfDay.Evening);
        Checks.Equal(3, fromEvening.Day, "Evening → Night leaves the day untouched");
        Checks.Equal(TimeOfDay.Night, fromEvening.Time, "AfterDungeonTrip(3, Evening) → Night");

        (int Day, TimeOfDay Time) fromNight = TownTime.AfterDungeonTrip(3, TimeOfDay.Night);
        Checks.Equal(4, fromNight.Day, "Night wrap advances the day by exactly one");
        Checks.Equal(TimeOfDay.Morning, fromNight.Time, "AfterDungeonTrip(3, Night) → Morning");

        // The day sweep: every non-Night phase keeps the start day; Night
        // wraps to the start day + 1 at Morning.
        foreach (int day in new[] { 1, 2, 14, 365 })
        {
            foreach (TimeOfDay time in new[]
                     {
                         TimeOfDay.Morning, TimeOfDay.Afternoon, TimeOfDay.Evening,
                     })
            {
                (int d, _) = TownTime.AfterDungeonTrip(day, time);
                Checks.Equal(day, d, $"AfterDungeonTrip({day}, {time}) keeps the day");
            }

            (int wrappedDay, TimeOfDay wrappedTime) =
                TownTime.AfterDungeonTrip(day, TimeOfDay.Night);
            Checks.Equal(day + 1, wrappedDay, $"AfterDungeonTrip({day}, Night) advances the day by exactly one");
            Checks.Equal(TimeOfDay.Morning, wrappedTime, $"AfterDungeonTrip({day}, Night) wraps to Morning");
        }

        // The out-of-range TimeOfDay guard (an invalid cast).
        Checks.True(ThrowsExact<ArgumentOutOfRangeException>(
                () => TownTime.AfterDungeonTrip(1, (TimeOfDay)99)),
            "AfterDungeonTrip with an unknown TimeOfDay throws ArgumentOutOfRangeException");
    }

    /// <summary>
    /// <see cref="TownTime.AfterDungeonTrip"/> is pure and deterministic:
    /// repeated calls with the same inputs yield equal results, four
    /// consecutive trips cycle through all four phases and land on
    /// <c>(day + 1, Morning)</c>, and the output depends only on the inputs.
    /// </summary>
    private static void AfterDungeonTripIsPureAndDeterministic()
    {
        (int Day, TimeOfDay Time) first = TownTime.AfterDungeonTrip(7, TimeOfDay.Evening);
        (int Day, TimeOfDay Time) second = TownTime.AfterDungeonTrip(7, TimeOfDay.Evening);
        Checks.Equal(first, second, "AfterDungeonTrip is deterministic (same inputs → equal result)");

        // Four trips from Morning return to (day + 1, Morning) — the full cycle.
        (int day, TimeOfDay time) = (7, TimeOfDay.Morning);
        foreach (TimeOfDay expected in new[]
                 {
                     TimeOfDay.Afternoon, TimeOfDay.Evening, TimeOfDay.Night, TimeOfDay.Morning,
                 })
        {
            (day, time) = TownTime.AfterDungeonTrip(day, time);
            Checks.Equal(expected, time, $"four-trip cycle lands on {expected}");
        }

        Checks.Equal(8, day, "four trips from day 7 land on day 8 (wrap once at Night)");
    }

    /// <summary>
    /// The D3 "time" field survives the CampaignMeta JSON round-trip: a
    /// non-default value serializes as the snake_case "time" key and reads
    /// back (whole-record equality — CampaignMeta is scalar-only), and the
    /// fresh-campaign default is "morning" (the constructor parameter
    /// default, emitted and preserved).
    /// </summary>
    private static void CampaignMetaJsonRoundTripPreservesTime()
    {
        CampaignMeta original = new(
            "Ashes of Rivenkeep",
            "The duke is dead; the roads are bandit-riddled.",
            "ramparts",
            Day: 3,
            Phase: "dungeon",
            StoryStep: 7,
            Status: "active",
            Seed: 918273645L,
            Time: "evening");

        string json = JsonSerializer.Serialize(original);
        Checks.True(json.Contains("\"time\":\"evening\"", StringComparison.Ordinal),
            "the D3 time field serializes as the snake_case \"time\" key");

        CampaignMeta? roundTripped = JsonSerializer.Deserialize<CampaignMeta>(json);
        Checks.NotNull(roundTripped, "deserialize yields a campaign meta");
        Checks.Equal(original, roundTripped!, "CampaignMeta round-trip preserves time (whole-record equality)");
        Checks.Equal("evening", roundTripped!.Time, "time survives the round-trip");

        // The fresh-campaign default: "morning" — emitted and preserved.
        CampaignMeta minimal = new("The Last Lamp", null, "citadel");
        Checks.Equal("morning", minimal.Time, "the default Time is \"morning\"");
        string minimalJson = JsonSerializer.Serialize(minimal);
        Checks.True(minimalJson.Contains("\"time\":\"morning\"", StringComparison.Ordinal),
            "the default time serializes as \"morning\"");
        Checks.Equal(minimal, JsonSerializer.Deserialize<CampaignMeta>(minimalJson)!,
            "default-Time CampaignMeta round-trip");
    }

    /// <summary>
    /// JSON compatibility (D3 — no migration, no shipped saves): a
    /// hand-written M1-era campaign.json — the §5.2 meta shape WITHOUT the
    /// "time" key — deserializes through <see cref="SaveRepository.ReadCampaignMeta"/>
    /// with <c>Time == "morning"</c> (the primary-constructor parameter falls
    /// back to its default), while every other field still reads.
    /// </summary>
    private static void HandwrittenMetaWithoutTimeDefaultsToMorning()
    {
        string root = NewTempRoot();
        try
        {
            const string id = "campaign_t11_legacy";
            string campaignDir = Path.Combine(root, "campaigns", id);
            Directory.CreateDirectory(campaignDir);

            // The pre-T1.1 campaign.json shape — no "time" key anywhere.
            File.WriteAllText(Path.Combine(campaignDir, "campaign.json"),
                """
                {
                  "name": "Legacy Campaign",
                  "premise": "Written before the time field existed.",
                  "castle_variant": "ramparts",
                  "day": 4,
                  "phase": "town",
                  "story_step": 2,
                  "status": "active",
                  "seed": 777
                }
                """);

            CampaignMeta meta = new SaveRepository(root).ReadCampaignMeta(id);
            Checks.Equal("morning", meta.Time,
                "a campaign.json without a \"time\" key deserializes to the \"morning\" default");

            // The other fields still read verbatim (no field was displaced).
            Checks.Equal("Legacy Campaign", meta.Name, "legacy meta: name");
            Checks.Equal("Written before the time field existed.", meta.Premise, "legacy meta: premise");
            Checks.Equal("ramparts", meta.CastleVariant, "legacy meta: castle_variant");
            Checks.Equal(4, meta.Day, "legacy meta: day");
            Checks.Equal("town", meta.Phase, "legacy meta: phase");
            Checks.Equal(2, meta.StoryStep, "legacy meta: story_step");
            Checks.Equal("active", meta.Status, "legacy meta: status");
            Checks.Equal(777L, meta.Seed, "legacy meta: seed");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Regression (D3/D13): <see cref="CampaignFactory.Create"/> into a temp
    /// root still succeeds with the new last optional parameter (its
    /// named-argument construction keeps compiling), the fresh campaign's
    /// meta carries <c>Time == "morning"</c>, the raw campaign.json writes
    /// the "time" key with the default, and <see
    /// cref="SaveRepository.ReadCampaignMeta"/> round-trips it.
    /// </summary>
    private static void CampaignFactoryCreateWritesMorningTime()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Regression Campaign", "The duke is dead; the roads are bandit-riddled.",
                4242L, repo, null));

            Checks.Equal("morning", summary.Meta.Time,
                "the created meta carries Time \"morning\"");

            // The raw campaign.json: the D3 "time" key is written with the
            // default value (parsed, not substring-matched — formatting-agnostic).
            string json = File.ReadAllText(
                Path.Combine(root, "campaigns", summary.Id, "campaign.json"));
            using JsonDocument doc = JsonDocument.Parse(json);
            Checks.True(doc.RootElement.TryGetProperty("time", out JsonElement time),
                "campaign.json carries the \"time\" key");
            Checks.Equal("morning", time.GetString(), "campaign.json time is \"morning\"");

            // The reader round-trips it.
            Checks.Equal("morning", repo.ReadCampaignMeta(summary.Id).Time,
                "ReadCampaignMeta preserves time");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-towntime-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// True when <paramref name="action"/> throws EXACTLY
    /// <typeparamref name="TException"/> (not a subclass — the null guard is
    /// pinned as ArgumentNullException, the unknown/empty cases as a plain
    /// ArgumentException).
    /// </summary>
    private static bool ThrowsExact<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (Exception ex)
        {
            return ex.GetType() == typeof(TException);
        }
    }
}
