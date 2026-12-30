using System.Text;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

// Stub story-arc generator (POC 1 T4.1, spec §6.1/§6.2/§6.3 stubbed;
// data-driven via the active theme pack). All narrative pools, name pools,
// theme/boss/castle catalogs come from ThemePack; the draw order is unchanged
// from the original static implementation so high_fantasy campaigns remain
// byte-identical for the same seed.

/// <summary>
/// Deterministic <see cref="IArcGenerator"/> seeded from <see cref="SeededRng.Mix"/> streams.
/// </summary>
public sealed class StubArcGenerator : IArcGenerator
{
    private const long ArcStreamIndex = 999;

    private static readonly FlagPurpose[] FlagPurposes =
    [
        FlagPurpose.Chest, FlagPurpose.Door, FlagPurpose.Teleport, FlagPurpose.Monster,
    ];

    /// <inheritdoc/>
    public StoryArcFile Generate(ArcRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        ThemePack pack = request.ThemePackId is null
            ? ThemePackRegistry.Current
            : ThemePackStore.Default().Load(request.ThemePackId);
        using IDisposable scope = ThemePackRegistry.Use(pack);

        SeededRng arcRng = new(SeededRng.Mix(request.Seed, ArcStreamIndex));
        int length = arcRng.NextInt(4, 9); // 4–8 quests (§6.1)
        CastleVariant castle = arcRng.Pick(CastleCatalog.All);

        var quests = new List<Quest>(length);
        string? previousThemeId = null;
        for (int k = 0; k < length; k++)
        {
            SeededRng questRng = new(SeededRng.Mix(request.Seed, k));
            Quest quest = BuildQuest(questRng, k, length, previousThemeId, pack);
            quests.Add(quest);
            previousThemeId = ParseThemeId(quest.Dungeon);
        }

        return new StoryArcFile(castle.Id, quests);
    }

    private static Quest BuildQuest(SeededRng rng, int index, int length, string? previousThemeId, ThemePack pack)
    {
        bool isFinal = index == length - 1;

        string? themeId = index switch
        {
            0 => pack.DungeonThemes[0].Id, // starter theme = first theme in pack order
            _ when index == length - 1 => null,
            _ => StoryNarrative.SelectMiddleThemeId(rng, index, length, previousThemeId),
        };
        ThemeDef theme = themeId is null
            ? rng.Pick(ThemeCatalog.V1)
            : ThemeCatalog.ById(themeId);

        BossDef? boss = isFinal ? rng.Pick(BossCatalog.ForTheme(theme.Id)) : null;

        string themeRef = rng.Pick(theme.NameFragments);
        string title = BuildTitle(rng, theme, pack);
        string description = BuildDescription(rng, theme, themeRef, index, length, previousThemeId, boss, pack);

        return new Quest(
            Id: $"q_{Slug(title)}_{index + 1}",
            Title: title,
            Description: description,
            Kind: "story",
            Giver: "castle_ruler",
            Dungeon: $"dg_{theme.Id}_{index + 1:00}",
            Flags: BuildFlags(rng, theme, themeRef, pack),
            Reward: BuildReward(rng, theme, index),
            BossId: boss?.Id,
            Status: index == 0 ? "active" : "hidden",
            Visible: index == 0,
            Floors: rng.NextInt(1, 5));
    }

    private static string BuildTitle(SeededRng rng, ThemeDef theme, ThemePack pack)
    {
        StoryPackDef story = pack.Story;
        string noun = rng.Pick(story.Nouns);
        IReadOnlyList<string> templates = story.TitleTemplates;
        int templateIndex = templates.Count == 2 ? rng.NextInt(0, 2) : rng.NextInt(0, templates.Count);
        string template = templates[templateIndex];
        string adjective = template.Contains("{adjective}", StringComparison.Ordinal)
            ? rng.Pick(story.Adjectives)
            : "";
        return RenderTemplate(template, ("noun", noun), ("adjective", adjective), ("theme_name", theme.DisplayName));
    }

    private static string BuildDescription(
        SeededRng rng, ThemeDef theme, string themeRef, int index, int length,
        string? previousThemeId, BossDef? boss, ThemePack pack)
    {
        int first = rng.NextInt(0, 4);
        int second = rng.NextInt(0, 4);
        bool includeSecond = rng.Chance(0.5);

        int chapter = index + 1;
        ChapterRole role = StoryNarrative.RoleFor(index, length);
        StubStoryDef stub = pack.Story.Stub;

        IReadOnlyList<string> firstPool = role switch
        {
            ChapterRole.Opening => stub.Opening,
            ChapterRole.Final => stub.Final,
            _ => stub.Middle,
        };
        IReadOnlyList<string> secondPool = role switch
        {
            ChapterRole.Opening => stub.OpeningSecond,
            ChapterRole.Final => stub.FinalSecond,
            _ => stub.MiddleSecond,
        };

        string previousRef = previousThemeId is not null
            ? ThemeCatalog.ById(previousThemeId).NameFragments[0]
            : "the last dungeon";
        string themeRole = StoryNarrative.ThemeRole(theme.Id);
        string bossName = boss?.Name ?? "the source of the realm's unrest";

        string firstSentence = RenderTemplate(
            firstPool[first % firstPool.Count],
            ("theme_ref", themeRef),
            ("boss_name", bossName),
            ("chapter", chapter.ToString()),
            ("length", length.ToString()),
            ("previous_ref", previousRef),
            ("theme_role", themeRole));
        string secondSentence = RenderTemplate(
            secondPool[second % secondPool.Count],
            ("theme_ref", themeRef),
            ("boss_name", bossName),
            ("chapter", chapter.ToString()),
            ("length", length.ToString()),
            ("previous_ref", previousRef),
            ("theme_role", themeRole));

        return includeSecond ? $"{firstSentence} {secondSentence}" : firstSentence;
    }

    private static IReadOnlyList<FlagDecl> BuildFlags(SeededRng rng, ThemeDef theme, string themeRef, ThemePack pack)
    {
        int count = rng.NextInt(1, 5);
        var decls = new List<FlagDecl>(count);
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        StoryPackDef story = pack.Story;

        for (int i = 0; i < count; i++)
        {
            FlagPurpose purpose = rng.Pick(FlagPurposes);
            string pattern = rng.Pick(story.FlagNamePatterns);
            string noun = pattern.Contains("{noun", StringComparison.Ordinal) ? rng.Pick(story.Nouns) : "";
            string baseName = RenderTemplate(pattern,
                ("theme", theme.Id),
                ("noun", noun),
                ("noun_lower", noun.ToLowerInvariant()));

            string name = baseName;
            int suffix = 2;
            while (!usedNames.Add(name))
            {
                name = $"{baseName}_{suffix++}";
            }

            int detailIndex = rng.NextInt(0, story.FlagDetails.Count);
            string detail = RenderTemplate(story.FlagDetails[detailIndex % story.FlagDetails.Count],
                ("theme_ref", themeRef),
                ("theme", theme.Id),
                ("chapter", ""),
                ("length", ""),
                ("theme_role", StoryNarrative.ThemeRole(theme.Id)));
            decls.Add(new FlagDecl(name, purpose, detail));
        }

        return decls;
    }

    private static QuestReward BuildReward(SeededRng rng, ThemeDef theme, int index)
    {
        int baseGold = rng.NextInt(10, 41);
        double multiplier = LevelScaling.StatMultiplier(LevelScaling.StoryLevel(index));
        double jitter = 0.8 + rng.NextDouble() * 0.4;
        int gold = (int)Math.Round(baseGold * multiplier * jitter);

        int itemCount = rng.NextInt(0, 3);
        var items = new List<InventoryItem>(itemCount);
        for (int i = 0; i < itemCount; i++)
        {
            items.Add(new InventoryItem(rng.Pick(theme.ItemPool), 1));
        }

        return new QuestReward(gold, items);
    }

    internal static string RenderTemplate(string template, params (string Key, string Value)[] pairs)
    {
        string result = template;
        foreach ((string key, string value) in pairs)
        {
            result = result.Replace("{" + key + "}", value, StringComparison.Ordinal);
        }
        return result;
    }

    private static string ParseThemeId(string dungeonId)
    {
        int start = dungeonId.IndexOf('_') + 1;
        int end = dungeonId.LastIndexOf('_');
        return start > 0 && end > start ? dungeonId[start..end] : dungeonId;
    }

    private static string Slug(string title)
    {
        var slug = new StringBuilder(title.Length + 4);
        foreach (char c in title.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '_')
            {
                slug.Append('_');
            }
        }

        while (slug.Length > 0 && slug[^1] == '_')
        {
            slug.Length--;
        }

        return slug.ToString();
    }
}
