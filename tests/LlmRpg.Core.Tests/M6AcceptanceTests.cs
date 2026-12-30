using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Town;

namespace LlmRpg.Core.Tests;

// Suite encoding the §20 M6 acceptance gate's HEADLESS half (T3.1 — the
// sign-off evidence for "Story arc: chronicler generation, boss selection,
// final confrontation, epilogue; campaign continue/old/new | Full campaign
// playable start → epilogue" + §18 Core testing: "seeded generator
// invariants, ..., save round-trips, level scaling curves. No LLM, no
// display — runs in CI"). Every check drives Core DIRECTLY — no CLI, no
// window, no live model — on Guid-named temp roots under
// Path.GetTempPath()/opencode (created/cleaned per section) — the real data
// dir is NEVER touched.
//
// The five sections (the card's Do list, one private method per section):
//   1. ChroniclerArcGenerationFixtures — a scripted fake IArcCallClient
//      returns recorded action-array fixtures per call: N-quest arc per seed
//      (N from the D5 stream-999 draw), castle ∈ CastleCatalog + locked
//      after call 1 (call 2+ context carries the locked variant), final boss
//      ∈ BossCatalog + D10 theme alignment + canonical dungeon-id shape,
//      D8 normalization invariants (giver/kind/visibility/ids/floors, D11
//      non-final boss strip, D7 reward band/items), D15 advisory tolerance,
//      D14 progress lines, retry (invalid castle → retry → success) and
//      exhaustion (ChroniclerGenerationException).
//   2. VisibilityAndScalingEndToEnd — CampaignFactory with a fixture
//      chronicler arc: story/arc.json + world.json shape (exactly one
//      visible STORY quest; the 3 posted side quests follow), dungeon-index
//      story levels == LevelScaling.StoryLevel(k), and the D8 travelable set
//      via the shared QuestOps.IsTravelable rule = quest 1's story dungeon
//      plus the posted side quests' dungeons (never rebuilt here).
//   3. Ending — IsDue transitions (fresh → false; middle/trailing-side
//      completions → false; final STORY quest completed → true); Complete →
//      "completed" + repo round-trip preserving every other meta field;
//      EpilogueWriter happy path (scripted display_dialog) + fallback (bad
//      reply / client throw) with party names + day count present in BOTH,
//      plus the archive context (campaign, castle, boss, quest titles).
//   4. Determinism — same campaign seed + same fixture chronicler script
//      into two temp roots → byte-identical story/arc.json (and world.json);
//      the stub path (Arc null) stays deterministic (regression).
//   5. FullLifecycleHeadlessRun — create (stub) → IsDue false → simulate the
//      final STORY quest completion → IsDue true → Complete → re-read →
//      "completed" persists; the pointer still resolves and every archive
//      reader (arc/world/party/inventory) still loads.
//
// This green run is the M6 headless sign-off evidence (suite count 55 → 56;
// the plan's "41 → 42 / 42nd" numbering is pre-rebase). No live model, no
// CLI, no DISPLAY/GPU; fixed seeds only.

/// <summary>
/// Suite encoding the §20 M6 acceptance gate's headless half (T3.1): the
/// scripted Chronicler arc-generation fixtures, the visibility + scaling +
/// D8 travelable end-to-end shape through CampaignFactory, completion +
/// epilogue writer (happy/fallback), determinism across roots (chronicler
/// and stub), and the full lifecycle through completion + archive readers.
/// </summary>
public static class M6AcceptanceTests
{
    // ═══ Fixture constants — ONE block (the M2–M5 acceptance suite idiom) ═══

    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>The fixture premise.</summary>
    private const string Premise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The seed sweep for the chronicler fixture section.</summary>
    private static readonly long[] ChroniclerSeeds = [4242L, 777L, 31415L];

    /// <summary>The fixture seed for the factory visibility/scaling section.</summary>
    private const long FactoryFixtureSeed = 5150;

    /// <summary>The fixture seed for the ending section.</summary>
    private const long EndingFixtureSeed = 4242;

    /// <summary>The fixture seed for the determinism section.</summary>
    private const long DeterminismSeed = 9091;

    /// <summary>The fixture seed for the full-lifecycle section.</summary>
    private const long LifecycleSeed = 2026;

    /// <summary>The D5 arc-length stream index (shared with the stub).</summary>
    private const long ArcStreamIndex = 999;

    /// <summary>The D5 arc-length bounds (§6.1: 4–8 quests).</summary>
    private const int ArcMinLength = 4;
    private const int ArcMaxLengthExclusive = 9;

    /// <summary>The D6 retry cap.</summary>
    private const int MaxAttempts = 3;

    /// <summary>The D7 reward gold base cap.</summary>
    private const int RewardGoldBaseCap = 40;

    /// <summary>The epilogue writer's stream index (clear of 999 and 0..7).</summary>
    private const long EpilogueStreamIndex = 888;

    /// <summary>The chronicler mode string (§13.8).</summary>
    private const string ChroniclerMode = "chronicler";

    /// <summary>The epilogue mode string (§13.8).</summary>
    private const string EpilogueMode = "epilogue";

    /// <summary>The completion day used for the ending fixture.</summary>
    private const int EndingDay = 12;

    /// <summary>The canonical dungeon-id shape (<c>dg_&lt;theme&gt;_&lt;NN&gt;</c>).</summary>
    private static readonly Regex DungeonIdPattern =
        new(@"^dg_([a-z0-9_]+)_(\d{2})$", RegexOptions.Compiled);

    /// <summary>The D8 quest-id regex.</summary>
    private static readonly Regex QuestIdPattern = new("^[a-z0-9_]{1,64}$", RegexOptions.Compiled);

    /// <summary>The final fixture boss id (frost pool, D10 alignment).</summary>
    private static string FrostBossId => BossCatalog.ForTheme("frost")[0].Id;

    public static void Run()
    {
        ChroniclerArcGenerationFixtures(); // 1 — scripted chronicler calls
        VisibilityAndScalingEndToEnd();    // 2 — factory + world + D8
        Ending();                          // 3 — IsDue / Complete / epilogue
        Determinism();                     // 4 — chronicler + stub bytes
        FullLifecycleHeadlessRun();        // 5 — create → complete → archive
    }

    // ═══ 1 — Chronicler arc generation (fixtures) ═══

    /// <summary>
    /// Scripted fake client → N-quest arc per seed: N from the D5 stream-999
    /// draw; castle ∈ CastleCatalog and locked after call 1; final boss ∈
    /// BossCatalog + D10 theme alignment + canonical dungeon-id shape; D8
    /// normalization invariants (giver/kind/visibility/ids/floors); D7
    /// reward band/items; D11 non-final boss strip; D14 progress lines.
    /// Then retry behavior: invalid castle → retry → success, and exhaustion
    /// → ChroniclerGenerationException.
    /// </summary>
    private static void ChroniclerArcGenerationFixtures()
    {
        foreach (long seed in ChroniclerSeeds)
        {
            int n = ArcLengthFor(seed);
            string castleId = FixtureCastleId(seed);
            List<object> steps = BuildHappySteps(seed);
            var client = new FakeArcCallClient(steps);
            var progress = new List<string>();
            StoryArcFile arc = new ChroniclerArcGenerator(client, progress.Add)
                .Generate(new ArcRequest(CampaignName, seed, Premise));
            string ctx = $"seed {seed}";

            // Arc shape + castle lock (D5/D6).
            Checks.Equal(n, arc.Quests.Count, $"{ctx}: arc length equals the D5 draw N");
            Checks.Between(n, ArcMinLength, ArcMaxLengthExclusive - 1,
                $"{ctx}: N lies in [4..8] (§6.1)");
            Checks.Equal(castleId, arc.CastleVariant,
                $"{ctx}: call-1 castle pick becomes the arc's locked castle variant");
            Checks.True(CastleCatalog.All.Any(v => v.Id == arc.CastleVariant),
                $"{ctx}: locked castle variant lies in CastleCatalog.All");
            Checks.Equal(n, client.Requests.Count, $"{ctx}: exactly N chronicler calls");
            Checks.Equal(n, progress.Count, $"{ctx}: progress fired N times");
            Checks.True(!client.Requests[0].Context.Contains("Locked castle variant:", StringComparison.Ordinal),
                $"{ctx}: call 1 has no locked castle line yet");
            for (int k = 1; k < n; k++)
            {
                Checks.True(client.Requests[k].Context.Contains(
                        $"Locked castle variant: {castleId}", StringComparison.Ordinal),
                    $"{ctx}: call {k + 1} context carries the castle variant locked after call 1");
            }

            // Per-call request contract + extended call-1 context (c608a14).
            string call1 = client.Requests[0].Context;
            Checks.True(call1.Contains("Theme choices:", StringComparison.Ordinal),
                $"{ctx}: call 1 context carries the theme choices");
            foreach (ThemeDef theme in ThemeCatalog.V1)
            {
                Checks.True(call1.Contains(theme.Id, StringComparison.Ordinal)
                        && call1.Contains(theme.ItemPool[0], StringComparison.Ordinal),
                    $"{ctx}: call 1 context carries theme '{theme.Id}' with its item pool");
            }

            Checks.True(call1.Contains(
                    $"Target level: {LevelScaling.StoryLevel(0)}", StringComparison.Ordinal),
                $"{ctx}: call 1 context carries quest 1's target level");
            Checks.True(call1.Contains($"arc length: {n} quests", StringComparison.Ordinal),
                $"{ctx}: call 1 context carries the D5 arc length");
            Checks.True(call1.Contains($"Reward band: [0..{RewardGoldCap(0)}] gold", StringComparison.Ordinal),
                $"{ctx}: call 1 context carries the D7 reward band");

            for (int k = 0; k < n; k++)
            {
                ArcCallRequest request = client.Requests[k];
                Checks.Equal(ChroniclerMode, request.Mode, $"{ctx}: call {k + 1} mode is chronicler");
                Checks.Equal(ChroniclerPrompts.ChroniclerSystemPrompt, request.SystemPrompt,
                    $"{ctx}: call {k + 1} system prompt is ChroniclerSystemPrompt");
                Checks.Equal(ExpectedSeed(seed, k, 0), request.Seed,
                    $"{ctx}: call {k + 1} attempt-0 seed follows the D6 formula");
                Checks.Equal($"Quest {k + 1} of {n} written…", progress[k],
                    $"{ctx}: progress line {k + 1} follows the D14 format in order");
            }

            // Per-quest normalization invariants (D8/D10/D11/D7).
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int k = 0; k < n; k++)
            {
                Quest quest = arc.Quests[k];
                bool isFinal = k == n - 1;
                string qctx = $"{ctx}: quest {k + 1} ('{quest.Id}')";

                Checks.Equal("castle_ruler", quest.Giver, $"{qctx}: giver normalized to castle_ruler");
                Checks.Equal("story", quest.Kind, $"{qctx}: kind normalized to story");
                Checks.Equal(k == 0 ? "active" : "hidden", quest.Status,
                    $"{qctx}: status normalized (quest 1 active, rest hidden)");
                Checks.Equal(k == 0, quest.Visible,
                    $"{qctx}: visibility normalized (only quest 1 visible)");
                Checks.Equal(ExpectedQuestId(seed, k), quest.Id, $"{qctx}: normalized id");
                Checks.True(QuestIdPattern.IsMatch(quest.Id), $"{qctx}: id matches the D8 regex");
                Checks.True(seenIds.Add(quest.Id), $"{qctx}: ids are unique across the arc");
                Checks.True(!string.IsNullOrWhiteSpace(quest.Title), $"{qctx}: title is non-empty");
                Checks.True(!string.IsNullOrWhiteSpace(quest.Description),
                    $"{qctx}: description is non-empty");

                Checks.Equal(ExpectedFloors(k), quest.Floors,
                    $"{qctx}: floors normalized/clamped/defaulted (D8)");
                Checks.Between(quest.Floors, 1, 4, $"{qctx}: floors lie in [1..4]");
                Checks.Equal((k % 4) + 1, quest.Flags.Count,
                    $"{qctx}: the declared flag count is preserved");

                Match dungeon = DungeonIdPattern.Match(quest.Dungeon);
                Checks.True(dungeon.Success,
                    $"{qctx}: dungeon id '{quest.Dungeon}' has the canonical shape");
                if (dungeon.Success)
                {
                    string themeId = dungeon.Groups[1].Value;
                    Checks.True(ThemeCatalog.V1.Any(t => t.Id == themeId),
                        $"{qctx}: dungeon theme '{themeId}' is in ThemeCatalog.V1");
                    Checks.Equal($"{k + 1:00}", dungeon.Groups[2].Value,
                        $"{qctx}: dungeon id suffix is the 1-based quest index");
                }

                Checks.Between(quest.Reward.Gold, 0, RewardGoldCap(k),
                    $"{qctx}: reward gold lies in the D7 band");
                foreach (InventoryItem item in quest.Reward.Items)
                {
                    Checks.True(item.Qty >= 1, $"{qctx}: reward item qty is at least 1");
                }

                if (isFinal)
                {
                    Checks.Equal(FrostBossId, quest.BossId,
                        $"{qctx}: final quest carries the catalog boss id");
                    Checks.True(BossCatalog.All.Any(b => b.Id == quest.BossId),
                        $"{qctx}: final boss is in BossCatalog.All");
                    BossDef boss = BossCatalog.All.First(b => b.Id == quest.BossId);
                    Checks.Equal(boss.ThemeId, "frost",
                        $"{qctx}: fixture final boss belongs to frost");
                    Checks.True(BossCatalog.ForTheme(boss.ThemeId).Any(b => b.Id == boss.Id),
                        $"{qctx}: final boss is in its theme pool");
                    Checks.Equal($"dg_frost_{n:00}", quest.Dungeon,
                        $"{qctx}: D10 boss-first alignment rewrites the dungeon theme + suffix");
                    Checks.Equal($"dg_frost_{n:00}", $"dg_{boss.ThemeId}_{n:00}",
                        $"{qctx}: final dungeon id equals dg_<boss theme>_<N:00>");
                    foreach (InventoryItem item in quest.Reward.Items)
                    {
                        Checks.True(ThemeCatalog.ById("frost").ItemPool.Contains(item.ItemId),
                            $"{qctx}: final reward item '{item.ItemId}' is in the boss theme pool");
                    }
                }
                else
                {
                    Checks.True(quest.BossId is null,
                        $"{qctx}: non-final boss_id stripped to null (D11)");
                    string expectedTheme = ThemeCatalog.V1[k % ThemeCatalog.V1.Count].Id;
                    Checks.Equal($"dg_{expectedTheme}_{k + 1:00}", quest.Dungeon,
                        $"{qctx}: non-final dungeon id is canonical dg_<proposed theme>_<k+1:00>");
                    foreach (InventoryItem item in quest.Reward.Items)
                    {
                        Checks.True(ThemeCatalog.ById(expectedTheme).ItemPool.Contains(item.ItemId),
                            $"{qctx}: non-final reward item '{item.ItemId}' is in its theme pool");
                    }
                }
            }
        }

        // Retry: invalid castle on attempt 0 → retry → success.
        {
            long seed = 8080;
            int n = ArcLengthFor(seed);
            string lockedCastle = FixtureCastleId(seed);
            var steps = new List<object>
            {
                BuildResponse(
                    0, n,
                    includeCastleFlag: true,
                    castleId: "not_a_real_castle",
                    themeId: "crypt",
                    questId: "q_bad_castle",
                    title: "Bad Castle Quest"),
            };
            steps.AddRange(BuildHappySteps(seed));
            var client = new FakeArcCallClient(steps);
            var progress = new List<string>();
            StoryArcFile arc = new ChroniclerArcGenerator(client, progress.Add)
                .Generate(new ArcRequest(CampaignName, seed, Premise));

            Checks.Equal(n + 1, client.Requests.Count,
                "castle retry: call 1 retried once, then N calls total");
            Checks.Equal(lockedCastle, arc.CastleVariant,
                "castle retry: attempt-1 valid castle pick is locked");
            Checks.Equal(ExpectedQuestId(seed, 0), arc.Quests[0].Id,
                "castle retry: attempt-1 quest content is accepted");
            Checks.Equal(n, progress.Count, "castle retry: progress still fires N times");
            Checks.Equal(ExpectedSeed(seed, 0, 0), client.Requests[0].Seed,
                "castle retry: attempt 0 uses attempt component 0");
            Checks.Equal(ExpectedSeed(seed, 0, 1), client.Requests[1].Seed,
                "castle retry: attempt 1 bumps the attempt component");
            Checks.Equal(ExpectedSeed(seed, 1, 0), client.Requests[2].Seed,
                "castle retry: call 2 returns to attempt component 0");
        }

        // Exhaustion: three invalid castle picks → ChroniclerGenerationException.
        {
            long seed = 8181;
            int n = ArcLengthFor(seed);
            var steps = new List<object>();
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                steps.Add(BuildResponse(
                    0, n,
                    includeCastleFlag: true,
                    castleId: $"not_a_castle_{attempt}",
                    themeId: "crypt",
                    questId: $"q_bad_castle_{attempt}"));
            }

            var client = new FakeArcCallClient(steps);
            int progressCount = 0;
            ChroniclerGenerationException? error = ExpectGenerationFailure(
                () => new ChroniclerArcGenerator(client, _ => progressCount++)
                    .Generate(new ArcRequest(CampaignName, seed, Premise)),
                "castle exhaustion");

            Checks.NotNull(error, "castle exhaustion: ChroniclerGenerationException was thrown");
            Checks.Equal(MaxAttempts, client.Requests.Count,
                "castle exhaustion: exactly MaxAttempts calls were made");
            Checks.Equal(0, progressCount, "castle exhaustion: progress never fired");
            if (error is not null)
            {
                Checks.Equal(0, error.QuestIndex, "castle exhaustion: exception names quest index 0");
                Checks.Equal(MaxAttempts, error.Attempts,
                    "castle exhaustion: exception names the attempt count");
            }

            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                Checks.Equal(ExpectedSeed(seed, 0, attempt), client.Requests[attempt].Seed,
                    $"castle exhaustion: attempt {attempt} seed follows the D6 formula");
            }
        }
    }

    // ═══ 2 — Visibility + scaling end-to-end (CampaignFactory) ═══

    /// <summary>
    /// CampaignFactory with a fixture chronicler arc → story/arc.json and
    /// world.json shape: exactly one visible STORY quest (the 3 posted side
    /// quests follow, visible+hidden); story dungeon-index levels ==
    /// LevelScaling.StoryLevel(k); the shared QuestOps.IsTravelable rule
    /// (M9 — D-M9-1) yields EXACTLY quest 1's story dungeon on a fresh
    /// campaign: the inline side dungeons are locked while their quests sit
    /// posted, while the barkeep def (posted, bound onto quest 1's dungeon)
    /// does not lock (the story-gate escape); accepting an inline side quest
    /// unlocks its dungeon.
    /// </summary>
    private static void VisibilityAndScalingEndToEnd()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            long seed = FactoryFixtureSeed;
            int n = ArcLengthFor(seed);
            string castleId = FixtureCastleId(seed);
            var client = new FakeArcCallClient(BuildHappySteps(seed));
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, seed, repo, new ChroniclerArcGenerator(client)));

            StoryArcFile arc = repo.ReadArc(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            string ctx = $"seed {seed}";

            // The story chain followed by the 3 posted side quests.
            int storyCount = arc.Quests.Count(q => q.Kind == "story");
            int sideCount = arc.Quests.Count - storyCount;
            Checks.Equal(n, storyCount, $"{ctx}: the chronicler fixture wrote N story quests");
            Checks.Equal(3, sideCount, $"{ctx}: the 3 posted side quests follow the story chain");
            for (int k = 0; k < storyCount; k++)
            {
                Checks.Equal("story", arc.Quests[k].Kind,
                    $"{ctx}: arc quest {k} is a story quest (story chain first)");
            }

            Checks.Equal(castleId, arc.CastleVariant,
                $"{ctx}: arc.json carries the locked chronicler castle variant");
            Checks.Equal(castleId, summary.Meta.CastleVariant,
                $"{ctx}: campaign meta carries the arc's castle variant");

            // Exactly one visible STORY quest (index 0, active); the rest
            // hidden/invisible.
            Checks.Equal(1,
                Enumerable.Range(0, storyCount).Count(k => arc.Quests[k].Visible),
                $"{ctx}: exactly one STORY quest is visible (D10)");
            for (int k = 0; k < storyCount; k++)
            {
                Quest quest = arc.Quests[k];
                string qctx = $"{ctx}: story quest {k + 1} ('{quest.Id}')";
                Checks.Equal(k == 0, quest.Visible, $"{qctx}: visibility (D10)");
                Checks.Equal(k == 0 ? "active" : "hidden", quest.Status,
                    $"{qctx}: status (D10)");
                Checks.Equal("castle_ruler", quest.Giver, $"{qctx}: giver (D8)");
                Checks.Equal(ExpectedQuestId(seed, k), quest.Id, $"{qctx}: normalized id");
                Checks.Between(quest.Floors, 1, 4, $"{qctx}: floors lie in [1..4]");
                Match dungeon = DungeonIdPattern.Match(quest.Dungeon);
                Checks.True(dungeon.Success, $"{qctx}: canonical dungeon-id shape");
            }

            // Posted side quests: visible + hidden (D1).
            for (int s = 0; s < sideCount; s++)
            {
                Quest side = arc.Quests[storyCount + s];
                string sctx = $"{ctx}: side quest {s} ('{side.Id}')";
                Checks.Equal("side", side.Kind, $"{sctx}: kind is side");
                Checks.True(side.Visible, $"{sctx}: posted side quest is visible (D1)");
                Checks.Equal("hidden", side.Status, $"{sctx}: posted side quest status is hidden (D1)");
            }

            // world.json echoes the full arc in order.
            Checks.Equal(arc.Quests.Count, world.Quests.Count,
                $"{ctx}: one world quest entry per arc quest");
            for (int i = 0; i < arc.Quests.Count; i++)
            {
                Quest quest = arc.Quests[i];
                QuestEntry entry = world.Quests[i];
                string ectx = $"{ctx}: world quest echo {i} ('{entry.Id}')";
                Checks.Equal(quest.Id, entry.Id, $"{ectx}: id");
                Checks.Equal(quest.Status, entry.Status, $"{ectx}: status");
                Checks.Equal(quest.Visible, entry.Visible, $"{ectx}: visible");
                Checks.Equal(quest.Dungeon, entry.Dungeon, $"{ectx}: dungeon");
            }

            // Dungeon index: story entries carry StoryLevel(k) + quest floors.
            Checks.Equal(storyCount + InlineSideDungeonCount(), world.Dungeons.Count,
                $"{ctx}: dungeon index covers story entries + inline side dungeons");
            for (int k = 0; k < storyCount; k++)
            {
                Quest quest = arc.Quests[k];
                DungeonIndexEntry entry = world.Dungeons[k];
                string dctx = $"{ctx}: story dungeon index {k} ('{entry.Id}')";
                Checks.Equal(quest.Dungeon, entry.Id, $"{dctx}: id echoes the story quest's dungeon");
                Checks.Equal(LevelScaling.StoryLevel(k), entry.Level,
                    $"{dctx}: level is StoryLevel({k}) (§6.3/§12.3)");
                Checks.Equal(quest.Floors, entry.Floors,
                    $"{dctx}: floors equal the arc quest's Floors");
                Match dungeon = DungeonIdPattern.Match(entry.Id);
                Checks.True(dungeon.Success, $"{dctx}: canonical dungeon id");
                if (dungeon.Success)
                {
                    Checks.Equal(dungeon.Groups[1].Value, entry.ThemeId,
                        $"{dctx}: theme matches the dungeon-id prefix");
                }

                Checks.True(ThemeCatalog.V1.Any(t => t.Id == entry.ThemeId),
                    $"{dctx}: theme is in ThemeCatalog.V1");
                DungeonFile file = repo.ReadDungeon(summary.Id, entry.Id);
                Checks.Equal(entry.Floors, file.Floors.Count,
                    $"{dctx}: carved dungeon floor count matches the index");
                Checks.Equal(LevelScaling.StoryLevel(k), file.Level,
                    $"{dctx}: carved dungeon level matches StoryLevel({k})");
            }

            // M9 travelable set via the shared rule (never rebuilt here —
            // D-M9-1, owner-approved deviation, D2 superseded): on a fresh
            // campaign EXACTLY quest 1's story dungeon is travelable; the
            // inline side dungeons are locked while their quests sit posted;
            // the barkeep def (posted, bound onto quest 1's dungeon) does not
            // lock (the story-gate escape).
            List<Quest> storyQuests = [.. arc.Quests.Where(q => q.Kind == "story")];
            List<Quest> sideQuests = [.. arc.Quests.Where(q => q.Kind == "side")];
            Quest firstStory = storyQuests[0];
            Checks.True(QuestOps.IsTravelable(world, firstStory.Dungeon),
                $"{ctx}: M9 — quest 1's dungeon is travelable on a fresh campaign");
            for (int k = 1; k < storyQuests.Count; k++)
            {
                Checks.True(!QuestOps.IsTravelable(world, storyQuests[k].Dungeon),
                    $"{ctx}: M9 — story quest {k + 1}'s dungeon is locked (invisible)");
            }

            List<string> travelableStory =
                [.. storyQuests.Select(q => q.Dungeon).Distinct(StringComparer.Ordinal)
                    .Where(id => QuestOps.IsTravelable(world, id))];
            Checks.Equal(1, travelableStory.Count,
                $"{ctx}: M9 — exactly one STORY dungeon is travelable");
            Checks.Equal(firstStory.Dungeon, travelableStory[0],
                $"{ctx}: M9 — the single travelable story dungeon is quest 1's dungeon");

            var expectedTravelable = new HashSet<string>(StringComparer.Ordinal)
            {
                firstStory.Dungeon,
            };
            foreach (Quest side in sideQuests)
            {
                if (side.Dungeon != firstStory.Dungeon)
                {
                    Checks.True(!QuestOps.IsTravelable(world, side.Dungeon),
                        $"{ctx}: M9 — posted side quest '{side.Id}' locks '{side.Dungeon}' until accepted");
                }
                else
                {
                    Checks.True(QuestOps.IsTravelable(world, side.Dungeon),
                        $"{ctx}: M9 — the posted barkeep does not lock quest 1's dungeon (the story-gate escape)");
                }
            }

            HashSet<string> actualTravelable = [.. world.Dungeons.Select(d => d.Id)
                .Where(id => QuestOps.IsTravelable(world, id))];
            Checks.True(actualTravelable.SetEquals(expectedTravelable),
                $"{ctx}: M9 — the full travelable set on a fresh campaign is exactly quest 1's story "
                + $"dungeon — expected [{string.Join(", ", expectedTravelable.OrderBy(i => i, StringComparer.Ordinal))}], "
                + $"got [{string.Join(", ", actualTravelable.OrderBy(i => i, StringComparer.Ordinal))}]");

            // Accepting an inline side quest unlocks its dungeon (the
            // request-board beat — AcceptQuest hidden → active).
            WorldState afterAccepts = world;
            foreach (Quest side in sideQuests.Where(q => q.Dungeon != firstStory.Dungeon))
            {
                afterAccepts = QuestOps.AcceptQuest(afterAccepts, side.Id);
                Checks.True(QuestOps.IsTravelable(afterAccepts, side.Dungeon),
                    $"{ctx}: M9 — accepting '{side.Id}' unlocks '{side.Dungeon}'");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 3 — Ending: IsDue / Complete / epilogue ═══

    /// <summary>
    /// IsDue transitions (fresh → false; middle/trailing side completions →
    /// false; final STORY quest completed → true), Complete → "completed" +
    /// repo round-trip preserving every other field, and EpilogueWriter
    /// happy path + fallback with party names + day count in both (plus the
    /// archive-derived epilogue input/context).
    /// </summary>
    private static void Ending()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, EndingFixtureSeed, repo, null));
            string id = summary.Id;

            StoryArcFile arc = repo.ReadArc(id);
            WorldState world = repo.ReadWorld(id);
            CampaignMeta freshMeta = repo.ReadCampaignMeta(id);

            // --- IsDue transitions (D12) ---
            Checks.True(!CampaignCompletion.IsDue(world, arc),
                "ending: IsDue is false on a fresh campaign");

            Quest finalStory = arc.Quests.Last(q => q.Kind == "story");
            Quest trailingSide = arc.Quests[^1];
            Checks.Equal("side", trailingSide.Kind,
                "ending: the trailing arc quest is a posted side quest");
            Checks.True(finalStory.Id != trailingSide.Id,
                "ending: the final story quest is distinct from the trailing side quest");

            // Negative: completing only the middle story quest and the
            // trailing side quest (in memory) leaves IsDue false.
            Quest? middleStory = arc.Quests.Where(q => q.Kind == "story")
                .Skip(1).SkipLast(1).FirstOrDefault();
            WorldState notFinalWorld = world;
            if (middleStory is not null)
            {
                notFinalWorld = SetQuestStatus(notFinalWorld, middleStory.Id, "completed");
            }

            notFinalWorld = SetQuestStatus(notFinalWorld, trailingSide.Id, "completed");
            Checks.True(!CampaignCompletion.IsDue(notFinalWorld, arc),
                "ending: middle/trailing-side completions do NOT trigger IsDue");

            // Simulate the final STORY quest completion → persist → re-read.
            WorldState completedWorld = SetQuestStatus(world, finalStory.Id, "completed");
            Checks.True(CampaignCompletion.IsDue(completedWorld, arc),
                "ending: completing the final story quest makes IsDue true");
            repo.WriteWorld(id, completedWorld);
            WorldState rereadWorld = repo.ReadWorld(id);
            Checks.True(CampaignCompletion.IsDue(rereadWorld, arc),
                "ending: the persisted, re-read world keeps IsDue true");

            // --- Complete → "completed" + repo round-trip ---
            // Set a distinct day/evening first so preservation is meaningful.
            CampaignMeta metaBefore = freshMeta with
            {
                Day = EndingDay,
                Time = TownTime.ToJson(TimeOfDay.Evening),
            };
            repo.WriteCampaignMeta(id, metaBefore);

            CampaignMeta completedMeta = CampaignCompletion.Complete(metaBefore);
            Checks.Equal(CampaignCompletion.CompletedStatus, completedMeta.Status,
                "ending: Complete flips status to completed");
            Checks.Equal("completed", completedMeta.Status,
                "ending: completed status string is \"completed\"");
            Checks.Equal(metaBefore with { Status = "completed" }, completedMeta,
                "ending: Complete preserves every other meta field");

            repo.WriteCampaignMeta(id, completedMeta);
            CampaignMeta rereadMeta = repo.ReadCampaignMeta(id);
            Checks.Equal("completed", rereadMeta.Status,
                "ending: re-read meta persists status completed");
            Checks.Equal(completedMeta, rereadMeta,
                "ending: completed meta round-trips whole through the repo");

            // --- EpilogueWriter: happy path + fallback ---
            PartyFile party = repo.ReadParty(id);
            List<string> partyNames = [.. party.Active.Select(c => c.Name)];
            Quest finalArcQuest = arc.Quests.Last(q => q.Kind == "story");
            BossDef finalBoss = BossCatalog.All.First(b => b.Id == finalArcQuest.BossId);
            List<string> questTitles = [.. arc.Quests.Where(q => q.Kind == "story").Select(q => q.Title)];
            EpilogueInput input = new(
                Seed: EndingFixtureSeed,
                CampaignName: rereadMeta.Name,
                CastleVariantId: rereadMeta.CastleVariant,
                PartyNames: partyNames,
                Day: rereadMeta.Day,
                FinalBossName: finalBoss.Name,
                QuestTitles: questTitles);
            string joinedParty = string.Join(", ", partyNames);
            string dayText = rereadMeta.Day.ToString(CultureInfo.InvariantCulture);
            string castleDisplayName = CastleCatalog.ById(rereadMeta.CastleVariant).DisplayName;

            Checks.Equal(EndingDay, rereadMeta.Day,
                "ending: re-read meta preserves the fixture day count");

            // Happy path: one scripted display_dialog (narrating party + day).
            string dialogText =
                $"On day {dayText} the castle remembers {joinedParty}, who stood before {finalBoss.Name}.";
            string happyReply = JsonSerializer.Serialize(new object[]
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "display_dialog",
                    ["text"] = dialogText,
                },
            });
            var happyClient = new FakeArcCallClient([happyReply]);
            string happy = EpilogueWriter.Write(happyClient, input);

            Checks.Equal(dialogText, happy,
                "ending happy: EpilogueWriter returns the single scripted display_dialog text");
            Checks.Equal(1, happyClient.Requests.Count,
                "ending happy: exactly one epilogue request");
            if (happyClient.Requests.Count == 1)
            {
                ArcCallRequest request = happyClient.Requests[0];
                Checks.Equal(EpilogueMode, request.Mode, "ending happy: mode is epilogue");
                Checks.Equal(ChroniclerPrompts.EpilogueSystemPrompt, request.SystemPrompt,
                    "ending happy: system prompt is EpilogueSystemPrompt");
                Checks.Equal(SeededRng.Mix(EndingFixtureSeed, EpilogueStreamIndex), request.Seed,
                    "ending happy: call seed is Mix(seed, 888)");
                Checks.True(request.Context.Contains(rereadMeta.Name, StringComparison.Ordinal),
                    "ending happy: context carries the campaign name");
                Checks.True(request.Context.Contains($"Day: {dayText}", StringComparison.Ordinal),
                    "ending happy: context carries the day count");
                Checks.True(request.Context.Contains(finalBoss.Name, StringComparison.Ordinal),
                    "ending happy: context carries the final boss name");
                Checks.True(request.Context.Contains(castleDisplayName, StringComparison.Ordinal),
                    "ending happy: context carries the castle display name");
                foreach (string name in partyNames)
                {
                    Checks.True(request.Context.Contains(name, StringComparison.Ordinal),
                        $"ending happy: context carries party name '{name}'");
                }

                foreach (string title in questTitles)
                {
                    Checks.True(request.Context.Contains(title, StringComparison.Ordinal),
                        $"ending happy: context carries quest title '{title}'");
                }
            }

            foreach (string name in partyNames)
            {
                Checks.True(happy.Contains(name, StringComparison.Ordinal),
                    $"ending happy: result contains party name '{name}'");
            }

            Checks.True(happy.Contains(dayText, StringComparison.Ordinal),
                "ending happy: result contains the day count");

            // Fallback: garbage reply AND throwing client each degrade to the
            // deterministic fallback narration.
            (string Label, FakeArcCallClient Client)[] fallbackCases =
            [
                ("garbage reply", new FakeArcCallClient(["not json at all"])),
                ("empty action array", new FakeArcCallClient(["[]"])),
                ("client throw", new FakeArcCallClient([new InvalidOperationException("simulated")])),
            ];
            foreach ((string label, FakeArcCallClient client) in fallbackCases)
            {
                string fallback = EpilogueWriter.Write(client, input);
                string fctx = $"ending fallback ({label})";
                Checks.True(!string.IsNullOrWhiteSpace(fallback), $"{fctx}: fallback is non-empty");
                Checks.Equal(1, client.Requests.Count, $"{fctx}: single attempt (no retries)");
                Checks.True(fallback != dialogText, $"{fctx}: fallback is not the rejected dialog");
                Checks.True(fallback.Contains(rereadMeta.Name, StringComparison.Ordinal),
                    $"{fctx}: fallback names the campaign");
                Checks.True(fallback.Contains(joinedParty, StringComparison.Ordinal),
                    $"{fctx}: fallback names the joined party");
                foreach (string name in partyNames)
                {
                    Checks.True(fallback.Contains(name, StringComparison.Ordinal),
                        $"{fctx}: fallback names party member '{name}'");
                }

                Checks.True(fallback.Contains(dayText, StringComparison.Ordinal),
                    $"{fctx}: fallback includes the day count");
                Checks.True(fallback.Contains(castleDisplayName, StringComparison.Ordinal),
                    $"{fctx}: fallback names the castle display name");
                Checks.True(fallback.Contains(finalBoss.Name, StringComparison.Ordinal),
                    $"{fctx}: fallback names the final boss");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ 4 — Determinism ═══

    /// <summary>
    /// Same campaign seed + same fixture chronicler script into two Guid
    /// temp roots → byte-identical story/arc.json (and world.json); the stub
    /// path (Arc null) stays byte-identical across roots too (regression).
    /// </summary>
    private static void Determinism()
    {
        // --- Fixture chronicler generator path ---
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        string stubRootA = NewTempRoot();
        string stubRootB = NewTempRoot();
        try
        {
            CampaignSummary a = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, DeterminismSeed, new SaveRepository(rootA),
                new ChroniclerArcGenerator(new FakeArcCallClient(BuildHappySteps(DeterminismSeed)))));
            CampaignSummary b = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, DeterminismSeed, new SaveRepository(rootB),
                new ChroniclerArcGenerator(new FakeArcCallClient(BuildHappySteps(DeterminismSeed)))));

            Checks.Equal(a.Id, b.Id, "determinism (chronicler): same seed → same campaign id");
            string arcRel = $"campaigns/{a.Id}/story/arc.json";
            string worldRel = $"campaigns/{a.Id}/world.json";
            byte[] arcA = File.ReadAllBytes(Path.Combine(rootA, arcRel));
            byte[] arcB = File.ReadAllBytes(Path.Combine(rootB, arcRel));
            Checks.True(arcA.Length > 0, "determinism (chronicler): arc.json is non-empty");
            Checks.True(arcA.SequenceEqual(arcB),
                "determinism (chronicler): same seed + same fixture script → byte-identical story/arc.json");
            byte[] worldA = File.ReadAllBytes(Path.Combine(rootA, worldRel));
            byte[] worldB = File.ReadAllBytes(Path.Combine(rootB, worldRel));
            Checks.True(worldA.SequenceEqual(worldB),
                "determinism (chronicler): same seed + fixture script → byte-identical world.json");

            // No temp-root path leaks into the deterministic files.
            string arcText = Encoding.UTF8.GetString(arcA);
            Checks.True(!arcText.Contains(rootA, StringComparison.Ordinal)
                    && !arcText.Contains(rootB, StringComparison.Ordinal),
                "determinism (chronicler): arc.json carries no temp-root path");

            // --- Stub path regression (Arc null) ---
            CampaignSummary stubA = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, DeterminismSeed, new SaveRepository(stubRootA), null));
            CampaignSummary stubB = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, DeterminismSeed, new SaveRepository(stubRootB), null));

            Checks.Equal(stubA.Id, stubB.Id, "determinism (stub): same seed → same campaign id");
            string stubArcRel = $"campaigns/{stubA.Id}/story/arc.json";
            byte[] stubArcA = File.ReadAllBytes(Path.Combine(stubRootA, stubArcRel));
            byte[] stubArcB = File.ReadAllBytes(Path.Combine(stubRootB, stubArcRel));
            Checks.True(stubArcA.Length > 0, "determinism (stub): stub arc.json is non-empty");
            Checks.True(stubArcA.SequenceEqual(stubArcB),
                "determinism (stub): Arc null still yields byte-identical story/arc.json");
            Checks.Between(stubA.Arc.Quests.Count(q => q.Kind == "story"),
                ArcMinLength, ArcMaxLengthExclusive - 1,
                "determinism (stub): stub story arc length still lies in [4..8]");
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
            CleanupTempRoot(stubRootA);
            CleanupTempRoot(stubRootB);
        }
    }

    // ═══ 5 — Full-lifecycle headless run ═══

    /// <summary>
    /// Create (stub) → IsDue false → simulate the final STORY quest
    /// completion → IsDue true → Complete → re-read → "completed" persists;
    /// the current pointer still resolves and the archive readers still load.
    /// </summary>
    private static void FullLifecycleHeadlessRun()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, LifecycleSeed, repo, null));
            string id = summary.Id;

            Checks.Equal($"campaign_{LifecycleSeed:x8}", id,
                "lifecycle: campaign id is campaign_<seed:x8>");
            Checks.Equal(id, repo.ReadCurrentCampaign(),
                "lifecycle: creation points the current-campaign pointer at the campaign");

            StoryArcFile arc = repo.ReadArc(id);
            WorldState world = repo.ReadWorld(id);
            CampaignMeta meta = repo.ReadCampaignMeta(id);
            Checks.Equal("active", meta.Status, "lifecycle: fresh meta status is active");
            Checks.True(!CampaignCompletion.IsDue(world, arc),
                "lifecycle: IsDue is false on the fresh campaign");

            // Simulate the final STORY quest completion (last Kind=="story",
            // NOT the trailing side quest) and persist world.json.
            Quest finalStory = arc.Quests.Last(q => q.Kind == "story");
            Checks.Equal("side", arc.Quests[^1].Kind,
                "lifecycle: the trailing arc quest is a posted side quest");
            WorldState completedWorld = SetQuestStatus(world, finalStory.Id, "completed");
            repo.WriteWorld(id, completedWorld);
            WorldState rereadWorld = repo.ReadWorld(id);
            Checks.True(CampaignCompletion.IsDue(rereadWorld, arc),
                "lifecycle: final story completion → IsDue true after world round-trip");

            // Complete → persist → re-read: "completed" persists and every
            // other meta field is preserved.
            CampaignMeta completedMeta = CampaignCompletion.Complete(meta);
            repo.WriteCampaignMeta(id, completedMeta);
            CampaignMeta rereadMeta = repo.ReadCampaignMeta(id);
            Checks.Equal("completed", rereadMeta.Status,
                "lifecycle: re-read meta persists status completed");
            Checks.Equal(meta with { Status = CompletedStatus }, rereadMeta,
                "lifecycle: every other meta field is preserved across Complete + round-trip");

            // The pointer still resolves (archive semantics at the op level).
            Checks.Equal(id, repo.ReadCurrentCampaign(),
                "lifecycle: the current-campaign pointer still resolves to the completed campaign");
            repo.SetCurrentCampaign(id);
            Checks.Equal(id, repo.ReadCurrentCampaign(),
                "lifecycle: SetCurrentCampaign + ReadCurrentCampaign round-trips the archive");
            IReadOnlyList<CampaignInfo> listed = repo.ListCampaigns();
            Checks.Equal(1, listed.Count, "lifecycle: the completed campaign still lists for load-old");
            if (listed.Count == 1)
            {
                Checks.Equal(id, listed[0].Id, "lifecycle: listed archive row id");
                Checks.Equal("completed", listed[0].Status,
                    "lifecycle: listed archive row shows status completed");
            }

            // Archive readers still load every artifact.
            StoryArcFile rereadArc = repo.ReadArc(id);
            WorldState archiveWorld = repo.ReadWorld(id);
            PartyFile archiveParty = repo.ReadParty(id);
            InventoryFile archiveInventory = repo.ReadInventory(id);
            Checks.Equal(arc.Quests.Count, rereadArc.Quests.Count,
                "lifecycle: ReadArc still loads the story arc");
            Checks.Equal(finalStory.Id, rereadArc.Quests.Last(q => q.Kind == "story").Id,
                "lifecycle: ReadArc preserves the final story quest");
            Checks.Equal("completed",
                archiveWorld.Quests.First(e => e.Id == finalStory.Id).Status,
                "lifecycle: ReadWorld still loads the completed final story quest entry");
            Checks.Equal(6, archiveParty.Active.Count,
                "lifecycle: ReadParty still loads the active roster");
            Checks.Equal(100, archiveInventory.Gold,
                "lifecycle: ReadInventory still loads the starter inventory");

            // Completion is idempotent at the op level.
            Checks.Equal(rereadMeta, CampaignCompletion.Complete(rereadMeta),
                "lifecycle: Complete is idempotent on the persisted completed meta");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ═══ Shared fixture helpers ═══

    /// <summary>The completion status literal (mirrors CampaignCompletion's contract).</summary>
    private const string CompletedStatus = "completed";

    private static int ArcLengthFor(long seed) =>
        new SeededRng(SeededRng.Mix(seed, ArcStreamIndex)).NextInt(ArcMinLength, ArcMaxLengthExclusive);

    private static long ExpectedSeed(long campaignSeed, int questIndex, int attempt) =>
        SeededRng.Mix(SeededRng.Mix(campaignSeed, questIndex), attempt);

    private static int RewardGoldCap(int questIndex) =>
        (int)Math.Round(
            RewardGoldBaseCap * LevelScaling.StatMultiplier(LevelScaling.StoryLevel(questIndex)));

    private static string FixtureCastleId(long seed) =>
        CastleCatalog.All[(int)(seed % CastleCatalog.All.Count)].Id;

    private static int InlineSideDungeonCount() =>
        SideQuestCatalog.All.Count(d => d.Dungeon is SideQuestDungeonTarget.InlineDungeon);

    private static string ExpectedQuestId(long seed, int k) => k switch
    {
        0 => $"q_m6_{seed}_1",
        1 => "q_2",   // duplicate id → D8 fallback q_{k+1}
        2 => "q_3",   // invalid id → D8 fallback q_{k+1}
        _ => $"q_m6_{seed}_{k + 1}",
    };

    private static int ExpectedFloors(int k) => k switch
    {
        0 => 1,       // proposed floors 0 clamps to 1
        1 => 4,       // proposed floors 9 clamps to 4
        2 => 2,       // missing floors defaults to 2
        3 => 3,
        _ => (k % 4) + 1,
    };

    private static List<object> BuildHappySteps(long seed)
    {
        int n = ArcLengthFor(seed);
        string castleId = FixtureCastleId(seed);
        var steps = new List<object>(n);
        for (int k = 0; k < n; k++)
        {
            bool isFinal = k == n - 1;
            string proposedTheme = isFinal
                ? "crypt"
                : ThemeCatalog.V1[k % ThemeCatalog.V1.Count].Id;
            string? bossId = isFinal
                ? FrostBossId
                : (k == 0 ? "skeleton_warlord" : null); // non-final boss stripped (D11)
            string questId = k switch
            {
                0 => $"q_m6_{seed}_1",
                1 => $"q_m6_{seed}_1", // duplicate → q_2
                2 => "Bad-ID!",        // invalid → q_3
                _ => $"q_m6_{seed}_{k + 1}",
            };
            int floors = k switch
            {
                0 => 0,
                1 => 9,
                2 => 2,
                3 => 3,
                _ => (k % 4) + 1,
            };
            steps.Add(BuildResponse(
                k,
                n,
                includeCastleFlag: k == 0,
                castleId: castleId,
                themeId: proposedTheme,
                bossId: bossId,
                questId: questId,
                includeQuestId: true,
                title: $"The Tested Path {k + 1}",
                description: $"First sentence of quest {k + 1}. Second sentence of quest {k + 1}.",
                floors: floors,
                includeFloors: k != 2, // k=2 omits floors → default 2
                gold: 10,
                flagCount: (k % 4) + 1,
                includeInlineNewDungeon: k == 0,
                includeAdvisoryCreateDungeon: k == 0));
        }

        return steps;
    }

    private static string BuildResponse(
        int k,
        int arcLength,
        bool includeCastleFlag = false,
        string? castleId = null,
        string? themeId = null,
        string? bossId = null,
        string? questId = null,
        bool includeQuestId = true,
        string title = "A Test Quest",
        string description = "First sentence here. Second sentence follows.",
        int floors = 2,
        bool includeFloors = true,
        string? floorsAsString = null,
        int gold = 10,
        IReadOnlyList<(string ItemId, int Qty)>? items = null,
        int flagCount = 1,
        bool includeInlineNewDungeon = false,
        bool includeAdvisoryCreateDungeon = false)
    {
        bool isFinal = k == arcLength - 1;
        string proposedTheme = themeId
            ?? (isFinal ? "crypt" : ThemeCatalog.V1[k % ThemeCatalog.V1.Count].Id);
        string? effectiveBossId = isFinal
            ? (bossId ?? FrostBossId)
            : bossId;
        string effectiveTheme = isFinal && effectiveBossId is not null
            ? BossCatalog.All.FirstOrDefault(b => b.Id == effectiveBossId)?.ThemeId ?? proposedTheme
            : proposedTheme;

        var flags = new List<Dictionary<string, object?>>(flagCount);
        for (int f = 0; f < flagCount; f++)
        {
            string purpose = (f % 4) switch
            {
                0 => "chest",
                1 => "door",
                2 => "teleport",
                _ => "monster",
            };
            flags.Add(new Dictionary<string, object?>
            {
                ["name"] = $"m6_q{k + 1}_f{f + 1}",
                ["purpose"] = purpose,
                ["detail"] = "A fixture flag detail.",
            });
        }

        IReadOnlyList<(string ItemId, int Qty)> rewardItems =
            items ?? [(ThemeCatalog.ById(effectiveTheme).ItemPool[0], 1)];

        var quest = new Dictionary<string, object?>
        {
            ["title"] = title,
            ["description"] = description,
            ["dungeon"] = $"dg_{proposedTheme}_{k + 1:00}",
            ["flags"] = flags,
            ["reward"] = new Dictionary<string, object?>
            {
                ["gold"] = gold,
                ["items"] = rewardItems
                    .Select(i => new Dictionary<string, object?>
                    {
                        ["item_id"] = i.ItemId,
                        ["qty"] = i.Qty,
                    })
                    .ToArray(),
            },
            ["boss_id"] = effectiveBossId,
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
            // D15 advisory only — deliberately contradicts top-level floors/theme.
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
            // D15 advisory only — parsed and ignored.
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

    private static WorldState SetQuestStatus(WorldState world, string questId, string status)
    {
        var entries = new List<QuestEntry>(world.Quests.Count);
        foreach (QuestEntry entry in world.Quests)
        {
            entries.Add(entry.Id == questId ? entry with { Status = status } : entry);
        }

        return world with { Quests = entries };
    }

    private static ChroniclerGenerationException? ExpectGenerationFailure(Action action, string what)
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

    /// <summary>Scripted fake seam: returns queued replies (Exception → throw) and records every request.</summary>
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

    // ---- Temp-root helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-m6acceptance-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
