using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;

namespace LlmRpg.Core.Story;

// One model call per quest over IArcCallClient. Replies are parsed here
// (ActionValidator is dialog-mode only): exactly one add_quest per call,
// up to three attempts, then ChroniclerGenerationException. Call 1 must
// open with set_flag "castle_variant"; the final quest must carry a
// catalog boss_id and is aligned to the boss's theme. On the final
// attempt, out-of-band gold clamps and out-of-pool items are stripped
// instead of retrying. Generate is synchronous: call off the render thread.

/// <summary>Thrown when a quest's call exhausts its retry cap; names the quest index and attempts spent.</summary>
public sealed class ChroniclerGenerationException : Exception
{
    public int QuestIndex { get; }

    public int Attempts { get; }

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
/// Drives one Chronicler model call per quest over <see cref="IArcCallClient"/>, normalizing each reply and retrying up to three attempts per call. Locks the call-1 castle variant and aligns the final quest to its boss.
/// </summary>
/// <remarks><see cref="Generate"/> is synchronous and blocks while the model runs; callers MUST invoke it off the render thread. The same request against the same client script produces an identical arc.</remarks>
public sealed class ChroniclerArcGenerator : IArcGenerator
{

    private const int MaxAttempts = 3;

    private const long ArcStreamIndex = 999;

    private const int ArcMinLength = 4;

    private const int ArcMaxLengthExclusive = 9;

    private const int MinFloors = 1;

    private const int MaxFloors = 4;

    private const int DefaultFloors = 2;

    private const string QuestIdPatternText = "^[a-z0-9_]{1,64}$";

    private static readonly Regex QuestIdPattern = new(QuestIdPatternText, RegexOptions.Compiled);

    private static readonly Regex DungeonIdPattern = new(@"^dg_([a-z0-9_]+)_\d{2}$", RegexOptions.Compiled);

    private const int RewardGoldBaseCap = 40;

    private const string ChroniclerMode = "chronicler";

    private const string CastleRulerGiver = "castle_ruler";

    private const string StoryQuestKind = "story";

    private const string ActiveStatus = "active";

    private const string HiddenStatus = "hidden";

    private const string FallbackQuestIdFormat = "q_{0}";

    private const string DungeonIdFormat = "dg_{0}_{1:00}";

    private const string ProgressLineFormat = "Quest {0} of {1} written\u2026";

    private const string RewardBandFormat = "[0..{0}] gold; items from the chosen dungeon theme's item pool";

    private const string CastleLineFormat = "{0}: {1} — {2}";

    private const string LockedCastleFormat = "{0} ({1}) — {2}";

    private const string ThemeLineFormat = "{0}: {1} — {2}; items: {3}; suits: {4}";

    private const string BossPoolLineFormat = "{0}: {1}";

    private const string BossEntryFormat = "{0} ({1})";

    private const string SummaryFormat = "{0}: {1}";

    private readonly IArcCallClient _client;

    private readonly Action<string>? _progress;

    /// <summary>Creates the generator over <paramref name="client"/>; <paramref name="progress"/> is invoked after each successful call.</summary>
    public ChroniclerArcGenerator(IArcCallClient client, Action<string>? progress = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _progress = progress;
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> is null.</exception>
    /// <exception cref="ChroniclerGenerationException">A quest's call failed all attempts.</exception>
    public StoryArcFile Generate(ArcRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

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

            _progress?.Invoke(string.Format(
                CultureInfo.InvariantCulture,
                ProgressLineFormat,
                k + 1,
                arcLength));
        }

        return new StoryArcFile(lockedCastle!.Id, quests);
    }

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
                    // Advisory only — parsed and ignored.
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

        if (!TryParseFlags(questElement, out IReadOnlyList<FlagDecl>? flags, out error))
        {
            return false;
        }

        if (!TryParseReward(
                questElement, out int gold, out List<(string ItemId, int Qty)> rawItems, out error))
        {
            return false;
        }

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

        ThemeDef theme = isFinal ? ThemeCatalog.ById(boss!.ThemeId) : proposedTheme;

        // Gold band: strict except on the final attempt, where it clamps.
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

        // Items must be in the effective theme's pool; strict except on the final attempt, where invalid items are stripped.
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

        int floors = ParseFloors(questElement);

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

                // Keep malformed items as invalid entries so the final-attempt strip applies uniformly.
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
    /// Normalizes a catalog id from the model wire: trims whitespace and strips enclosing quote/backslash noise from over-escaped ids (e.g. raw JSON <c>"\"royal\""</c>). Callers still validate against the catalog.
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

    private static int RewardGoldCap(int questIndex) =>
        (int)Math.Round(
            RewardGoldBaseCap * LevelScaling.StatMultiplier(LevelScaling.StoryLevel(questIndex)));
}
