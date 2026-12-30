using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for ChroniclerArcGenerator + the IArcCallClient seam (M6 T1.2,
// spec §6.1–§6.3, §12.3, §13.2, §13.8, §15.3; D1, D2, D5, D6, D7, D8, D10,
// D11, D14, D15). Fully headless/fixture-driven: a FAKE IArcCallClient
// scripts raw JSON action arrays per call and records every ArcCallRequest.
// Covers the happy path (seeded N, normalized quests, final boss alignment,
// D15 advisory actions ignored, progress lines), castle pick retry/lock/
// exhaustion, client-throw retry, final boss retry/exhaustion + D10
// alignment, all D7/D8 normalization cases (ids, floors clamp/default,
// non-final boss strip, unknown item strip, final-attempt gold clamp),
// D6 seed formula and determinism / seed divergence.

/// <summary>
/// Suite for <see cref="ChroniclerArcGenerator"/> and
/// <see cref="ArcCallRequest"/> (M6 T1.2): fake-client scripted validation
/// of the iterative Chronicler protocol, normalization, retries and seeds.
/// </summary>
public static class ChroniclerGeneratorTests
{
    // ═══ Fixture constants — ONE block ═══

    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "Chronicler Test Campaign";

    /// <summary>The fixture premise.</summary>
    private const string Premise = "The old road is closed and the crypt stirs.";

    /// <summary>The expected chronicler mode string (§13.8).</summary>
    private const string ChroniclerMode = "chronicler";

    /// <summary>The retry cap (D6).</summary>
    private const int MaxAttempts = 3;

    /// <summary>The D7 reward gold base cap.</summary>
    private const int RewardGoldBaseCap = 40;

    /// <summary>The dungeon-id shape (test-side invariant check).</summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_(crypt|ember|frost)_([0-9]{2})$", RegexOptions.Compiled);

    /// <summary>The D8 quest-id regex.</summary>
    private static readonly Regex QuestIdPattern = new("^[a-z0-9_]{1,64}$", RegexOptions.Compiled);

    public static void Run()
    {
        HappyPathGeneratesNormalizedArc();
        CastlePickRetriesAndLocks();
        CastlePickExhaustionThrows();
        ClientThrowRetriesWithNextAttemptSeed();
        FinalBossRetryAndAlignment();
        FinalBossExhaustionThrows();
        NormalizationStripsAndClamps();
        OverEscapedCastlePickAccepted();
        OverEscapedFinalBossAccepted();
        PerCallSeedsFollowD6Formula();
        DeterminismAndDifferentSeeds();
    }

    // ---- Happy path ----

    private static void HappyPathGeneratesNormalizedArc()
    {
        long seed = 4242;
        int n = ArcLengthFor(seed);
        string castleId = CastleCatalog.All[1].Id;

        // Call 1 also carries advisory D15 noise (create_dungeon + inline
        // new_dungeon with a contradictory theme/floors) that must be ignored.
        var steps = new List<object>
        {
            BuildResponse(
                0, n,
                includeCastleFlag: true,
                castleId: castleId,
                themeId: "crypt",
                questId: "q_arc_1",
                title: "The Crypt Gate",
                description: "Scouts vanish below the chapel. The Ruler calls for answers.",
                floors: 2,
                gold: 10,
                items: [("bone_dust", 1)],
                includeInlineNewDungeon: true,
                includeAdvisoryCreateDungeon: true),
        };
        for (int k = 1; k < n; k++)
        {
            steps.Add(BuildHappyQuestStep(seed, k, n, "q_arc_" + (k + 1), $"Quest {k + 1} Title"));
        }

        var client = new FakeArcCallClient(steps);
        var progress = new List<string>();
        var generator = new ChroniclerArcGenerator(client, progress.Add);

        StoryArcFile arc = generator.Generate(new ArcRequest(CampaignName, seed, Premise));

        Checks.Equal(n, arc.Quests.Count, "happy path: arc length equals the D5 draw N");
        Checks.Equal(castleId, arc.CastleVariant, "happy path: call-1 castle pick is the arc's castle variant");
        Checks.True(CastleCatalog.All.Any(v => v.Id == arc.CastleVariant),
            "happy path: castle variant lies in CastleCatalog.All");
        Checks.Equal(n, client.Requests.Count, "happy path: exactly N chronicler calls");
        Checks.Equal(n, progress.Count, "happy path: progress fired N times");

        for (int k = 0; k < n; k++)
        {
            ArcCallRequest request = client.Requests[k];
            Checks.Equal(ChroniclerMode, request.Mode, $"call {k + 1}: mode is chronicler");
            Checks.Equal(ChroniclerPrompts.ChroniclerSystemPrompt, request.SystemPrompt,
                $"call {k + 1}: system prompt is ChroniclerSystemPrompt");
            Checks.Equal(ExpectedSeed(seed, k, 0), request.Seed,
                $"call {k + 1}: attempt-0 seed follows D6");
            Checks.Equal($"Quest {k + 1} of {n} written…", progress[k],
                $"progress line {k + 1} is in order and uses the D14 format");
        }

        Checks.True(client.Requests[0].Context.Contains($"arc length: {n} quests", StringComparison.Ordinal),
            "call 1 context carries the D5 arc length");
        string call1Context = client.Requests[0].Context;
        Checks.True(call1Context.Contains("Theme choices:", StringComparison.Ordinal),
            "call 1 context carries the theme choices section");
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            Checks.True(call1Context.Contains(theme.Id, StringComparison.Ordinal)
                    && call1Context.Contains(theme.ItemPool[0], StringComparison.Ordinal),
                $"call 1 context carries theme '{theme.Id}' with its item pool");
        }

        Checks.True(call1Context.Contains($"Target level: {LevelScaling.StoryLevel(0)}", StringComparison.Ordinal),
            "call 1 context carries quest 1's target level");
        string call1Band = $"[0..{RewardGoldCap(0)}] gold; items from the chosen dungeon theme's item pool";
        Checks.True(call1Context.Contains(call1Band, StringComparison.Ordinal),
            "call 1 context carries the D7 reward band for quest 0");
        Checks.True(call1Context.Contains("\"value\":\"fairy\"", StringComparison.Ordinal)
                && call1Context.Contains("JSON string", StringComparison.Ordinal),
            "call 1 context carries the quoted string-value castle_variant example");
        CastleVariant chosenCastle = CastleCatalog.ById(castleId);
        Checks.True(client.Requests[0].Context.Contains(chosenCastle.DisplayName, StringComparison.Ordinal)
                && client.Requests[0].Context.Contains(chosenCastle.Tone, StringComparison.Ordinal),
            "call 1 context carries castle catalog id/display/tone lines");
        Checks.True(client.Requests[1].Context.Contains(castleId, StringComparison.Ordinal),
            "call 2 context carries the locked castle variant");
        Checks.True(client.Requests[n - 1].Context.Contains("Boss pool", StringComparison.Ordinal),
            "final call context carries the boss pool section");
        Checks.True(client.Requests[n - 1].Context.Contains(BossCatalog.All[0].Id, StringComparison.Ordinal),
            "final call context lists catalog boss ids");

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        for (int k = 0; k < n; k++)
        {
            Quest quest = arc.Quests[k];
            bool isFinal = k == n - 1;
            string ctx = $"happy path quest {k + 1}";

            Checks.Equal("castle_ruler", quest.Giver, $"{ctx}: giver normalized (D8)");
            Checks.Equal("story", quest.Kind, $"{ctx}: kind normalized (D8)");
            Checks.Equal(k == 0 ? "active" : "hidden", quest.Status, $"{ctx}: status normalized (D8/D10)");
            Checks.Equal(k == 0, quest.Visible, $"{ctx}: visibility normalized (D8/D10)");
            Checks.Equal($"q_arc_{k + 1}", quest.Id, $"{ctx}: valid unique quest id kept");
            Checks.True(QuestIdPattern.IsMatch(quest.Id), $"{ctx}: quest id matches the D8 regex");
            Checks.True(seenIds.Add(quest.Id), $"{ctx}: quest ids are unique across the arc");

            Match dungeon = DungeonIdPattern.Match(quest.Dungeon);
            Checks.True(dungeon.Success, $"{ctx}: dungeon id '{quest.Dungeon}' has the canonical shape");
            if (dungeon.Success)
            {
                string themeId = dungeon.Groups[1].Value;
                Checks.Equal($"{k + 1:00}", dungeon.Groups[2].Value, $"{ctx}: dungeon id uses the 1-based quest suffix");
                Checks.True(ThemeCatalog.V1.Any(t => t.Id == themeId), $"{ctx}: dungeon theme is in ThemeCatalog.V1");
                ThemeDef theme = ThemeCatalog.ById(themeId);

                Checks.Between(quest.Floors, 1, 4, $"{ctx}: floors lie in [1..4]");
                Checks.Equal(2, quest.Floors, $"{ctx}: D15 advisory new_dungeon did not override top-level floors");

                Checks.Between(quest.Reward.Gold, 0, RewardGoldCap(k), $"{ctx}: reward gold lies in the D7 band");
                foreach (InventoryItem item in quest.Reward.Items)
                {
                    Checks.True(theme.ItemPool.Contains(item.ItemId, StringComparer.Ordinal),
                        $"{ctx}: reward item '{item.ItemId}' lies in the '{themeId}' pool");
                    Checks.True(item.Qty >= 1, $"{ctx}: reward item qty is at least 1");
                }

                if (isFinal)
                {
                    Checks.NotNull(quest.BossId, $"{ctx}: final quest carries a boss_id");
                    BossDef? boss = BossCatalog.All.FirstOrDefault(b => b.Id == quest.BossId);
                    Checks.NotNull(boss, $"{ctx}: final boss is in BossCatalog.All");
                    if (boss is not null)
                    {
                        Checks.Equal(boss.ThemeId, themeId, $"{ctx}: final theme equals the boss theme (D10)");
                        Checks.Equal($"dg_{boss.ThemeId}_{n:00}", quest.Dungeon,
                            $"{ctx}: final dungeon id is dg_<boss theme>_<N:00>");
                    }
                }
                else
                {
                    Checks.True(quest.BossId is null, $"{ctx}: non-final quest carries no boss (D11)");
                }
            }
        }
    }

    // ---- Castle pick / retry / lock ----

    private static void CastlePickRetriesAndLocks()
    {
        long seed = 777;
        int n = ArcLengthFor(seed);
        string lockedCastleId = CastleCatalog.All[2].Id;

        var steps = new List<object>
        {
            BuildResponse(
                0, n,
                includeCastleFlag: true,
                castleId: "not_a_real_castle",
                themeId: "crypt",
                questId: "q_bad_castle",
                title: "Bad Castle Quest",
                description: "First sentence of the bad attempt. Second sentence."),
            BuildResponse(
                0, n,
                includeCastleFlag: true,
                castleId: lockedCastleId,
                themeId: "crypt",
                questId: "q_castle_retry",
                title: "Good Castle Quest",
                description: "First sentence of the retry. Second sentence.",
                floors: 3),
        };
        for (int k = 1; k < n; k++)
        {
            steps.Add(BuildHappyQuestStep(seed, k, n, $"q_rest_{k + 1}", $"Rest {k + 1}"));
        }

        var client = new FakeArcCallClient(steps);
        StoryArcFile arc = new ChroniclerArcGenerator(client)
            .Generate(new ArcRequest(CampaignName, seed, Premise));

        Checks.Equal(n + 1, client.Requests.Count, "castle retry: call 1 retried once (N+1 requests)");
        Checks.Equal(lockedCastleId, arc.CastleVariant, "castle retry: attempt-1 castle pick is locked");
        Checks.Equal("q_castle_retry", arc.Quests[0].Id, "castle retry: attempt-1 quest is accepted");
        Checks.Equal("Good Castle Quest", arc.Quests[0].Title, "castle retry: attempt-1 content wins");

        Checks.Equal(ExpectedSeed(seed, 0, 0), client.Requests[0].Seed,
            "castle retry: attempt 0 uses attempt component 0");
        Checks.Equal(ExpectedSeed(seed, 0, 1), client.Requests[1].Seed,
            "castle retry: attempt 1 bumps the attempt component");
        Checks.Equal(ExpectedSeed(seed, 1, 0), client.Requests[2].Seed,
            "castle retry: call 2 returns to attempt component 0");

        Checks.Equal(client.Requests[0].Context, client.Requests[1].Context,
            "castle retry: call-1 retries use the same call-1 context (variant not yet locked)");
        Checks.True(client.Requests[2].Context.Contains(lockedCastleId, StringComparison.Ordinal),
            "castle retry: call 2 context carries the locked cast variant");
        Checks.True(client.Requests[2].Context.Contains("Good Castle Quest", StringComparison.Ordinal)
                && client.Requests[2].Context.Contains("First sentence of the retry.", StringComparison.Ordinal),
            "call 2 context carries prior-quest title + first sentence");
    }

    private static void CastlePickExhaustionThrows()
    {
        long seed = 778;
        int n = ArcLengthFor(seed);
        var steps = new List<object>();
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            steps.Add(BuildResponse(
                0, n,
                includeCastleFlag: true,
                castleId: "not_a_real_castle",
                themeId: "crypt",
                questId: $"q_bad_{attempt}"));
        }

        var client = new FakeArcCallClient(steps);
        int progressCount = 0;
        ChroniclerGenerationException? error = ExpectFailure(
            () => new ChroniclerArcGenerator(client, _ => progressCount++)
                .Generate(new ArcRequest(CampaignName, seed, Premise)),
            "castle exhaustion");

        Checks.Equal(MaxAttempts, client.Requests.Count,
            "castle exhaustion: exactly MaxAttempts calls were made");
        Checks.Equal(0, progressCount, "castle exhaustion: progress never fired");
        Checks.NotNull(error, "castle exhaustion: ChroniclerGenerationException was thrown");
        if (error is not null)
        {
            Checks.Equal(0, error.QuestIndex, "castle exhaustion: exception names quest index 0");
            Checks.Equal(MaxAttempts, error.Attempts, "castle exhaustion: exception names the attempt count");
            Checks.True(error.Message.Contains("quest index 0", StringComparison.Ordinal)
                    && error.Message.Contains(MaxAttempts.ToString(), StringComparison.Ordinal),
                "castle exhaustion: message names quest index + attempt count");
        }

        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            Checks.Equal(ExpectedSeed(seed, 0, attempt), client.Requests[attempt].Seed,
                $"castle exhaustion: attempt {attempt} seed matches D6");
        }
    }

    private static void ClientThrowRetriesWithNextAttemptSeed()
    {
        long seed = 888;
        int n = ArcLengthFor(seed);
        var steps = new List<object> { new InvalidOperationException("simulated transport failure") };
        steps.AddRange(BuildHappySteps(seed));

        var client = new FakeArcCallClient(steps);
        StoryArcFile arc = new ChroniclerArcGenerator(client)
            .Generate(new ArcRequest(CampaignName, seed, Premise));

        Checks.Equal(n, arc.Quests.Count, "client throw: arc still generated after a retry");
        Checks.Equal(n + 1, client.Requests.Count, "client throw: retried once then completed N calls");
        Checks.Equal(ExpectedSeed(seed, 0, 0), client.Requests[0].Seed,
            "client throw: throwing attempt used attempt component 0");
        Checks.Equal(ExpectedSeed(seed, 0, 1), client.Requests[1].Seed,
            "client throw: retry used attempt component 1");
    }

    // ---- Final boss retry + D10 alignment ----

    private static void FinalBossRetryAndAlignment()
    {
        long seed = 2026;
        int n = ArcLengthFor(seed);
        string emberBossId = BossCatalog.ForTheme("ember")[0].Id;
        string emberItem = ThemeCatalog.ById("ember").ItemPool[0];

        var steps = new List<object>();
        for (int k = 0; k < n - 1; k++)
        {
            steps.Add(BuildResponse(
                k, n,
                includeCastleFlag: k == 0,
                castleId: CastleCatalog.All[0].Id,
                themeId: "crypt",
                questId: $"q_before_boss_{k + 1}",
                title: $"Before Boss {k + 1}"));
        }

        // Final attempt 0: invented boss -> retry.
        steps.Add(BuildResponse(
            n - 1, n,
            themeId: "crypt",
            bossId: "invented_boss",
            questId: "q_final_bad",
            title: "Bad Boss Final",
            gold: 10));

        // Final attempt 1: real ember boss but proposed crypt dungeon — D10
        // boss-first alignment forces theme ember and rewrites the id.
        steps.Add(BuildResponse(
            n - 1, n,
            themeId: "crypt",
            bossId: emberBossId,
            questId: "q_final_good",
            title: "Good Boss Final",
            floors: 3,
            gold: 10,
            items: [(emberItem, 1)]));

        var client = new FakeArcCallClient(steps);
        var progress = new List<string>();
        StoryArcFile arc = new ChroniclerArcGenerator(client, progress.Add)
            .Generate(new ArcRequest(CampaignName, seed, Premise));

        Checks.Equal(n + 1, client.Requests.Count, "boss retry: final call retried once (N+1 requests)");
        Checks.Equal(n, progress.Count, "boss retry: progress still fired N times");

        Quest finalQuest = arc.Quests[n - 1];
        Checks.Equal(emberBossId, finalQuest.BossId, "boss retry: attempt-1 boss id accepted");
        Checks.Equal($"dg_ember_{n:00}", finalQuest.Dungeon,
            "boss alignment: final dungeon id rewritten with the boss theme and quest number");
        Checks.Equal(3, finalQuest.Floors, "boss alignment: non-theme fields preserved");

        BossDef boss = BossCatalog.All.First(b => b.Id == emberBossId);
        Checks.Equal(boss.ThemeId, "ember", "boss alignment: final theme equals boss theme");

        Checks.Equal(ExpectedSeed(seed, n - 1, 0), client.Requests[n - 1].Seed,
            "boss retry: final attempt 0 seed follows D6");
        Checks.Equal(ExpectedSeed(seed, n - 1, 1), client.Requests[n].Seed,
            "boss retry: final attempt 1 seed follows D6");
    }

    private static void FinalBossExhaustionThrows()
    {
        long seed = 2030;
        int n = ArcLengthFor(seed);
        var steps = new List<object>();
        for (int k = 0; k < n - 1; k++)
        {
            steps.Add(BuildResponse(
                k, n,
                includeCastleFlag: k == 0,
                castleId: CastleCatalog.All[0].Id,
                themeId: "crypt",
                questId: $"q_ok_{k + 1}"));
        }

        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            steps.Add(BuildResponse(
                n - 1, n,
                themeId: "crypt",
                bossId: "not_a_boss",
                questId: $"q_bad_boss_{attempt}"));
        }

        var client = new FakeArcCallClient(steps);
        ChroniclerGenerationException? error = ExpectFailure(
            () => new ChroniclerArcGenerator(client)
                .Generate(new ArcRequest(CampaignName, seed, Premise)),
            "boss exhaustion");

        Checks.Equal((n - 1) + MaxAttempts, client.Requests.Count,
            "boss exhaustion: prior quests then MaxAttempts final calls");
        Checks.NotNull(error, "boss exhaustion: ChroniclerGenerationException was thrown");
        if (error is not null)
        {
            Checks.Equal(n - 1, error.QuestIndex, "boss exhaustion: exception names the final quest index");
            Checks.Equal(MaxAttempts, error.Attempts, "boss exhaustion: exception names the attempt count");
        }
    }

    // ---- D7/D8 normalization ----

    private static void NormalizationStripsAndClamps()
    {
        long seed = 31415;
        int n = ArcLengthFor(seed);
        string cryptItem = ThemeCatalog.ById("crypt").ItemPool[0];
        string emberItem = ThemeCatalog.ById("ember").ItemPool[0];
        string frostItem = ThemeCatalog.ById("frost").ItemPool[0];
        string frostBossId = BossCatalog.ForTheme("frost")[0].Id;

        var steps = new List<object>
        {
            // k=0: floors 0 -> clamp 1; non-final boss_id stripped; id kept.
            BuildResponse(
                0, n,
                includeCastleFlag: true,
                castleId: CastleCatalog.All[0].Id,
                themeId: "crypt",
                questId: "q_shared",
                floors: 0,
                gold: 10,
                items: [(cryptItem, 1)],
                bossId: "skeleton_warlord"),
            // k=1 attempt 0: over-band gold -> strict retry.
            BuildResponse(
                1, n,
                themeId: "crypt",
                questId: "q_shared",
                floors: 99,
                gold: 100000,
                items: [(cryptItem, 1)]),
            // k=1 attempt 1: unknown reward item -> strict retry.
            BuildResponse(
                1, n,
                themeId: "crypt",
                questId: "q_shared",
                floors: 99,
                gold: 10,
                items: [("not_a_real_item", 1)]),
            // k=1 attempt 2 (final attempt): over-band gold clamps, unknown
            // item strips, valid item survives; duplicate id -> q_2; floors 99 -> 4.
            BuildResponse(
                1, n,
                themeId: "crypt",
                questId: "q_shared",
                floors: 99,
                gold: 100000,
                items: [("not_a_real_item", 1), (cryptItem, 2)]),
            // k=2: bad quest id -> q_3; missing floors -> default 2.
            BuildResponse(
                2, n,
                themeId: "ember",
                questId: "Bad-ID!",
                includeFloors: false,
                gold: 10,
                items: [(emberItem, 1)]),
        };

        for (int k = 3; k <= n - 2; k++)
        {
            steps.Add(BuildResponse(
                k, n,
                themeId: "frost",
                questId: $"q_mid_{k + 1}",
                gold: 10,
                items: [(frostItem, 1)]));
        }

        // Final quest: invalid (non-integer) floors -> default 2; bad id -> q_n.
        steps.Add(BuildResponse(
            n - 1, n,
            themeId: "frost",
            bossId: frostBossId,
            questId: "BAD FINAL",
            floorsAsString: "three",
            gold: 10,
            items: [(frostItem, 1)]));

        var client = new FakeArcCallClient(steps);
        var progress = new List<string>();
        StoryArcFile arc = new ChroniclerArcGenerator(client, progress.Add)
            .Generate(new ArcRequest(CampaignName, seed, Premise));

        Checks.Equal(n, arc.Quests.Count, "normalization: arc still has N quests");
        Checks.Equal(n + 2, client.Requests.Count, "normalization: k=1 retried twice (N+2 requests)");
        Checks.Equal(n, progress.Count, "normalization: progress fired N times");

        Quest q0 = arc.Quests[0];
        Checks.Equal("q_shared", q0.Id, "normalization: valid unique quest id kept");
        Checks.Equal(1, q0.Floors, "normalization: floors 0 clamps to 1");
        Checks.True(q0.BossId is null, "normalization: non-final boss_id stripped (D11)");
        Checks.Equal("active", q0.Status, "normalization: quest 1 active");
        Checks.True(q0.Visible, "normalization: quest 1 visible");

        Quest q1 = arc.Quests[1];
        Checks.Equal("q_2", q1.Id, "normalization: duplicate quest id falls back to q_{k+1}");
        Checks.Equal(4, q1.Floors, "normalization: floors 99 clamps to 4");
        Checks.Equal(RewardGoldCap(1), q1.Reward.Gold,
            "normalization: over-band gold clamped to the D7 cap on the final attempt");
        Checks.Equal(1, q1.Reward.Items.Count,
            "normalization: unknown reward item stripped on final attempt, valid kept");
        if (q1.Reward.Items.Count == 1)
        {
            Checks.Equal(cryptItem, q1.Reward.Items[0].ItemId,
                "normalization: surviving item is the valid theme-pool item");
            Checks.Equal(2, q1.Reward.Items[0].Qty, "normalization: valid item qty preserved");
        }

        Checks.Equal(ExpectedSeed(seed, 1, 0), client.Requests[1].Seed,
            "normalization: k=1 attempt 0 seed follows D6");
        Checks.Equal(ExpectedSeed(seed, 1, 1), client.Requests[2].Seed,
            "normalization: k=1 attempt 1 seed follows D6");
        Checks.Equal(ExpectedSeed(seed, 1, 2), client.Requests[3].Seed,
            "normalization: k=1 attempt 2 seed follows D6");

        Checks.Equal("q_3", arc.Quests[2].Id, "normalization: bad quest id falls back to q_{k+1}");
        Checks.Equal(2, arc.Quests[2].Floors, "normalization: missing floors defaults to 2");

        Quest finalQuest = arc.Quests[n - 1];
        Checks.Equal($"q_{n}", finalQuest.Id, "normalization: bad final quest id falls back to q_N");
        Checks.Equal(2, finalQuest.Floors, "normalization: non-integer floors defaults to 2");
        Checks.Equal(frostBossId, finalQuest.BossId, "normalization: final boss preserved");
    }

    // ---- Over-escaped catalog ids (LLM wire quirk) ----

    private static void OverEscapedCastlePickAccepted()
    {
        long seed = 9091;
        int n = ArcLengthFor(seed);

        // Raw wire value serializes as "value":"\"fairy\"" and deserializes to
        // '"fairy"' with literal quote chars; normalization strips them.
        string overEscapedCastleId = "\"fairy\"";
        var steps = new List<object>
        {
            BuildResponse(
                0, n,
                includeCastleFlag: true,
                castleId: overEscapedCastleId,
                themeId: "crypt",
                questId: "q_castle_escaped",
                title: "Escaped Castle Quest",
                description: "First sentence. Second sentence."),
        };
        for (int k = 1; k < n; k++)
        {
            steps.Add(BuildHappyQuestStep(seed, k, n, $"q_escaped_{k + 1}", $"Escaped {k + 1}"));
        }

        var client = new FakeArcCallClient(steps);
        StoryArcFile arc = new ChroniclerArcGenerator(client)
            .Generate(new ArcRequest(CampaignName, seed, Premise));

        Checks.Equal(n, client.Requests.Count, "escaped castle: accepted on attempt 0 without retry");
        Checks.Equal("fairy", arc.CastleVariant,
            "escaped castle: over-escaped quoted castle_variant is normalized and locks fairy");
        Checks.Equal("fairy", CastleCatalog.ById(arc.CastleVariant).Id,
            "escaped castle: locked variant is the catalog fairy entry");
        Checks.True(client.Requests[1].Context.Contains("fairy", StringComparison.Ordinal),
            "escaped castle: normalized locked variant flows into call 2 context");
    }

    private static void OverEscapedFinalBossAccepted()
    {
        long seed = 9092;
        int n = ArcLengthFor(seed);

        // Raw wire value serializes as "boss_id":"\"skeleton_warlord\"".
        string overEscapedBossId = "\"skeleton_warlord\"";
        var steps = new List<object>();
        for (int k = 0; k < n - 1; k++)
        {
            steps.Add(BuildHappyQuestStep(seed, k, n, $"q_boss_esc_{k + 1}", $"Escaped {k + 1}"));
        }

        // Proposed theme ember contradicts the boss's crypt theme; D10
        // alignment must force crypt and rewrite the dungeon id.
        steps.Add(BuildResponse(
            n - 1, n,
            themeId: "ember",
            bossId: overEscapedBossId,
            questId: "q_boss_esc_final",
            title: "Escaped Boss Final",
            floors: 3,
            gold: 10,
            items: [(ThemeCatalog.ById("crypt").ItemPool[0], 1)]));

        var client = new FakeArcCallClient(steps);
        StoryArcFile arc = new ChroniclerArcGenerator(client)
            .Generate(new ArcRequest(CampaignName, seed, Premise));

        Checks.Equal(n, client.Requests.Count, "escaped boss: accepted on attempt 0 without retry");
        Quest finalQuest = arc.Quests[n - 1];
        Checks.Equal("skeleton_warlord", finalQuest.BossId,
            "escaped boss: over-escaped quoted boss_id is normalized and accepted");
        Checks.Equal($"dg_crypt_{n:00}", finalQuest.Dungeon,
            "escaped boss: D10 alignment rewrites dungeon id with the boss theme and quest number");
        Checks.Equal(3, finalQuest.Floors, "escaped boss: non-theme fields are preserved");
    }

    // ---- D6 seed formula ----

    private static void PerCallSeedsFollowD6Formula()
    {
        long seed = 5150;
        int n = ArcLengthFor(seed);
        var steps = new List<object>
        {
            BuildResponse(
                0, n,
                includeCastleFlag: true,
                castleId: "unknown_castle",
                themeId: "crypt",
                questId: "q_retry"),
            BuildResponse(
                0, n,
                includeCastleFlag: true,
                castleId: CastleCatalog.All[0].Id,
                themeId: "crypt",
                questId: "q_retry"),
        };
        for (int k = 1; k < n; k++)
        {
            steps.Add(BuildHappyQuestStep(seed, k, n, $"q_seed_{k + 1}", $"Seed Quest {k + 1}"));
        }

        var client = new FakeArcCallClient(steps);
        new ChroniclerArcGenerator(client).Generate(new ArcRequest(CampaignName, seed, Premise));

        Checks.Equal(n + 1, client.Requests.Count, "seed formula: N calls plus one retry");
        Checks.Equal(ExpectedSeed(seed, 0, 0), client.Requests[0].Seed,
            "seed formula: retried call attempt 0 = Mix(Mix(seed, 0), 0)");
        Checks.Equal(ExpectedSeed(seed, 0, 1), client.Requests[1].Seed,
            "seed formula: retried call attempt 1 = Mix(Mix(seed, 0), 1)");
        Checks.True(client.Requests[0].Seed != client.Requests[1].Seed,
            "seed formula: a retry bumps the seed via the attempt component");
        for (int k = 1; k < n; k++)
        {
            Checks.Equal(ExpectedSeed(seed, k, 0), client.Requests[k + 1].Seed,
                $"seed formula: call {k + 1} attempt 0 = Mix(Mix(seed, {k}), 0)");
        }
    }

    // ---- Determinism ----

    private static void DeterminismAndDifferentSeeds()
    {
        long seedA = 4242;
        StoryArcFile first = new ChroniclerArcGenerator(new FakeArcCallClient(BuildHappySteps(seedA)))
            .Generate(new ArcRequest(CampaignName, seedA, Premise));
        StoryArcFile second = new ChroniclerArcGenerator(new FakeArcCallClient(BuildHappySteps(seedA)))
            .Generate(new ArcRequest(CampaignName, seedA, Premise));

        // StoryArcFile/Quest hold lists, so use STJ re-serialization equality
        // (the ArcTests precedent) as the structural record equality check.
        Checks.Equal(
            JsonSerializer.Serialize(first),
            JsonSerializer.Serialize(second),
            "determinism: same request + same client script yields an identical arc");

        long seedB = 4243;
        string castleA = CastleCatalog.All[(int)(seedA % CastleCatalog.All.Count)].Id;
        string castleB = CastleCatalog.All[(int)(seedB % CastleCatalog.All.Count)].Id;
        StoryArcFile arcA = new ChroniclerArcGenerator(
                new FakeArcCallClient(BuildHappySteps(seedA, castleId: castleA, titlePrefix: "A")))
            .Generate(new ArcRequest(CampaignName, seedA, Premise));
        StoryArcFile arcB = new ChroniclerArcGenerator(
                new FakeArcCallClient(BuildHappySteps(seedB, castleId: castleB, titlePrefix: "B")))
            .Generate(new ArcRequest(CampaignName, seedB, Premise));

        Checks.True(
            JsonSerializer.Serialize(arcA) != JsonSerializer.Serialize(arcB),
            "determinism: different campaign seeds produce different arcs");
    }

    // ---- Shared fixture helpers ----

    private static int ArcLengthFor(long seed) =>
        new SeededRng(SeededRng.Mix(seed, 999)).NextInt(4, 9);

    private static long ExpectedSeed(long campaignSeed, int questIndex, int attempt) =>
        SeededRng.Mix(SeededRng.Mix(campaignSeed, questIndex), attempt);

    private static int RewardGoldCap(int questIndex) =>
        (int)Math.Round(
            RewardGoldBaseCap * LevelScaling.StatMultiplier(LevelScaling.StoryLevel(questIndex)));

    private static List<object> BuildHappySteps(
        long seed,
        string? castleId = null,
        string? titlePrefix = null)
    {
        int n = ArcLengthFor(seed);
        var steps = new List<object>(n);
        for (int k = 0; k < n; k++)
        {
            string title = titlePrefix is null
                ? $"Quest {k + 1} Title"
                : $"{titlePrefix} Quest {k + 1}";
            steps.Add(BuildHappyQuestStep(
                seed,
                k,
                n,
                $"q_arc_{k + 1}",
                title,
                castleId: castleId));
        }

        return steps;
    }

    private static string BuildHappyQuestStep(
        long seed,
        int k,
        int n,
        string questId,
        string title,
        string? castleId = null)
    {
        bool isFinal = k == n - 1;
        string themeId = isFinal
            ? "frost"
            : ThemeCatalog.V1[k % ThemeCatalog.V1.Count].Id;
        string? bossId = isFinal ? BossCatalog.ForTheme(themeId)[0].Id : null;
        string itemId = ThemeCatalog.ById(themeId).ItemPool[0];
        return BuildResponse(
            k, n,
            includeCastleFlag: k == 0,
            castleId: castleId ?? CastleCatalog.All[0].Id,
            themeId: themeId,
            bossId: bossId,
            questId: questId,
            title: title,
            description: $"First sentence of quest {k + 1}. Second sentence of quest {k + 1}.",
            floors: 2,
            gold: 10,
            items: [(itemId, 1)]);
    }

    private static string BuildResponse(
        int k,
        int arcLength,
        bool includeCastleFlag = false,
        string? castleId = null,
        string? themeId = null,
        string? bossId = null,
        bool includeBossId = true,
        string? questId = null,
        bool includeQuestId = true,
        string title = "A Test Quest",
        string description = "First sentence here. Second sentence follows.",
        int floors = 2,
        bool includeFloors = true,
        string? floorsAsString = null,
        int gold = 10,
        IReadOnlyList<(string ItemId, int Qty)>? items = null,
        string? flagName = null,
        bool includeInlineNewDungeon = false,
        bool includeAdvisoryCreateDungeon = false)
    {
        string theme = themeId
            ?? (k == arcLength - 1 ? "crypt" : ThemeCatalog.V1[k % ThemeCatalog.V1.Count].Id);

        var quest = new Dictionary<string, object?>
        {
            ["title"] = title,
            ["description"] = description,
            ["dungeon"] = $"dg_{theme}_{k + 1:00}",
            ["flags"] = new[]
            {
                new Dictionary<string, object?>
                {
                    ["name"] = flagName ?? $"test_flag_{k + 1}",
                    ["purpose"] = "chest",
                    ["detail"] = "Test flag detail.",
                },
            },
            ["reward"] = new Dictionary<string, object?>
            {
                ["gold"] = gold,
                ["items"] = (items
                        ?? [(ThemeCatalog.ById(theme).ItemPool[0], 1)])
                    .Select(i => new Dictionary<string, object?>
                    {
                        ["item_id"] = i.ItemId,
                        ["qty"] = i.Qty,
                    })
                    .ToArray(),
            },
            ["boss_id"] = includeBossId ? bossId : null,
        };

        if (includeQuestId)
        {
            quest["id"] = questId ?? $"q_test_{k + 1}";
        }

        if (includeFloors)
        {
            quest["floors"] = floorsAsString is not null ? floorsAsString : floors;
        }

        if (includeInlineNewDungeon)
        {
            // D15 advisory only: deliberately contradicts top-level floors/theme.
            quest["new_dungeon"] = new Dictionary<string, object?>
            {
                ["theme_id"] = "frost",
                ["floors"] = 4,
            };
        }

        var actions = new List<object>();
        if (includeCastleFlag)
        {
            actions.Add(new Dictionary<string, object?>
            {
                ["type"] = "set_flag",
                ["flag"] = "castle_variant",
                ["value"] = castleId ?? CastleCatalog.All[0].Id,
            });
        }

        actions.Add(new Dictionary<string, object?>
        {
            ["type"] = "add_quest",
            ["quest"] = quest,
        });

        if (includeAdvisoryCreateDungeon)
        {
            // D15 advisory only: parsed and ignored.
            actions.Add(new Dictionary<string, object?>
            {
                ["type"] = "create_dungeon",
                ["theme_id"] = "ember",
                ["floors"] = 3,
                ["name"] = "Advisory Dungeon",
            });
        }

        return JsonSerializer.Serialize(actions);
    }

    private static ChroniclerGenerationException? ExpectFailure(Action action, string what)
    {
        try
        {
            action();
        }
        catch (ChroniclerGenerationException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            Checks.True(false, $"{what}: expected ChroniclerGenerationException, got {ex.GetType().Name}");
            return null;
        }

        Checks.True(false, $"{what}: expected ChroniclerGenerationException but none was thrown");
        return null;
    }

    /// <summary>Scripted fake seam: returns queued replies (or throws queued exceptions) and records every request.</summary>
    private sealed class FakeArcCallClient : IArcCallClient
    {
        private readonly Queue<object> _steps;

        public FakeArcCallClient(IEnumerable<object> steps)
        {
            _steps = new Queue<object>(steps);
        }

        public List<ArcCallRequest> Requests { get; } = [];

        public string Request(ArcCallRequest request)
        {
            Requests.Add(request);
            if (_steps.Count == 0)
            {
                throw new InvalidOperationException("Fake script exhausted.");
            }

            object step = _steps.Dequeue();
            if (step is Exception ex)
            {
                throw ex;
            }

            return (string)step;
        }
    }
}
