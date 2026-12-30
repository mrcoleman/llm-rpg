using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for CampaignCompletion (M6 T1.4, spec A.2 §5.1 / A.4 §6.1 /
// A.7 §6.4; D12): the IsDue epilogue trigger and the Complete meta status
// transition.
//
// IsDue: false on a fresh arc (active/hidden entries); true when ONLY the
// final STORY quest's world entry is "completed" (regardless of world entry
// order) — including when the M4-appended side quests trail the story chain
// (shipped arc shape: N story quests then 3 Kind="side" quests); false when
// only a middle quest or only a trailing side quest is completed; false for
// an arc with no Kind="story" quest (side-only); false for null/empty/
// missing-id inputs, null entries, and non-ordinal status casing — never
// throws. Complete: flips Status to "completed", leaves every other field
// equal, never mutates the input, is idempotent, and tolerates null
// defensively. Save round-trip: WriteCampaignMeta + ReadCampaignMeta
// preserves "completed" and every other field.
//
// The round-trip test runs on a Guid-named temp root under
// Path.GetTempPath()/opencode (created/cleaned per test) — the real data
// dir is NEVER touched.

/// <summary>
/// Suite for <see cref="CampaignCompletion"/> (M6 T1.4, D12): the final-
/// story-quest completion trigger, the pure/idempotent completed-status
/// transition, defensive inputs, and the save round-trip.
/// </summary>
public static class CampaignCompletionTests
{
    public static void Run()
    {
        FreshArcIsNotDue();
        FinalQuestCompletedIsDue();
        MiddleQuestCompletedIsNotDue();
        ShippedShapeTrailingSideQuests();
        DefensiveInputsReturnFalse();
        CompleteFlipsStatusAndIsPure();
        CompleteIsIdempotentAndNullSafe();
        RepoRoundTripPreservesCompletedStatus();
    }

    /// <summary>
    /// A fresh arc: quest 1 active, later quests hidden — no world entry is
    /// completed → IsDue is false.
    /// </summary>
    private static void FreshArcIsNotDue()
    {
        StoryArcFile arc = SampleArc();
        WorldState world = WorldWith(
            new QuestEntry("q1", "active", true, "dg_crypt_01"),
            new QuestEntry("q2", "hidden", false, "dg_ember_02"),
            new QuestEntry("q3", "hidden", false, "dg_frost_03"));

        Checks.True(!CampaignCompletion.IsDue(world, arc),
            "fresh arc: every entry active/hidden → IsDue false");
    }

    /// <summary>
    /// Only the FINAL arc quest's world entry is "completed" (the earlier
    /// entries remain completed-or-active as applicable) → IsDue is true;
    /// world entry order does not matter (matched by id, ordinal).
    /// </summary>
    private static void FinalQuestCompletedIsDue()
    {
        StoryArcFile arc = SampleArc();

        // Only the final entry is completed; earlier entries stay untouched.
        WorldState onlyFinal = WorldWith(
            new QuestEntry("q1", "active", true, "dg_crypt_01"),
            new QuestEntry("q2", "hidden", false, "dg_ember_02"),
            new QuestEntry("q3", "completed", true, "dg_frost_03"));
        Checks.True(CampaignCompletion.IsDue(onlyFinal, arc),
            "only the final entry completed → IsDue true");

        // The world list order is reversed — still matched by id.
        WorldState reversedWorld = WorldWith(
            new QuestEntry("q3", "completed", true, "dg_frost_03"),
            new QuestEntry("q2", "ready_to_turn_in", true, "dg_ember_02"),
            new QuestEntry("q1", "completed", true, "dg_crypt_01"));
        Checks.True(CampaignCompletion.IsDue(reversedWorld, arc),
            "final entry completed (reversed world order) → IsDue true");

        // Status comparison is ordinal — different casing does not trigger.
        WorldState wrongCase = WorldWith(
            new QuestEntry("q1", "active", true, "dg_crypt_01"),
            new QuestEntry("q2", "hidden", false, "dg_ember_02"),
            new QuestEntry("q3", "Completed", true, "dg_frost_03"));
        Checks.True(!CampaignCompletion.IsDue(wrongCase, arc),
            "status \"Completed\" (non-ordinal) → IsDue false");

        // A final entry with the wrong id (same prefix) does not match.
        WorldState wrongId = WorldWith(
            new QuestEntry("q1", "active", true, "dg_crypt_01"),
            new QuestEntry("q2", "hidden", false, "dg_ember_02"),
            new QuestEntry("q30", "completed", true, "dg_frost_03"));
        Checks.True(!CampaignCompletion.IsDue(wrongId, arc),
            "final quest id missing (only a similar id) → IsDue false");
    }

    /// <summary>
    /// Shipped M4/D9 arc shape: the N story quests are followed by posted
    /// side quests (Kind="side", trailing arc.Quests[^1]). IsDue targets the
    /// last Kind="story" quest — never the trailing side entry.
    /// </summary>
    private static void ShippedShapeTrailingSideQuests()
    {
        StoryArcFile shippedArc = SampleShippedArc();

        // (a) Final STORY entry completed while every trailing side entry is
        // still "hidden" → IsDue true.
        WorldState storyDoneSideHidden = WorldWith(
            new QuestEntry("q1", "completed", true, "dg_crypt_01"),
            new QuestEntry("q2", "completed", true, "dg_ember_02"),
            new QuestEntry("q3", "completed", true, "dg_frost_03"),
            new QuestEntry("s1", "hidden", true, "dg_crypt_01"),
            new QuestEntry("s2", "hidden", true, "dg_crypt_01"),
            new QuestEntry("s3", "hidden", true, "dg_crypt_01"));
        Checks.True(CampaignCompletion.IsDue(storyDoneSideHidden, shippedArc),
            "shipped arc: final story completed + trailing side hidden → IsDue true");

        // (b) Only a trailing SIDE entry completed; final story hidden → false.
        WorldState sideDoneStoryHidden = WorldWith(
            new QuestEntry("q1", "completed", true, "dg_crypt_01"),
            new QuestEntry("q2", "completed", true, "dg_ember_02"),
            new QuestEntry("q3", "hidden", false, "dg_frost_03"),
            new QuestEntry("s1", "hidden", true, "dg_crypt_01"),
            new QuestEntry("s2", "hidden", true, "dg_crypt_01"),
            new QuestEntry("s3", "completed", true, "dg_crypt_01"));
        Checks.True(!CampaignCompletion.IsDue(sideDoneStoryHidden, shippedArc),
            "shipped arc: only trailing side completed + final story hidden → IsDue false");

        // (b') Same with final story active (not completed) → false.
        WorldState sideDoneStoryActive = WorldWith(
            new QuestEntry("q1", "completed", true, "dg_crypt_01"),
            new QuestEntry("q2", "completed", true, "dg_ember_02"),
            new QuestEntry("q3", "active", true, "dg_frost_03"),
            new QuestEntry("s1", "completed", true, "dg_crypt_01"),
            new QuestEntry("s2", "completed", true, "dg_crypt_01"),
            new QuestEntry("s3", "completed", true, "dg_crypt_01"));
        Checks.True(!CampaignCompletion.IsDue(sideDoneStoryActive, shippedArc),
            "shipped arc: trailing sides completed + final story active → IsDue false");

        // (c) Side-only arc: no Kind="story" quest at all → false even when
        // a side entry is completed.
        var sideOnlyArc = shippedArc with
        {
            Quests =
            [
                SampleSideQuest("s1"),
                SampleSideQuest("s2"),
            ],
        };
        WorldState sideCompleted = WorldWith(
            new QuestEntry("s1", "completed", true, "dg_crypt_01"),
            new QuestEntry("s2", "completed", true, "dg_crypt_01"));
        Checks.True(!CampaignCompletion.IsDue(sideCompleted, sideOnlyArc),
            "side-only arc (no Kind==\"story\" quest) → IsDue false");

        // (d) Null trailing entry after the final story quest: still resolves
        // the final story quest (no throw) both for completed → true and
        // not-completed → false.
        var trailingNullArc = shippedArc with
        {
            Quests =
            [
                SampleQuest("q1"),
                SampleQuest("q2"),
                SampleQuest("q3"),
                null!,
            ],
        };
        Checks.True(CampaignCompletion.IsDue(storyDoneSideHidden, trailingNullArc),
            "trailing null arc entry skipped: final story completed → IsDue true");
        WorldState trailingNullNotDone = WorldWith(
            new QuestEntry("q1", "completed", true, "dg_crypt_01"),
            new QuestEntry("q2", "completed", true, "dg_ember_02"),
            new QuestEntry("q3", "active", true, "dg_frost_03"));
        Checks.True(!CampaignCompletion.IsDue(trailingNullNotDone, trailingNullArc),
            "trailing null arc entry skipped: final story active → IsDue false");
    }

    /// <summary>
    /// A completed MIDDLE quest with the final quest still locked/active →
    /// IsDue is false (the trigger is the final quest only).
    /// </summary>
    private static void MiddleQuestCompletedIsNotDue()
    {
        StoryArcFile arc = SampleArc();
        WorldState world = WorldWith(
            new QuestEntry("q1", "completed", true, "dg_crypt_01"),
            new QuestEntry("q2", "completed", true, "dg_ember_02"),
            new QuestEntry("q3", "active", true, "dg_frost_03"));
        Checks.True(!CampaignCompletion.IsDue(world, arc),
            "middle quests completed, final not → IsDue false");

        // Even when the final entry is ready_to_turn_in (not completed).
        WorldState ready = WorldWith(
            new QuestEntry("q1", "completed", true, "dg_crypt_01"),
            new QuestEntry("q2", "completed", true, "dg_ember_02"),
            new QuestEntry("q3", "ready_to_turn_in", true, "dg_frost_03"));
        Checks.True(!CampaignCompletion.IsDue(ready, arc),
            "final entry ready_to_turn_in (not completed) → IsDue false");
    }

    /// <summary>
    /// The defensive never-throw matrix: null world/arc, null or empty quest
    /// lists, missing final id, null entries / null final quest → false.
    /// </summary>
    private static void DefensiveInputsReturnFalse()
    {
        StoryArcFile arc = SampleArc();
        WorldState world = WorldWith(
            new QuestEntry("q1", "active", true, "dg_crypt_01"),
            new QuestEntry("q3", "completed", true, "dg_frost_03"));

        Checks.True(!CampaignCompletion.IsDue(null!, arc), "null world → false");
        Checks.True(!CampaignCompletion.IsDue(world, null!), "null arc → false");
        Checks.True(!CampaignCompletion.IsDue(null!, null!), "null world and arc → false");

        var emptyArcList = arc with { Quests = [] };
        Checks.True(!CampaignCompletion.IsDue(world, emptyArcList),
            "empty arc quest list → false");

        var nullArcList = arc with { Quests = null! };
        Checks.True(!CampaignCompletion.IsDue(world, nullArcList),
            "null arc quest list → false");

        WorldState emptyWorldList = world with { Quests = [] };
        Checks.True(!CampaignCompletion.IsDue(emptyWorldList, arc),
            "empty world quest list → false");

        WorldState nullWorldList = world with { Quests = null! };
        Checks.True(!CampaignCompletion.IsDue(nullWorldList, arc),
            "null world quest list → false");

        WorldState missingId = WorldWith(
            new QuestEntry("q1", "active", true, "dg_crypt_01"),
            new QuestEntry("q2", "hidden", false, "dg_ember_02"));
        Checks.True(!CampaignCompletion.IsDue(missingId, arc),
            "final quest id absent from world → false");

        WorldState nullEntry = WorldWith(
            new QuestEntry("q1", "active", true, "dg_crypt_01"),
            null!,
            new QuestEntry("q3", "completed", true, "dg_frost_03"));
        Checks.True(CampaignCompletion.IsDue(nullEntry, arc),
            "null non-matching entry is skipped (final still matches) → true");

        WorldState onlyNullEntries = WorldWith(null!, null!);
        Checks.True(!CampaignCompletion.IsDue(onlyNullEntries, arc),
            "all-null world entries → false");

        // No story quest at all (null final arc entry) → false. Defensive:
        // never throws.
        var nullFinalQuest = arc with { Quests = [null!] };
        Checks.True(!CampaignCompletion.IsDue(world, nullFinalQuest),
            "null final arc quest (no story quest) → false");

        // Missing final STORY quest id: the final story quest is q3, but the
        // world only carries q1/q2 → false even if a side entry is completed.
        var nullFinalStoryQuest = arc with
        {
            Quests = [SampleQuest("q1"), SampleQuest("q2"), SampleQuest("q3"), null!],
        };
        WorldState missingFinalStoryId = WorldWith(
            new QuestEntry("q1", "completed", true, "dg_crypt_01"),
            new QuestEntry("q2", "completed", true, "dg_ember_02"));
        Checks.True(!CampaignCompletion.IsDue(missingFinalStoryId, nullFinalStoryQuest),
            "final story quest id missing from world (trailing null skipped) → false");

        // Null story quest id → false.
        var nullIdFinalStory = arc with
        {
            Quests = [SampleQuest("q1"), SampleQuest("q2") with { Id = null! }],
        };
        Checks.True(!CampaignCompletion.IsDue(world, nullIdFinalStory),
            "final story quest with null Id → false");
    }

    /// <summary>
    /// Complete: flips Status to "completed", every other field is equal,
    /// the input instance is unchanged (and not the returned reference).
    /// </summary>
    private static void CompleteFlipsStatusAndIsPure()
    {
        CampaignMeta meta = SampleMeta();
        CampaignMeta completed = CampaignCompletion.Complete(meta);

        Checks.Equal("completed", completed.Status, "Complete: status flips to completed");
        Checks.Equal(meta.Name, completed.Name, "Complete: Name untouched");
        Checks.Equal(meta.Premise, completed.Premise, "Complete: Premise untouched");
        Checks.Equal(meta.CastleVariant, completed.CastleVariant, "Complete: CastleVariant untouched");
        Checks.Equal(meta.Day, completed.Day, "Complete: Day untouched");
        Checks.Equal(meta.Phase, completed.Phase, "Complete: Phase untouched");
        Checks.Equal(meta.StoryStep, completed.StoryStep, "Complete: StoryStep untouched (M4 owns it)");
        Checks.Equal(meta.Seed, completed.Seed, "Complete: Seed untouched");
        Checks.Equal(meta.Time, completed.Time, "Complete: Time untouched");

        // The input is unchanged (record is immutable, but assert explicitly).
        Checks.Equal("active", meta.Status, "Complete: input status unchanged");
        Checks.Equal(SampleMeta(), meta, "Complete: input record still equals the original meta");
        Checks.True(!ReferenceEquals(meta, completed), "Complete: returns a new record copy");

        // A meta that is already completed returns an equal meta.
        CampaignMeta alreadyCompleted = SampleMeta() with { Status = "completed" };
        Checks.Equal(alreadyCompleted, CampaignCompletion.Complete(alreadyCompleted),
            "Complete: completing an already completed meta returns an equal meta");
    }

    /// <summary>
    /// Complete is idempotent (Complete(Complete(meta)) equals Complete(meta))
    /// and tolerates null defensively (returns null, never throws).
    /// </summary>
    private static void CompleteIsIdempotentAndNullSafe()
    {
        CampaignMeta meta = SampleMeta();
        CampaignMeta once = CampaignCompletion.Complete(meta);
        CampaignMeta twice = CampaignCompletion.Complete(once);

        Checks.Equal(once, twice, "Complete: idempotent (Complete(Complete(meta)) == Complete(meta))");
        Checks.Equal("completed", twice.Status, "Complete: idempotent result stays completed");
        Checks.Equal(meta.Day, twice.Day, "Complete: idempotent Day preserved");
        Checks.Equal(meta.StoryStep, twice.StoryStep, "Complete: idempotent StoryStep preserved");

        Checks.True(CampaignCompletion.Complete(null!) is null,
            "Complete: null meta returns null (defensive, never throws)");
    }

    /// <summary>
    /// Repository round-trip: WriteCampaignMeta + ReadCampaignMeta preserves
    /// "completed" and every other field on a completed meta.
    /// </summary>
    private static void RepoRoundTripPreservesCompletedStatus()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            const string campaignId = "campaign_completed";

            CampaignMeta completed = CampaignCompletion.Complete(SampleMeta());
            repo.WriteCampaignMeta(campaignId, completed);

            CampaignMeta read = repo.ReadCampaignMeta(campaignId);
            Checks.Equal("completed", read.Status, "round-trip: status preserved as completed");
            Checks.Equal(completed, read, "round-trip: whole completed meta equal");
            Checks.Equal(completed.Name, read.Name, "round-trip: Name preserved");
            Checks.Equal(completed.Premise, read.Premise, "round-trip: Premise preserved");
            Checks.Equal(completed.CastleVariant, read.CastleVariant, "round-trip: CastleVariant preserved");
            Checks.Equal(completed.Day, read.Day, "round-trip: Day preserved");
            Checks.Equal(completed.Phase, read.Phase, "round-trip: Phase preserved");
            Checks.Equal(completed.StoryStep, read.StoryStep, "round-trip: StoryStep preserved");
            Checks.Equal(completed.Seed, read.Seed, "round-trip: Seed preserved");
            Checks.Equal(completed.Time, read.Time, "round-trip: Time preserved");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- Fixtures ----

    /// <summary>A scalar-complete campaign meta (every field non-default).</summary>
    private static CampaignMeta SampleMeta() => new(
        "Ashes of Rivenkeep",
        "The duke is dead; the roads are bandit-riddled.",
        "ramparts",
        Day: 3,
        Phase: "town",
        StoryStep: 4,
        Status: "active",
        Seed: 918273645L,
        Time: "evening");

    /// <summary>A 3-quest story arc (q1, q2, q3 — q3 is the final story quest).</summary>
    private static StoryArcFile SampleArc() => new(
        CastleVariant: "ramparts",
        Quests:
        [
            SampleQuest("q1"),
            SampleQuest("q2"),
            SampleQuest("q3"),
        ]);

    /// <summary>
    /// The shipped arc shape (M4/D9): the 3-quest story chain followed by 3
    /// posted side quests (Kind="side") trailing at the end of arc.Quests.
    /// </summary>
    private static StoryArcFile SampleShippedArc() => new(
        CastleVariant: "ramparts",
        Quests:
        [
            SampleQuest("q1"),
            SampleQuest("q2"),
            SampleQuest("q3"),
            SampleSideQuest("s1"),
            SampleSideQuest("s2"),
            SampleSideQuest("s3"),
        ]);

    /// <summary>A minimal story quest with the given id.</summary>
    private static Quest SampleQuest(string id) => new(
        Id: id,
        Title: $"Quest {id}",
        Description: "A story quest fixture for the completion suite.",
        Kind: "story",
        Giver: "castle_ruler",
        Dungeon: "dg_crypt_01",
        Flags: [new FlagDecl("fixture_flag", FlagPurpose.Chest, "a fixture flag")],
        Reward: new QuestReward(10, []),
        BossId: null,
        Status: "hidden",
        Visible: false,
        Floors: 1);

    /// <summary>A posted side quest fixture (Kind="side", visible, hidden status).</summary>
    private static Quest SampleSideQuest(string id) => SampleQuest(id) with
    {
        Title = $"Side quest {id}",
        Description = "A posted side quest fixture for the completion suite.",
        Kind = "side",
        Status = "hidden",
        Visible = true,
    };

    /// <summary>A world state holding the given quest entries (no flags/dungeons).</summary>
    private static WorldState WorldWith(params QuestEntry[] entries) =>
        new(Flags: [], Quests: entries, Dungeons: []);

    // ---- Helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-campaigncompletion-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
