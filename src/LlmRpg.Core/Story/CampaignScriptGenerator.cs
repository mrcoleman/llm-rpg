using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

public sealed record CampaignGenerationRequest(
    string Name,
    long Seed,
    string? ThemePackId = null,
    string Language = CampaignLanguages.English);

public sealed record GeneratedCampaign(StoryArcFile Arc, CampaignScript Script);

public sealed class CampaignGenerationException : Exception
{
    public string Phase { get; }
    public int Attempts { get; }

    public CampaignGenerationException(string phase, int attempts, string reason)
        : base($"Campaign generation failed during {phase} after {attempts} attempt(s): {reason}")
    {
        Phase = phase;
        Attempts = attempts;
    }
}

/// <summary>
/// Multi-phase pre-generation pipeline: outline → NPC personalities → story
/// quests + main state machine → NPC dialogue per state → side-quest state
/// machines + dialogue/points of interest → epilogue. Every model call gets
/// two attempts (retry once on transport, parse or validation failure); the
/// second failure throws <see cref="CampaignGenerationException"/>.
/// </summary>
public sealed class CampaignScriptGenerator
{
    private const int MaxAttempts = 2;
    private const int MaxParagraphs = 5;
    private const int DefaultSideQuestCount = 3;
    private const int OutlineMaxTokens = 1800;
    private const int PersonalityMaxTokens = 1800;
    private const int QuestMaxTokens = 1200;
    private const int StateMachineMaxTokens = 2200;
    private const int DialogueMaxTokens = 1600;
    private const int SideQuestStructureMaxTokens = 2600;
    private const int SideQuestDialogueMaxTokens = 1400;
    private const int EpilogueMaxTokens = 1600;

    private static readonly Regex SnakeRegex = new("^[a-z0-9]+(_[a-z0-9]+)*$", RegexOptions.Compiled);
    private static readonly Regex MissingKeyQuoteRegex = new(
        @"(?<prefix>[\{,]\s*)""(?<key>[A-Za-z_][A-Za-z0-9_]*):(?=\s*[\[\{""\-0-9tfn])",
        RegexOptions.Compiled);
    private static readonly Regex OrphanParagraphRegex = new(
        @"(?<prefix>""paragraphs""\s*:\s*\[)(?<items>[^\]]*)(?<close>\])\s*,\s*(?<extra>""(?:[^""\\]|\\.)*"")\s*(?=[,}])",
        RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex OrphanTextStringRegex = new(
        @"""(?<key>text|dialogue|content)""\s*:\s*""(?<first>(?:[^""\\]|\\.)*)""(?<orphans>(?:\s*,\s*""(?:[^""\\]|\\.)*""(?!\s*:))*)\s*(?=\})",
        RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex QuotedStringTokenRegex = new("""(?<token>"(?:[^"\\]|\\.)*")""", RegexOptions.Compiled);
    private static readonly string[] DialogueTextKeys = ["text", "dialogue", "content"];

    private readonly IArcCallClient _client;
    private readonly ThemePack _pack;
    private readonly int _sideQuestCount;
    private readonly Action<string>? _log;
    private readonly Dictionary<string, string?> _npcLookupCache = new(StringComparer.Ordinal);

    public CampaignScriptGenerator(
        IArcCallClient client,
        ThemePack? pack = null,
        int sideQuestCount = DefaultSideQuestCount,
        Action<string>? log = null)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _pack = pack ?? ThemePackRegistry.Current;
        _sideQuestCount = sideQuestCount;
        _log = log;
    }

    private void Log(string message) => _log?.Invoke($"[script-gen] {message}");

    /// <summary>
    /// Resolves a model-provided NPC reference to its canonical pack id.
    /// Accepts the id, display name, or role (case-insensitive) since the
    /// model often emits display names like "Bran" instead of "guildmaster".
    /// </summary>
    private string? ResolveNpcId(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        string value = raw.Trim();
        if (_pack.NpcsById.ContainsKey(value))
        {
            return value;
        }

        if (_npcLookupCache.TryGetValue(value, out string? cached))
        {
            return cached;
        }

        string? matchId = _pack.Npcs.FirstOrDefault(n =>
            string.Equals(n.Name, value, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.Role, value, StringComparison.OrdinalIgnoreCase)
            || string.Equals(n.Id, NormalizeKey(value), StringComparison.Ordinal))?.Id;
        if (matchId is not null)
        {
            Log($"npc-id fallback: resolved \"{value}\" -> '{matchId}'");
        }

        _npcLookupCache[value] = matchId;
        return matchId;
    }

    private static string NormalizeKey(string value)
    {
        var sb = new StringBuilder();
        foreach (char c in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        }
        return sb.ToString().Trim('_');
    }

    public GeneratedCampaign Generate(CampaignGenerationRequest request, Action<string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        long seed = request.Seed;
        int arcLength = ArcLength(seed);
        Log($"start campaign='{request.Name}' seed={seed} pack={_pack.Id} language={CampaignLanguages.Normalize(request.Language)} arcLength={arcLength} sideQuests={_sideQuestCount}");
        progress?.Invoke("Weaving the plot outline…");

        Log("phase 1/6: outline");
        string outline = GenerateOutline(request, seed, progress);
        var chapterSummaries = ExtractChapterSummaries(outline);
        Log($"outline complete: {outline.Length} chars, parsed chapter summaries={chapterSummaries.Count}");

        Log("phase 2/6: npc personalities");
        progress?.Invoke("Shaping the NPC personalities…");
        IReadOnlyList<ScriptNpc> npcs = GeneratePersonalities(request, outline, seed, progress);
        Log($"personalities complete: {npcs.Count} npc(s)");

        Log("phase 3/6: story quests");
        progress?.Invoke("Writing the story quests…");
        var flagsUsed = new HashSet<string>(StringComparer.Ordinal);
        StoryArcFile arc = GenerateStoryQuests(request, outline, seed, flagsUsed, progress);
        Log($"story quests complete: count={arc.Quests.Count}, flags={flagsUsed.Count}");

        Log("phase 4/6: main state machine");
        progress?.Invoke("Wiring the campaign state machine…");
        IReadOnlyList<ScriptState> states = GenerateStateMachine(request, outline, arc, seed, progress);
        Log($"state machine complete: states={states.Count}, endingStates={states.Count(st => st.IsEnding)}");

        Log("phase 5/6: main dialogue");
        progress?.Invoke("Writing the main-story dialogue…");
        states = GenerateMainDialogues(request, outline, npcs, arc, states, seed, progress);
        Log($"main dialogue complete: {states.Count} state(s)");

        Log("phase 6/6: side quests + epilogue");
        var sideQuests = new List<SideQuestScript>();
        var sideQuestIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < _sideQuestCount; i++)
        {
            progress?.Invoke($"Sprinkling side quest {i + 1} of {_sideQuestCount}…");
            Log($"side quest {i + 1}/{_sideQuestCount}: start");
            SideQuestScript side = GenerateSideQuest(
                request, outline, npcs, arc, states, flagsUsed, sideQuestIds, i, seed, progress);
            sideQuests.Add(side);
            Log($"side quest {i + 1}/{_sideQuestCount}: complete id={side.Id} states={side.States.Count} dungeons={side.Dungeons.Count} pois={side.Pois.Count}");
        }

        progress?.Invoke("Writing the epilogue…");
        string epilogue = GenerateEpilogue(request, outline, arc, seed);
        Log($"epilogue complete: {epilogue.Length} chars");
        progress?.Invoke("The chronicle is ready.");
        Log("all phases complete");

        var script = new CampaignScript(
            CampaignScript.CurrentVersion,
            outline,
            npcs,
            states,
            sideQuests,
            epilogue);
        return new GeneratedCampaign(arc, script);
    }

    // ==================================================================
    // Phase 1 — outline
    // ==================================================================

    private string GenerateOutline(CampaignGenerationRequest req, long seed, Action<string>? progress)
    {
        int arcLength = ArcLength(seed);
        string context = ScriptPrompts.WithLanguageDirective(
            ScriptPrompts.OutlineContext(req.Name, seed, arcLength, _pack), req.Language);
        JsonElement root = CallJson(
            "outline", ScriptPrompts.OutlineSystem, context, seed, OutlineMaxTokens, progress,
            element =>
            {
                if (RequireString(element, "outline").Length < 40)
                {
                    throw new FormatException("outline is too short");
                }

                JsonElement chapters = RequireProperty(element, "chapters");
                if (chapters.ValueKind != JsonValueKind.Array || chapters.GetArrayLength() != arcLength)
                {
                    throw new FormatException($"chapters must be an array of exactly {arcLength} entries");
                }

                foreach (JsonElement chapter in chapters.EnumerateArray())
                {
                    RequireString(chapter, "title");
                    RequireString(chapter, "summary");
                }
            });

        var sb = new StringBuilder();
        sb.AppendLine(RequireString(root, "outline").Trim());
        int idx = 0;
        foreach (JsonElement chapter in root.GetProperty("chapters").EnumerateArray())
        {
            idx++;
            sb.AppendLine();
            sb.AppendLine($"Chapter {idx} — {RequireString(chapter, "title").Trim()}: {RequireString(chapter, "summary").Trim()}");
        }

        return sb.ToString().Trim();
    }

    private static List<(string Title, string Summary)> ExtractChapterSummaries(string outline)
    {
        var list = new List<(string, string)>();
        foreach (string line in outline.Split('\n'))
        {
            string trimmed = line.Trim();
            if (!trimmed.StartsWith("Chapter ", StringComparison.Ordinal))
            {
                continue;
            }

            int dash = trimmed.IndexOf('—');
            int colon = trimmed.IndexOf(':');
            if (dash > 0 && colon > dash)
            {
                string title = trimmed[(dash + 1)..colon].Trim();
                string summary = trimmed[(colon + 1)..].Trim();
                list.Add((title, summary));
            }
        }

        return list;
    }

    // ==================================================================
    // Phase 2 — NPC personalities
    // ==================================================================

    private IReadOnlyList<ScriptNpc> GeneratePersonalities(
        CampaignGenerationRequest req, string outline, long seed, Action<string>? progress)
    {
        string context = ScriptPrompts.WithLanguageDirective(
            ScriptPrompts.PersonalityContext(outline, _pack), req.Language);
        JsonElement root = CallJson(
            "npcs", ScriptPrompts.PersonalitySystem, context, seed + 7, PersonalityMaxTokens, progress,
            element =>
            {
                JsonElement arr = RequireProperty(element, "npcs");
                if (arr.ValueKind != JsonValueKind.Array)
                {
                    throw new FormatException("npcs must be an array");
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (JsonElement npc in arr.EnumerateArray())
                {
                    if (npc.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string? rawId = GetStringOrNull(npc, "id");
                    string? id = rawId is null ? null : ResolveNpcId(rawId);
                    if (id is null)
                    {
                        Log($"npcs: ignoring entry with unknown/missing npc id '{rawId ?? "(missing)"}'");
                        continue;
                    }

                    if (!seen.Add(id))
                    {
                        Log($"npcs: ignoring duplicate entry for '{id}'");
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(GetStringOrNull(npc, "personality")))
                    {
                        Log($"npcs: entry for '{id}' has no personality — will use pack persona fallback");
                    }
                }

                if (seen.Count == 0)
                {
                    throw new FormatException("no usable npc personality entries");
                }
            });

        var result = new List<ScriptNpc>();
        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonElement entry in root.GetProperty("npcs").EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? rawId = GetStringOrNull(entry, "id");
            string? id = rawId is null ? null : ResolveNpcId(rawId);
            string? personality = GetStringOrNull(entry, "personality")?.Trim();
            if (id is not null && !string.IsNullOrWhiteSpace(personality))
            {
                parsed.TryAdd(id, personality);
            }
        }

        foreach (NpcDef npc in _pack.Npcs)
        {
            if (parsed.TryGetValue(npc.Id, out string? personality))
            {
                result.Add(new ScriptNpc(npc.Id, personality));
            }
            else
            {
                Log($"npcs: missing/empty personality for '{npc.Id}' — using pack persona fallback");
                result.Add(new ScriptNpc(npc.Id, npc.Persona));
            }
        }

        return result;
    }

    // ==================================================================
    // Phase 3a — story quests
    // ==================================================================

    private StoryArcFile GenerateStoryQuests(
        CampaignGenerationRequest req,
        string outline,
        long seed,
        HashSet<string> flagsUsed,
        Action<string>? progress)
    {
        int arcLength = ArcLength(seed);
        CastleVariant castle = new SeededRng(SeededRng.Mix(seed, 999)).Pick(_pack.Castles);
        var quests = new List<Quest>(arcLength);
        var chapterSummaries = ExtractChapterSummaries(outline);
        var prior = new List<string>();
        var usedQuestIds = new HashSet<string>(StringComparer.Ordinal);

        for (int k = 0; k < arcLength; k++)
        {
            int index = k;
            bool isFinal = index == arcLength - 1;
            string chapter = index < chapterSummaries.Count
                ? $"{chapterSummaries[index].Title}: {chapterSummaries[index].Summary}"
                : $"Chapter {index + 1}";
            int targetLevel = LevelScaling.StoryLevel(index);
            int maxGold = (int)Math.Round(40 * LevelScaling.StatMultiplier(targetLevel));
            string context = ScriptPrompts.WithLanguageDirective(
                ScriptPrompts.StoryQuestContext(
                    req.Name, seed, outline, index, arcLength, chapter, prior, _pack, targetLevel, maxGold, isFinal),
                req.Language);

            progress?.Invoke($"Story quest {index + 1} of {arcLength}…");
            Log($"story quest {index + 1}/{arcLength}: requesting (final={isFinal}, targetLevel={targetLevel}, maxGold={maxGold})");
            JsonElement root = CallJson(
                $"story quest {index + 1}", ScriptPrompts.StoryQuestSystem, context, seed + 100 + index * 17,
                QuestMaxTokens, progress, element => ValidateStoryQuestJson(element, index, isFinal));

            JsonElement q = RequireProperty(root, "quest");
            string title = (GetStoryQuestString(root, q, "title") ?? $"Quest {index + 1}").Trim();
            string description = (GetStoryQuestString(root, q, "description") ?? "The company follows the trail.").Trim();
            string defaultTheme = _pack.DungeonThemes[0].Id;
            string rawTheme = (GetStoryQuestString(root, q, "theme_id") ?? "").Trim();
            string themeId = rawTheme.Length > 0 ? rawTheme : defaultTheme;
            if (rawTheme.Length == 0 || !_pack.ThemesById.ContainsKey(themeId))
            {
                Log($"story quest {index + 1}: missing/unknown theme_id '{rawTheme}' — using '{defaultTheme}'");
                themeId = defaultTheme;
            }

            int rawFloors = TryGetStoryQuestField(root, q, "floors", out JsonElement floorsEl)
                ? GetIntValue(floorsEl, 2)
                : 2;
            int floors = Math.Clamp(rawFloors, 1, 4);
            string? bossId = null;
            if (isFinal)
            {
                bossId = GetStoryQuestString(root, q, "boss_id")?.Trim();
                BossDef? boss = bossId is null ? null : _pack.Bosses.FirstOrDefault(b => b.Id == bossId);
                if (boss is null)
                {
                    boss = _pack.Bosses.FirstOrDefault(b => b.ThemeId == themeId) ?? _pack.Bosses[0];
                    Log($"story quest {index + 1}: unknown/missing final boss '{bossId ?? "(none)"}' — using '{boss.Id}'");
                    bossId = boss.Id;
                }

                themeId = boss.ThemeId;
            }

            string baseId = $"q_{Slug(title)}_{index + 1}";
            string questId = baseId;
            int dup = 2;
            while (!usedQuestIds.Add(questId))
            {
                questId = $"{baseId}_{dup++}";
            }

            var flags = new List<FlagDecl>();
            if (TryGetStoryQuestField(root, q, "flags", out JsonElement flagsEl)
                && flagsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement f in flagsEl.EnumerateArray())
                {
                    if (flags.Count >= 4)
                    {
                        break;
                    }

                    if (f.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string name = NormalizeFlagName(GetStringOrNull(f, "name") ?? $"flag_{index + 1}_{flags.Count + 1}", $"flag_{index + 1}_{flags.Count + 1}");
                    string unique = name;
                    int n = 2;
                    while (!flagsUsed.Add(unique))
                    {
                        unique = $"{name}_{n++}";
                    }

                    string purposeText = (GetStringOrNull(f, "purpose") ?? "chest").Trim().ToLowerInvariant();
                    FlagPurpose purpose = purposeText switch
                    {
                        "chest" => FlagPurpose.Chest,
                        "door" => FlagPurpose.Door,
                        "teleport" => FlagPurpose.Teleport,
                        "monster" => FlagPurpose.Monster,
                        _ => FlagPurpose.Chest,
                    };
                    if (purposeText is not ("chest" or "door" or "teleport" or "monster"))
                    {
                        Log($"story quest {index + 1}: unknown flag purpose '{purposeText}' — using chest");
                    }

                    string detail = (GetStringOrNull(f, "detail") ?? "A quest objective.").Trim();
                    flags.Add(new FlagDecl(unique, purpose, detail, null));
                }
            }

            if (flags.Count == 0)
            {
                string fallbackFlag = $"quest_{index + 1}_progress";
                string unique = fallbackFlag;
                int n = 2;
                while (!flagsUsed.Add(unique))
                {
                    unique = $"{fallbackFlag}_{n++}";
                }

                Log($"story quest {index + 1}: no flags produced — adding fallback '{unique}'");
                flags.Add(new FlagDecl(unique, FlagPurpose.Chest, "A quest objective.", null));
            }

            int gold = 0;
            var items = new List<InventoryItem>();
            if (TryGetStoryQuestField(root, q, "reward", out JsonElement rewardEl)
                && rewardEl.ValueKind == JsonValueKind.Object)
            {
                gold = Math.Clamp(GetIntOrDefault(rewardEl, "gold", 0), 0, maxGold);
                if (rewardEl.TryGetProperty("items", out JsonElement itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement it in itemsEl.EnumerateArray())
                    {
                        string? itemId = null;
                        int qty = 1;
                        if (it.ValueKind == JsonValueKind.String)
                        {
                            itemId = it.GetString()!.Trim();
                        }
                        else if (it.ValueKind == JsonValueKind.Object)
                        {
                            itemId = GetStringOrNull(it, "item_id");
                            qty = GetIntOrDefault(it, "qty", 1);
                        }

                        if (!string.IsNullOrEmpty(itemId) && _pack.ItemsById.ContainsKey(itemId))
                        {
                            items.Add(new InventoryItem(itemId, Math.Clamp(qty, 1, 5)));
                        }
                    }
                }
            }

            quests.Add(new Quest(
                Id: questId,
                Title: title,
                Description: description,
                Kind: "story",
                Giver: QuestOps.RulerGiverId,
                Dungeon: $"dg_{themeId}_{index + 1:00}",
                Flags: flags,
                Reward: new QuestReward(gold, items),
                BossId: bossId,
                Status: index == 0 ? "active" : "hidden",
                Visible: index == 0,
                Floors: floors));

            prior.Add($"{title}: {description}");
        }

        return new StoryArcFile(castle.Id, quests);
    }

    private static void ValidateStoryQuestJson(JsonElement root, int index, bool isFinal)
    {
        JsonElement q = RequireProperty(root, "quest");
        if (q.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("quest must be an object");
        }

        RequireString(q, "title");
        RequireString(q, "description");
        // theme_id, floors, flags, reward and boss_id are normalized/repaired
        // during parsing (including when the model hoists them out of `quest`).
    }

    private static bool TryGetStoryQuestField(JsonElement root, JsonElement quest, string name, out JsonElement value)
    {
        if (quest.ValueKind == JsonValueKind.Object && quest.TryGetProperty(name, out value))
        {
            return true;
        }

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static string? GetStoryQuestString(JsonElement root, JsonElement quest, string name)
    {
        if (!TryGetStoryQuestField(root, quest, name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    // ==================================================================
    // Phase 3b — main state machine
    // ==================================================================

    private IReadOnlyList<ScriptState> GenerateStateMachine(
        CampaignGenerationRequest req,
        string outline,
        StoryArcFile arc,
        long seed,
        Action<string>? progress)
    {
        string context = ScriptPrompts.WithLanguageDirective(
            ScriptPrompts.StateMachineContext(outline, arc, _pack), req.Language);
        var questIds = arc.Quests.Select(q => q.Id).ToHashSet(StringComparer.Ordinal);

        JsonElement root = CallJson(
            "state machine", ScriptPrompts.StateMachineSystem, context, seed + 17, StateMachineMaxTokens, progress,
            element => ValidateStateMachineJson(element));

        // Two-pass parse: normalize state ids (models sometimes include
        // apostrophes/punctuation) and map transition targets to them.
        var idMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        var rawActions = new List<(string Id, string Title, string QuestId, bool IsEnding,
            List<(string RawTo, List<string> WhenAll, List<string> WhenNot)> Transitions)>();

        foreach (JsonElement s in RequireProperty(root, "states").EnumerateArray())
        {
            string rawId = RequireString(s, "id").Trim();
            if (!idMap.TryGetValue(rawId, out string? id))
            {
                id = NormalizeFlagName(rawId, $"state_{rawActions.Count + 1}");
                if (!usedIds.Add(id))
                {
                    string baseId = id;
                    int n = 2;
                    while (!usedIds.Add(id = $"{baseId}_{n++}")) { }
                }

                idMap[rawId] = id;
            }
            else
            {
                Log($"state machine: duplicate raw state id '{rawId}' — skipping later duplicate");
                continue;
            }

            string title = (GetStringOrNull(s, "title") ?? id).Trim();
            if (title.Length == 0) title = id;
            string rawQuestId = GetStringOrNull(s, "quest_id")?.Trim() ?? "";
            string questId = "";
            if (rawQuestId.Length > 0)
            {
                questId = ResolveStoryQuestId(rawQuestId, arc);
                if (questId.Length == 0)
                {
                    Log($"state machine: state '{id}' unknown quest_id '{rawQuestId}' — clearing");
                }
                else if (!string.Equals(questId, rawQuestId, StringComparison.Ordinal))
                {
                    Log($"state machine: state '{id}' quest_id '{rawQuestId}' resolved to '{questId}'");
                }
            }

            bool isEnding = s.TryGetProperty("is_ending", out JsonElement ending)
                && ending.ValueKind == JsonValueKind.True;
            var transitions = new List<(string, List<string>, List<string>)>();
            if (s.TryGetProperty("transitions", out JsonElement transEl) && transEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement t in transEl.EnumerateArray())
                {
                    if (t.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string? to = GetStringOrNull(t, "to");
                    if (string.IsNullOrWhiteSpace(to))
                    {
                        continue;
                    }

                    transitions.Add((
                        to.Trim(),
                        ReadStringList(t, "when_all"),
                        ReadStringList(t, "when_not")));
                }
            }

            rawActions.Add((id, title, questId, isEnding, transitions));
        }

        var states = new List<ScriptState>();
        foreach (var raw in rawActions)
        {
            var transitions = new List<ScriptTransition>();
            foreach (var t in raw.Transitions)
            {
                string to = idMap.TryGetValue(t.RawTo, out string? mapped) ? mapped : t.RawTo;
                transitions.Add(new ScriptTransition(
                    to,
                    t.WhenAll.Select(x => NormalizeFlagName(x, x)).ToList(),
                    t.WhenNot.Select(x => NormalizeFlagName(x, x)).ToList()));
            }

            states.Add(new ScriptState(raw.Id, raw.Title, raw.QuestId, transitions, [], raw.IsEnding));
        }

        return NormalizeStateMachine(states, arc);
    }

    private static void ValidateStateMachineJson(JsonElement root)
    {
        JsonElement statesEl = RequireProperty(root, "states");
        if (statesEl.ValueKind != JsonValueKind.Array || statesEl.GetArrayLength() == 0)
        {
            throw new FormatException("states must be a non-empty array");
        }

        bool hasUsableState = false;
        foreach (JsonElement s in statesEl.EnumerateArray())
        {
            if (s.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            // Titles, ending flags, transition targets and missing story
            // states are normalized during parsing; only a usable state id is
            // required here (an empty transition `to` is dropped later).
            JsonElement id = RequireProperty(s, "id");
            if (id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString()))
            {
                throw new FormatException("property 'id' must be a non-empty string");
            }

            hasUsableState = true;
        }

        if (!hasUsableState)
        {
            throw new FormatException("states must contain at least one object with an id");
        }
    }

    private sealed class MachineStateBuild
    {
        public required string Id { get; init; }
        public required string Title { get; set; }
        public required string QuestId { get; init; }
        public bool IsEnding { get; init; }
        public List<ScriptTransition> Transitions { get; } = [];
    }

    /// <summary>
    /// Repairs a model-authored state machine into a playable one: ensures an
    /// ending state exists, every story quest has a state and a progress
    /// transition, the first state is story quest 1, and transition
    /// conditions only reference known story flags. Missing story quests are
    /// inserted into the chain instead of aborting generation.
    /// </summary>
    private IReadOnlyList<ScriptState> NormalizeStateMachine(
        IReadOnlyList<ScriptState> rawStates, StoryArcFile arc)
    {
        var questIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < arc.Quests.Count; i++)
        {
            questIndex[arc.Quests[i].Id] = i;
        }

        var knownFlags = arc.Quests.SelectMany(q => q.Flags).Select(f => f.Name)
            .ToHashSet(StringComparer.Ordinal);
        var ids = new HashSet<string>(rawStates.Select(s => s.Id), StringComparer.Ordinal);

        var builds = new List<MachineStateBuild>(rawStates.Count + 2);
        foreach (ScriptState source in rawStates)
        {
            string questId = source.QuestId is not null && questIndex.ContainsKey(source.QuestId)
                ? source.QuestId
                : "";
            if (source.IsEnding && questId.Length > 0)
            {
                Log($"normalize: ending state '{source.Id}' carried quest_id '{questId}' — clearing so the quest gets its own state");
                questId = "";
            }

            var state = new MachineStateBuild
            {
                Id = source.Id,
                Title = source.Title,
                QuestId = questId,
                IsEnding = source.IsEnding,
            };

            foreach (ScriptTransition transition in source.Transitions ?? [])
            {
                if (!ids.Contains(transition.To))
                {
                    Log($"normalize: dropping transition {source.Id} -> {transition.To} (unknown target state)");
                    continue;
                }

                List<string> whenAll = (transition.WhenAll ?? [])
                    .Where(knownFlags.Contains).Distinct(StringComparer.Ordinal).ToList();
                List<string> whenNot = (transition.WhenNot ?? [])
                    .Where(knownFlags.Contains).Distinct(StringComparer.Ordinal).ToList();
                // Drop transitions whose required flags don't exist (never fire)
                // and unconditional transitions (would skip gameplay).
                if ((transition.WhenAll ?? []).Any(f => !knownFlags.Contains(f)))
                {
                    Log($"normalize: dropping transition {source.Id} -> {transition.To} (unknown when_all flags: {string.Join(",", (transition.WhenAll ?? []).Where(f => !knownFlags.Contains(f)))})");
                    continue;
                }

                if (whenAll.Count == 0 && whenNot.Count == 0)
                {
                    Log($"normalize: dropping unconditional transition {source.Id} -> {transition.To}");
                    continue;
                }

                state.Transitions.Add(new ScriptTransition(transition.To, whenAll, whenNot));
            }

            builds.Add(state);
        }

        // Normalize story-progress transitions: if a story-quest state has a
        // transition to a later story state / ending, its when_all must contain
        // every flag of the current quest (add missing ones).
        foreach (MachineStateBuild state in builds)
        {
            if (!questIndex.TryGetValue(state.QuestId, out int currentQuestIndex))
            {
                continue;
            }

            List<string> questFlags = QuestFlagNames(arc.Quests[currentQuestIndex]);
            for (int t = 0; t < state.Transitions.Count; t++)
            {
                ScriptTransition transition = state.Transitions[t];
                MachineStateBuild? target = builds.FirstOrDefault(x => x.Id == transition.To);
                if (target is null)
                {
                    continue;
                }

                int targetQuestIndex = target.IsEnding
                    ? int.MaxValue
                    : questIndex.TryGetValue(target.QuestId, out int tqi) ? tqi : -1;
                if (targetQuestIndex <= currentQuestIndex)
                {
                    continue;
                }

                List<string> whenAll = transition.WhenAll?.ToList() ?? [];
                if (whenAll.Any(f => !questFlags.Contains(f)))
                {
                    Log($"normalize: dropping progress transition {state.Id} -> {transition.To} (uses flags outside current quest)");
                    state.Transitions.RemoveAt(t--);
                    continue;
                }

                List<string> missing = questFlags.Where(f => !whenAll.Contains(f)).ToList();
                if (missing.Count > 0)
                {
                    Log($"normalize: augmenting progress transition {state.Id} -> {transition.To} with missing quest flags [{string.Join(",", missing)}]");
                    whenAll.AddRange(missing);
                    state.Transitions[t] = transition with { WhenAll = whenAll };
                }
            }
        }

        if (builds.Count == 0)
        {
            builds.Add(new MachineStateBuild
            {
                Id = MakeUniqueStateId(ids, "state_1"),
                Title = arc.Quests[0].Title,
                QuestId = arc.Quests[0].Id,
            });
        }

        // Ensure an ending state exists.
        if (!builds.Any(s => s.IsEnding))
        {
            string endingId = MakeUniqueStateId(ids, "ending");
            Log($"normalize: model omitted ending state — appending '{endingId}'");
            builds.Add(new MachineStateBuild
            {
                Id = endingId,
                Title = "The chronicle ends",
                QuestId = "",
                IsEnding = true,
            });
        }

        // Ensure every story quest has a state; insert missing ones into the chain.
        for (int k = 0; k < arc.Quests.Count; k++)
        {
            Quest quest = arc.Quests[k];
            if (builds.Any(s => s.QuestId == quest.Id))
            {
                continue;
            }

            int successorIdx = builds.FindIndex(s =>
                s.IsEnding || (questIndex.TryGetValue(s.QuestId, out int qi) && qi > k));
            if (successorIdx < 0)
            {
                successorIdx = builds.FindIndex(s => s.IsEnding);
            }

            int insertPos = successorIdx >= 0 ? successorIdx : builds.Count;

            int predecessorIdx = -1;
            for (int i = insertPos - 1; i >= 0; i--)
            {
                if (questIndex.TryGetValue(builds[i].QuestId, out int pi) && pi < k)
                {
                    predecessorIdx = i;
                    break;
                }
            }

            string newId = MakeUniqueStateId(ids, $"state_{k + 1}");
            Log($"normalize: story quest {k + 1}/{arc.Quests.Count} '{quest.Id}' missing from model states — inserting '{newId}' at index {insertPos}");
            var inserted = new MachineStateBuild
            {
                Id = newId,
                Title = quest.Title,
                QuestId = quest.Id,
            };

            if (successorIdx >= 0)
            {
                string successorId = builds[successorIdx].Id;
                inserted.Transitions.Add(new ScriptTransition(
                    successorId, QuestFlagNames(quest), []));
            }

            if (predecessorIdx >= 0)
            {
                MachineStateBuild predecessor = builds[predecessorIdx];
                int predecessorQuest = questIndex[predecessor.QuestId];
                bool redirected = false;
                for (int t = 0; t < predecessor.Transitions.Count; t++)
                {
                    ScriptTransition transition = predecessor.Transitions[t];
                    MachineStateBuild? target = builds.FirstOrDefault(s => s.Id == transition.To);
                    if (target is null)
                    {
                        continue;
                    }

                    int targetQuest = target.IsEnding
                        ? int.MaxValue
                        : questIndex.TryGetValue(target.QuestId, out int tqi) ? tqi : -1;
                    if (targetQuest > k)
                    {
                        predecessor.Transitions[t] = transition with { To = newId };
                        redirected = true;
                    }
                }

                if (!redirected)
                {
                    predecessor.Transitions.Add(new ScriptTransition(
                        newId, QuestFlagNames(arc.Quests[predecessorQuest]), []));
                }
            }

            builds.Insert(insertPos, inserted);
        }

        // The campaign must start on story quest 1.
        int firstQuestState = builds.FindIndex(s => s.QuestId == arc.Quests[0].Id);
        if (firstQuestState > 0)
        {
            MachineStateBuild first = builds[firstQuestState];
            Log($"normalize: moving story quest 1 state '{first.Id}' from index {firstQuestState} to index 0");
            builds.RemoveAt(firstQuestState);
            builds.Insert(0, first);
        }

        // Every story-quest state must have a way to progress to the next
        // chapter (or the ending); add a canonical flag transition if missing.
        for (int k = 0; k < arc.Quests.Count; k++)
        {
            Quest quest = arc.Quests[k];
            string? nextId = k + 1 < arc.Quests.Count
                ? builds.FirstOrDefault(s => s.QuestId == arc.Quests[k + 1].Id)?.Id
                : builds.FirstOrDefault(s => s.IsEnding)?.Id;

            foreach (MachineStateBuild state in builds.Where(s => s.QuestId == quest.Id))
            {
                bool hasProgress = state.Transitions.Any(t =>
                {
                    MachineStateBuild? target = builds.FirstOrDefault(s => s.Id == t.To);
                    if (target is null)
                    {
                        return false;
                    }

                    if (target.IsEnding)
                    {
                        return true;
                    }

                    return questIndex.TryGetValue(target.QuestId, out int ti) && ti > k;
                });

                if (!hasProgress && nextId is not null)
                {
                    Log($"normalize: adding canonical progress transition {state.Id} -> {nextId} on flags [{string.Join(",", QuestFlagNames(quest))}]");
                    state.Transitions.Add(new ScriptTransition(nextId, QuestFlagNames(quest), []));
                }
            }
        }

        // Ending states are terminal.
        foreach (MachineStateBuild ending in builds.Where(s => s.IsEnding))
        {
            ending.Transitions.Clear();
        }

        return builds.Select(s => new ScriptState(
            s.Id, s.Title, s.QuestId, s.Transitions.ToList(), [], s.IsEnding)).ToList();
    }

    private static List<string> QuestFlagNames(Quest quest) =>
        quest.Flags.Select(f => f.Name).Distinct(StringComparer.Ordinal).ToList();

    private static string MakeUniqueStateId(HashSet<string> used, string baseId)
    {
        string candidate = baseId;
        int suffix = 2;
        while (!used.Add(candidate))
        {
            candidate = $"{baseId}_{suffix++}";
        }

        return candidate;
    }

    // ==================================================================
    // Phase 4 — dialogue for each state / NPC
    // ==================================================================

    private IReadOnlyList<ScriptState> GenerateMainDialogues(
        CampaignGenerationRequest req,
        string outline,
        IReadOnlyList<ScriptNpc> npcs,
        StoryArcFile arc,
        IReadOnlyList<ScriptState> states,
        long seed,
        Action<string>? progress)
    {
        var result = new List<ScriptState>(states.Count);

        for (int i = 0; i < states.Count; i++)
        {
            ScriptState state = states[i];
            Quest? quest = arc.Quests.FirstOrDefault(q => q.Id == state.QuestId);
            List<ScriptState> previousStates = states.Take(i).ToList();
            Log($"dialogue state {i + 1}/{states.Count}: id={state.Id} quest={state.QuestId} title=\"{state.Title}\" npcs={_pack.Npcs.Count}");
            var dialogues = new List<ScriptDialogue>(_pack.Npcs.Count);

            for (int ni = 0; ni < _pack.Npcs.Count; ni++)
            {
                NpcDef npcDef = _pack.Npcs[ni];
                ScriptNpc scriptNpc = npcs.FirstOrDefault(n => n.Id == npcDef.Id)
                    ?? new ScriptNpc(npcDef.Id, npcDef.Persona);
                string context = ScriptPrompts.WithLanguageDirective(
                    ScriptPrompts.StateNpcDialogueContext(
                        outline, scriptNpc, state, quest, previousStates, arc, i, states.Count, _pack),
                    req.Language);
                string phase = $"dialogue for state '{state.Id}' npc '{npcDef.Id}'";
                DialogueReply reply = CallDialogue(
                    phase,
                    ScriptPrompts.StateNpcDialogueSystem,
                    context,
                    seed + 300 + i * 23 + ni * 101,
                    DialogueMaxTokens,
                    progress);
                dialogues.Add(new ScriptDialogue(npcDef.Id, reply.Paragraphs, [], [], reply.Events));
            }

            result.Add(state with { Dialogues = dialogues });
        }

        return result;
    }

    private void ValidateDialogueMap(JsonElement root, string property, IReadOnlyList<string> requiredIds)
    {
        JsonElement arr = RequireProperty(root, property);
        if (arr.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException($"{property} must be an array");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string? rawId = GetStringOrNull(item, "npc_id");
            string? id = rawId is null ? null : ResolveNpcId(rawId);
            if (id is null)
            {
                Log($"dialogue map: ignoring entry with unknown npc_id '{rawId ?? "(missing)"}'");
                continue;
            }

            if (!requiredIds.Contains(id))
            {
                continue;
            }

            if (!seen.Add(id))
            {
                Log($"dialogue map: ignoring duplicate entry for '{id}'");
                continue;
            }

            if (ReadDialogueParagraphs(item).Count == 0)
            {
                throw new FormatException($"empty paragraphs for '{id}'");
            }
        }

        foreach (string id in requiredIds)
        {
            if (!seen.Contains(id))
            {
                throw new FormatException($"missing dialogue for '{id}'");
            }
        }
    }

    // ==================================================================
    // Phase 5 — side quests
    // ==================================================================

    private SideQuestScript GenerateSideQuest(
        CampaignGenerationRequest req,
        string outline,
        IReadOnlyList<ScriptNpc> npcs,
        StoryArcFile arc,
        IReadOnlyList<ScriptState> mainStates,
        HashSet<string> flagsUsed,
        HashSet<string> sideQuestIds,
        int sideIndex,
        long seed,
        Action<string>? progress)
    {
        string context = ScriptPrompts.WithLanguageDirective(
            ScriptPrompts.SideQuestStructureContext(
                outline, npcs, arc, mainStates, flagsUsed, sideIndex, _pack),
            req.Language);
        string phase = $"side quest {sideIndex + 1} structure";
        Log($"{phase}: requesting");
        JsonElement root = CallJson(
            phase, ScriptPrompts.SideQuestStructureSystem, context, seed + 700 + sideIndex * 37,
            SideQuestStructureMaxTokens, progress, element =>
                ValidateSideQuestStructure(element, arc, mainStates, flagsUsed, _pack));

        JsonElement sq = RequireProperty(root, "side_quest");
        string title = (GetSideQuestString(root, sq, "title") ?? $"Side Quest {sideIndex + 1}").Trim();
        if (title.Length == 0) title = $"Side Quest {sideIndex + 1}";
        string description = (GetSideQuestString(root, sq, "description") ?? "A side quest.").Trim();
        if (description.Length == 0) description = "A side quest.";
        string rawGiver = GetSideQuestString(root, sq, "giver") ?? "";
        string giver = ResolveNpcId(rawGiver) ?? _pack.Npcs[0].Id;
        if (ResolveNpcId(rawGiver) is null)
        {
            Log($"side quest {sideIndex + 1}: invalid/missing giver '{rawGiver}' — falling back to '{giver}'");
        }

        string availableFrom = GetSideQuestString(root, sq, "available_from_state") ?? mainStates[0].Id;
        if (!mainStates.Any(s => s.Id == availableFrom))
        {
            Log($"side quest {sideIndex + 1}: available_from_state '{availableFrom}' is not a main state — using '{mainStates[0].Id}'");
            availableFrom = mainStates[0].Id;
        }

        string idBase = $"sq_{Slug(title)}_{sideIndex + 1}";
        string sideId = idBase;
        int dup = 2;
        while (!sideQuestIds.Add(sideId))
        {
            sideId = $"{idBase}_{dup++}";
        }

        // Reward: tolerate items as strings or {item_id, qty} objects.
        int gold = 0;
        var rewardItems = new List<InventoryItem>();
        if (TryGetSideQuestField(root, sq, "reward", out JsonElement rewardEl) && rewardEl.ValueKind == JsonValueKind.Object)
        {
            gold = Math.Clamp(GetIntOrDefault(rewardEl, "gold", 0), 0, 120);
            if (rewardEl.TryGetProperty("items", out JsonElement ri) && ri.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement it in ri.EnumerateArray())
                {
                    string? itemId = null;
                    int qty = 1;
                    if (it.ValueKind == JsonValueKind.String)
                    {
                        itemId = it.GetString()!.Trim();
                    }
                    else if (it.ValueKind == JsonValueKind.Object)
                    {
                        itemId = GetStringOrNull(it, "item_id");
                        qty = GetIntOrDefault(it, "qty", 1);
                    }

                    if (!string.IsNullOrEmpty(itemId) && _pack.ItemsById.ContainsKey(itemId))
                    {
                        rewardItems.Add(new InventoryItem(itemId, Math.Clamp(qty, 1, 3)));
                    }
                    else if (!string.IsNullOrEmpty(itemId))
                    {
                        Log($"side quest {sideIndex + 1}: dropping unknown reward item '{itemId}'");
                    }
                }
            }
        }

        // Dungeons + flags. Keep mutable lists so referenced-but-undeclared
        // transition flags can be synthesized into the first dungeon.
        var dungeonDrafts = new List<DungeonDraft>();
        var flagRename = new Dictionary<string, string>(StringComparer.Ordinal);
        var sideFlagNames = new HashSet<string>(StringComparer.Ordinal);
        string defaultTheme = _pack.DungeonThemes[0].Id;

        if (TryGetSideQuestField(root, sq, "dungeons", out JsonElement dungeonsEl) && dungeonsEl.ValueKind == JsonValueKind.Array)
        {
            int dIndex = 0;
            foreach (JsonElement d in dungeonsEl.EnumerateArray())
            {
                dIndex++;
                if (d.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string refRaw = GetStringOrNull(d, "ref") ?? $"dungeon_{dIndex}";
                string dungeonRef = NormalizeFlagName(refRaw, $"dungeon_{dIndex}");
                if (dungeonDrafts.Any(x => x.Ref == dungeonRef))
                {
                    dungeonRef = $"{dungeonRef}_{dIndex}";
                }

                string themeId = GetStringOrNull(d, "theme_id") ?? defaultTheme;
                if (!_pack.ThemesById.ContainsKey(themeId))
                {
                    Log($"side quest {sideIndex + 1}: unknown theme '{themeId}' — using '{defaultTheme}'");
                    themeId = defaultTheme;
                }

                int floors = Math.Clamp(GetIntOrDefault(d, "floors", 2), 1, 4);
                var flags = new List<FlagDecl>();
                if (d.TryGetProperty("flags", out JsonElement fe) && fe.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement f in fe.EnumerateArray())
                    {
                        if (f.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        string original = (GetStringOrNull(f, "name") ?? $"flag_{dIndex}_{flags.Count + 1}").Trim();
                        string name = NormalizeFlagName(original, $"sq{sideIndex + 1}_flag_{flags.Count + 1}");
                        string unique = name;
                        int n = 2;
                        while (!flagsUsed.Add(unique) || !sideFlagNames.Add(unique))
                        {
                            unique = $"sq{sideIndex + 1}_{name}_{n++}";
                        }

                        if (!string.Equals(original, unique, StringComparison.Ordinal))
                        {
                            flagRename[original] = unique;
                            Log($"side quest {sideIndex + 1}: flag '{original}' renamed to '{unique}'");
                        }

                        string purposeText = (GetStringOrNull(f, "purpose") ?? "chest").Trim().ToLowerInvariant();
                        FlagPurpose purpose = purposeText switch
                        {
                            "chest" => FlagPurpose.Chest,
                            "door" => FlagPurpose.Door,
                            "teleport" => FlagPurpose.Teleport,
                            "monster" => FlagPurpose.Monster,
                            "poi" => FlagPurpose.Poi,
                            _ => FlagPurpose.Chest,
                        };
                        string? encounter = null;
                        if (purpose == FlagPurpose.Poi && f.TryGetProperty("encounter", out JsonElement enc)
                            && enc.ValueKind == JsonValueKind.String)
                        {
                            string encText = enc.GetString()!.Trim();
                            if (AllowedEncountersForTheme(themeId).Contains(encText))
                            {
                                encounter = encText;
                            }
                        }

                        flags.Add(new FlagDecl(unique, purpose, GetStringOrNull(f, "detail") ?? "A side-quest objective.", encounter));
                    }
                }

                dungeonDrafts.Add(new DungeonDraft(dungeonRef, themeId, floors, flags));
            }
        }

        if (dungeonDrafts.Count == 0)
        {
            Log($"side quest {sideIndex + 1}: no usable dungeons — creating a default one");
            dungeonDrafts.Add(new DungeonDraft("dungeon_a", defaultTheme, 1, []));
        }

        // States (array, or object map keyed by state id).
        var stateDrafts = new List<StateDraft>();
        var stateIdMap = new Dictionary<string, string>(StringComparer.Ordinal);
        if (TryGetSideQuestField(root, sq, "states", out JsonElement statesEl))
        {
            var stateEntries = new List<(string? ImpliedId, JsonElement Value)>();
            if (statesEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in statesEl.EnumerateArray())
                {
                    stateEntries.Add((null, item));
                }
            }
            else if (statesEl.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty prop in statesEl.EnumerateObject())
                {
                    stateEntries.Add((prop.Name, prop.Value));
                }
            }
            else
            {
                Log($"side quest {sideIndex + 1}: states has unsupported kind {statesEl.ValueKind} — side_quest keys=[{ObjectKeys(sq)}], root keys=[{ObjectKeys(root)}]");
            }

            int sIndex = 0;
            foreach ((string? impliedId, JsonElement s) in stateEntries)
            {
                sIndex++;
                if (s.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string rawId = GetStringOrNull(s, "id") ?? impliedId ?? $"state_{sIndex}";
                string sid = NormalizeFlagName(rawId, $"state_{sIndex}");
                if (stateDrafts.Any(x => x.Id == sid))
                {
                    Log($"side quest {sideIndex + 1}: duplicate state id '{sid}' — skipping duplicate entry");
                    stateIdMap[rawId] = sid;
                    continue;
                }

                string stitle = GetStringOrNull(s, "title") ?? sid;
                string objective = GetStringOrNull(s, "objective") ?? "Advance the side quest.";
                string? dungeonRef = GetStringOrNull(s, "dungeon_ref");
                if (!string.IsNullOrEmpty(dungeonRef) && !dungeonDrafts.Any(d => d.Ref == dungeonRef))
                {
                    Log($"side quest {sideIndex + 1}: state '{sid}' references unknown dungeon_ref '{dungeonRef}' — clearing it");
                    dungeonRef = null;
                }

                string? rawSpeaker = GetStringOrNull(s, "speaker");
                string? speaker = rawSpeaker is null ? giver : (ResolveNpcId(rawSpeaker) ?? giver);
                bool complete = s.TryGetProperty("complete", out JsonElement ce) && ce.ValueKind == JsonValueKind.True;
                string? nextState = GetStringOrNull(s, "next_state");
                var transitions = new List<ScriptTransition>();
                if (s.TryGetProperty("transitions", out JsonElement te) && te.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement t in te.EnumerateArray())
                    {
                        if (t.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        string? to = GetStringOrNull(t, "to");
                        if (string.IsNullOrEmpty(to))
                        {
                            continue;
                        }

                        transitions.Add(new ScriptTransition(
                            to.Trim(),
                            ReadStringList(t, "when_all"),
                            ReadStringList(t, "when_not")));
                    }
                }

                stateDrafts.Add(new StateDraft(sid, stitle, objective, dungeonRef, speaker, complete, nextState, transitions));
                stateIdMap[rawId] = sid;
            }

            if (stateDrafts.Count == 0)
            {
                Log($"side quest {sideIndex + 1}: states produced no usable entries — side_quest keys=[{ObjectKeys(sq)}], root keys=[{ObjectKeys(root)}]");
            }
        }
        else
        {
            Log($"side quest {sideIndex + 1}: missing states property — side_quest keys=[{ObjectKeys(sq)}], root keys=[{ObjectKeys(root)}]");
        }

        if (stateDrafts.Count == 0)
        {
            Log($"side quest {sideIndex + 1}: no usable states — creating default offer/objective/complete states");
            string? declaredFlag = dungeonDrafts
                .SelectMany(d => d.Flags)
                .Select(f => f.Name)
                .FirstOrDefault();
            string progressFlag = declaredFlag
                ?? EnsureSynthesizedFlag("sidequest_progress", sideIndex + 1, dungeonDrafts, flagsUsed, sideFlagNames);
            stateDrafts.Add(new StateDraft("available", title, description, null, giver, false, null, []));
            stateDrafts.Add(new StateDraft("objective", "Objective", "Complete the side-quest objective.",
                dungeonDrafts[0].Ref, giver, false, null,
                [new ScriptTransition("done", [progressFlag], [])]));
            stateDrafts.Add(new StateDraft("done", "Complete", "Return for your reward.", null, giver, true, null, []));
        }
        else if (stateDrafts.Count == 1)
        {
            var existingIds = stateDrafts.Select(st => st.Id).ToHashSet(StringComparer.Ordinal);
            if (stateDrafts[0].Complete)
            {
                string offerId = MakeUniqueStateId(existingIds, "available");
                stateDrafts.Insert(0, new StateDraft(offerId, title, description, null, giver, false, null, []));
                Log($"side quest {sideIndex + 1}: only state was complete — inserted offer state '{offerId}'");
            }
            else
            {
                string doneId = MakeUniqueStateId(existingIds, "done");
                stateDrafts.Add(new StateDraft(doneId, "Complete", "Return for your reward.", null, giver, true, null, []));
            }
        }

        // Repair a quest whose states never reference its dungeon (e.g. only
        // offer + complete): without an objective state the dungeon/POI can
        // never be required before completion.
        if (!stateDrafts.Any(st => !string.IsNullOrEmpty(st.DungeonRef)) && stateDrafts.Count >= 2)
        {
            DungeonDraft firstDungeon = dungeonDrafts[0];
            string progressFlag = firstDungeon.Flags.FirstOrDefault()?.Name
                ?? EnsureSynthesizedFlag("sidequest_progress", sideIndex + 1, dungeonDrafts, flagsUsed, sideFlagNames);
            var usedStateIds = stateDrafts.Select(st => st.Id).ToHashSet(StringComparer.Ordinal);
            string objectiveId = MakeUniqueStateId(usedStateIds, "objective");
            string afterObjective = stateDrafts[1].Id;
            StateDraft objective = new(
                objectiveId,
                "Objective",
                string.IsNullOrWhiteSpace(description) ? "Complete the side-quest objective." : description,
                firstDungeon.Ref,
                giver,
                false,
                null,
                [new ScriptTransition(afterObjective, [progressFlag], [])]);
            stateDrafts.Insert(1, objective);
            Log($"side quest {sideIndex + 1}: no state referenced a dungeon — inserted objective state '{objectiveId}' (dungeon '{firstDungeon.Ref}', flag '{progressFlag}')");
        }

        var stateIds = stateDrafts.Select(st => st.Id).ToHashSet(StringComparer.Ordinal);
        // Resolve/filter state references and synthesize undeclared flags.
        foreach (StateDraft state in stateDrafts)
        {
            if (!string.IsNullOrEmpty(state.NextState))
            {
                string? resolvedNext = ResolveNormalizedStateRef(state.NextState, stateIdMap, stateIds);
                if (resolvedNext is null)
                {
                    Log($"side quest {sideIndex + 1}: state '{state.Id}' next_state '{state.NextState}' unknown — clearing");
                    state.NextState = null;
                }
                else
                {
                    state.NextState = resolvedNext;
                }
            }

            for (int t = 0; t < state.Transitions.Count; t++)
            {
                ScriptTransition tr = state.Transitions[t];
                string? resolvedTo = ResolveNormalizedStateRef(tr.To, stateIdMap, stateIds);
                if (resolvedTo is null)
                {
                    Log($"side quest {sideIndex + 1}: dropping transition {state.Id} -> {tr.To} (unknown state)");
                    state.Transitions.RemoveAt(t--);
                    continue;
                }

                List<string> whenAll = ResolveConditionFlags(tr.WhenAll, flagRename, sideFlagNames, flagsUsed, dungeonDrafts, sideIndex + 1);
                List<string> whenNot = ResolveConditionFlags(tr.WhenNot, flagRename, sideFlagNames, flagsUsed, dungeonDrafts, sideIndex + 1);
                if (whenAll.Count == 0 && whenNot.Count == 0)
                {
                    Log($"side quest {sideIndex + 1}: dropping unconditional transition {state.Id} -> {resolvedTo}");
                    state.Transitions.RemoveAt(t--);
                    continue;
                }

                state.Transitions[t] = new ScriptTransition(resolvedTo, whenAll, whenNot);
            }
        }

        if (!stateDrafts.Skip(1).Any(st => st.Complete))
        {
            Log($"side quest {sideIndex + 1}: no active completion state — marking '{stateDrafts[^1].Id}' complete");
            stateDrafts[^1].Complete = true;
        }

        // Repair unreachable non-offer states: prune transitions that cannot
        // reach a completion state and wire a fallback progress transition.
        var completeIds = stateDrafts
            .Skip(1)
            .Where(st => st.Complete)
            .Select(st => st.Id)
            .ToHashSet(StringComparer.Ordinal);

        var reachable = new HashSet<string>(completeIds, StringComparer.Ordinal);
        MarkReachablePredecessors(stateDrafts, reachable);
        for (int i = stateDrafts.Count - 2; i >= 1; i--)
        {
            StateDraft st = stateDrafts[i];
            if (reachable.Contains(st.Id))
            {
                continue;
            }

            int pruned = st.Transitions.RemoveAll(t => !reachable.Contains(t.To));
            if (!string.IsNullOrEmpty(st.NextState) && !reachable.Contains(st.NextState))
            {
                st.NextState = null;
            }

            StateDraft? target = stateDrafts.Skip(i + 1).FirstOrDefault(x => reachable.Contains(x.Id));
            target ??= stateDrafts[^1];
            string flag = ProgressFlagForState(st, dungeonDrafts, sideIndex + 1, flagsUsed, sideFlagNames);
            st.Transitions.Add(new ScriptTransition(target.Id, [flag], []));
            Log($"side quest {sideIndex + 1}: state '{st.Id}' could not reach completion (dropped {pruned} transition(s)) — wiring transition to '{target.Id}' on flag '{flag}'");
            reachable.Add(st.Id);
            MarkReachablePredecessors(stateDrafts, reachable);
        }

        var rawStates = stateDrafts
            .Select(st => (st.Id, st.Title, st.Objective, st.DungeonRef, st.Speaker, st.Complete, st.NextState, st.Transitions))
            .ToList();

        List<SideQuestDungeon> dungeons = dungeonDrafts
            .Select(d => new SideQuestDungeon(d.Ref, d.ThemeId, d.Floors, d.Flags.ToList(), null))
            .ToList();

        // Phase 5b — raw-text dialogue with optional fenced JSON system events:
        // one call per side-quest state and per POI, feeding the previous states,
        // the current state and the speaker's persona (no JSON wrapper).
        var sideAllowedFlags = dungeons.SelectMany(d => d.Flags)
            .Select(f => f.Name)
            .ToList();
        foreach (var raw in rawStates)
        {
            foreach (ScriptTransition transition in raw.Transitions)
            {
                foreach (string flag in transition.WhenAll ?? [])
                {
                    if (!sideAllowedFlags.Contains(flag, StringComparer.Ordinal))
                    {
                        sideAllowedFlags.Add(flag);
                    }
                }
            }
        }

        var dialogueByState = new Dictionary<string, DialogueReply>(StringComparer.Ordinal);
        for (int si = 0; si < rawStates.Count; si++)
        {
            var st = rawStates[si];
            string statePhase = $"side quest {sideIndex + 1} state {si + 1}/{rawStates.Count} dialogue";
            Log($"{statePhase}: requesting state_id={st.Id} speaker={st.Speaker ?? "(none)"}");
            string speakerId = st.Speaker ?? giver;
            ScriptNpc speakerNpc = npcs.FirstOrDefault(n => n.Id == speakerId)
                ?? new ScriptNpc(speakerId, _pack.NpcById(speakerId)?.Persona ?? "");
            List<(string Id, string Title, string Objective, string? Speaker)> previousSideStates =
                rawStates.Take(si).Select(p => (p.Id, p.Title, p.Objective, p.Speaker)).ToList();
            string stateContext = ScriptPrompts.WithLanguageDirective(
                ScriptPrompts.SideQuestStateDialogueContext(
                    outline, speakerNpc, title, description, giver,
                    previousSideStates, st.Id, st.Title, st.Objective, st.DungeonRef,
                    st.Complete, st.NextState, st.Transitions, sideAllowedFlags, _pack),
                req.Language);
            dialogueByState[st.Id] = CallDialogue(
                statePhase,
                ScriptPrompts.SideQuestStateDialogueSystem,
                stateContext,
                seed + 900 + sideIndex * 41 + si * 7,
                SideQuestDialogueMaxTokens,
                progress);
        }

        var poiReplies = new Dictionary<string, DialogueReply>(StringComparer.Ordinal);
        var poiFlagsList = dungeons.SelectMany(d => d.Flags)
            .Where(f => f.Purpose == FlagPurpose.Poi)
            .ToList();
        List<(string Id, string Title)> sideStatesSummary = rawStates
            .Select(s => (s.Id, s.Title))
            .ToList();
        for (int pi = 0; pi < poiFlagsList.Count; pi++)
        {
            FlagDecl flag = poiFlagsList[pi];
            string poiPhase = $"side quest {sideIndex + 1} poi {pi + 1}/{poiFlagsList.Count} dialogue";
            Log($"{poiPhase}: requesting flag={flag.Name}");
            string poiContext = ScriptPrompts.WithLanguageDirective(
                ScriptPrompts.SideQuestPoiDialogueContext(
                    outline, title, description, sideStatesSummary, flag.Name, flag.Detail,
                    flag.Encounter, sideAllowedFlags, _pack),
                req.Language);
            poiReplies[flag.Name] = CallDialogue(
                poiPhase,
                ScriptPrompts.SideQuestPoiDialogueSystem,
                poiContext,
                seed + 1300 + sideIndex * 53 + pi * 11,
                SideQuestDialogueMaxTokens,
                progress);
        }

        var sideStates = new List<SideQuestState>();
        foreach (var raw in rawStates)
        {
            var dialogues = new List<ScriptDialogue>();
            if (!string.IsNullOrEmpty(raw.Speaker))
            {
                DialogueReply reply = dialogueByState.TryGetValue(raw.Id, out DialogueReply? r)
                    ? r
                    : new DialogueReply(["..."], []);
                dialogues.Add(new ScriptDialogue(
                    raw.Speaker!,
                    reply.Paragraphs,
                    [],
                    [],
                    reply.Events));
            }

            sideStates.Add(new SideQuestState(
                raw.Id, raw.Title, raw.Objective, raw.DungeonRef, raw.Speaker,
                raw.Transitions, dialogues, raw.Complete, raw.NextState));
        }

        var pois = new List<PoiDef>();
        foreach (FlagDecl flag in dungeons.SelectMany(d => d.Flags).Where(f => f.Purpose == FlagPurpose.Poi))
        {
            DialogueReply reply = poiReplies.TryGetValue(flag.Name, out DialogueReply? r)
                ? r
                : new DialogueReply(["..."], []);
            pois.Add(new PoiDef(
                flag.Name,
                flag.Detail,
                reply.Paragraphs,
                flag.Encounter,
                reply.Events));
        }

        return new SideQuestScript(
            sideId,
            title,
            description,
            giver,
            new QuestReward(gold, rewardItems),
            availableFrom,
            rawStates[0].Id,
            sideStates,
            dungeons,
            pois);
    }

    private void ValidateSideQuestStructure(
        JsonElement root,
        StoryArcFile arc,
        IReadOnlyList<ScriptState> mainStates,
        HashSet<string> flagsUsed,
        ThemePack pack)
    {
        // Only require a minimally usable side-quest object; the parser
        // normalizes/repairs missing dungeons, flags, rewards and state fields.
        JsonElement sq = RequireProperty(root, "side_quest");
        if (sq.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("side_quest must be an object");
        }

        if (string.IsNullOrWhiteSpace(GetSideQuestString(root, sq, "title")))
        {
            throw new FormatException("missing side-quest title");
        }

        if (string.IsNullOrWhiteSpace(GetSideQuestString(root, sq, "description")))
        {
            throw new FormatException("missing side-quest description");
        }

        // Giver, available_from_state, dungeons, flags, rewards and states are
        // normalized/repaired during parsing (with safe pack/state fallbacks).
    }

    private void MarkReachablePredecessors(List<StateDraft> states, HashSet<string> reachable)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (StateDraft st in states)
            {
                if (reachable.Contains(st.Id))
                {
                    continue;
                }

                bool reaches = st.Transitions.Any(t => reachable.Contains(t.To))
                    || (!string.IsNullOrEmpty(st.NextState) && reachable.Contains(st.NextState));
                if (reaches)
                {
                    reachable.Add(st.Id);
                    changed = true;
                }
            }
        }
    }

    private string ProgressFlagForState(
        StateDraft state,
        List<DungeonDraft> dungeons,
        int sideNumber,
        HashSet<string> flagsUsed,
        HashSet<string> sideFlagNames)
    {
        if (!string.IsNullOrEmpty(state.DungeonRef))
        {
            FlagDecl? own = dungeons.FirstOrDefault(d => d.Ref == state.DungeonRef)?.Flags.FirstOrDefault();
            if (own is not null)
            {
                return own.Name;
            }
        }

        FlagDecl? any = dungeons.SelectMany(d => d.Flags).FirstOrDefault();
        return any?.Name ?? EnsureSynthesizedFlag("sidequest_progress", sideNumber, dungeons, flagsUsed, sideFlagNames);
    }

    private static string ObjectKeys(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return element.ValueKind.ToString();
        }

        return string.Join(",", element.EnumerateObject().Select(p => p.Name));
    }

    private static string? GetSideQuestString(JsonElement root, JsonElement sq, string name)
    {
        if (sq.ValueKind == JsonValueKind.Object
            && sq.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(name, out value)
            && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }

        return null;
    }

    private static bool TryGetSideQuestField(JsonElement root, JsonElement sq, string name, out JsonElement value)
    {
        if (sq.ValueKind == JsonValueKind.Object
            && sq.TryGetProperty(name, out value)
            && value.ValueKind != JsonValueKind.Undefined)
        {
            return true;
        }

        if (root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(name, out value)
            && value.ValueKind != JsonValueKind.Undefined)
        {
            return true;
        }

        value = default;
        return false;
    }

    private sealed class DungeonDraft
    {
        public string Ref { get; init; }
        public string ThemeId { get; init; }
        public int Floors { get; init; }
        public List<FlagDecl> Flags { get; } = [];
        public DungeonDraft(string rf, string theme, int floors, List<FlagDecl> flags)
        {
            Ref = rf; ThemeId = theme; Floors = floors; Flags = flags;
        }
    }

    private sealed class StateDraft
    {
        public string Id { get; init; }
        public string Title { get; init; }
        public string Objective { get; init; }
        public string? DungeonRef { get; init; }
        public string? Speaker { get; init; }
        public bool Complete { get; set; }
        public string? NextState { get; set; }
        public List<ScriptTransition> Transitions { get; init; }
        public StateDraft(string id, string title, string obj, string? dref, string? speaker, bool complete, string? next, List<ScriptTransition> transitions)
        {
            Id = id; Title = title; Objective = obj; DungeonRef = dref; Speaker = speaker;
            Complete = complete; NextState = next; Transitions = transitions;
        }
    }

    private string EnsureSynthesizedFlag(
        string baseName,
        int sideNumber,
        List<DungeonDraft> dungeons,
        HashSet<string> flagsUsed,
        HashSet<string> sideFlagNames)
    {
        string name = $"{baseName}_{sideNumber}";
        string unique = name;
        int n = 2;
        while (!flagsUsed.Add(unique) || !sideFlagNames.Add(unique))
        {
            unique = $"{name}_{n++}";
        }

        DungeonDraft first = dungeons[0];
        first.Flags.Add(new FlagDecl(unique, FlagPurpose.Chest, "A side-quest objective.", null));
        Log($"side quest {sideNumber}: synthesized flag '{unique}' in dungeon '{first.Ref}'");
        return unique;
    }

    private List<string> ResolveConditionFlags(
        IReadOnlyList<string>? rawFlags,
        Dictionary<string, string> flagRename,
        HashSet<string> sideFlagNames,
        HashSet<string> flagsUsed,
        List<DungeonDraft> dungeons,
        int sideNumber)
    {
        var result = new List<string>();
        if (rawFlags is null)
        {
            return result;
        }

        foreach (string raw in rawFlags)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string flag = raw.Trim();
            if (flagRename.TryGetValue(flag, out string? renamed))
            {
                flag = renamed;
            }
            else if (!sideFlagNames.Contains(flag))
            {
                // Side-quest transitions must use flags declared by THIS quest;
                // a referenced story/other flag is synthesized into the quest's
                // own dungeon instead of depending on external state.
                string synth = EnsureSynthesizedFlag(flag, sideNumber, dungeons, flagsUsed, sideFlagNames);
                flagRename[flag] = synth;
                flag = synth;
            }

            if (!result.Contains(flag, StringComparer.Ordinal))
            {
                result.Add(flag);
            }
        }

        return result;
    }

    private static string? ResolveNormalizedStateRef(
        string raw,
        Dictionary<string, string> rawToNormalized,
        HashSet<string> normalizedStateIds)
    {
        string value = raw.Trim();
        if (rawToNormalized.TryGetValue(value, out string? mapped))
        {
            return mapped;
        }

        if (normalizedStateIds.Contains(value))
        {
            return value;
        }

        string normalized = NormalizeFlagName(value, value);
        return normalizedStateIds.Contains(normalized) ? normalized : null;
    }

    private static string? GetStringOrNull(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static int GetIntOrDefault(JsonElement obj, string name, int fallback)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out JsonElement value))
        {
            return fallback;
        }

        return GetIntValue(value, fallback);
    }

    private static int GetIntValue(JsonElement value, int fallback)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n)) return n;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out n)) return n;
        return fallback;
    }

    private static void ValidateSideQuestDialogues(JsonElement root, IReadOnlyList<string> stateIds, IReadOnlyList<string> poiFlags)
    {
        JsonElement states = RequireProperty(root, "states");
        if (states.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("states must be an array");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement st in states.EnumerateArray())
        {
            string id = RequireString(st, "state_id");
            if (stateIds.Contains(id))
            {
                seen.Add(id);
            }

            if (ReadParagraphs(st).Count == 0)
            {
                throw new FormatException($"empty dialogue for state '{id}'");
            }
        }

        foreach (string id in stateIds)
        {
            if (!seen.Contains(id))
            {
                throw new FormatException($"missing dialogue for state '{id}'");
            }
        }

        if (poiFlags.Count > 0)
        {
            JsonElement pois = RequireProperty(root, "pois");
            if (pois.ValueKind != JsonValueKind.Array)
            {
                throw new FormatException("pois must be an array");
            }

            var seenPoi = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement p in pois.EnumerateArray())
            {
                string flag = RequireString(p, "flag");
                if (poiFlags.Contains(flag))
                {
                    seenPoi.Add(flag);
                }

                if (ReadParagraphs(p).Count == 0)
                {
                    throw new FormatException($"empty paragraphs for poi '{flag}'");
                }
            }

            foreach (string flag in poiFlags)
            {
                if (!seenPoi.Contains(flag))
                {
                    throw new FormatException($"missing poi dialogue for '{flag}'");
                }
            }
        }
    }

    // ==================================================================
    // Phase 6 — epilogue
    // ==================================================================

    private string GenerateEpilogue(
        CampaignGenerationRequest req, string outline, StoryArcFile arc, long seed)
    {
        PartyFile party = StartingRoster.Generate(seed);
        IReadOnlyList<string> names = party.Active.Select(c => c.Name).ToList();
        Quest finalQuest = arc.Quests[^1];
        string bossName = finalQuest.BossId is { } bid
            ? _pack.Bosses.FirstOrDefault(b => b.Id == bid)?.Name ?? bid
            : "the final foe";
        Log($"epilogue: requesting (party={string.Join(",", names)}, boss={bossName})");
        string context = ScriptPrompts.WithLanguageDirective(
            ScriptPrompts.EpilogueContext(req.Name, outline, names, bossName, arc.Quests.Select(q => q.Title).ToList(), _pack),
            req.Language);
        DialogueReply reply = CallDialogue(
            "epilogue", ScriptPrompts.EpilogueSystem, context, seed + 1300, EpilogueMaxTokens, null);
        return string.Join("\n\n", reply.Paragraphs).Trim();
    }

    // ==================================================================
    // Model call + JSON helpers
    // ==================================================================

    private sealed record DialogueReply(IReadOnlyList<string> Paragraphs, IReadOnlyList<GameAction> Events);

    private DialogueReply CallDialogue(
        string phase,
        string systemPrompt,
        string context,
        long seed,
        int maxTokens,
        Action<string>? progress)
    {
        string? lastError = null;
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            long callSeed = seed + attempt;
            Log($"call '{phase}' attempt {attempt + 1}/{MaxAttempts}: seed={callSeed} maxTokens={maxTokens} systemChars={systemPrompt.Length} contextChars={context.Length}");
            try
            {
                var request = new ArcCallRequest(
                    "script",
                    systemPrompt,
                    context,
                    callSeed,
                    MaxTokens: maxTokens,
                    AppendActionSchema: false);
                string raw = _client.Request(request);
                Log($"call '{phase}' attempt {attempt + 1}: reply received ({raw.Length} chars)");
                try
                {
                    DialogueReply reply = ParseDialogueReply(raw);
                    Log($"call '{phase}' attempt {attempt + 1}: parsed OK (paragraphs={reply.Paragraphs.Count}, events={reply.Events.Count})");
                    return reply;
                }
                catch (Exception ex)
                {
                    string snippet = raw.Length > 8000 ? raw[..8000] + "…[truncated]" : raw;
                    Log($"call '{phase}' attempt {attempt + 1}: reply invalid ({ex.GetType().Name}: {ex.Message})");
                    Log($"call '{phase}' attempt {attempt + 1}: raw reply:\n{snippet}");
                    throw;
                }
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                Log($"call '{phase}' attempt {attempt + 1}/{MaxAttempts} FAILED: {ex.GetType().Name}: {ex.Message}");
                if (attempt + 1 < MaxAttempts)
                {
                    progress?.Invoke($"{phase}: attempt {attempt + 1} failed — retrying…");
                }
            }
        }

        Log($"call '{phase}' exhausted {MaxAttempts} attempts — giving up: {lastError}");
        throw new CampaignGenerationException(phase, MaxAttempts, lastError ?? "unknown error");
    }

    /// <summary>
    /// Parses a raw-text dialogue reply: prose paragraphs plus optional JSON
    /// system events wrapped in markdown code fences. Fenced blocks are
    /// stripped from the prose and parsed into <see cref="GameAction"/>s;
    /// malformed/unsupported event blocks are ignored with a log line rather
    /// than failing the dialogue.
    /// </summary>
    private DialogueReply ParseDialogueReply(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new FormatException("empty model reply");
        }

        string text = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var events = new List<GameAction>();
        var prose = new StringBuilder();
        int index = 0;
        while (index < text.Length)
        {
            int open = text.IndexOf("```", index, StringComparison.Ordinal);
            if (open < 0)
            {
                prose.Append(text, index, text.Length - index);
                break;
            }

            prose.Append(text, index, open - index);
            int bodyStart = open + 3;
            int close = text.IndexOf("```", bodyStart, StringComparison.Ordinal);
            int bodyEnd = close >= 0 ? close : text.Length;
            ParseDialogueEventBlock(text[bodyStart..bodyEnd], events);
            index = close >= 0 ? close + 3 : text.Length;
        }

        var paragraphs = new List<string>();
        foreach (string block in Regex.Split(prose.ToString().Trim(), @"\n\s*\n"))
        {
            string paragraph = SanitizeParagraph(block);
            if (paragraph.Length > 0)
            {
                paragraphs.Add(paragraph);
            }
        }

        if (paragraphs.Count == 0)
        {
            throw new FormatException("dialogue reply contains no prose text");
        }

        if (paragraphs.Count > MaxParagraphs)
        {
            paragraphs = paragraphs.GetRange(0, MaxParagraphs);
        }

        return new DialogueReply(paragraphs, events);
    }

    private void ParseDialogueEventBlock(string body, List<GameAction> events)
    {
        string trimmed = body.Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        // Tolerate a language label on the fence line (```json / ```JSONC /
        // ``` json) or inline payloads sharing that line.
        if (trimmed[0] is not ('{' or '['))
        {
            int jsonStart = trimmed.IndexOfAny(['{', '[']);
            if (jsonStart > 0)
            {
                string label = trimmed[..jsonStart].Trim();
                if (label.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '+'))
                {
                    trimmed = trimmed[jsonStart..];
                }
            }
        }

        if (trimmed.Length == 0)
        {
            return;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(trimmed);
        }
        catch (JsonException ex)
        {
            Log($"dialogue events: ignoring malformed json code block ({ex.Message})");
            return;
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in root.EnumerateArray())
                {
                    ParseDialogueEventObject(item, events);
                }
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                if (TryGetEventsArray(root, out JsonElement arr))
                {
                    foreach (JsonElement item in arr.EnumerateArray())
                    {
                        ParseDialogueEventObject(item, events);
                    }
                }
                else
                {
                    ParseDialogueEventObject(root, events);
                }
            }
            else
            {
                Log($"dialogue events: ignoring non-object/non-array json code block ({root.ValueKind})");
            }
        }
    }

    private static bool TryGetEventsArray(JsonElement root, out JsonElement array)
    {
        foreach (string key in new[] { "events", "actions", "system_events" })
        {
            if (root.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.Array)
            {
                array = value;
                return true;
            }
        }

        array = default;
        return false;
    }

    private void ParseDialogueEventObject(JsonElement item, List<GameAction> events)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        string? rawType = GetStringOrNull(item, "type")
            ?? GetStringOrNull(item, "action")
            ?? GetStringOrNull(item, "event");
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return;
        }

        string type = rawType.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_');
        switch (type)
        {
            case "set_flag":
            case "toggle_flag":
            case "setflag":
            case "flag":
            {
                string? rawFlag = GetStringOrNull(item, "flag")
                    ?? GetStringOrNull(item, "name")
                    ?? GetStringOrNull(item, "flag_name");
                string flag = string.IsNullOrWhiteSpace(rawFlag) ? "" : NormalizeFlagName(rawFlag, "");
                if (flag.Length == 0)
                {
                    Log($"dialogue events: ignoring set_flag with invalid flag '{rawFlag ?? "(missing)"}'");
                    return;
                }

                if (item.TryGetProperty("value", out JsonElement valueEl))
                {
                    if (valueEl.ValueKind == JsonValueKind.False)
                    {
                        Log($"dialogue events: ignoring set_flag '{flag}' with value false (flags cannot be cleared)");
                        return;
                    }

                    if (valueEl.ValueKind == JsonValueKind.String
                        && bool.TryParse(valueEl.GetString(), out bool parsed)
                        && !parsed)
                    {
                        Log($"dialogue events: ignoring set_flag '{flag}' with value false (flags cannot be cleared)");
                        return;
                    }
                }

                events.Add(new SetFlagAction(flag, new FlagValue(true, null)));
                break;
            }
            case "give_item":
            case "give":
            case "add_item":
            case "grant_item":
                ParseDialogueItemEvent(item, isGive: true, events);
                break;
            case "take_item":
            case "remove_item":
            case "take":
                ParseDialogueItemEvent(item, isGive: false, events);
                break;
            case "give_gold":
            case "add_gold":
                ParseDialogueCurrencyEvent(item, "gold", isGive: true, events);
                break;
            case "take_gold":
            case "remove_gold":
            case "spend_gold":
                ParseDialogueCurrencyEvent(item, "gold", isGive: false, events);
                break;
            case "give_shards":
            case "add_shards":
                ParseDialogueCurrencyEvent(item, "shards", isGive: true, events);
                break;
            case "take_shards":
            case "remove_shards":
            case "spend_shards":
                ParseDialogueCurrencyEvent(item, "shards", isGive: false, events);
                break;
            default:
                Log($"dialogue events: ignoring unsupported event type '{rawType}'");
                break;
        }
    }

    private void ParseDialogueItemEvent(JsonElement item, bool isGive, List<GameAction> events)
    {
        string? rawItem = GetStringOrNull(item, "item_id")
            ?? GetStringOrNull(item, "item")
            ?? GetStringOrNull(item, "id");
        if (string.IsNullOrWhiteSpace(rawItem))
        {
            Log($"dialogue events: ignoring {(isGive ? "give_item" : "take_item")} with missing item id");
            return;
        }

        string itemId = rawItem.Trim();
        if (itemId.Equals("gold", StringComparison.OrdinalIgnoreCase))
        {
            itemId = "gold";
        }
        else if (itemId.Equals("shards", StringComparison.OrdinalIgnoreCase)
            || itemId.Equals("amber_shards", StringComparison.OrdinalIgnoreCase))
        {
            itemId = "shards";
        }
        else if (!_pack.ItemsById.ContainsKey(itemId))
        {
            ItemDef? match = _pack.Items.FirstOrDefault(i =>
                string.Equals(i.Id, itemId, StringComparison.OrdinalIgnoreCase));
            if (match is null)
            {
                Log($"dialogue events: ignoring unknown item id '{itemId}'");
                return;
            }

            itemId = match.Id;
        }

        int qty = GetDialogueQty(item);
        events.Add(isGive ? new GiveItemAction(itemId, qty) : new TakeItemAction(itemId, qty));
    }

    private static void ParseDialogueCurrencyEvent(JsonElement item, string currency, bool isGive, List<GameAction> events)
    {
        int qty = GetDialogueQty(item);
        events.Add(isGive ? new GiveItemAction(currency, qty) : new TakeItemAction(currency, qty));
    }

    private static int GetDialogueQty(JsonElement item)
    {
        int qty = 1;
        foreach (string key in new[] { "qty", "quantity", "amount", "count", "value" })
        {
            if (item.TryGetProperty(key, out JsonElement qtyEl))
            {
                qty = GetIntValue(qtyEl, qty);
            }
        }

        return Math.Clamp(qty, 1, 99);
    }

    private JsonElement CallJson(
        string phase,
        string systemPrompt,
        string context,
        long seed,
        int maxTokens,
        Action<string>? progress,
        Action<JsonElement> validate)
    {
        string? lastError = null;
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            long callSeed = seed + attempt;
            Log($"call '{phase}' attempt {attempt + 1}/{MaxAttempts}: seed={callSeed} maxTokens={maxTokens} systemChars={systemPrompt.Length} contextChars={context.Length}");
            try
            {
                var request = new ArcCallRequest(
                    "script",
                    systemPrompt,
                    context,
                    callSeed,
                    MaxTokens: maxTokens,
                    AppendActionSchema: false);
                string raw = _client.Request(request);
                Log($"call '{phase}' attempt {attempt + 1}: reply received ({raw.Length} chars)");
                try
                {
                    JsonElement root = ParseJsonObject(raw);
                    validate(root);
                    Log($"call '{phase}' attempt {attempt + 1}: parsed + validated OK");
                    return root;
                }
                catch (Exception ex)
                {
                    string snippet = raw.Length > 8000 ? raw[..8000] + "…[truncated]" : raw;
                    Log($"call '{phase}' attempt {attempt + 1}: reply invalid ({ex.GetType().Name}: {ex.Message})");
                    Log($"call '{phase}' attempt {attempt + 1}: raw reply:\n{snippet}");
                    throw;
                }
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
                Log($"call '{phase}' attempt {attempt + 1}/{MaxAttempts} FAILED: {ex.GetType().Name}: {ex.Message}");
                if (attempt + 1 < MaxAttempts)
                {
                    progress?.Invoke($"{phase}: attempt {attempt + 1} failed — retrying…");
                }
            }
        }

        Log($"call '{phase}' exhausted {MaxAttempts} attempts — giving up: {lastError}");
        throw new CampaignGenerationException(phase, MaxAttempts, lastError ?? "unknown error");
    }

    private static JsonElement ParseJsonObject(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new FormatException("empty model reply");
        }

        string text = raw.Trim();

        // Prefer a JSON object inside a markdown fence if one is present:
        // with the sampler grammar disabled the model may wrap JSON replies
        // in ```json blocks with prose around them.
        string source;
        string? fenced = ExtractFirstFencedBlock(text);
        int fencedObjectStart = fenced?.IndexOf('{') ?? -1;
        if (fenced is not null && fencedObjectStart >= 0)
        {
            source = fenced[fencedObjectStart..];
        }
        else
        {
            int start = text.IndexOf('{');
            if (start < 0)
            {
                throw new FormatException("reply did not contain a JSON object");
            }

            source = text[start..];
        }
        // Fix a missing property-name quote BEFORE balanced extraction: an
        // unclosed quote otherwise swallows the rest of the reply (including
        // trailing tool-call markers/commentary) and hides the real object end.
        string preRepaired = RepairMissingKeyQuotes(source);
        // Prefer the first balanced top-level object so trailing commentary,
        // tool-call markers or prose containing braces cannot corrupt it.
        string candidate = ExtractFirstBalancedObject(preRepaired)
            ?? ExtractFirstBalancedObject(source)
            ?? preRepaired;
        string closed = CloseBalancedJson(candidate);
        string repaired = RepairModelJson(closed);

        if (TryParseJsonObject(candidate, out JsonElement exact))
        {
            return exact;
        }

        if (repaired != candidate && TryParseJsonObject(repaired, out JsonElement fixedElement))
        {
            return fixedElement;
        }

        if (closed != candidate && closed != repaired
            && TryParseJsonObject(closed, out JsonElement closedElement))
        {
            return closedElement;
        }

        // Surface the parse error from the best repaired candidate.
        using JsonDocument doc = JsonDocument.Parse(repaired);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("reply root is not a JSON object");
        }

        return doc.RootElement.Clone();
    }

    private static bool TryParseJsonObject(string text, out JsonElement result)
    {
        result = default;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            result = doc.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ExtractFirstFencedBlock(string text)
    {
        int open = text.IndexOf("```", StringComparison.Ordinal);
        if (open < 0)
        {
            return null;
        }

        int bodyStart = open + 3;
        int close = text.IndexOf("```", bodyStart, StringComparison.Ordinal);
        int end = close >= 0 ? close : text.Length;
        return text[bodyStart..end];
    }

    private static string? ExtractFirstBalancedObject(string text)
    {
        int start = text.IndexOf('{');
        if (start < 0)
        {
            return null;
        }

        int depth = 0;
        bool inString = false;
        bool escaped = false;
        for (int i = start; i < text.Length; i++)
        {
            char c = text[i];
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }

            if (c == '"')
            {
                inString = true;
            }
            else if (c == '{')
            {
                depth++;
            }
            else if (c == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return text[start..(i + 1)];
                }
            }
        }

        return null;
    }

    private static string RepairModelJson(string text)
    {
        // Common small-model typo: a missing quote after a property name
        // (e.g. `"transitions":[]`).
        text = RepairMissingKeyQuotes(text);
        // Some replies put an extra paragraph as a bare string after the
        // paragraphs array: `"paragraphs":["a"],"b"}`. Fold it back in.
        text = OrphanParagraphRegex.Replace(text, m =>
        {
            string items = m.Groups["items"].Value.TrimEnd();
            string extra = m.Groups["extra"].Value;
            string comma = items.Length == 0 || items.EndsWith(",", StringComparison.Ordinal) ? "" : ",";
            return $"{m.Groups["prefix"].Value}{items}{comma}{extra}{m.Groups["close"].Value}";
        });
        // Some replies put extra paragraphs as bare string values after "text":
        // {"text":"one","two"} -> {"text":"one\n\ntwo"}.
        text = OrphanTextStringRegex.Replace(text, m =>
        {
            string orphans = m.Groups["orphans"].Value;
            if (string.IsNullOrWhiteSpace(orphans))
            {
                return m.Value;
            }

            var sb = new StringBuilder();
            sb.Append('"').Append(m.Groups["key"].Value).Append("\":\"");
            sb.Append(m.Groups["first"].Value);
            foreach (Match token in QuotedStringTokenRegex.Matches(orphans))
            {
                string quoted = token.Value;
                sb.Append(quoted, 1, quoted.Length - 2);
            }
            sb.Append('"');
            return sb.ToString();
        });
        return text;
    }

    private static string RepairMissingKeyQuotes(string text) =>
        MissingKeyQuoteRegex.Replace(text,
            m => $"{m.Groups[1].Value}\"{m.Groups["key"].Value}\":");

    private static string CloseBalancedJson(string text)
    {
        var stack = new Stack<char>();
        bool inString = false;
        bool escaped = false;
        foreach (char c in text)
        {
            if (inString)
            {
                if (escaped) escaped = false;
                else if (c == '\\') escaped = true;
                else if (c == '"') inString = false;
                continue;
            }

            if (c == '"') inString = true;
            else if (c == '{') stack.Push('}');
            else if (c == '[') stack.Push(']');
            else if ((c == '}' || c == ']') && stack.Count > 0 && stack.Peek() == c) stack.Pop();
        }

        var sb = new StringBuilder(text);
        if (inString) sb.Append('"');
        while (stack.Count > 0) sb.Append(stack.Pop());
        return sb.ToString();
    }

    private static List<string> ReadDialogueParagraphs(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        foreach (string key in DialogueTextKeys)
        {
            if (element.TryGetProperty(key, out JsonElement textValue))
            {
                List<string> parts = ReadParagraphValue(textValue);
                if (parts.Count > 0)
                {
                    return parts;
                }
            }
        }

        if (element.TryGetProperty("paragraphs", out JsonElement paragraphsValue))
        {
            return ReadParagraphValue(paragraphsValue);
        }

        return [];
    }

    private static string SanitizeParagraph(string text)
    {
        string trimmed = text.Trim();
        // Small models occasionally degenerate into repeated markdown code
        // fences inside an open JSON string ("```json```json..."). A dialogue
        // line has no legitimate use for fenced code; cut at the first fence.
        int fence = trimmed.IndexOf("```", StringComparison.Ordinal);
        return fence >= 0 ? trimmed[..fence].TrimEnd() : trimmed;
    }

    private static List<string> ReadParagraphValue(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            string? text = value.GetString();
            if (string.IsNullOrWhiteSpace(text))
            {
                return [];
            }

            return text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(SanitizeParagraph)
                .Where(p => p.Length > 0)
                .Take(MaxParagraphs)
                .ToList();
        }

        if (value.ValueKind == JsonValueKind.Array)
        {
            var paragraphs = new List<string>();
            foreach (JsonElement para in value.EnumerateArray())
            {
                if (para.ValueKind == JsonValueKind.String)
                {
                    string text = SanitizeParagraph(para.GetString()!);
                    if (text.Length > 0)
                    {
                        paragraphs.Add(text);
                    }
                }
            }

            if (paragraphs.Count > MaxParagraphs)
            {
                paragraphs = paragraphs.GetRange(0, MaxParagraphs);
            }

            return paragraphs;
        }

        return [];
    }

    private static string ResolveStoryQuestId(string raw, StoryArcFile arc)
    {
        if (arc.Quests.Any(q => string.Equals(q.Id, raw, StringComparison.Ordinal)))
        {
            return raw;
        }

        string normalized = NormalizeKey(raw);
        var matches = arc.Quests.Where(q =>
        {
            string qNorm = NormalizeKey(q.Id);
            return qNorm == normalized
                || (normalized.Length > 0 && StripTrailingNumberSuffix(qNorm) == normalized);
        }).ToList();
        return matches.Count == 1 ? matches[0].Id : "";
    }

    private static string StripTrailingNumberSuffix(string value)
    {
        int end = value.Length;
        while (end > 0 && char.IsDigit(value[end - 1]))
        {
            end--;
        }

        return end > 0 && end < value.Length && value[end - 1] == '_' ? value[..(end - 1)] : value;
    }

    private static JsonElement RequireProperty(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out JsonElement value))
        {
            throw new FormatException($"missing property '{name}'");
        }

        return value;
    }

    private static string RequireString(JsonElement element, string name)
    {
        JsonElement value = RequireProperty(element, name);
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new FormatException($"property '{name}' must be a non-empty string");
        }

        return value.GetString()!;
    }

    private static int RequireInt(JsonElement element, string name)
    {
        JsonElement value = RequireProperty(element, name);
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number))
        {
            return number;
        }

        throw new FormatException($"property '{name}' must be an integer");
    }

    private static List<string> ReadStringList(JsonElement element, string name)
    {
        var result = new List<string>();
        if (element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out JsonElement arr)
            && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                {
                    result.Add(item.GetString()!.Trim());
                }
            }
        }

        return result;
    }

    private static List<string> ReadParagraphs(JsonElement element)
    {
        var paragraphs = new List<string>();
        JsonElement arr = RequireProperty(element, "paragraphs");
        if (arr.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("paragraphs must be an array");
        }

        foreach (JsonElement para in arr.EnumerateArray())
        {
            if (para.ValueKind == JsonValueKind.String)
            {
                string text = para.GetString()!.Trim();
                if (text.Length > 0)
                {
                    paragraphs.Add(text);
                }
            }
        }

        if (paragraphs.Count > MaxParagraphs)
        {
            paragraphs = paragraphs.GetRange(0, MaxParagraphs);
        }

        return paragraphs;
    }

    private static int ArcLength(long seed) =>
        new SeededRng(SeededRng.Mix(seed, 999)).NextInt(4, 9);

    private static string NormalizeFlagName(string raw, string fallback)
    {
        var sb = new StringBuilder();
        foreach (char c in raw.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
            }
            else if (sb.Length > 0 && sb[^1] != '_')
            {
                sb.Append('_');
            }
        }

        string result = sb.ToString().Trim('_');
        return SnakeRegex.IsMatch(result) ? result : fallback;
    }

    private static string Slug(string text)
    {
        var sb = new StringBuilder();
        foreach (char c in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(c);
            }
            else if (sb.Length > 0 && sb[^1] != '_')
            {
                sb.Append('_');
            }
        }

        string result = sb.ToString().Trim('_');
        return result.Length > 0 ? result : "quest";
    }

    private HashSet<string> AllowedEncountersForTheme(string themeId)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (BossDef boss in _pack.Bosses)
        {
            if (boss.ThemeId == themeId)
            {
                set.Add("boss_" + boss.Id);
            }
        }

        if (_pack.ThemesById.TryGetValue(themeId, out ThemeDef? theme) && theme is not null)
        {
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef p in band.Parties)
                {
                    set.Add(p.Id);
                }
            }
        }

        return set;
    }
}
