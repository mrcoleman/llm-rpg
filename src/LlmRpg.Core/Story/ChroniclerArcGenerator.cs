using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Story;

// ChroniclerArcGenerator (M6 T1.2, spec §6.1–§6.3, §12.3, §13.2, §13.8,
// §15.3; D5, D6, D7, D8, D10, D11, D14, D15): the real IArcGenerator. One
// model call per quest over the synchronous IArcCallClient seam (D1/D2):
//   - arc length N is chosen by the GAME (D5): the stub's stream-999 draw
//     new SeededRng(SeededRng.Mix(request.Seed, 999)).NextInt(4, 9);
//   - call 1 (k = 0) sends Call1Context (castle catalog, theme lines,
//     target level, D7 reward band, arc length) and requires the FIRST action
//     to be set_flag "castle_variant" with a CastleCatalog id string (the
//     pick locks on success, D6) plus one add_quest;
//   - calls 2..N-1 send QuestContext (prior summaries + locked variant) and
//     require one add_quest;
//   - call N sends the boss-pool QuestContext and requires one add_quest
//     carrying a catalog boss_id; the final quest's theme is forced to the
//     boss's theme and its dungeon id rewritten (D10, boss-first alignment);
//   - every call has MaxAttempts = 3 attempts; the per-call seed is
//     SeededRng.Mix(SeededRng.Mix(request.Seed, k), attempt) (D6 — attempt 0
//     is the spec's base seed); parse/validation failures and client throws
//     retry, then exhaust to ChroniclerGenerationException (quest index +
//     attempt count);
//   - each successful call fires the optional progress callback with
//     "Quest {k+1} of {N} written…" (D14).
//
// PARSE STEP (reconciled at dispatch — ActionValidator is DIALOG-mode only
// and unconditionally rejects the string set_flag / castle_variant pick):
// this generator parses the raw JSON action array itself with
// System.Text.Json and enforces the chronicler-mode rules. Accepted wire
// shape (the §13.2 action-array protocol + the CampaignModels.Quest JSON
// field names):
//   - array of action objects with "type":
//       set_flag        { "flag": string, "value": bool|string } (advisory
//                         except call 1's first-action castle_variant pick);
//       add_quest       { "quest": <quest object> } — exactly ONE per call;
//       create_dungeon  { "theme_id", "floors", "name"? } — parsed/advisory
//                         and IGNORED (D15);
//     unknown action types or malformed JSON fail the attempt.
//   - quest object fields (matching CampaignModels.Quest/QuestReward):
//       "id"          optional string (kept iff ^[a-z0-9_]{1,64}$ and unique
//                     across the arc, else q_{k+1});
//       "title"       required non-empty string;
//       "description" required non-empty string;
//       "dungeon"     required string dg_<theme>_<NN> whose theme is in
//                     ThemeCatalog.V1 (unparseable/unknown -> retry); the
//                     emitted id is canonical dg_{effectiveTheme}_{k+1:00};
//       "floors"      optional integer, clamped 1..4; missing/non-integer
//                     -> default 2;
//       "flags"       required 1..4 objects { "name", "purpose"
//                     (chest|door|teleport|monster), "detail"? };
//       "reward"      required { "gold": integer, "items": [ { "item_id",
//                     "qty" } ]? };
//       "boss_id"     string|null — final quest requires a BossCatalog.All
//                     id (else retry); non-final quests are stripped to null
//                     (D11);
//       "new_dungeon" optional object — parsed/advisory and IGNORED (D15).
//     Unknown extra JSON fields are tolerated.
//   - LLM wire quirk tolerance: catalog id strings (call-1 castle_variant
//     value and final quest boss_id) occasionally arrive over-escaped, so
//     raw JSON "value":"\"royal\"" deserializes to '"royal"' with literal
//     quote characters. Both are stripped of enclosing quote/backslash
//     noise before the catalog membership check, which still rejects any
//     unknown/invalid id.
//
// D7 retry/clamp split: attempts 0 and 1 are strict — out-of-band gold or
// an unknown/out-of-pool reward item invalidates the attempt and retries.
// On the FINAL attempt (MaxAttempts - 1) out-of-band gold clamps into
// [0, 40 * StatMultiplier(StoryLevel(k))] and unknown reward items are
// stripped instead. Other failure classes (parse, missing add_quest,
// invalid castle pick, invalid dungeon theme, bad boss) still exhaust to
// ChroniclerGenerationException on the final attempt.
//
// D15: create_dungeon actions and inline new_dungeon blocks are advisory
// only — this generator parses/tolerates them and ignores their content.
// The dungeon carve stays factory-side (CampaignFactory carves each quest's
// dungeon from the normalized Quest: dungeon id theme + top-level Floors).
//
// D2: the seam is synchronous; Generate blocks on the calling thread and
// callers MUST run it off the render thread (the Game loading scene owns
// that). Same request + same client script -> identical arc (record/list
// equality caveat: STJ re-serialization equality, the ArcTests pattern).

/// <summary>
/// Thrown when <see cref="ChroniclerArcGenerator"/> exhausts its
/// <c>MaxAttempts</c> retries for one quest (M6 T1.2, D6 → D4 fallback). The
/// message and properties name the failing 0-based <see cref="QuestIndex"/>
/// and the <see cref="Attempts"/> spent.
/// </summary>
public sealed class ChroniclerGenerationException : Exception
{
    /// <summary>The 0-based index of the quest whose call exhausted its attempts.</summary>
    public int QuestIndex { get; }

    /// <summary>The number of attempts spent on that quest (the retry cap).</summary>
    public int Attempts { get; }

    /// <summary>
    /// Creates the exhaustion exception naming the quest index, the attempt
    /// count and the last failure reason.
    /// </summary>
    /// <param name="questIndex">The 0-based quest index k.</param>
    /// <param name="attempts">The number of attempts spent.</param>
    /// <param name="reason">The last attempt's failure detail.</param>
    public ChroniclerGenerationException(int questIndex, int attempts, string reason)
        : base(string.Format(
            CultureInfo.InvariantCulture,
            "Chronicler generation failed for quest index {0} after {1} attempt(s): {2}",
            questIndex,
            attempts,
            reason))
    {
        QuestIndex = questIndex;
        Attempts = attempts;
    }
}

/// <summary>
/// The real <see cref="IArcGenerator"/> (M6 T1.2): drives one Chronicler
/// model call per quest over <see cref="IArcCallClient"/>, parses and
/// normalizes each reply (D7/D8/D10/D11/D15), retries up to three attempts
/// per call (D6), locks the call-1 castle variant, aligns the final quest to
/// its boss, reports progress after each quest (D14), and throws
/// <see cref="ChroniclerGenerationException"/> on exhaustion.
/// </summary>
/// <remarks>
/// <b>D2 threading contract:</b> <see cref="Generate"/> is synchronous and
/// blocks while <see cref="IArcCallClient.Request"/> runs the model turns.
/// Model-backed callers MUST invoke it off the render thread. The same
/// request against the same client script produces an identical arc.
/// </remarks>
public sealed class ChroniclerArcGenerator : IArcGenerator
{
    // ==================================================================
    // Tunables — ONE constants block (D5, D6, D7, D8, D14, D15).
    // ==================================================================

    /// <summary>The per-call retry cap (D6).</summary>
    private const int MaxAttempts = 3;

    /// <summary>The Mix index of the game-chosen arc-length stream (D5 — same as the stub).</summary>
    private const long ArcStreamIndex = 999;

    /// <summary>The minimum arc length, inclusive (§6.1).</summary>
    private const int ArcMinLength = 4;

    /// <summary>The arc-length upper bound, exclusive (§6.1: 4–8 quests).</summary>
    private const int ArcMaxLengthExclusive = 9;

    /// <summary>The floor-count lower bound, inclusive (D8).</summary>
    private const int MinFloors = 1;

    /// <summary>The floor-count upper bound, inclusive (D8).</summary>
    private const int MaxFloors = 4;

    /// <summary>The floor-count default when missing or non-integer (D8).</summary>
    private const int DefaultFloors = 2;

    /// <summary>The quest-id regex; a proposed id outside it falls back to q_{k+1} (D8).</summary>
    private const string QuestIdPatternText = "^[a-z0-9_]{1,64}$";

    /// <summary>The compiled D8 quest-id regex.</summary>
    private static readonly Regex QuestIdPattern = new(QuestIdPatternText, RegexOptions.Compiled);

    /// <summary>The dungeon-id shape — parses the proposed theme prefix (D8).</summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_([a-z0-9_]+)_\d{2}$", RegexOptions.Compiled);

    /// <summary>The D7 reward gold base cap: band max = base × StatMultiplier(StoryLevel(k)).</summary>
    private const int RewardGoldBaseCap = 40;

    /// <summary>The chronicler call mode (§13.8).</summary>
    private const string ChroniclerMode = "chronicler";

    /// <summary>The story-quest giver id (§6.1).</summary>
    private const string CastleRulerGiver = "castle_ruler";

    /// <summary>The story-quest kind (§6.1).</summary>
    private const string StoryQuestKind = "story";

    /// <summary>Quest 1's visible status (D10/D8).</summary>
    private const string ActiveStatus = "active";

    /// <summary>Quests 2..N hidden status (D10/D8).</summary>
    private const string HiddenStatus = "hidden";

    /// <summary>The fallback quest id format (D8): q_{k+1}.</summary>
    private const string FallbackQuestIdFormat = "q_{0}";

    /// <summary>The canonical dungeon id format (D8): dg_{theme}_{k+1:00}.</summary>
    private const string DungeonIdFormat = "dg_{0}_{1:00}";

    /// <summary>The progress line format (D14): "Quest {k+1} of {N} written…".</summary>
    private const string ProgressLineFormat = "Quest {0} of {1} written\u2026";

    /// <summary>The D7 reward-band prompt line.</summary>
    private const string RewardBandFormat = "[0..{0}] gold; items from the chosen dungeon theme's item pool";

    /// <summary>The castle-catalog line: id + display name + tone.</summary>
    private const string CastleLineFormat = "{0}: {1} — {2}";

    /// <summary>The locked castle-variant context line.</summary>
    private const string LockedCastleFormat = "{0} ({1}) — {2}";

    /// <summary>The theme-catalog line: id + display name + hook + item pool + chapter fit.</summary>
    private const string ThemeLineFormat = "{0}: {1} — {2}; items: {3}; suits: {4}";

    /// <summary>The boss-pool line header for one theme (§15.3).</summary>
    private const string BossPoolLineFormat = "{0}: {1}";

    /// <summary>The per-boss pool entry: id + display name.</summary>
    private const string BossEntryFormat = "{0} ({1})";

    /// <summary>The prior-quest summary separator.</summary>
    private const string SummaryFormat = "{0}: {1}";

    /// <summary>The client seam (D1/D2).</summary>
    private readonly IArcCallClient _client;

    /// <summary>The optional per-quest progress callback (D14).</summary>
    private readonly Action<string>? _progress;

    /// <summary>
    /// Creates the Chronicler arc generator over <paramref name="client"/>.
    /// </summary>
    /// <param name="client">The model transport seam (D1/D2).</param>
    /// <param name="progress">
    /// Optional progress callback invoked after each successful call with
    /// "Quest {k+1} of {N} written…" (D14); may be null.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="client"/> is null.</exception>
    public ChroniclerArcGenerator(IArcCallClient client, Action<string>? progress = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _progress = progress;
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="ChroniclerGenerationException">
    /// Any quest's call failed all <c>MaxAttempts</c> attempts (D6).
    /// </exception>
    public StoryArcFile Generate(ArcRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        // D5: the GAME chooses the arc length via the stub's stream-999 draw.
        int arcLength = new SeededRng(SeededRng.Mix(request.Seed, ArcStreamIndex))
            .NextInt(ArcMinLength, ArcMaxLengthExclusive);

        IReadOnlyList<string> castleLines = ComposeCastleLines();
        IReadOnlyList<string> themeLines = ComposeThemeLines();
        IReadOnlyList<string>? bossPoolLines = ComposeBossPoolLines();

        var quests = new List<Quest>(arcLength);
        var usedQuestIds = new HashSet<string>(StringComparer.Ordinal);
        CastleVariant? lockedCastle = null;

        for (int k = 0; k < arcLength; k++)
        {
            bool isFinal = k == arcLength - 1;
            Quest? accepted = null;
            string lastError = "no attempt made";

            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                bool finalAttempt = attempt == MaxAttempts - 1;

                // D6: per-call seed = Mix(Mix(campaignSeed, k), attempt).
                long callSeed = SeededRng.Mix(SeededRng.Mix(request.Seed, k), attempt);

                string context = BuildContext(
                    request, k, arcLength, lockedCastle, castleLines, themeLines,
                    bossPoolLines, quests, isFinal);

                var callRequest = new ArcCallRequest(
                    ChroniclerMode,
                    ChroniclerPrompts.ChroniclerSystemPrompt,
                    context,
                    callSeed);

                string reply;
                try
                {
                    reply = _client.Request(callRequest);
                }
                catch (Exception ex)
                {
                    // D6: transport/client failures retry within the cap.
                    lastError = $"client threw {ex.GetType().Name}: {ex.Message}";
                    continue;
                }

                if (TryParseReply(
                        reply, k, arcLength, isFinal, finalAttempt,
                        usedQuestIds, out Quest? parsedQuest, out string? pickedCastle,
                        out string? error))
                {
                    if (k == 0)
                    {
                        // D6: the castle variant locks only after call 1 succeeds
                        // (a retry before that point re-picks freely).
                        lockedCastle = CastleCatalog.ById(pickedCastle!);
                    }

                    accepted = parsedQuest;
                    break;
                }

                lastError = error ?? "invalid chronicler reply";
            }

            if (accepted is null)
            {
                throw new ChroniclerGenerationException(k, MaxAttempts, lastError);
            }

            quests.Add(accepted);
            usedQuestIds.Add(accepted.Id);

            // D14: plain progress line after each successful call.
            _progress?.Invoke(string.Format(
                CultureInfo.InvariantCulture,
                ProgressLineFormat,
                k + 1,
                arcLength));
        }

        return new StoryArcFile(lockedCastle!.Id, quests);
    }

    // ---- Context composition ----

    private static IReadOnlyList<string> ComposeCastleLines() =>
        [.. CastleCatalog.All.Select(v => string.Format(
            CultureInfo.InvariantCulture, CastleLineFormat, v.Id, v.DisplayName, v.Tone))];

    private static string ComposeLockedCastleLine(CastleVariant castle) =>
        string.Format(CultureInfo.InvariantCulture, LockedCastleFormat,
            castle.Id, castle.DisplayName, castle.Tone);

    private static IReadOnlyList<string> ComposeThemeLines() =>
        [.. ThemeCatalog.V1.Select(theme => string.Format(
            CultureInfo.InvariantCulture,
            ThemeLineFormat,
            theme.Id,
            theme.DisplayName,
            theme.ElementalHook.Replace('_', ' '),
            string.Join(", ", theme.ItemPool),
            StoryNarrative.ThemeRole(theme.Id)))];

    private static IReadOnlyList<string> ComposeBossPoolLines()
    {
        // §15.3: BossCatalog.All grouped by theme, in theme-catalog order.
        var lines = new List<string>();
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            IReadOnlyList<BossDef> bosses = BossCatalog.ForTheme(theme.Id);
            if (bosses.Count == 0)
            {
                continue;
            }

            string entries = string.Join(", ", bosses.Select(
                b => string.Format(CultureInfo.InvariantCulture, BossEntryFormat, b.Id, b.Name)));
            lines.Add(string.Format(CultureInfo.InvariantCulture, BossPoolLineFormat, theme.Id, entries));
        }

        return lines;
    }

    private static string ComposeRewardBand(int questIndex)
    {
        int cap = RewardGoldCap(questIndex);
        return string.Format(CultureInfo.InvariantCulture, RewardBandFormat, cap);
    }

    private static string BuildContext(
        ArcRequest request,
        int questIndex,
        int arcLength,
        CastleVariant? lockedCastle,
        IReadOnlyList<string> castleLines,
        IReadOnlyList<string> themeLines,
        IReadOnlyList<string> bossPoolLines,
        IReadOnlyList<Quest> priorQuests,
        bool isFinal)
    {
        if (questIndex == 0)
        {
            return ChroniclerPrompts.Call1Context(
                request.CampaignName,
                request.Premise,
                arcLength,
                castleLines,
                themeLines,
                LevelScaling.StoryLevel(0),
                ComposeRewardBand(0));
        }

        IReadOnlyList<string> summaries =
            [.. priorQuests.Select(q => string.Format(
                CultureInfo.InvariantCulture,
                SummaryFormat,
                q.Title,
                FirstSentence(q.Description)))];

        return ChroniclerPrompts.QuestContext(
            request.CampaignName,
            request.Premise,
            ComposeLockedCastleLine(lockedCastle!),
            questIndex,
            arcLength,
            summaries,
            LevelScaling.StoryLevel(questIndex),
            themeLines,
            isFinal ? bossPoolLines : null,
            ComposeRewardBand(questIndex));
    }

    /// <summary>The first sentence of <paramref name="text"/> (up to and including the first .!?); the full trimmed text when none exists.</summary>
    private static string FirstSentence(string text)
    {
        string trimmed = text.Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            if (c is '.' or '!' or '?')
            {
                return trimmed[..(i + 1)].Trim();
            }
        }

        return trimmed;
    }

    // ---- Reply parsing + chronicler-mode validation + D7/D8 normalization ----

    private static bool TryParseReply(
        string? rawJsonArray,
        int questIndex,
        int arcLength,
        bool isFinal,
        bool finalAttempt,
        HashSet<string> usedQuestIds,
        out Quest? quest,
        out string? pickedCastle,
        out string? error)
    {
        quest = null;
        pickedCastle = null;
        error = null;

        if (string.IsNullOrWhiteSpace(rawJsonArray))
        {
            error = "the reply was empty";
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(rawJsonArray);
        }
        catch (JsonException ex)
        {
            error = $"the reply is not valid JSON: {ex.Message}";
            return false;
        }

        using (document)
        {
            try
            {
                return TryParseReplyCore(
                    document.RootElement, questIndex, arcLength, isFinal,
                    finalAttempt, usedQuestIds, out quest, out pickedCastle, out error);
            }
            catch (Exception ex)
            {
                // Model input must never escape as an unexpected exception.
                quest = null;
                pickedCastle = null;
                error = $"the reply could not be parsed: {ex.Message}";
                return false;
            }
        }
    }

    private static bool TryParseReplyCore(
        JsonElement root,
        int questIndex,
        int arcLength,
        bool isFinal,
        bool finalAttempt,
        HashSet<string> usedQuestIds,
        out Quest? quest,
        out string? pickedCastle,
        out string? error)
    {
        quest = null;
        pickedCastle = null;
        error = null;

        if (root.ValueKind != JsonValueKind.Array)
        {
            error = "the reply must be a JSON action array";
            return false;
        }

        JsonElement? addQuestQuest = null;
        int addQuestCount = 0;
        int actionIndex = 0;

        foreach (JsonElement action in root.EnumerateArray())
        {
            if (action.ValueKind != JsonValueKind.Object)
            {
                error = $"action {actionIndex} is not a JSON object";
                return false;
            }

            if (!TryGetString(action, "type", out string? type) || string.IsNullOrWhiteSpace(type))
            {
                error = $"action {actionIndex} is missing a string 'type'";
                return false;
            }

            switch (type)
            {
                case "set_flag":
                {
                    if (!TryGetString(action, "flag", out string? flag) || string.IsNullOrWhiteSpace(flag))
                    {
                        error = $"action {actionIndex}: set_flag is missing a flag name";
                        return false;
                    }

                    if (!action.TryGetProperty("value", out JsonElement valueElement)
                        || valueElement.ValueKind == JsonValueKind.Undefined)
                    {
                        error = $"action {actionIndex}: set_flag '{flag}' is missing a value";
                        return false;
                    }

                    if (questIndex == 0 && actionIndex == 0)
                    {
                        // D6 / §6.2: call 1 opens with the reserved castle pick.
                        if (flag != FlagRegistry.ReservedCastleVariant)
                        {
                            error = $"the first action must be set_flag '{FlagRegistry.ReservedCastleVariant}'";
                            return false;
                        }

                        if (valueElement.ValueKind != JsonValueKind.String)
                        {
                            error = "the castle_variant value must be a catalog id string";
                            return false;
                        }

                        string variantId = NormalizeCatalogId(valueElement.GetString() ?? string.Empty);
                        if (!CastleCatalog.All.Any(v => v.Id == variantId))
                        {
                            error = $"unknown castle variant id '{variantId}'";
                            return false;
                        }

                        pickedCastle = variantId;
                    }

                    break;
                }
                case "add_quest":
                {
                    addQuestCount++;
                    if (!action.TryGetProperty("quest", out JsonElement questElement)
                        || questElement.ValueKind != JsonValueKind.Object)
                    {
                        error = $"action {actionIndex}: add_quest requires a quest object";
                        return false;
                    }

                    addQuestQuest = questElement;
                    break;
                }
                case "create_dungeon":
                    // D15: advisory only — parsed and IGNORED.
                    break;
                default:
                    error = $"action {actionIndex}: unknown chronicler action type '{type}'";
                    return false;
            }

            actionIndex++;
        }

        if (addQuestCount != 1 || addQuestQuest is not JsonElement questElement2)
        {
            error = $"the reply must contain exactly one add_quest (got {addQuestCount})";
            return false;
        }

        if (questIndex == 0 && pickedCastle is null)
        {
            error = $"the first action must be set_flag '{FlagRegistry.ReservedCastleVariant}' with a catalog id";
            return false;
        }

        return TryNormalizeQuest(
            questElement2,
            questIndex,
            arcLength,
            isFinal,
            finalAttempt,
            usedQuestIds,
            out quest,
            out error);
    }

    private static bool TryNormalizeQuest(
        JsonElement questElement,
        int questIndex,
        int arcLength,
        bool isFinal,
        bool finalAttempt,
        HashSet<string> usedQuestIds,
        out Quest? quest,
        out string? error)
    {
        quest = null;

        if (!TryGetString(questElement, "title", out string? titleRaw) || string.IsNullOrWhiteSpace(titleRaw))
        {
            error = "quest title must be a non-empty string";
            return false;
        }

        if (!TryGetString(questElement, "description", out string? descriptionRaw)
            || string.IsNullOrWhiteSpace(descriptionRaw))
        {
            error = "quest description must be a non-empty string";
            return false;
        }

        string title = titleRaw.Trim();
        string description = descriptionRaw.Trim();

        // D8: validate the proposed dungeon id + theme prefix.
        if (!TryGetString(questElement, "dungeon", out string? proposedDungeon)
            || string.IsNullOrWhiteSpace(proposedDungeon))
        {
            error = "quest dungeon id must be a non-empty string";
            return false;
        }

        Match dungeonMatch = DungeonIdPattern.Match(proposedDungeon.Trim());
        if (!dungeonMatch.Success)
        {
            error = $"quest dungeon id '{proposedDungeon}' does not match dg_<theme>_<NN>";
            return false;
        }

        string proposedThemeId = dungeonMatch.Groups[1].Value;
        ThemeDef? proposedTheme = ThemeCatalog.V1.FirstOrDefault(t => t.Id == proposedThemeId);
        if (proposedTheme is null)
        {
            error = $"unknown dungeon theme '{proposedThemeId}'";
            return false;
        }

        // Flags (A.6 / §13.2): 1–4, unique non-empty names, valid purposes.
        if (!TryParseFlags(questElement, out IReadOnlyList<FlagDecl>? flags, out error))
        {
            return false;
        }

        // Reward block (D7): parse raw gold + items first.
        if (!TryParseReward(
                questElement, out int gold, out List<(string ItemId, int Qty)> rawItems, out error))
        {
            return false;
        }

        // D10 / D11: boss handling. Final requires a catalog boss; non-final strips.
        BossDef? boss = null;
        if (isFinal)
        {
            if (!TryGetString(questElement, "boss_id", out string? bossIdRaw)
                || string.IsNullOrWhiteSpace(bossIdRaw))
            {
                error = "the final quest must carry a catalog boss_id";
                return false;
            }

            string bossId = NormalizeCatalogId(bossIdRaw);
            boss = BossCatalog.All.FirstOrDefault(b => b.Id == bossId);
            if (boss is null)
            {
                error = $"unknown boss_id '{bossId}'";
                return false;
            }
        }

        // D10: boss-first alignment — the final quest's effective theme is
        // the boss's theme; non-final quests use the validated dungeon theme.
        ThemeDef theme = isFinal ? ThemeCatalog.ById(boss!.ThemeId) : proposedTheme;

        // D7: gold band [0, 40 * StatMultiplier(StoryLevel(k))]; strict on
        // attempts 0..MaxAttempts-2, clamp on the final attempt.
        int goldCap = RewardGoldCap(questIndex);
        if (gold < 0 || gold > goldCap)
        {
            if (!finalAttempt)
            {
                error = $"reward gold {gold} is outside the band [0..{goldCap}]";
                return false;
            }

            gold = Math.Clamp(gold, 0, goldCap);
        }

        // D7: items restricted to the effective theme's item pool; strict on
        // earlier attempts, strip unknown/out-of-pool items on the final one.
        var items = new List<InventoryItem>(rawItems.Count);
        foreach ((string itemId, int qty) in rawItems)
        {
            bool valid = theme.ItemPool.Contains(itemId, StringComparer.Ordinal) && qty >= 1;
            if (!valid)
            {
                if (!finalAttempt)
                {
                    error = $"reward item '{itemId}' (qty {qty}) is not in the '{theme.Id}' item pool";
                    return false;
                }

                continue;
            }

            items.Add(new InventoryItem(itemId, qty));
        }

        // D8: floors — integer out of range clamps 1..4; missing/non-integer -> default 2.
        int floors = ParseFloors(questElement);

        // D8: quest id kept iff regex + unique across the arc, else q_{k+1}.
        string questId;
        if (TryGetString(questElement, "id", out string? proposedId)
            && proposedId is not null
            && QuestIdPattern.IsMatch(proposedId)
            && !usedQuestIds.Contains(proposedId))
        {
            questId = proposedId;
        }
        else
        {
            questId = string.Format(CultureInfo.InvariantCulture, FallbackQuestIdFormat, questIndex + 1);
            int suffix = 2;
            while (usedQuestIds.Contains(questId))
            {
                questId = string.Format(
                    CultureInfo.InvariantCulture, "{0}_{1}",
                    string.Format(CultureInfo.InvariantCulture, FallbackQuestIdFormat, questIndex + 1),
                    suffix++);
            }
        }

        string canonicalDungeon = string.Format(
            CultureInfo.InvariantCulture, DungeonIdFormat, theme.Id, questIndex + 1);

        quest = new Quest(
            Id: questId,
            Title: title,
            Description: description,
            Kind: StoryQuestKind,
            Giver: CastleRulerGiver,
            Dungeon: canonicalDungeon,
            Flags: flags,
            Reward: new QuestReward(gold, items),
            BossId: isFinal ? boss!.Id : null,
            Status: questIndex == 0 ? ActiveStatus : HiddenStatus,
            Visible: questIndex == 0,
            Floors: floors);
        return true;
    }

    private static bool TryParseFlags(
        JsonElement questElement,
        out IReadOnlyList<FlagDecl> flags,
        out string? error)
    {
        flags = [];
        error = null;

        if (!questElement.TryGetProperty("flags", out JsonElement flagsElement)
            || flagsElement.ValueKind != JsonValueKind.Array)
        {
            error = "quest flags must be an array";
            return false;
        }

        int count = flagsElement.GetArrayLength();
        if (count < 1 || count > 4)
        {
            error = $"quest must declare 1–4 flags (got {count})";
            return false;
        }

        var parsed = new List<FlagDecl>(count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement flagElement in flagsElement.EnumerateArray())
        {
            if (flagElement.ValueKind != JsonValueKind.Object)
            {
                error = "quest flag must be an object";
                return false;
            }

            if (!TryGetString(flagElement, "name", out string? name) || string.IsNullOrWhiteSpace(name))
            {
                error = "quest flag name must be non-empty";
                return false;
            }

            if (!names.Add(name.Trim()))
            {
                error = $"duplicate quest flag name '{name.Trim()}'";
                return false;
            }

            if (!TryGetString(flagElement, "purpose", out string? purposeText)
                || !TryParsePurpose(purposeText, out FlagPurpose purpose))
            {
                error = $"quest flag '{name.Trim()}' has an invalid purpose '{purposeText}'";
                return false;
            }

            string detail = TryGetString(flagElement, "detail", out string? detailRaw)
                ? (detailRaw ?? string.Empty)
                : string.Empty;

            parsed.Add(new FlagDecl(name.Trim(), purpose, detail));
        }

        flags = parsed;
        return true;
    }

    private static bool TryParsePurpose(string? raw, out FlagPurpose purpose)
    {
        switch (raw?.Trim().ToLowerInvariant())
        {
            case "chest":
                purpose = FlagPurpose.Chest;
                return true;
            case "door":
                purpose = FlagPurpose.Door;
                return true;
            case "teleport":
                purpose = FlagPurpose.Teleport;
                return true;
            case "monster":
                purpose = FlagPurpose.Monster;
                return true;
            default:
                purpose = default;
                return false;
        }
    }

    private static bool TryParseReward(
        JsonElement questElement,
        out int gold,
        out List<(string ItemId, int Qty)> items,
        out string? error)
    {
        gold = 0;
        items = [];
        error = null;

        if (!questElement.TryGetProperty("reward", out JsonElement rewardElement)
            || rewardElement.ValueKind != JsonValueKind.Object)
        {
            error = "quest reward must be an object";
            return false;
        }

        if (!rewardElement.TryGetProperty("gold", out JsonElement goldElement)
            || goldElement.ValueKind != JsonValueKind.Number
            || !goldElement.TryGetInt32(out gold))
        {
            error = "quest reward gold must be an integer";
            return false;
        }

        if (rewardElement.TryGetProperty("items", out JsonElement itemsElement)
            && itemsElement.ValueKind != JsonValueKind.Null)
        {
            if (itemsElement.ValueKind != JsonValueKind.Array)
            {
                error = "quest reward items must be an array";
                return false;
            }

            foreach (JsonElement itemElement in itemsElement.EnumerateArray())
            {
                string? itemId = null;
                int qty = 0;
                if (itemElement.ValueKind == JsonValueKind.Object)
                {
                    TryGetString(itemElement, "item_id", out itemId);
                    if (itemElement.TryGetProperty("qty", out JsonElement qtyElement)
                        && qtyElement.ValueKind == JsonValueKind.Number)
                    {
                        qtyElement.TryGetInt32(out qty);
                    }
                }

                // Malformed/unknown items are kept as invalid entries here so
                // the D7 strict/final-attempt strip split applies uniformly.
                items.Add((itemId?.Trim() ?? string.Empty, qty));
            }
        }

        return true;
    }

    private static int ParseFloors(JsonElement questElement)
    {
        if (!questElement.TryGetProperty("floors", out JsonElement floorsElement)
            || floorsElement.ValueKind != JsonValueKind.Number
            || !floorsElement.TryGetInt32(out int floors))
        {
            return DefaultFloors;
        }

        return Math.Clamp(floors, MinFloors, MaxFloors);
    }

    /// <summary>
    /// Normalizes a catalog id string from the model wire: trims whitespace
    /// and tolerates the LLM quirk of over-escaped quoted ids (raw JSON
    /// <c>"\"royal\""</c> deserializes to <c>"royal"</c> including literal
    /// quotes) by stripping enclosing quote/backslash noise from both ends.
    /// Callers still validate against the catalog, so over-trimming cannot
    /// invent an id.
    /// </summary>
    private static string NormalizeCatalogId(string raw)
    {
        string value = raw.Trim();
        while (value.Length >= 2
            && ((value[0] == '"' && value[^1] == '"')
                || value.StartsWith("\\\"", StringComparison.Ordinal)
                || value.EndsWith("\\\"", StringComparison.Ordinal)
                || value.StartsWith("\\\\", StringComparison.Ordinal)
                || value.EndsWith("\\\\", StringComparison.Ordinal)))
        {
            value = value.Trim('"', '\\').Trim();
        }

        return value;
    }

    private static bool TryGetString(JsonElement element, string property, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(property, out JsonElement propertyElement)
            || propertyElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = propertyElement.GetString();
        return true;
    }

    /// <summary>The D7 gold cap for quest <paramref name="questIndex"/>: 40 × StatMultiplier(StoryLevel(k)).</summary>
    private static int RewardGoldCap(int questIndex) =>
        (int)Math.Round(
            RewardGoldBaseCap * LevelScaling.StatMultiplier(LevelScaling.StoryLevel(questIndex)));
}
