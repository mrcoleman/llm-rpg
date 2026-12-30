using System.Text;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

/// <summary>Prompt builders for the multi-phase campaign script generation.</summary>
public static class ScriptPrompts
{
    /// <summary>
    /// Prepends the selected language instruction to a phase context so every
    /// generation call writes player-facing prose in that language while the
    /// JSON contract and ids stay English.
    /// </summary>
    public static string WithLanguageDirective(string context, string? languageId) =>
        CampaignLanguages.PromptInstruction(languageId) + "\n" + context;

    public const string OutlineSystem =
        """
        You are the Chronicler writing the plot outline for a fantasy RPG campaign.
        Return ONLY a JSON object, no markdown. Shape:
        {"outline":"2-4 paragraph plot overview","chapters":[{"title":"short chapter title","summary":"2-3 sentence chapter summary"}]}
        Write exactly the requested number of chapters. Each chapter must advance one coherent main-story step with a clear objective and escalating stakes. Use the theme pack's world and tone.
        """;

    public const string PersonalitySystem =
        """
        You are the Chronicler defining the cast for a fantasy RPG campaign.
        Return ONLY a JSON object, no markdown. Shape:
        {"npcs":[{"id":"npc_id","personality":"2-3 sentences: voice, attitude, current concerns, secrets or biases"}]}
        Provide exactly one entry for every NPC id listed — the entries array must contain one object per listed id, never only a single entry. Keep every personality distinct and grounded in the campaign outline.
        """;

    public const string StoryQuestSystem =
        """
        You are the Chronicler writing one chapter's dungeon quest.
        Return ONLY a JSON object, no markdown and no commentary after it. Shape:
        {"quest":{"title":"short title","description":"2-3 sentences: objective and stakes","theme_id":"theme_id","floors":2,"flags":[{"name":"snake_case_flag","purpose":"chest|door|teleport|monster","detail":"what event fires this flag"}],"reward":{"gold":30,"items":[{"item_id":"item_id","qty":1}]},"boss_id":null}}
        All fields (theme_id, floors, flags, reward, boss_id) belong INSIDE the single "quest" object; do not close "quest" before them. Use 1-4 flags. Flag names must be unique snake_case. Use only the listed themes and item ids. Reward gold must fit the given band. On the final quest set boss_id to an id from the listed boss pool and use that boss's theme; otherwise boss_id must be null.
        """;

    public const string StateMachineSystem =
        """
        You are the Chronicler wiring the campaign's explicit state machine.
        Return ONLY a JSON object, no markdown and no commentary, verification notes or text after the JSON. Shape:
        {"states":[{"id":"state_1","title":"chapter/state title","quest_id":"story quest id or empty","is_ending":false,"transitions":[{"to":"state_2","when_all":["flag_a"],"when_not":[]}]}]}
        The first state must carry the first story quest id. It is MANDATORY to include one state for EVERY listed story quest id, in order, each with its own quest_id; before answering, count the listed quests and verify the same count appears as quest_id values. Include a final ending state after all quest states (quest_id "" and is_ending true) with an empty transitions array []. Do not put a quest_id on an ending state and never emit a transition with an empty to value. A state advances when ALL flags in when_all are set and NONE in when_not are set; use the story quests' declared flags. Transitions must point to existing state ids. You may add extra branching or ending states after covering every quest. State ids are unique snake_case.
        """;

    public const string StateNpcDialogueSystem =
        """
        You are role-playing one character in a fantasy RPG campaign. Write only that character's dialogue for the current campaign state.
        Write 1 to 3 substantial paragraphs of plain prose in the character's own voice and personality, separated by blank lines. Do not return a JSON object around the prose and do not wrap the prose in code fences. No choices or player lines.
        If the dialogue should change the game state, append one fenced markdown code block after the prose containing valid JSON system events — a single event object or an array of objects:
        ```json
        [{"type":"set_flag","flag":"flag_name","value":true}]
        ```
        Allowed events: set_flag (flag, value), give_item (item_id, qty), take_item (item_id, qty). Only use flag names and item ids listed in the message. Omit the block if no state change is needed. Everything outside the code block is shown to the player as dialogue; the event JSON block is not shown.
        """;

    public const string SideQuestStructureSystem =
        """
        You are the Chronicler adding one side quest to a fantasy RPG campaign.
        Return ONLY a JSON object, no markdown. Shape:
        {"side_quest":{"title":"short title","description":"1-2 sentences","giver":"npc_id","available_from_state":"state_id","reward":{"gold":40,"items":[]},"dungeons":[{"ref":"dungeon_a","theme_id":"theme_id","floors":1,"flags":[{"name":"snake_case_flag","purpose":"chest|door|teleport|monster|poi","detail":"what happens","encounter":null}]}],"states":[{"id":"available","title":"offer","objective":"what the NPC asks","dungeon_ref":null,"speaker":"npc_id","complete":false,"transitions":[]},{"id":"stage_1","title":"objective","objective":"what the party must do","dungeon_ref":"dungeon_a","speaker":"npc_id","complete":false,"transitions":[{"to":"done","when_all":["flag"]}]},{"id":"done","title":"resolution","objective":"return to the NPC","dungeon_ref":null,"speaker":"npc_id","complete":true,"transitions":[]}]}}
        Use exactly 1 dungeon and 3 or 4 states. "available_from_state" must be one of the listed main state ids, and "giver"/"speaker" must be exact npc ids from the cast. State 1 is the offer (no transitions); State 2 is the objective (dungeon_ref set to the dungeon ref, one flag transition to the next state); the last state is the resolution and has complete true. Transitions may only reference flags declared in this side quest, using only the flags listed in that state's dungeon. If a state requires the player to talk to an NPC before the next objective (for example returning to report a found item), set "next_state" on that state to the following state id; that state's dialogue advances the quest there. A "poi" flag is a point of interest in its dungeon; optionally set encounter to an id from the encounter list (boss_<id> for a single elite mini-boss). Use only valid npc, theme and item ids. Keep the story self-contained and coherent with the campaign outline.
        """;

    public const string SideQuestStateDialogueSystem =
        """
        You are role-playing one character in a fantasy RPG campaign. Write only the listed speaker's dialogue for the current side-quest state.
        Write 1 to 3 substantial paragraphs of plain prose in the speaker's own voice and personality, separated by blank lines. Do not return a JSON object around the prose and do not wrap the prose in code fences. No choices or player lines.
        If the dialogue should change the game state, append one fenced markdown code block after the prose containing valid JSON system events — a single event object or an array of objects:
        ```json
        [{"type":"set_flag","flag":"flag_name","value":true}]
        ```
        Allowed events: set_flag (flag, value), give_item (item_id, qty), take_item (item_id, qty). Only use flag names and item ids listed in the message. Omit the block if no state change is needed. Everything outside the code block is shown to the player as dialogue; the event JSON block is not shown.
        """;

    public const string SideQuestPoiDialogueSystem =
        """
        You are the narrator of a fantasy RPG dungeon. Write only the scene the party experiences when stepping on this point of interest.
        Write 1 to 4 paragraphs of plain prose describing what the party sees, hears and experiences, separated by blank lines. Do not return a JSON object around the prose and do not wrap the prose in code fences. If an encounter is listed, end with the threat revealing itself. No choices or player lines.
        If the scene should change the game state, append one fenced markdown code block after the prose containing valid JSON system events — a single event object or an array of objects:
        ```json
        [{"type":"set_flag","flag":"flag_name","value":true}]
        ```
        Allowed events: set_flag (flag, value), give_item (item_id, qty), take_item (item_id, qty). Only use flag names and item ids listed in the message. Omit the block if no state change is needed. Everything outside the code block is shown to the player as the scene; the event JSON block is not shown.
        """;

    public const string EpilogueSystem =
        """
        You are the Chronicler closing the campaign.
        Write the epilogue as 2 to 4 paragraphs of plain prose separated by blank lines, in the Ruler's voice, referencing the party members by name and the final boss. Use the literal token {day} where the day count should appear. No choices. Return only prose: do not return a JSON object and do not wrap the prose in code fences.
        """;

    public static string OutlineContext(string name, long seed, int arcLength, ThemePack pack)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Campaign: {name}");
        sb.AppendLine($"Seed: {seed}");
        sb.AppendLine($"World: {pack.Town.Name} — {pack.Town.Tagline}");
        sb.AppendLine($"Story frame: {pack.Story.CampaignTheme}");
        sb.AppendLine($"Chapters required: {arcLength}");
        sb.AppendLine($"Tone: {pack.Description}");
        sb.AppendLine("Themes: " + string.Join(", ", pack.DungeonThemes.Select(t => $"{t.Id} ({t.DisplayName})")));
        sb.AppendLine("NPCs:");
        foreach (NpcDef npc in pack.Npcs)
        {
            sb.AppendLine($"- {npc.Id}: {npc.Name}, {npc.Role} at {npc.Location}");
        }

        return sb.ToString();
    }

    public static string PersonalityContext(string outline, ThemePack pack)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Campaign outline:");
        sb.AppendLine(outline);
        sb.AppendLine("NPCs (write one personality per id):");
        foreach (NpcDef npc in pack.Npcs)
        {
            sb.AppendLine($"- id={npc.Id} name={npc.Name} role={npc.Role} location={npc.Location} tone={npc.ToneHint} base={npc.Persona}");
        }

        sb.AppendLine($"Required npcs entries ({pack.Npcs.Count} total): " + string.Join(", ", pack.Npcs.Select(n => $"id={n.Id}")));
        sb.AppendLine("Write one entry for EVERY listed id — do not stop after the first entry.");
        return sb.ToString();
    }

    public static string StoryQuestContext(
        string campaignName,
        long seed,
        string outline,
        int questIndex,
        int arcLength,
        string chapterSummary,
        IReadOnlyList<string> priorQuests,
        ThemePack pack,
        int targetLevel,
        int rewardGoldMax,
        bool isFinal)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Campaign: {campaignName} — story quest {questIndex + 1} of {arcLength}");
        sb.AppendLine($"Seed: {seed}");
        sb.AppendLine("Plot outline:");
        sb.AppendLine(outline);
        sb.AppendLine($"This chapter: {chapterSummary}");
        if (priorQuests.Count > 0)
        {
            sb.AppendLine("Prior quests:");
            foreach (string prior in priorQuests)
            {
                sb.AppendLine("- " + prior);
            }
        }

        sb.AppendLine($"Target level: {targetLevel}; reward gold 0..{Math.Max(0, rewardGoldMax)}");
        sb.AppendLine("Themes: " + string.Join("; ", pack.DungeonThemes.Select(t =>
            $"{t.Id} ({t.DisplayName}: {t.Description ?? string.Join(", ", t.NameFragments)})")));
        sb.AppendLine("Item ids: " + string.Join(", ", pack.Items.Select(i => i.Id)));
        if (isFinal)
        {
            sb.AppendLine("Final boss pool (choose one; theme is forced to the boss's theme): " +
                string.Join(", ", pack.Bosses.Select(b => $"{b.Id} [{b.ThemeId}] {b.Name}")));
        }
        else
        {
            sb.AppendLine("This is not the final quest: set boss_id to null.");
        }

        return sb.ToString();
    }

    public static string StateMachineContext(string outline, StoryArcFile arc, ThemePack pack)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Plot outline:");
        sb.AppendLine(outline);
        sb.AppendLine("Story quests (in order):");
        for (int i = 0; i < arc.Quests.Count; i++)
        {
            Quest q = arc.Quests[i];
            sb.AppendLine($"- quest_id={q.Id} title={q.Title} flags=[{string.Join(", ", q.Flags.Select(f => f.Name))}] description={q.Description}");
        }

        sb.AppendLine("Castle variant: " + arc.CastleVariant);
        return sb.ToString();
    }

    public static string StateNpcDialogueContext(
        string outline,
        ScriptNpc npc,
        ScriptState state,
        Quest? quest,
        IReadOnlyList<ScriptState> previousStates,
        StoryArcFile arc,
        int stateIndex,
        int stateCount,
        ThemePack pack)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"State {stateIndex + 1} of {stateCount}");
        if (previousStates.Count == 0)
        {
            sb.AppendLine("Previous states: (none — this is the first state)");
        }
        else
        {
            sb.AppendLine("Previous states (oldest first):");
            foreach (ScriptState prev in previousStates)
            {
                Quest? prevQuest = arc.Quests.FirstOrDefault(q => q.Id == prev.QuestId);
                string questText = prevQuest is null
                    ? "no quest"
                    : $"{prevQuest.Title}: {prevQuest.Description}";
                sb.AppendLine($"- id={prev.Id} title=\"{prev.Title}\" quest=\"{questText}\"");
            }
        }

        sb.AppendLine($"Current state: id={state.Id} title=\"{state.Title}\"");
        sb.AppendLine(quest is not null
            ? $"Current story quest: {quest.Title} — {quest.Description}"
            : "This is an ending state after the final quest.");
        if (state.Transitions.Count > 0)
        {
            sb.AppendLine("State exits on flags: " + string.Join("; ", state.Transitions.Select(t =>
                $"to {t.To} when all [{string.Join(", ", t.WhenAll ?? [])}] but not [{string.Join(", ", t.WhenNot ?? [])}]")));
        }

        var flags = new List<string>();
        foreach (ScriptTransition transition in state.Transitions)
        {
            foreach (string flag in transition.WhenAll ?? [])
            {
                if (!flags.Contains(flag, StringComparer.Ordinal))
                {
                    flags.Add(flag);
                }
            }
        }

        if (quest is not null)
        {
            foreach (FlagDecl flag in quest.Flags)
            {
                if (!flags.Contains(flag.Name, StringComparer.Ordinal))
                {
                    flags.Add(flag.Name);
                }
            }
        }

        sb.AppendLine("Flags for this state (use in set_flag events): " + (flags.Count > 0 ? string.Join(", ", flags) : "(none)"));
        AppendAllowedItems(sb, pack);
        AppendCharacterPersona(sb, npc, pack);
        sb.AppendLine("Plot outline:");
        sb.AppendLine(outline);
        return sb.ToString();
    }

    public static string SideQuestStructureContext(
        string outline,
        IReadOnlyList<ScriptNpc> npcs,
        StoryArcFile arc,
        IReadOnlyList<ScriptState> mainStates,
        HashSet<string> usedFlags,
        int sideIndex,
        ThemePack pack)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Side quest number {sideIndex + 1}.");
        sb.AppendLine("Plot outline:");
        sb.AppendLine(outline);
        sb.AppendLine("Main states: " + string.Join(", ", mainStates.Select(s => $"{s.Id} ({s.Title})")));
        sb.AppendLine("Story quests/flags: " + string.Join("; ", arc.Quests.Select(q =>
            $"{q.Id}: {string.Join(",", q.Flags.Select(f => f.Name))}")));
        sb.AppendLine("Already-used flag names (do not reuse): " + string.Join(", ", usedFlags));
        sb.AppendLine("NPC cast:");
        foreach (ScriptNpc npc in npcs)
        {
            NpcDef? def = pack.NpcById(npc.Id);
            sb.AppendLine($"- id={npc.Id} name={def?.Name ?? npc.Id} role={def?.Role ?? "NPC"} personality={npc.Personality}");
        }

        sb.AppendLine("Themes: " + string.Join("; ", pack.DungeonThemes.Select(t => $"{t.Id} ({t.DisplayName})")));
        sb.AppendLine("Item ids: " + string.Join(", ", pack.Items.Select(i => i.Id)));
        sb.AppendLine("Encounter ids for poi flags: " + string.Join(", ", AllowedEncounterIds(pack)));
        return sb.ToString();
    }

    public static string SideQuestStateDialogueContext(
        string outline,
        ScriptNpc speakerNpc,
        string title,
        string description,
        string giver,
        IReadOnlyList<(string Id, string Title, string Objective, string? Speaker)> previousStates,
        string stateId,
        string stateTitle,
        string objective,
        string? dungeonRef,
        bool complete,
        string? nextState,
        IReadOnlyList<ScriptTransition> transitions,
        IReadOnlyList<string> allowedFlags,
        ThemePack pack)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Side quest: {title} — {description}");
        sb.AppendLine($"Giver: {giver}");
        if (previousStates.Count == 0)
        {
            sb.AppendLine("Previous side-quest states: (none — this is the offer state)");
        }
        else
        {
            sb.AppendLine("Previous side-quest states (oldest first):");
            foreach ((string id, string stitle, string objectiveText, string? speaker) in previousStates)
            {
                sb.AppendLine($"- id={id} title=\"{stitle}\" objective={objectiveText} speaker={speaker ?? "narrator"}");
            }
        }

        sb.AppendLine($"Current side-quest state: id={stateId} title=\"{stateTitle}\"");
        sb.AppendLine($"Objective: {objective}");
        sb.AppendLine($"Dungeon: {dungeonRef ?? "(none)"}");
        if (transitions.Count > 0)
        {
            sb.AppendLine("State exits on flags: " + string.Join("; ", transitions.Select(t =>
                $"to {t.To} when all [{string.Join(", ", t.WhenAll ?? [])}] but not [{string.Join(", ", t.WhenNot ?? [])}]")));
        }

        sb.AppendLine($"Complete on this dialogue: {(complete ? "yes" : "no")}; following state on this dialogue: {nextState ?? "(none)"}");
        sb.AppendLine("Flags for this state (use in set_flag events): " + (allowedFlags.Count > 0 ? string.Join(", ", allowedFlags) : "(none)"));
        AppendAllowedItems(sb, pack);
        AppendCharacterPersona(sb, speakerNpc, pack);
        sb.AppendLine("Plot outline:");
        sb.AppendLine(outline);
        return sb.ToString();
    }

    public static string SideQuestPoiDialogueContext(
        string outline,
        string questTitle,
        string questDescription,
        IReadOnlyList<(string Id, string Title)> sideStates,
        string flag,
        string detail,
        string? encounter,
        IReadOnlyList<string> allowedFlags,
        ThemePack pack)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Side quest: {questTitle} — {questDescription}");
        if (sideStates.Count > 0)
        {
            sb.AppendLine("Side-quest states: " + string.Join(", ", sideStates.Select(s => $"{s.Id} ({s.Title})")));
        }

        sb.AppendLine($"Point of interest flag: {flag}");
        sb.AppendLine($"What is there: {detail}");
        sb.AppendLine($"Encounter: {encounter ?? "(none)"}");
        sb.AppendLine("Flags for this scene (use in set_flag events): " + (allowedFlags.Count > 0 ? string.Join(", ", allowedFlags) : "(none)"));
        AppendAllowedItems(sb, pack);
        sb.AppendLine("Narrator persona: third-person dungeon narrator describing only what the party perceives.");
        sb.AppendLine("Plot outline:");
        sb.AppendLine(outline);
        return sb.ToString();
    }

    public static string EpilogueContext(
        string campaignName,
        string outline,
        IReadOnlyList<string> partyNames,
        string finalBossName,
        IReadOnlyList<string> questTitles,
        ThemePack pack)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Campaign: {campaignName}");
        sb.AppendLine("Plot outline:");
        sb.AppendLine(outline);
        sb.AppendLine("Party: " + (partyNames.Count > 0 ? string.Join(", ", partyNames) : "(the heroes)"));
        sb.AppendLine($"Final boss defeated: {finalBossName}");
        sb.AppendLine("Story chapters: " + string.Join(", ", questTitles));
        sb.AppendLine($"Setting: {pack.Town.Name} — {pack.Town.Tagline}");
        return sb.ToString();
    }

    private static void AppendCharacterPersona(StringBuilder sb, ScriptNpc npc, ThemePack pack)
    {
        NpcDef? def = pack.NpcById(npc.Id);
        sb.AppendLine($"Character persona: id={npc.Id} name={def?.Name ?? npc.Id} role={def?.Role ?? "NPC"} location={def?.Location ?? ""} tone={def?.ToneHint ?? ""}");
        sb.AppendLine($"personality={npc.Personality}");
    }

    private static void AppendAllowedItems(StringBuilder sb, ThemePack pack)
    {
        var ids = pack.Items.Select(i => i.Id).ToList();
        ids.Add("gold");
        ids.Add("shards");
        sb.AppendLine("Allowed item ids for give_item/take_item: " + string.Join(", ", ids));
    }

    private static IEnumerable<string> AllowedEncounterIds(ThemePack pack)
    {
        foreach (BossDef boss in pack.Bosses)
        {
            yield return "boss_" + boss.Id;
        }

        foreach (ThemeDef theme in pack.DungeonThemes)
        {
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    yield return party.Id;
                }
            }
        }
    }
}
