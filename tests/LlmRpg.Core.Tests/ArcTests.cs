using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for the stub arc generator (T4.1, spec §6.1/§6.2/§6.3 stubbed):
// determinism (the same ArcRequest re-serializes identically — STJ default
// options, the established pattern from CampaignModelsTests), the §6.1
// length bounds, the §6.3 gold-vs-curve consistency (documented
// interpretation — Quest carries no Level field, so the StoryLevel(k)
// curve shows up in Reward.Gold), the §6.2 step 3 final-quest boss
// alignment, the §6.1 giver/kind invariants, the A.6 flag shape (1–4
// flags, valid purposes, snake_case names unique within the quest), the
// D10 visibility rule, unique dg_<theme>_<NN> dungeon ids whose theme
// prefix IS the quest's theme (Quest carries no ThemeId field — the
// dungeon id carries it; quest 1 = the crypt starter theme, §15.7),
// Floors 1–4 (the POC extension), and the castle-variant catalog
// membership.

/// <summary>
/// Suite for <see cref="StubArcGenerator"/> (T4.1): determinism, arc
/// shape, and the §6.1/§6.2/§6.3 invariants of the generated story arc.
/// </summary>
public static class ArcTests
{
    /// <summary>The campaign name every fixture request uses.</summary>
    private const string CampaignName = "Test Campaign";

    /// <summary>Number of seeds exercised per premise fixture.</summary>
    private const int SeedCount = 20;

    /// <summary>The snake_case flag-name shape (A.6).</summary>
    private static readonly Regex SnakeCaseName = new("^[a-z0-9_]+$", RegexOptions.Compiled);

    /// <summary>The dungeon-id shape: dg_&lt;theme&gt;_&lt;NN&gt; with a pack theme.</summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_([a-z0-9_]+)_([0-9]{2})$", RegexOptions.Compiled);

    public static void Run()
    {
        SameRequestYieldsIdenticalArcs();
        ArcInvariantsHoldAcrossSeeds();
    }

    /// <summary>
    /// The premise fixtures — null and a non-null premise. The stub
    /// generator preserves both without using them (unused-but-preserved;
    /// no assertion beyond compile).
    /// </summary>
    private static string?[] Premises() =>
    [
        null,
        "The duke is dead; the roads are bandit-riddled.",
    ];

    /// <summary>
    /// Determinism (§6.2 reproducible retries): the same ArcRequest drawn
    /// twice must re-serialize identically (STJ default options —
    /// whole-record equality is unusable for list-holding records, the
    /// note from CampaignModelsTests).
    /// </summary>
    private static void SameRequestYieldsIdenticalArcs()
    {
        for (int seed = 0; seed < 5; seed++)
        {
            long seedValue = seed * 104729 + 7;
            foreach (string? premise in Premises())
            {
                ArcRequest request = new(CampaignName, seedValue, premise);
                string first = JsonSerializer.Serialize(new StubArcGenerator().Generate(request));
                string second = JsonSerializer.Serialize(new StubArcGenerator().Generate(request));
                Checks.Equal(first, second,
                    $"seed {seedValue}: the same request re-serializes identically (§6.2)");
            }
        }
    }

    /// <summary>
    /// The invariant battery over <see cref="SeedCount"/> seeds × both
    /// premise fixtures.
    /// </summary>
    private static void ArcInvariantsHoldAcrossSeeds()
    {
        for (int seed = 0; seed < SeedCount; seed++)
        {
            long seedValue = seed * 7919 + 13;
            foreach (string? premise in Premises())
            {
                ArcRequest request = new(CampaignName, seedValue, premise);
                CheckArc(new StubArcGenerator().Generate(request), $"seed {seedValue}");
            }
        }
    }

    /// <summary>Every A.6 / §6.1–§6.3 invariant of one arc.</summary>
    private static void CheckArc(StoryArcFile arc, string ctx)
    {
        // §6.1: a chain of 4–8 quests; the castle variant is a catalog id.
        Checks.Between(arc.Quests.Count, 4, 8, $"{ctx}: the arc length lies in [4..8] (§6.1)");
        Checks.True(CastleCatalog.All.Any(v => v.Id == arc.CastleVariant),
            $"{ctx}: CastleVariant '{arc.CastleVariant}' lies in CastleCatalog.All");

        var dungeonIds = new HashSet<string>(StringComparer.Ordinal);
        int last = arc.Quests.Count - 1;
        string? previousThemeId = null;
        for (int k = 0; k < arc.Quests.Count; k++)
        {
            Quest quest = arc.Quests[k];
            bool isFinal = k == last;
            string qctx = $"{ctx}, quest {k + 1} ('{quest.Title}')";

            // §6.1: story quests are given by the castle Ruler; kind "story".
            Checks.Equal("castle_ruler", quest.Giver, $"{qctx}: the giver is the castle Ruler (§6.1)");
            Checks.Equal("story", quest.Kind, $"{qctx}: the kind is \"story\"");

            // A.6: required non-empty strings; the id is q_<slug>_<k+1>.
            Checks.True(!string.IsNullOrEmpty(quest.Title), $"{qctx}: the title is non-empty");
            Checks.True(!string.IsNullOrEmpty(quest.Description), $"{qctx}: the description is non-empty");

            // M8 story/dialogue depth: each story quest is a chapter of the
            // campaign book — the opening introduces the unknown guild company
            // answering the Ruler's call; middle chapters follow the trail as
            // the guild company; the final chapter resolves the final conflict.
            if (k == 0)
            {
                Checks.True(quest.Description.Contains("guild", StringComparison.OrdinalIgnoreCase),
                    $"{qctx}: the opening chapter description names the guild company");
                Checks.True(quest.Description.Contains("Ruler's call", StringComparison.OrdinalIgnoreCase),
                    $"{qctx}: the opening chapter description names the Ruler's call");
            }
            else if (isFinal)
            {
                Checks.True(quest.Description.Contains("final chapter", StringComparison.OrdinalIgnoreCase),
                    $"{qctx}: the final chapter description marks the final chapter");
                Checks.True(quest.Description.Contains("final conflict", StringComparison.OrdinalIgnoreCase),
                    $"{qctx}: the final chapter description names the final conflict");
                Checks.True(quest.Description.Contains("guild", StringComparison.OrdinalIgnoreCase),
                    $"{qctx}: the final chapter description names the guild company");
            }
            else
            {
                Checks.True(quest.Description.Contains($"Chapter {k + 1} of {arc.Quests.Count}", StringComparison.Ordinal),
                    $"{qctx}: the middle chapter description numbers the chapter");
                Checks.True(quest.Description.Contains("guild", StringComparison.OrdinalIgnoreCase)
                        && quest.Description.Contains("company", StringComparison.OrdinalIgnoreCase),
                    $"{qctx}: the middle chapter description follows the guild company");
            }
            Checks.True(quest.Id.StartsWith("q_", StringComparison.Ordinal)
                    && quest.Id.EndsWith($"_{k + 1}", StringComparison.Ordinal),
                $"{qctx}: the id is \"q_<slug>_{k + 1}\"");

            // POC extension beyond A.6: the arc carries 1–4 floors per quest.
            Checks.Between(quest.Floors, 1, 4, $"{qctx}: Floors lies in [1..4]");

            // Dungeon id: dg_<theme>_<NN>, unique in the arc, theme a v1
            // theme — the theme prefix IS the quest's theme (Quest carries
            // no ThemeId field; the dungeon id carries it).
            Match dungeon = DungeonIdPattern.Match(quest.Dungeon);
            Checks.True(dungeon.Success,
                $"{qctx}: the dungeon id '{quest.Dungeon}' matches ^dg_<theme>_[0-9]{2}$");
            if (!dungeon.Success) { continue; }
            string themeId = dungeon.Groups[1].Value;
            Checks.True(dungeonIds.Add(quest.Dungeon), $"{qctx}: the dungeon id is unique in the arc");
            Checks.True(ThemeCatalog.V1.Any(t => t.Id == themeId),
                $"{qctx}: the theme '{themeId}' is a v1 theme");
            if (k == 0)
            {
                // §15.7: quest 1 is the starter theme (deterministic by design).
                Checks.Equal("crypt", themeId, $"{qctx}: quest 1 uses the starter theme crypt (§15.7)");
            }
            else
            {
                // M8 story/dialogue depth: middle chapters never repeat the
                // previous chapter's theme (the progression moves the company
                // to a new region per chapter); the final chapter is boss-aligned.
                if (!isFinal)
                {
                    Checks.True(themeId != previousThemeId,
                        $"{qctx}: the middle chapter theme '{themeId}' differs from the previous chapter's theme");
                }
            }

            previousThemeId = themeId;
            ThemeDef theme = ThemeCatalog.ById(themeId);

            // D10: only quest 1 is visible ("active") until its predecessor completes.
            if (k == 0)
            {
                Checks.Equal("active", quest.Status, $"{qctx}: quest 1 is active (D10)");
                Checks.True(quest.Visible, $"{qctx}: quest 1 is visible (D10)");
            }
            else
            {
                Checks.Equal("hidden", quest.Status, $"{qctx}: quest {k + 1} starts hidden (D10)");
                Checks.True(!quest.Visible, $"{qctx}: quest {k + 1} starts invisible (D10)");
            }

            // A.6: 1–4 flags — valid purposes, snake_case names unique within the quest.
            Checks.Between(quest.Flags.Count, 1, 4, $"{qctx}: the flag count lies in [1..4] (A.6)");
            var flagNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlagDecl flag in quest.Flags)
            {
                Checks.True(Enum.IsDefined(flag.Purpose),
                    $"{qctx}: the flag purpose '{flag.Purpose}' is a FlagPurpose value");
                Checks.True(SnakeCaseName.IsMatch(flag.Name),
                    $"{qctx}: the flag name '{flag.Name}' is snake_case");
                Checks.True(flagNames.Add(flag.Name),
                    $"{qctx}: the flag name '{flag.Name}' is unique within the quest");
            }

            // §6.3 curve consistency — documented interpretation: Quest
            // carries no Level field (T1.7 shape / A.6), so the
            // StoryLevel(k) curve shows up in Reward.Gold = base (10–40) ×
            // StatMultiplier(StoryLevel(k)) × jitter (0.8–1.2), rounded:
            // Gold ∈ [8·mult, 48·mult] modulo ±0.5 rounding slack.
            double multiplier = LevelScaling.StatMultiplier(LevelScaling.StoryLevel(k));
            Checks.Between(quest.Reward.Gold, 8.0 * multiplier - 0.5, 48.0 * multiplier + 0.5,
                $"{qctx}: the gold {quest.Reward.Gold} matches base×StatMultiplier(StoryLevel({k}))×jitter (§6.3, ±20% jitter ± rounding)");

            // A.6 reward items: 0–2 theme-pool picks, single stacks.
            Checks.Between(quest.Reward.Items.Count, 0, 2, $"{qctx}: the reward item count lies in [0..2]");
            foreach (InventoryItem item in quest.Reward.Items)
            {
                Checks.True(theme.ItemPool.Contains(item.ItemId),
                    $"{qctx}: the reward item '{item.ItemId}' lies in the '{themeId}' pool");
                Checks.Equal(1, item.Qty, $"{qctx}: the reward item qty is 1");
            }

            // §6.2 step 3: only the final quest carries a boss, drawn from
            // the final theme's pool — theme aligned to the boss by construction.
            if (isFinal)
            {
                Checks.NotNull(quest.BossId, $"{qctx}: the final quest carries a boss id");
                if (quest.BossId is not null)
                {
                    Checks.True(BossCatalog.ForTheme(themeId).Any(b => b.Id == quest.BossId),
                        $"{qctx}: the boss '{quest.BossId}' lies in the '{themeId}' boss pool (§6.2 step 3)");
                    BossDef? boss = BossCatalog.All.FirstOrDefault(b => b.Id == quest.BossId);
                    Checks.NotNull(boss, $"{qctx}: '{quest.BossId}' is a catalog boss");
                    if (boss is not null)
                    {
                        Checks.Equal(themeId, boss.ThemeId,
                            $"{qctx}: the final theme is aligned to its boss (§6.2 step 3)");
                    }
                }
            }
            else
            {
                Checks.True(quest.BossId is null, $"{qctx}: only the final quest carries a boss");
            }
        }
    }
}
