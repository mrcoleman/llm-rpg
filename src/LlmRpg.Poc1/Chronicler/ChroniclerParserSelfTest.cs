using System.Text.Json;
using LlmRpg.Core.Dungeons;

namespace LlmRpg.Poc1.Chronicler;

// T6.2 self-test — the Chronicler parser's test artifact (the card has no
// Core.Tests suite; this plain assert block runs via the harness's
// `--selftest` flag: `dotnet run --project src/LlmRpg.Poc1 -c Release --
// --selftest`). Cases (orchestrator clarification 5):
//
// 1. A VALID sample built programmatically from catalog ids (CastleCatalog /
//    ThemeCatalog / BossCatalog — so it cannot drift): castle_variant as the
//    first action + 3 add_quest actions (the first two with boss_id null,
//    the third with a boss_id from its theme's pool) + one create_dungeon
//    action → SUCCESS, with the typed structure verified (order, themes,
//    flags, boss alignment).
// 2. The malformed corpus, each classified correctly: (a) prose-wrapped
//    valid array → SUCCESS (defensive extraction); (b) unknown theme id →
//    validation error; (c) floors 0 → validation error; (d) zero flags →
//    validation error; (e) missing/empty description → validation error;
//    (f) fence-wrapped valid array (```json … ```) → SUCCESS.
// 3. Extra coverage: an unknown action type → validation error (the subset
//    is closed).
// 4. Garbage inputs (empty string, whitespace, random prose without
//    brackets, truncated JSON, non-JSON, a bracketed prose word) → error
//    result, NEVER an exception (card: "garbage input -> fallback signal,
//    never an exception").
//
// Output: `[selftest]`-prefixed PASS/FAIL line per case (with the observed
// classification detail) + a summary; Run() returns exit code 0 iff every
// case was classified correctly, 1 otherwise.

internal static class ChroniclerParserSelfTest
{
    internal static int Run()
    {
        var results = new List<(string Name, bool Passed, string Detail)>();

        void Check(string name, bool passed, string detail) =>
            results.Add((name, passed, detail));

        void ExpectSuccess(string name, string input)
        {
            try
            {
                ChroniclerParseResult result = ChroniclerArcParser.Parse(input);
                Check(
                    name,
                    result.IsSuccess,
                    result.IsSuccess
                        ? $"success — {result.Actions.Count} typed action(s)"
                        : $"expected success, got validation error: \"{result.ValidationMessage}\"");
            }
            catch (Exception ex)
            {
                Check(name, false, $"threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        void ExpectInvalid(string name, string input)
        {
            try
            {
                ChroniclerParseResult result = ChroniclerArcParser.Parse(input);
                Check(
                    name,
                    !result.IsSuccess,
                    result.IsSuccess
                        ? "expected a validation error, got success"
                        : $"validation error: \"{result.ValidationMessage}\"");
            }
            catch (Exception ex)
            {
                Check(name, false, $"threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        // ---- Catalog-derived ids (clarification 5: the valid sample is
        // built programmatically from catalog ids so it cannot drift). ----
        string castleId = CastleCatalog.All[0].Id;
        string starterTheme = ThemeCatalog.V1[0].Id; // crypt — §15.7 starter theme
        string midTheme = ThemeCatalog.V1[1].Id;     // ember
        string finalTheme = ThemeCatalog.V1[2].Id;   // frost
        string finalBoss = BossCatalog.ForTheme(finalTheme).First().Id;

        // ---- The valid sample: castle_variant first + 3 add_quest actions
        // (first two boss_id null, third with a boss from its theme's pool)
        // + one create_dungeon action. ----
        string validJson = JsonSerializer.Serialize(new object[]
        {
            new { type = "set_flag", flag = "castle_variant", value = castleId },
            QuestAction(
                starterTheme, 2,
                [Flag("slain_starter_warden", "monster")],
                "Trouble stirs beneath the crypts; the Ruler demands an answer."),
            QuestAction(
                midTheme, 3,
                [Flag("kindled_mid_beacon", "teleport"), Flag("claimed_mid_relic", "chest")],
                "An ill wind rises from the depths.", gold: 250),
            QuestAction(
                finalTheme, 4,
                [Flag("opened_final_vault", "door")],
                "End what waits below.", gold: 500, bossId: finalBoss),
            new { type = "create_dungeon", theme_id = starterTheme, floors = 1, name = "The Practice Vault" },
        });

        // ---- 1. The valid sample: SUCCESS + the typed structure. ----
        var failures = new List<string>();
        try
        {
            ChroniclerParseResult result = ChroniclerArcParser.Parse(validJson);
            if (!result.IsSuccess)
            {
                failures.Add($"expected success, got validation error: \"{result.ValidationMessage}\"");
            }
            else
            {
                VerifyValidSample(result, failures, castleId, starterTheme, midTheme, finalTheme, finalBoss);
            }
        }
        catch (Exception ex)
        {
            failures.Add($"threw {ex.GetType().Name}: {ex.Message}");
        }

        Check(
            "valid sample (castle_variant first + 3 quests + create_dungeon)",
            failures.Count == 0,
            failures.Count == 0
                ? "success — 5 typed actions in order, final boss aligned to its theme's pool"
                : string.Join("; ", failures));

        // ---- 2. (a) Prose-wrapped valid array → SUCCESS (defensive
        // extraction: leading/trailing prose stripped). ----
        ExpectSuccess(
            "(a) prose-wrapped valid array",
            "Sure thing — here is the arc as requested:\n" + validJson + "\nMay the tale continue!");

        // ---- 3. (b) Unknown theme id → validation error. ----
        ExpectInvalid(
            "(b) unknown theme id",
            JsonSerializer.Serialize(new object[]
            {
                CastleFlag(castleId),
                QuestAction("volcano", 2, [Flag("slain_volcano_warden", "monster")]),
            }));

        // ---- 4. (c) Floors 0 → validation error. ----
        ExpectInvalid(
            "(c) floors 0",
            JsonSerializer.Serialize(new object[]
            {
                CastleFlag(castleId),
                QuestAction(starterTheme, 0, [Flag("slain_starter_warden", "monster")]),
            }));

        // ---- 5. (d) Zero flags → validation error. ----
        ExpectInvalid(
            "(d) zero flags",
            JsonSerializer.Serialize(new object[]
            {
                CastleFlag(castleId),
                QuestAction(starterTheme, 2, []),
            }));

        // ---- 6. (e) Missing/empty description → validation error. ----
        ExpectInvalid(
            "(e) empty description",
            JsonSerializer.Serialize(new object[]
            {
                CastleFlag(castleId),
                QuestAction(starterTheme, 2, [Flag("slain_starter_warden", "monster")], description: ""),
            }));

        ExpectInvalid(
            "(e2) missing description key",
            JsonSerializer.Serialize(new object[]
            {
                CastleFlag(castleId),
                QuestActionMissingDescription(starterTheme, 2, [Flag("slain_starter_warden", "monster")]),
            }));

        // ---- 7. (f) Fence-wrapped valid array → SUCCESS. ----
        ExpectSuccess(
            "(f) fence-wrapped valid array",
            "```json\n" + validJson + "\n```");

        // ---- 8. Unknown action type → validation error (the subset is
        // closed — card: "Unknown action type values → validation error"). ----
        ExpectInvalid(
            "(g) unknown action type",
            JsonSerializer.Serialize(new object[]
            {
                CastleFlag(castleId),
                new { type = "level_up", hero = "Bram" },
            }));

        // ---- 9. Garbage inputs → error result, never an exception (card). ----
        ExpectInvalid("garbage: empty string", "");
        ExpectInvalid("garbage: whitespace only", "  \n\t ");
        ExpectInvalid(
            "garbage: prose without brackets",
            "The Chronicler ponders the blank page for a while, then writes nothing at all.");
        ExpectInvalid(
            "garbage: truncated JSON (cut mid-array)",
            validJson[..(validJson.Length * 2 / 3)]);
        ExpectInvalid("garbage: non-JSON", "not json at all {{{ ??? }}}");
        ExpectInvalid(
            "garbage: bracketed prose word",
            "Here is the [array] — oh wait, I mean the tale.");

        // ---- Summary (exit 0 iff every case classified correctly). ----
        Console.WriteLine("[selftest] Chronicler action-array parser self-test (T6.2)");
        int failedCount = 0;
        foreach ((string name, bool passed, string detail) in results)
        {
            Console.WriteLine($"[selftest] {(passed ? "PASS" : "FAIL")}  {name} — {detail}");
            if (!passed)
            {
                failedCount++;
            }
        }

        Console.WriteLine($"[selftest] {results.Count - failedCount}/{results.Count} cases passed");
        return failedCount == 0 ? 0 : 1;
    }

    /// <summary>
    /// Structural checks on the valid sample's typed result: 5 actions in
    /// reply order — the reserved castle flag (string value = the catalog
    /// id), 3 quests (themes in order, 1-4 flags each, boss_id null on the
    /// first two, the final boss from its theme's pool), 1 create_dungeon.
    /// </summary>
    private static void VerifyValidSample(
        ChroniclerParseResult result,
        List<string> failures,
        string castleId,
        string starterTheme,
        string midTheme,
        string finalTheme,
        string finalBoss)
    {
        if (result.Actions.Count != 5)
        {
            failures.Add($"expected 5 actions, got {result.Actions.Count}");
            return;
        }

        // Action 1: the reserved castle flag — polymorphic string value.
        if (result.Actions[0] is not ChroniclerSetFlagAction castle
                || castle.Flag != ChroniclerArcParser.CastleVariantFlag
                || castle.Value.GetString() != castleId)
        {
            failures.Add(
                "action 1: expected set_flag 'castle_variant' with the catalog castle id as its value");
        }

        // Actions 2-4: three quests, in order; only the final one carries a boss.
        string[] expectedThemes = [starterTheme, midTheme, finalTheme];
        for (int k = 0; k < 3; k++)
        {
            if (result.Actions[1 + k] is not ChroniclerAddQuestAction questAction)
            {
                failures.Add($"action {2 + k}: expected add_quest, got {result.Actions[1 + k].GetType().Name}");
                continue;
            }

            ChroniclerQuest quest = questAction.Quest;
            if (quest.Title.Length == 0 || quest.Description.Length == 0)
            {
                failures.Add($"quest {k + 1}: title/description must be non-empty");
            }

            if (quest.NewDungeon?.ThemeId != expectedThemes[k])
            {
                failures.Add(
                    $"quest {k + 1}: theme \"{quest.NewDungeon?.ThemeId}\" != \"{expectedThemes[k]}\"");
            }

            if (quest.Flags.Count is < 1 or > 4)
            {
                failures.Add($"quest {k + 1}: expected 1-4 flags, got {quest.Flags.Count}");
            }

            if (k < 2 && quest.BossId is not null)
            {
                failures.Add($"quest {k + 1}: earlier quests carry boss_id null (got \"{quest.BossId}\")");
            }

            if (k == 2 && quest.BossId != finalBoss)
            {
                failures.Add(
                    $"quest 3: boss_id \"{quest.BossId}\" != \"{finalBoss}\" (the final theme's pool)");
            }
        }

        // Action 5: the standalone dungeon.
        if (result.Actions[4] is not ChroniclerCreateDungeonAction dungeon)
        {
            failures.Add($"action 5: expected create_dungeon, got {result.Actions[4].GetType().Name}");
        }
        else if (dungeon.ThemeId != starterTheme || dungeon.Floors != 1 || dungeon.Name != "The Practice Vault")
        {
            failures.Add(
                $"create_dungeon: theme \"{dungeon.ThemeId}\", floors {dungeon.Floors}, name \"{dungeon.Name}\"");
        }
    }

    /// <summary>The reserved castle_variant set_flag action (the arc's first
    /// action — §6.2: call 1 picks the castle variant).</summary>
    private static object CastleFlag(string castleId) =>
        new { type = "set_flag", flag = "castle_variant", value = castleId };

    /// <summary>One add_quest action — dungeon "new" with an inline
    /// new_dungeon block (the Chronicler subset's quest shape per
    /// ChroniclerPrompt.cs).</summary>
    private static object QuestAction(
        string themeId,
        int floors,
        object[] flags,
        string description = "The Ruler has marked it for the campaign.",
        int gold = 100,
        string? bossId = null) => new
    {
        type = "add_quest",
        quest = new
        {
            title = $"The Trials of {themeId}",
            description,
            dungeon = "new",
            new_dungeon = new { theme_id = themeId, floors },
            flags,
            reward = new { gold, items = Array.Empty<object>() },
            boss_id = bossId,
        },
    };

    /// <summary>One add_quest action WITHOUT the description key at all
    /// (the missing-description corpus case).</summary>
    private static object QuestActionMissingDescription(string themeId, int floors, object[] flags) => new
    {
        type = "add_quest",
        quest = new
        {
            title = $"The Trials of {themeId}",
            dungeon = "new",
            new_dungeon = new { theme_id = themeId, floors },
            flags,
            reward = new { gold = 100, items = Array.Empty<object>() },
            boss_id = (string?)null,
        },
    };

    /// <summary>One flag declaration (name + purpose + detail).</summary>
    private static object Flag(string name, string purpose, string detail = "Put an end to the danger.") =>
        new { name, purpose, detail };
}