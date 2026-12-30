using System.Text.Json;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Tests;

// Suite for EpilogueWriter + EpilogueInput (M6 T1.3, spec §6.4/§13.8,
// Appendix A.7/A.10; D9). Fully headless/fixture-driven: a fake
// IArcCallClient scripts raw JSON action arrays and records every request.
// Covers the happy path (single display_dialog text returned; request mode,
// seed Mix(seed, 888), system prompt and context carrying party names, day,
// boss and castle display name), every fallback shape (zero/multiple/other
// actions, empty/whitespace/missing text, malformed/non-array/null replies,
// client throw with a single attempt and no retries), and defensive
// never-throw behavior on null client/input, unknown castle id, empty/null
// party lists and blank strings — plus determinism.

/// <summary>
/// Suite for <see cref="EpilogueWriter"/> and <see cref="EpilogueInput"/>
/// (M6 T1.3, D9): fake-client validation of the epilogue call, parse rule
/// and deterministic fallback narration.
/// </summary>
public static class EpilogueWriterTests
{
    // ═══ Fixture constants — ONE block ═══

    /// <summary>The campaign seed fixture.</summary>
    private const long Seed = 4242;

    /// <summary>The fixture campaign name.</summary>
    private const string CampaignName = "The Glass Crown";

    /// <summary>The fixture locked castle-variant id.</summary>
    private const string CastleVariantId = "fairy";

    /// <summary>The fixture campaign day count.</summary>
    private const int Day = 12;

    /// <summary>The fixture final boss display name.</summary>
    private const string FinalBossName = "The Ashen Warden";

    /// <summary>The expected epilogue mode string (§13.8).</summary>
    private const string EpilogueMode = "epilogue";

    /// <summary>The writer's stream index (clear of arc 999 and quest indices 0..7).</summary>
    private const long EpilogueStreamIndex = 888;

    /// <summary>The fixture party names.</summary>
    private static readonly string[] PartyNames =
    [
        "Aria",
        "Bram",
        "Celia",
    ];

    /// <summary>The fixture story quest titles.</summary>
    private static readonly string[] QuestTitles =
    [
        "The Hollow Crypt",
        "Embers Below",
    ];

    /// <summary>The fixture Ruler narration in the scripted display_dialog.</summary>
    private const string DialogText =
        "Aria, Bram and Celia: on this day the castle remembers your names.";

    public static void Run()
    {
        HappyPathReturnsDialogTextAndBuildsRequest();
        BadReplyShapesFallBack();
        ClientThrowFallsBackWithoutRetry();
        BadInputsNeverThrow();
        Determinism();
    }

    // ---- Happy path ----

    private static void HappyPathReturnsDialogTextAndBuildsRequest()
    {
        string reply = JsonSerializer.Serialize(new object[]
        {
            new Dictionary<string, object?>
            {
                ["type"] = "display_dialog",
                ["text"] = DialogText,
                ["mood"] = "warm",
            },
        });
        var client = new FakeArcCallClient([reply]);

        string result = EpilogueWriter.Write(client, BaseInput());

        Checks.Equal(DialogText, result, "happy path: returns the display_dialog text verbatim");
        Checks.Equal(1, client.Requests.Count, "happy path: exactly one call");
        if (client.Requests.Count != 1)
        {
            return;
        }

        ArcCallRequest request = client.Requests[0];
        Checks.Equal(EpilogueMode, request.Mode, "happy path: mode is epilogue");
        Checks.Equal(ChroniclerPrompts.EpilogueSystemPrompt, request.SystemPrompt,
            "happy path: system prompt is EpilogueSystemPrompt");
        Checks.Equal(SeededRng.Mix(Seed, EpilogueStreamIndex), request.Seed,
            "happy path: call seed is SeededRng.Mix(campaign seed, 888)");
        Checks.Equal(SeededRng.Mix(Seed, 888), request.Seed,
            "happy path: call seed uses the documented 888 stream index");

        Checks.True(request.Context.Contains(CampaignName, StringComparison.Ordinal),
            "happy path: context carries the campaign name");
        Checks.True(request.Context.Contains($"Day: {Day}", StringComparison.Ordinal),
            "happy path: context carries the day count");
        Checks.True(request.Context.Contains(FinalBossName, StringComparison.Ordinal),
            "happy path: context carries the final boss name");
        string castleDisplayName = CastleCatalog.ById(CastleVariantId).DisplayName;
        Checks.True(request.Context.Contains(castleDisplayName, StringComparison.Ordinal),
            "happy path: context carries the castle display name");
        Checks.True(request.Context.Contains(CastleVariantId, StringComparison.Ordinal),
            "happy path: context carries the castle variant id");
        foreach (string name in PartyNames)
        {
            Checks.True(request.Context.Contains(name, StringComparison.Ordinal),
                $"happy path: context carries party name '{name}'");
        }

        foreach (string title in QuestTitles)
        {
            Checks.True(request.Context.Contains(title, StringComparison.Ordinal),
                $"happy path: context carries quest title '{title}'");
        }
    }

    // ---- Fallback on every bad reply shape ----

    private static void BadReplyShapesFallBack()
    {
        (object? Reply, string Label)[] cases =
        [
            (JsonSerializer.Serialize(Array.Empty<object>()), "zero actions"),
            (JsonSerializer.Serialize(new object[]
            {
                DialogAction(DialogText),
                DialogAction("A second closing line."),
            }), "multiple display_dialog actions"),
            (JsonSerializer.Serialize(new object[]
            {
                DialogAction(DialogText),
                new Dictionary<string, object?>
                {
                    ["type"] = "set_flag",
                    ["flag"] = "epilogue_done",
                    ["value"] = true,
                },
            }), "display_dialog plus another action"),
            (JsonSerializer.Serialize(new object[]
            {
                new Dictionary<string, object?>
                {
                    ["type"] = "set_flag",
                    ["flag"] = "epilogue_done",
                    ["value"] = true,
                },
            }), "other action only"),
            (JsonSerializer.Serialize(new object[] { DialogAction(string.Empty) }), "empty dialog text"),
            (JsonSerializer.Serialize(new object[] { DialogAction("   \t ") }), "whitespace dialog text"),
            (JsonSerializer.Serialize(new object[]
            {
                new Dictionary<string, object?> { ["type"] = "display_dialog" },
            }), "missing dialog text"),
            (JsonSerializer.Serialize(new object[]
            {
                new Dictionary<string, object?> { ["type"] = "display_dialog", ["text"] = 42 },
            }), "non-string dialog text"),
            (JsonSerializer.Serialize(new object[] { new object?[] { null } }), "null action element"),
            (JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["type"] = "display_dialog",
                ["text"] = DialogText,
            }), "non-array root"),
            ("not json at all", "malformed JSON"),
            ("", "empty reply"),
            (null, "null reply"),
        ];

        foreach ((object? reply, string label) in cases)
        {
            var client = new FakeArcCallClient([reply]);
            string result = WriteSafely(client, BaseInput(), label);
            AssertFallback(result, label);
            Checks.Equal(1, client.Requests.Count,
                $"{label}: single attempt only (no retries)");
        }
    }

    private static void ClientThrowFallsBackWithoutRetry()
    {
        const string label = "client throw";
        var client = new FakeArcCallClient([new InvalidOperationException("simulated transport failure")]);
        string result = WriteSafely(client, BaseInput(), label);

        AssertFallback(result, label);
        Checks.Equal(1, client.Requests.Count,
            "client throw: single attempt only (no retries)");
    }

    // ---- Defensive never-throw on bad inputs ----

    private static void BadInputsNeverThrow()
    {
        // Null client with a valid input still produces the full fallback.
        string nullClientResult = WriteSafely(null, BaseInput(), "null client");
        AssertFallback(nullClientResult, "null client");

        // Null input never calls the client and still returns fallback copy.
        var untouchedClient = new FakeArcCallClient([]);
        string nullInputResult = WriteSafely(untouchedClient, null, "null input");
        Checks.True(!string.IsNullOrWhiteSpace(nullInputResult), "null input: returns fallback text");
        Checks.Equal(0, untouchedClient.Requests.Count, "null input: no client call");

        string bothNullResult = WriteSafely(null, null, "null client + null input");
        Checks.True(!string.IsNullOrWhiteSpace(bothNullResult),
            "null client + null input: returns fallback text");

        // Unknown / blank castle ids, empty party list and blank strings.
        var inputs = new (EpilogueInput? Input, string Label)[]
        {
            (BaseInput() with { CastleVariantId = "no_such_castle" }, "unknown castle id"),
            (BaseInput() with { CastleVariantId = "" }, "empty castle id"),
            (BaseInput() with { CastleVariantId = null! }, "null castle id"),
            (BaseInput() with { PartyNames = [] }, "empty party list"),
            (BaseInput() with { PartyNames = null! }, "null party list"),
            (BaseInput() with { PartyNames = ["  ", null!, "Aria"] }, "party names with blank/null entries"),
            (BaseInput() with { QuestTitles = null! }, "null quest titles"),
            (BaseInput() with { CampaignName = "" }, "empty campaign name"),
            (BaseInput() with { CampaignName = null! }, "null campaign name"),
            (BaseInput() with { FinalBossName = "   " }, "blank final boss name"),
            (BaseInput() with { Day = 0 }, "zero day"),
            (BaseInput() with { Day = -3 }, "negative day"),
        };

        foreach ((EpilogueInput? input, string label) in inputs)
        {
            string result = WriteSafely(null, input, label);
            Checks.True(!string.IsNullOrWhiteSpace(result), $"{label}: returns fallback text");

            // The same bad input with a scripted valid dialog must not throw
            // and must still return the dialog because the reply is sound.
            var client = new FakeArcCallClient([ScriptedDialogReply()]);
            string liveResult = WriteSafely(client, input, $"{label} (live)");
            Checks.Equal(DialogText, liveResult, $"{label} (live): valid reply still returns dialog text");
        }

        // Bad input + bad reply still degrades cleanly to fallback.
        var badReplyClient = new FakeArcCallClient(["garbage"]);
        string badBoth = WriteSafely(
            badReplyClient,
            BaseInput() with { CastleVariantId = "no_such_castle", PartyNames = [] },
            "bad input + bad reply");
        Checks.True(!string.IsNullOrWhiteSpace(badBoth),
            "bad input + bad reply: returns non-empty fallback");
    }

    // ---- Determinism ----

    private static void Determinism()
    {
        string first = EpilogueWriter.Write(new FakeArcCallClient([ScriptedDialogReply()]), BaseInput());
        string second = EpilogueWriter.Write(new FakeArcCallClient([ScriptedDialogReply()]), BaseInput());
        Checks.Equal(first, second, "determinism: same input + same reply yields the same dialog text");

        string fallbackFirst = EpilogueWriter.Write(null!, BaseInput());
        string fallbackSecond = EpilogueWriter.Write(null!, BaseInput());
        Checks.Equal(fallbackFirst, fallbackSecond,
            "determinism: fallback narration is identical for identical inputs");

        string badFirst = EpilogueWriter.Write(new FakeArcCallClient(["[]"]), BaseInput());
        string badSecond = EpilogueWriter.Write(new FakeArcCallClient(["[]"]), BaseInput());
        Checks.Equal(badFirst, badSecond,
            "determinism: bad-reply fallback is identical for identical inputs");
    }

    // ---- Shared fixture helpers ----

    private static EpilogueInput BaseInput() =>
        new(Seed, CampaignName, CastleVariantId, PartyNames, Day, FinalBossName, QuestTitles);

    private static Dictionary<string, object?> DialogAction(string text) =>
        new()
        {
            ["type"] = "display_dialog",
            ["text"] = text,
        };

    private static string ScriptedDialogReply() =>
        JsonSerializer.Serialize(new object[] { DialogAction(DialogText) });

    private static string WriteSafely(IArcCallClient? client, EpilogueInput? input, string what)
    {
        try
        {
            return EpilogueWriter.Write(client!, input!);
        }
        catch (Exception ex)
        {
            Checks.True(false, $"{what}: Write threw {ex.GetType().Name}: {ex.Message}");
            return string.Empty;
        }
    }

    private static void AssertFallback(string result, string what)
    {
        Checks.True(!string.IsNullOrWhiteSpace(result), $"{what}: fallback is non-empty");
        Checks.True(result.Contains(CampaignName, StringComparison.Ordinal),
            $"{what}: fallback names the campaign");
        Checks.True(result.Contains(string.Join(", ", PartyNames), StringComparison.Ordinal),
            $"{what}: fallback names the joined party");
        Checks.True(result.Contains(Day.ToString(System.Globalization.CultureInfo.InvariantCulture),
                StringComparison.Ordinal),
            $"{what}: fallback includes the day count");
        foreach (string name in PartyNames)
        {
            Checks.True(result.Contains(name, StringComparison.Ordinal),
                $"{what}: fallback includes party member '{name}'");
        }

        Checks.True(result.Contains(CastleCatalog.ById(CastleVariantId).DisplayName,
                StringComparison.Ordinal),
            $"{what}: fallback names the castle display name");
        Checks.True(result.Contains(FinalBossName, StringComparison.Ordinal),
            $"{what}: fallback names the final boss");
        Checks.True(!result.Contains(DialogText, StringComparison.Ordinal),
            $"{what}: fallback is not the rejected dialog text");
    }

    /// <summary>Scripted fake seam: returns queued replies (null → null reply, Exception → throw) and records every request.</summary>
    private sealed class FakeArcCallClient : IArcCallClient
    {
        private readonly Queue<object?> _steps;

        public FakeArcCallClient(IEnumerable<object?> steps)
        {
            _steps = new Queue<object?>(steps);
        }

        public List<ArcCallRequest> Requests { get; } = [];

        public string Request(ArcCallRequest request)
        {
            Requests.Add(request);
            if (_steps.Count == 0)
            {
                throw new InvalidOperationException("Fake script exhausted.");
            }

            object? step = _steps.Dequeue();
            if (step is Exception ex)
            {
                throw ex;
            }

            if (step is null)
            {
                return null!;
            }

            return (string)step;
        }
    }
}
