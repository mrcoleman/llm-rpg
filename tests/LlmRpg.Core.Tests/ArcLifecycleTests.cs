using System.Text;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for M6 T1.5 (spec A.3 §5.2 / A.4 §6.1 / A.6 §6.3 / A.9 §12.3; D8 /
// D12): the arc-lifecycle integration suite over the EXISTING pipeline —
// CampaignFactory (stub arc) + SaveRepository + LevelScaling/ThemeCatalog +
// QuestOps.IsTravelable + CampaignCompletion — with no new production
// source. Every check is an invariant/bound over the persisted files, never a
// magic output:
//
//   1. Visibility (§6.1 / D10): over several seeds, story/arc.json's STORY
//      quests hold exactly one visible quest (index 0, "active"); story
//      quests 2..N are Visible=false / "hidden"; giver castle_ruler; kind
//      story; canonical dungeon id dg_{theme}_{k+1:00}. The 3 posted side
//      quests (T2.2/D9) sit after the story chain visible+hidden (D1), and
//      world.json's quest entries echo EVERY arc quest in order
//      (id/status/visible/dungeon).
//   2. Scaling (§6.3/§12.3): the story dungeon-index slice carries
//      LevelScaling.StoryLevel(k) for every story k (and the curve itself
//      matches clamp(3 + 6k, 3, 100) — 3, 9, 15, … 100); every index theme
//      is in ThemeCatalog.V1; every index entry's floors equal its arc
//      quest's Floors (story AND inline side — T2.2/D9). The trailing inline
//      side index entries live outside the story curve (creation-time party
//      average level 1, D6 — existing CampaignFactoryTests contract).
//   3. M9 travelable consistency (D-M9-1): on a fresh campaign the shared
//      rule QuestOps.IsTravelable yields exactly quest 1's dungeon as the
//      ONLY travelable dungeon (the full set — the owner's "all but one
//      dungeon should be hidden"); story quests 2..N lock theirs via the
//      story gate; the inline side dungeons are locked while their quests
//      sit posted (the M9 posted lock — D2 superseded, owner-approved
//      deviation); the barkeep def (posted, bound onto quest 1's dungeon)
//      does not lock (the story-gate escape); accepting an inline side
//      quest unlocks its dungeon. The rule is NEVER rebuilt here — only
//      QuestOps.IsTravelable is read.
//   4. Completion integration (D12): the shipped arc shape is the story
//      chain (Kind="story") followed by 3 posted side quests (Kind="side",
//      trailing arc.Quests[^1]). IsDue targets the LAST Kind="story" quest:
//      on a fresh campaign it is false; hand-setting ONLY that final story
//      quest's world entry (matched by id, not [^1]) to "completed" (written
//      + re-read through the repo) makes IsDue true; hand-setting only the
//      trailing side entry leaves IsDue false; CampaignCompletion.Complete +
//      WriteCampaignMeta + ReadCampaignMeta re-reads status "completed" with
//      every other field preserved.
//   5. Determinism: the same seed created into two Guid-named temp roots
//      produces byte-identical story/arc.json and world.json (raw file
//      bytes), and neither file leaks either temp-root path.
//
// Every test runs on a Guid-named temp root under Path.GetTempPath()/opencode
// (created/cleaned per section/test in finally) — the real data dir is NEVER
// touched.

/// <summary>
/// Suite for M6 T1.5 (D8 / D12; the travelable section re-pinned by M9 —
/// D-M9-1): the arc-lifecycle integration invariants — visibility,
/// level/theme/floor scaling, the M9 travelable rule over a fresh campaign,
/// the D12 completion trigger + persisted completed status, and cross-root
/// byte-level determinism.
/// </summary>
public static class ArcLifecycleTests
{
    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "Arc Lifecycle";

    /// <summary>The fixture premise (unused by the stub generator — preserved).</summary>
    private const string Premise = "An arc-lifecycle fixture campaign.";

    /// <summary>The multi-seed sweep for the visibility + scaling sections.</summary>
    private static readonly long[] Seeds = [0L, 4242L, 12345L, 99999L];

    /// <summary>The single-seed fixture for the M9 travelable + completion sections.</summary>
    private const long FixtureSeed = 4242;

    /// <summary>The dungeon-id shape carrying the theme + canonical 1-based suffix.</summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_(\w+)_(\d{2})$", RegexOptions.Compiled);

    public static void Run()
    {
        VisibilityAcrossSeeds();
        ScalingAcrossSeeds();
        M9TravelableConsistency();
        CompletionIntegration();
        DeterminismSameSeedAcrossRoots();
    }

    /// <summary>
    /// Section 1 — visibility (§6.1/D10): over several seeds, the story
    /// quests carry exactly one visible quest (index 0, "active"), the rest
    /// Visible=false/"hidden", giver castle_ruler, kind story, canonical
    /// dungeon id dg_{theme}_{k+1:00}; the posted side quests are visible +
    /// "hidden" (D1/T2.2/D9); and world.json's quest entries echo the full arc
    /// in order (id/status/visible/dungeon).
    /// </summary>
    private static void VisibilityAcrossSeeds()
    {
        foreach (long seed in Seeds)
        {
            string root = NewTempRoot();
            try
            {
                SaveRepository repo = new(root);
                CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                    CampaignName, Premise, seed, repo, null));
                string ctx = $"seed {seed}";

                StoryArcFile arc = repo.ReadArc(summary.Id);
                WorldState world = repo.ReadWorld(summary.Id);

                // The stub story chain (§6.1: 4–8 story quests, followed by the
                // 3 posted side quests appended by T2.2/D9).
                int storyCount = arc.Quests.Count(q => q.Kind == "story");
                Checks.Between(storyCount, 4, 8, $"{ctx}: the story arc length lies in [4..8] (§6.1)");
                for (int k = 0; k < storyCount; k++)
                {
                    Checks.Equal("story", arc.Quests[k].Kind,
                        $"{ctx}: arc quest {k} is a story quest (story chain first)");
                }

                int sideCount = arc.Quests.Count - storyCount;
                Checks.Equal(SideQuestCatalog.All.Count, sideCount,
                    $"{ctx}: the 3 catalog side quests follow the story chain (T2.2/D9)");

                // Story visibility (D10): exactly one visible story quest —
                // index 0, "active"; quests 2..N invisible + "hidden".
                Checks.Equal(1, Enumerable.Range(0, storyCount).Count(k => arc.Quests[k].Visible),
                    $"{ctx}: exactly one STORY quest is visible (D10)");
                for (int k = 0; k < storyCount; k++)
                {
                    Quest quest = arc.Quests[k];
                    string qctx = $"{ctx}: story quest {k} ('{quest.Id}')";
                    bool expectedVisible = k == 0;
                    string expectedStatus = k == 0 ? "active" : "hidden";

                    Checks.Equal(expectedVisible, quest.Visible, $"{qctx}: visible (D10)");
                    Checks.Equal(expectedStatus, quest.Status, $"{qctx}: status (D10)");
                    Checks.Equal("story", quest.Kind, $"{qctx}: kind is story");
                    Checks.Equal(QuestOps.RulerGiverId, quest.Giver,
                        $"{qctx}: giver is the castle Ruler (§6.1)");

                    // Canonical dungeon id dg_{theme}_{k+1:00} (owner decision).
                    Match match = DungeonIdPattern.Match(quest.Dungeon);
                    Checks.True(match.Success,
                        $"{qctx}: dungeon id '{quest.Dungeon}' matches ^dg_(\\w+)_\\d{{2}}$");
                    if (match.Success)
                    {
                        Checks.Equal($"{k + 1:00}", match.Groups[2].Value,
                            $"{qctx}: dungeon id suffix is the 1-based quest index");
                        string theme = match.Groups[1].Value;
                        Checks.True(ThemeCatalog.V1.Any(t => t.Id == theme),
                            $"{qctx}: dungeon theme '{theme}' is in ThemeCatalog.V1");
                    }
                }

                // Posted side quests (D1/T2.2/D9): visible + "hidden".
                for (int s = 0; s < sideCount; s++)
                {
                    Quest side = arc.Quests[storyCount + s];
                    string sctx = $"{ctx}: side quest {s} ('{side.Id}')";
                    Checks.Equal("side", side.Kind, $"{sctx}: kind is side");
                    Checks.True(side.Visible, $"{sctx}: posted side quest is visible (D1)");
                    Checks.Equal("hidden", side.Status, $"{sctx}: posted side quest status is hidden (D1)");
                }

                // world.json echoes the arc in order (id/status/visible/dungeon).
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
            }
            finally
            {
                CleanupTempRoot(root);
            }
        }
    }

    /// <summary>
    /// Section 2 — scaling (§6.3/§12.3): the story dungeon-index slice
    /// carries LevelScaling.StoryLevel(k), the StoryLevel curve matches
    /// clamp(3 + 6k, 3, 100) (3, 9, 15, … clamped at 100), every index theme
    /// lies in ThemeCatalog.V1 and every index entry's floors equal the
    /// corresponding arc quest's Floors.
    /// </summary>
    private static void ScalingAcrossSeeds()
    {
        // The §12.3 curve contract itself (clamped at 100).
        for (int k = 0; k <= 25; k++)
        {
            int expected = (int)Math.Clamp(3L + 6L * k, 3L, 100L);
            Checks.Equal(expected, LevelScaling.StoryLevel(k),
                $"StoryLevel({k}) matches clamp(3 + 6k, 3, 100)");
        }

        Checks.Equal(3, LevelScaling.StoryLevel(0), "StoryLevel(0) is 3");
        Checks.Equal(9, LevelScaling.StoryLevel(1), "StoryLevel(1) is 9");
        Checks.Equal(15, LevelScaling.StoryLevel(2), "StoryLevel(2) is 15");
        Checks.Equal(100, LevelScaling.StoryLevel(17), "StoryLevel(17) is clamped at 100");

        foreach (long seed in Seeds)
        {
            string root = NewTempRoot();
            try
            {
                SaveRepository repo = new(root);
                CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                    CampaignName, Premise, seed, repo, null));
                string ctx = $"seed {seed}";

                StoryArcFile arc = repo.ReadArc(summary.Id);
                WorldState world = repo.ReadWorld(summary.Id);
                int storyCount = arc.Quests.Count(q => q.Kind == "story");

                Checks.True(world.Dungeons.Count >= storyCount,
                    $"{ctx}: the dungeon index covers every story dungeon");

                // The story dungeon-index slice: one entry per story quest k,
                // level StoryLevel(k), floors equal to the arc quest's Floors.
                for (int k = 0; k < storyCount; k++)
                {
                    Quest quest = arc.Quests[k];
                    DungeonIndexEntry index = world.Dungeons[k];
                    string dctx = $"{ctx}: story dungeon index {k} ('{index.Id}')";

                    Checks.Equal(quest.Dungeon, index.Id, $"{dctx}: id echoes the story quest's dungeon");
                    Checks.Equal(LevelScaling.StoryLevel(k), index.Level,
                        $"{dctx}: level is StoryLevel({k}) (§6.3/§12.3)");
                    Checks.Equal(quest.Floors, index.Floors,
                        $"{dctx}: floors equal the arc quest's Floors");
                }

                // Every index entry (story + inline side entries — T2.2/D9):
                // theme ∈ ThemeCatalog.V1; floors equal its arc quest's Floors.
                foreach (DungeonIndexEntry index in world.Dungeons)
                {
                    string dctx = $"{ctx}: dungeon index '{index.Id}'";
                    Checks.True(ThemeCatalog.V1.Any(t => t.Id == index.ThemeId),
                        $"{dctx}: theme '{index.ThemeId}' is in ThemeCatalog.V1");

                    Quest? quest = arc.Quests.FirstOrDefault(q => q.Dungeon == index.Id);
                    Checks.NotNull(quest, $"{dctx}: an arc quest references the dungeon");
                    if (quest is not null)
                    {
                        Checks.Equal(quest.Floors, index.Floors,
                            $"{dctx}: floors equal the arc quest's Floors");
                    }
                }
            }
            finally
            {
                CleanupTempRoot(root);
            }
        }
    }

    /// <summary>
    /// Section 3 — M9 travelable consistency (D-M9-1 — owner-approved
    /// deviation, D2 superseded): on a fresh campaign the shared
    /// <see cref="QuestOps.IsTravelable"/> rule yields exactly quest 1's
    /// dungeon as the ONLY travelable dungeon (the full set — the owner's
    /// "all but one dungeon should be hidden"). Story quests 2..N lock
    /// theirs via the story gate; the inline side dungeons are locked while
    /// their quests sit posted; the barkeep def (posted, bound onto quest
    /// 1's dungeon) does not lock (the story-gate escape); accepting an
    /// inline side quest unlocks its dungeon.
    /// </summary>
    private static void M9TravelableConsistency()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            StoryArcFile arc = repo.ReadArc(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);

            List<Quest> storyQuests = [.. arc.Quests.Where(q => q.Kind == "story")];
            Checks.True(storyQuests.Count >= 4,
                "the fresh campaign carries a multi-quest story chain (§6.1)");

            // Exactly quest 1's dungeon is travelable among the STORY quests.
            Quest firstStory = storyQuests[0];
            Checks.True(QuestOps.IsTravelable(world, firstStory.Dungeon),
                "D8: quest 1's dungeon is travelable on a fresh campaign");

            for (int k = 1; k < storyQuests.Count; k++)
            {
                Checks.True(!QuestOps.IsTravelable(world, storyQuests[k].Dungeon),
                    $"D8: story quest {k + 1}'s dungeon ('{storyQuests[k].Dungeon}') is not travelable (invisible quest)");
            }

            List<string> travelableStory =
                [.. storyQuests.Select(q => q.Dungeon).Distinct(StringComparer.Ordinal)
                    .Where(id => QuestOps.IsTravelable(world, id))];
            Checks.Equal(1, travelableStory.Count,
                "D8: exactly one STORY dungeon is travelable on a fresh campaign");
            Checks.Equal(firstStory.Dungeon, travelableStory[0],
                "D8: the single travelable story dungeon is quest 1's dungeon");

            // M9 (D-M9-1 — owner-approved deviation, D2 superseded): the full
            // travelable set on a fresh campaign is EXACTLY quest 1's dungeon —
            // the inline side dungeons are locked while their quests sit
            // posted; the barkeep def (posted, bound onto quest 1's dungeon)
            // does not lock (the story-gate escape).
            var expectedTravelable = new HashSet<string>(StringComparer.Ordinal) { firstStory.Dungeon };
            foreach (Quest side in arc.Quests.Where(q => q.Kind == "side"))
            {
                if (side.Dungeon != firstStory.Dungeon)
                {
                    Checks.True(!QuestOps.IsTravelable(world, side.Dungeon),
                        $"M9: posted side quest '{side.Id}' locks '{side.Dungeon}' until accepted");
                }
                else
                {
                    Checks.True(QuestOps.IsTravelable(world, side.Dungeon),
                        $"M9: the posted barkeep does not lock quest 1's dungeon (the story-gate escape)");
                }
            }

            HashSet<string> actualTravelable = [.. world.Dungeons.Select(d => d.Id)
                .Where(id => QuestOps.IsTravelable(world, id))];
            Checks.True(actualTravelable.SetEquals(expectedTravelable),
                "M9: the full travelable set on a fresh campaign is exactly quest 1's dungeon — "
                + $"expected [{string.Join(", ", expectedTravelable.OrderBy(i => i, StringComparer.Ordinal))}], "
                + $"got [{string.Join(", ", actualTravelable.OrderBy(i => i, StringComparer.Ordinal))}]");

            // Accepting an inline side quest unlocks its dungeon (the
            // request-board beat — AcceptQuest hidden → active).
            WorldState afterAccepts = world;
            foreach (Quest side in arc.Quests.Where(q => q.Kind == "side" && q.Dungeon != firstStory.Dungeon))
            {
                afterAccepts = QuestOps.AcceptQuest(afterAccepts, side.Id);
                Checks.True(QuestOps.IsTravelable(afterAccepts, side.Dungeon),
                    $"M9: accepting '{side.Id}' unlocks '{side.Dungeon}'");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Section 4 — completion integration (D12): the shipped arc shape is the
    /// story chain (Kind="story") followed by 3 posted side quests
    /// (Kind="side", trailing arc.Quests[^1]). IsDue is false on a fresh
    /// campaign; hand-setting ONLY the final story quest's world entry
    /// (matched by id) to "completed" (written and re-read through the
    /// repository) makes IsDue true; hand-setting only the trailing side
    /// entry to "completed" leaves IsDue false; Complete + write + re-read
    /// shows the persisted meta status "completed" with every other field
    /// preserved.
    /// </summary>
    private static void CompletionIntegration()
    {
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, repo, null));

            StoryArcFile arc = repo.ReadArc(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);

            Checks.Equal("active", meta.Status, "fresh campaign: meta status is active");
            Checks.True(!CampaignCompletion.IsDue(world, arc),
                "D12: IsDue is false on a fresh campaign");

            // The final STORY quest (not arcs.Quests[^1], which is the last of
            // the trailing posted side quests appended by M4/D9).
            Quest finalStory = arc.Quests.Last(q => q.Kind == "story");
            Quest trailingSide = arc.Quests[^1];
            Checks.Equal("side", trailingSide.Kind,
                "shipped arc: the trailing arc quest is a posted side quest (side)");
            Checks.True(finalStory.Id != trailingSide.Id,
                "shipped arc: the final story quest is distinct from the trailing side quest");

            QuestEntry? finalEntry = world.Quests.FirstOrDefault(e => e.Id == finalStory.Id);
            Checks.NotNull(finalEntry,
                "D12: the final story quest has a world entry (matched by id)");

            // Negative: hand-setting ONLY the trailing side entry to
            // "completed" while the final story stays not completed → still
            // not due (IsDue targets the final STORY quest).
            List<QuestEntry> sideEntries = [.. world.Quests];
            int sideIndex = sideEntries.FindIndex(e => e.Id == trailingSide.Id);
            Checks.True(sideIndex >= 0,
                "D12: the trailing side quest has a world entry (matched by id)");
            if (sideIndex >= 0)
            {
                sideEntries[sideIndex] = sideEntries[sideIndex] with { Status = "completed" };
                WorldState sideCompletedWorld = world with { Quests = sideEntries };
                Checks.True(!CampaignCompletion.IsDue(sideCompletedWorld, arc),
                    "D12: completing only the trailing side entry leaves IsDue false");
            }

            // Hand-set ONLY the final story quest's world entry to
            // "completed", persist + re-read.
            List<QuestEntry> entries = [.. world.Quests];
            int finalIndex = entries.FindIndex(e => e.Id == finalStory.Id);
            if (finalIndex >= 0)
            {
                entries[finalIndex] = entries[finalIndex] with { Status = "completed" };
            }

            WorldState completedWorld = world with { Quests = entries };
            Checks.True(CampaignCompletion.IsDue(completedWorld, arc),
                "D12: hand-setting ONLY the final story quest's world entry to completed makes IsDue true");
            Checks.True(!CampaignCompletion.IsDue(world, arc),
                "D12: IsDue is pure — the original world stays not due");

            repo.WriteWorld(summary.Id, completedWorld);
            WorldState reloadedWorld = repo.ReadWorld(summary.Id);
            Checks.True(CampaignCompletion.IsDue(reloadedWorld, arc),
                "D12: the persisted, re-read completed world makes IsDue true");

            // Complete → write → re-read via the repo shows "completed".
            CampaignMeta completedMeta = CampaignCompletion.Complete(meta);
            Checks.Equal("completed", completedMeta.Status,
                "D12: Complete sets status to completed");
            repo.WriteCampaignMeta(summary.Id, completedMeta);
            CampaignMeta rereadMeta = repo.ReadCampaignMeta(summary.Id);
            Checks.Equal("completed", rereadMeta.Status,
                "D12: meta re-read via the repo shows status completed");
            Checks.Equal(completedMeta, rereadMeta,
                "D12: the completed meta round-trips whole (every other field preserved)");
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Section 5 — determinism: the same seed created into two Guid-named
    /// temp roots produces byte-identical story/arc.json and world.json, and
    /// neither file carries either temp-root path.
    /// </summary>
    private static void DeterminismSameSeedAcrossRoots()
    {
        string rootA = NewTempRoot();
        string rootB = NewTempRoot();
        try
        {
            CampaignSummary a = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, new SaveRepository(rootA), null));
            CampaignSummary b = new CampaignFactory().Create(new CampaignOptions(
                CampaignName, Premise, FixtureSeed, new SaveRepository(rootB), null));

            Checks.Equal(a.Id, b.Id, "same seed → the same campaign id");

            string arcRel = $"campaigns/{a.Id}/story/arc.json";
            string worldRel = $"campaigns/{a.Id}/world.json";

            byte[] arcA = File.ReadAllBytes(Path.Combine(rootA, arcRel));
            byte[] arcB = File.ReadAllBytes(Path.Combine(rootB, arcRel));
            Checks.True(arcA.SequenceEqual(arcB),
                "same seed → byte-identical story/arc.json across roots");

            byte[] worldA = File.ReadAllBytes(Path.Combine(rootA, worldRel));
            byte[] worldB = File.ReadAllBytes(Path.Combine(rootB, worldRel));
            Checks.True(worldA.SequenceEqual(worldB),
                "same seed → byte-identical world.json across roots");

            // No temp-root path leaks into either file's content.
            string arcText = Encoding.UTF8.GetString(arcA);
            string worldText = Encoding.UTF8.GetString(worldA);
            Checks.True(!arcText.Contains(rootA, StringComparison.Ordinal)
                    && !arcText.Contains(rootB, StringComparison.Ordinal),
                "story/arc.json carries no temp-root path");
            Checks.True(!worldText.Contains(rootA, StringComparison.Ordinal)
                    && !worldText.Contains(rootB, StringComparison.Ordinal),
                "world.json carries no temp-root path");
        }
        finally
        {
            CleanupTempRoot(rootA);
            CleanupTempRoot(rootB);
        }
    }

    // ---- Helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the test creates it).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-arclifecycle-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
