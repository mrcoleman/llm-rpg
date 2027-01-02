using System.Text.Json;
using System.Text.RegularExpressions;
using LlmRpg.Core;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Tests;

/// <summary>
/// Pre-generated campaign script tests: the multi-phase generator (with a
/// scripted fake model client), state-machine progression, side-quest
/// state/reward flow, dialogue selection and POI placement.
/// </summary>
public static class CampaignScriptTests
{
    public static void Run()
    {
        GeneratedCampaignGeneratesAndPersists();
        DefaultSideQuestCountExceedsStoryQuestCount();
        StoryStateMachineAdvancesAndRewards();
        SideQuestStateMachineAndDialogueFlow();
        PointOfInterestIsPlacedInDungeon();
        SideQuestWithoutPoiFlagGetsSynthesizedPoi();
        StubScriptContainsPoiFlagAndPoiDef();
        MissingStoryStateIsRepaired();
        MalformedStateMachineJsonIsRepaired();
        StateMachineMissingKeyQuoteWithTrailingCommentaryIsRepaired();
        StoryQuestIdsWithoutSuffixAreResolved();
        SideQuestStatesObjectMapIsAccepted();
        PartialNpcPersonalitiesFallBackToPackPersona();
        SideQuestTransitionCannotUseStoryFlag();
        MalformedModelOutputsAreRepaired();
        DialogueReturnsRawTextAndParsesFencedEvents();
        DialoguePromptContainsPreviousStatesCurrentStateAndPersona();
        MalformedEventCodeBlockIsIgnored();
        FencedJsonPhaseReplyIsParsed();
        SideQuestStructureRepairsHoistedAndUnreachableStates();
        SideQuestWithoutObjectiveGetsDungeonObjectiveState();
        SingleCompleteSideQuestStateIsRepaired();
        GeneratorRetriesOnceThenFails();
        FreshScriptCampaignLocksSideDungeonsUntilOffered();
        MultiDungeonSideQuestUnlocksStageByStage();
        StubScriptExistingDungeonDefStaysTravelable();
        LanguageCatalogExposesRequestedChoices();
        JsonPhasesConstrainOutputAndDialoguePhasesDoNot();
        GenerationLanguageIsInjectedIntoEveryPrompt();
        CampaignLanguageIsPersistedInMeta();
        OutlineSystemDescribesRpgStoryQuestAndOutputFormat();
        OutlineContextIncludesPackNpcThemeAndCastleMetadata();
        DialogueSystemPromptsUseVoiceDrivenLengthNotCounts();
    }

    private static void DialogueSystemPromptsUseVoiceDrivenLengthNotCounts()
    {
        // Character dialogue (main state + side-quest state) must let the
        // persona/voice decide length and style — no paragraph, sentence or
        // word counts and no short-speech bias. Both prompts keep the
        // plain-prose / no-JSON-object / no-code-fences rules and the fenced
        // system-events block (set_flag / give_item / take_item).
        foreach ((string prompt, string label, string voice) in new[]
        {
            (ScriptPrompts.StateNpcDialogueSystem, "main state dialogue", "character's own voice"),
            (ScriptPrompts.SideQuestStateDialogueSystem, "side-quest state dialogue", "speaker's own voice"),
        })
        {
            Checks.True(!prompt.Contains("paragraph", StringComparison.OrdinalIgnoreCase),
                $"{label} system prompt has no paragraph-count wording");
            Checks.True(!prompt.Contains("substantial", StringComparison.OrdinalIgnoreCase),
                $"{label} system prompt has no 'substantial paragraphs' wording");
            Checks.True(!prompt.Contains("sentence", StringComparison.OrdinalIgnoreCase),
                $"{label} system prompt has no sentence-count wording");
            Checks.True(!prompt.Contains("words", StringComparison.OrdinalIgnoreCase),
                $"{label} system prompt has no word-count wording");
            Checks.True(!prompt.Contains("1 to 3", StringComparison.Ordinal),
                $"{label} system prompt has no '1 to 3' length count");
            Checks.True(!prompt.Contains("few short sentences", StringComparison.Ordinal),
                $"{label} system prompt has no 'few short sentences' bias");
            Checks.True(!prompt.Contains("short, readable", StringComparison.Ordinal),
                $"{label} system prompt has no short-speech bias");
            Checks.True(!prompt.Contains("not a wall of prose", StringComparison.Ordinal),
                $"{label} system prompt has no wall-of-prose length bias");
            Checks.True(prompt.Contains("plain prose", StringComparison.Ordinal),
                $"{label} system prompt keeps plain prose");
            Checks.True(prompt.Contains(voice, StringComparison.Ordinal),
                $"{label} system prompt keeps the {voice} guidance");
            Checks.True(prompt.Contains("persona and voice decide", StringComparison.Ordinal),
                $"{label} system prompt lets the persona/voice decide length");
            Checks.True(prompt.Contains("brief", StringComparison.Ordinal)
                    && prompt.Contains("verbose", StringComparison.Ordinal)
                    && prompt.Contains("wander at length", StringComparison.Ordinal),
                $"{label} system prompt allows brief and verbose voices");
            Checks.True(prompt.Contains("do not pad or truncate to hit a length target", StringComparison.Ordinal),
                $"{label} system prompt forbids padding/truncating to a length target");
            Checks.True(prompt.Contains("Do not return a JSON object around the prose", StringComparison.Ordinal),
                $"{label} system prompt keeps the no-JSON-object rule");
            Checks.True(prompt.Contains("do not wrap the prose in code fences", StringComparison.Ordinal),
                $"{label} system prompt keeps the no-code-fences rule for prose");
            Checks.True(prompt.Contains("No choices or player lines", StringComparison.Ordinal),
                $"{label} system prompt keeps the no-choices rule");
            Checks.True(prompt.Contains("```json", StringComparison.Ordinal),
                $"{label} system prompt keeps the fenced JSON system-events block");
            Checks.True(prompt.Contains("set_flag", StringComparison.Ordinal),
                $"{label} system prompt documents set_flag events");
            Checks.True(prompt.Contains("give_item", StringComparison.Ordinal),
                $"{label} system prompt documents give_item events");
            Checks.True(prompt.Contains("take_item", StringComparison.Ordinal),
                $"{label} system prompt documents take_item events");
        }

        // POI narration: no paragraph count; length follows the scene.
        Checks.True(!ScriptPrompts.SideQuestPoiDialogueSystem.Contains("1 to 4 paragraphs", StringComparison.Ordinal),
            "POI narrator prompt has no paragraph-count wording");
        Checks.True(ScriptPrompts.SideQuestPoiDialogueSystem.Contains("as brief or detailed as the scene warrants", StringComparison.Ordinal),
            "POI narrator prompt lets the scene decide narration length");
        Checks.True(ScriptPrompts.SideQuestPoiDialogueSystem.Contains("do not pad or truncate to hit a length target", StringComparison.Ordinal),
            "POI narrator prompt forbids padding/truncating to a length target");
        Checks.True(ScriptPrompts.SideQuestPoiDialogueSystem.Contains("end with the threat revealing itself", StringComparison.Ordinal),
            "POI narrator prompt keeps the encounter-reveal ending");
        Checks.True(ScriptPrompts.SideQuestPoiDialogueSystem.Contains("Do not return a JSON object around the prose", StringComparison.Ordinal),
            "POI narrator prompt keeps the no-JSON-object rule");
        Checks.True(ScriptPrompts.SideQuestPoiDialogueSystem.Contains("```json", StringComparison.Ordinal),
            "POI narrator prompt keeps the fenced JSON system-events block");

        // Epilogue: no paragraph count; natural length in the Ruler's voice,
        // still prose-only with the {day} token.
        Checks.True(!ScriptPrompts.EpilogueSystem.Contains("2 to 4 paragraphs", StringComparison.Ordinal),
            "epilogue prompt has no paragraph-count wording");
        Checks.True(!ScriptPrompts.EpilogueSystem.Contains("paragraph", StringComparison.OrdinalIgnoreCase),
            "epilogue prompt has no paragraph wording");
        Checks.True(ScriptPrompts.EpilogueSystem.Contains("natural length", StringComparison.Ordinal),
            "epilogue prompt lets the epilogue take its natural length");
        Checks.True(ScriptPrompts.EpilogueSystem.Contains("do not pad or truncate to hit a length target", StringComparison.Ordinal),
            "epilogue prompt forbids padding/truncating to a length target");
        Checks.True(ScriptPrompts.EpilogueSystem.Contains("Ruler's voice", StringComparison.Ordinal),
            "epilogue prompt keeps the Ruler's voice");
        Checks.True(ScriptPrompts.EpilogueSystem.Contains("party members by name", StringComparison.Ordinal)
                && ScriptPrompts.EpilogueSystem.Contains("final boss", StringComparison.Ordinal),
            "epilogue prompt keeps the party-names and final-boss requirements");
        Checks.True(ScriptPrompts.EpilogueSystem.Contains("{day}", StringComparison.Ordinal),
            "epilogue prompt keeps the {day} token");
        Checks.True(ScriptPrompts.EpilogueSystem.Contains("Return only prose", StringComparison.Ordinal)
                && ScriptPrompts.EpilogueSystem.Contains("do not return a JSON object", StringComparison.Ordinal)
                && ScriptPrompts.EpilogueSystem.Contains("do not wrap the prose in code fences", StringComparison.Ordinal),
            "epilogue prompt keeps the prose-only / no-JSON / no-fences rules");
    }

    private static void OutlineSystemDescribesRpgStoryQuestAndOutputFormat()
    {
        string prompt = ScriptPrompts.OutlineSystem;
        Checks.True(prompt.Contains("town-hub dungeon-crawl RPG", StringComparison.Ordinal),
            "outline system frames the game as a town-hub dungeon-crawl RPG");
        Checks.True(prompt.Contains("player creates a party", StringComparison.Ordinal),
            "outline system says the player creates the party");
        Checks.True(prompt.Contains("Labyrinth dungeons", StringComparison.Ordinal),
            "outline system mentions Labyrinth dungeon descents");
        Checks.True(prompt.Contains("fights monsters and bosses", StringComparison.Ordinal),
            "outline system mentions fighting monsters and bosses");
        Checks.True(prompt.Contains("final boss", StringComparison.Ordinal),
            "outline system mentions escalation toward a final boss");
        Checks.True(prompt.Contains("campaign completion", StringComparison.Ordinal),
            "outline system mentions campaign completion");
        Checks.True(prompt.Contains("story quest is a main-arc quest", StringComparison.Ordinal),
            "outline system defines a story quest");
        Checks.True(prompt.Contains("castle_ruler", StringComparison.Ordinal),
            "outline system names castle_ruler as the story-quest giver");
        Checks.True(prompt.Contains("single dungeon descent", StringComparison.Ordinal),
            "outline system describes one dungeon descent per story quest");
        Checks.True(prompt.Contains("turn-in", StringComparison.Ordinal),
            "outline system mentions the return/turn-in beat");
        Checks.True(prompt.Contains("pre-seeded", StringComparison.Ordinal),
            "outline system says story quests are pre-seeded, not granted in dialogue");
        Checks.True(prompt.Contains("Side quests are separate, optional", StringComparison.Ordinal),
            "outline system distinguishes side quests from story quests");
        Checks.True(prompt.Contains("{\"outline\":", StringComparison.Ordinal),
            "outline system states the exact JSON shape");
        Checks.True(prompt.Contains("\"chapters\"", StringComparison.Ordinal),
            "outline system states the chapters array");
        Checks.True(!prompt.Contains("2-4 paragraph", StringComparison.Ordinal),
            "outline system has no paragraph-count length rule");
        Checks.True(!prompt.Contains("2-3 sentences", StringComparison.Ordinal),
            "outline system has no sentence-count length rule");
        Checks.True(!prompt.Contains("paragraph", StringComparison.OrdinalIgnoreCase)
                && !prompt.Contains("sentence", StringComparison.OrdinalIgnoreCase),
            "outline system has no paragraph/sentence length forcing");
        Checks.True(prompt.Contains("\"outline\":\"plot overview\"", StringComparison.Ordinal)
                && prompt.Contains("\"summary\":\"chapter summary\"", StringComparison.Ordinal),
            "outline system keeps the exact JSON shape without length counts");
        Checks.True(prompt.Contains("the chapter's objective, what the party finds or does in its dungeon, and what changes when it is turned in", StringComparison.Ordinal),
            "outline system keeps the chapter-summary content requirements");
        Checks.True(prompt.Contains("exactly the requested number of chapters", StringComparison.Ordinal),
            "outline system requires exactly the requested chapter count");
        Checks.True(prompt.Contains("one coherent main-story step", StringComparison.Ordinal)
                && prompt.Contains("escalating stakes", StringComparison.Ordinal),
            "outline system keeps the one-coherent-step / escalating-stakes rule");
        Checks.True(prompt.Contains("final chapter must be a final-boss confrontation", StringComparison.Ordinal),
            "outline system requires a final-boss final chapter");
        Checks.True(prompt.Contains("do not invent party names", StringComparison.Ordinal),
            "outline system says no party names exist yet");
        Checks.True(prompt.Contains("keep the Ruler's identity generic and flexible", StringComparison.Ordinal),
            "outline system keeps the Ruler generic because the castle variant is picked later");
    }

    private static void OutlineContextIncludesPackNpcThemeAndCastleMetadata()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        string context = ScriptPrompts.OutlineContext("Test Campaign", 42, 5, pack);

        Checks.True(context.Contains("Campaign: Test Campaign", StringComparison.Ordinal),
            "outline context names the campaign");
        Checks.True(context.Contains("Seed: 42", StringComparison.Ordinal),
            "outline context includes the seed");
        Checks.True(context.Contains($"Theme pack: {pack.Id} ({pack.Name})", StringComparison.Ordinal),
            "outline context includes pack id and name");
        Checks.True(context.Contains($"{pack.Town.Name} — {pack.Town.Tagline}", StringComparison.Ordinal),
            "outline context includes town name and tagline");
        Checks.True(context.Contains(pack.Story.CampaignTheme, StringComparison.Ordinal),
            "outline context includes the story frame");
        Checks.True(context.Contains("Chapters required: 5", StringComparison.Ordinal),
            "outline context keeps the chapters-required line");
        Checks.True(context.Contains(pack.Description, StringComparison.Ordinal),
            "outline context includes pack tone/description");
        Checks.True(context.Contains("Party: not yet created", StringComparison.Ordinal),
            "outline context says the party is not yet created");
        Checks.True(context.Contains(pack.Story.ChapterGuidance.Opening, StringComparison.Ordinal),
            "outline context includes opening chapter guidance");
        Checks.True(context.Contains(pack.Story.ChapterGuidance.Final, StringComparison.Ordinal),
            "outline context includes final chapter guidance");

        NpcDef npc = pack.Npcs[0];
        Checks.True(context.Contains(npc.Id, StringComparison.Ordinal),
            "outline context includes NPC id");
        Checks.True(context.Contains(npc.Name, StringComparison.Ordinal),
            "outline context includes NPC name");
        Checks.True(context.Contains(npc.ToneHint, StringComparison.Ordinal),
            "outline context includes NPC tone");
        Checks.True(context.Contains(npc.Persona, StringComparison.Ordinal),
            "outline context includes NPC persona");
        Checks.True(context.Contains(npc.ThinkingFlavor, StringComparison.Ordinal),
            "outline context includes NPC thinking flavor");
        Checks.True(npc.CannedLines.Count == 0 || context.Contains(npc.CannedLines[0], StringComparison.Ordinal),
            "outline context includes NPC canned lines");

        ThemeDef theme = pack.DungeonThemes[0];
        Checks.True(context.Contains(theme.Id, StringComparison.Ordinal),
            "outline context includes dungeon theme id");
        Checks.True(context.Contains(theme.DisplayName, StringComparison.Ordinal),
            "outline context includes dungeon theme display name");
        Checks.True(theme.ElementalHook.Length == 0 || context.Contains(theme.ElementalHook, StringComparison.Ordinal),
            "outline context includes dungeon theme elemental hook");
        Checks.True(string.IsNullOrWhiteSpace(theme.Family) || context.Contains(theme.Family, StringComparison.Ordinal),
            "outline context includes dungeon theme family");
        Checks.True(string.IsNullOrWhiteSpace(theme.StoryRole) || context.Contains(theme.StoryRole, StringComparison.Ordinal),
            "outline context includes dungeon theme story_role");
        Checks.True(string.IsNullOrWhiteSpace(theme.Description) || context.Contains(theme.Description, StringComparison.Ordinal),
            "outline context includes dungeon theme description");
        Checks.True(theme.NameFragments.Count == 0 || context.Contains(theme.NameFragments[0], StringComparison.Ordinal),
            "outline context includes dungeon theme example names");
        Checks.True(theme.Bands.Count == 0 || context.Contains("level bands:", StringComparison.Ordinal),
            "outline context includes dungeon theme level bands");
        BossDef? themeBoss = pack.Bosses.FirstOrDefault(b => b.ThemeId == theme.Id);
        Checks.True(themeBoss is null || context.Contains(themeBoss.Name, StringComparison.Ordinal),
            "outline context includes bosses for the dungeon theme");

        CastleVariant castle = pack.Castles[0];
        Checks.True(context.Contains(castle.Id, StringComparison.Ordinal),
            "outline context includes castle variant id");
        Checks.True(context.Contains(castle.DisplayName, StringComparison.Ordinal),
            "outline context includes castle variant display name");
        Checks.True(context.Contains(castle.Tone, StringComparison.Ordinal),
            "outline context includes castle variant tone");
        Checks.True(context.Contains("possibilities only", StringComparison.Ordinal),
            "outline context presents castle variants as possibilities only");
        Checks.True(context.Contains("picked by seed after this outline", StringComparison.Ordinal),
            "outline context says the castle variant is picked by seed after the outline");
    }

    private static void LanguageCatalogExposesRequestedChoices()
    {
        string[] expected = ["English", "Japanese", "Chinese Simplified", "Spanish", "French", "German"];
        Checks.Equal(expected.Length, CampaignLanguages.All.Count, "six selectable languages");
        for (int i = 0; i < expected.Length; i++)
        {
            Checks.Equal(expected[i], CampaignLanguages.All[i].DisplayName, $"language {i} display name");
        }

        Checks.Equal(CampaignLanguages.English, CampaignLanguages.Normalize(null), "null language defaults to English");
        Checks.Equal(CampaignLanguages.English, CampaignLanguages.Normalize("klingon"), "unknown language defaults to English");
        Checks.Equal(CampaignLanguages.ChineseSimplified, CampaignLanguages.Normalize("chinese-simplified"), "hyphenated id normalizes");
        Checks.True(CampaignLanguages.PromptInstruction(CampaignLanguages.Japanese).Contains("Japanese", StringComparison.Ordinal),
            "Japanese prompt instruction names Japanese");
        Checks.True(CampaignLanguages.PromptInstruction(CampaignLanguages.Japanese).Contains("English", StringComparison.Ordinal),
            "Japanese prompt instruction keeps ids/keys in English");
        Checks.True(CampaignLanguages.PromptInstruction(CampaignLanguages.ChineseSimplified).Contains("Simplified Chinese", StringComparison.Ordinal),
            "Chinese Simplified prompt instruction names the language");
    }

    private static void JsonPhasesConstrainOutputAndDialoguePhasesDoNot()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient();
        new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));

        ArcCallRequest outline = client.Requests.First(r => r.SystemPrompt == ScriptPrompts.OutlineSystem);
        Checks.True(outline.RequireJsonObject, "outline JSON call requests a JSON-object grammar");
        ArcCallRequest stateMachine = client.Requests.First(r => r.SystemPrompt == ScriptPrompts.StateMachineSystem);
        Checks.True(stateMachine.RequireJsonObject, "state machine JSON call requests a JSON-object grammar");
        ArcCallRequest structure = client.Requests.First(r => r.SystemPrompt == ScriptPrompts.SideQuestStructureSystem);
        Checks.True(structure.RequireJsonObject, "side-quest structure JSON call requests a JSON-object grammar");
        ArcCallRequest dialogue = client.Requests.First(r => r.SystemPrompt == ScriptPrompts.StateNpcDialogueSystem);
        Checks.True(!dialogue.RequireJsonObject, "dialogue prose call stays unconstrained");
    }

    private static void GenerationLanguageIsInjectedIntoEveryPrompt()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient();
        var generator = new CampaignScriptGenerator(client, pack, sideQuestCount: 1);
        generator.Generate(new CampaignGenerationRequest("Test", 0, pack.Id, CampaignLanguages.Japanese));
        string expected = CampaignLanguages.PromptInstruction(CampaignLanguages.Japanese);
        Checks.True(client.Requests.Count >= 9, "all generation phases called");
        foreach (ArcCallRequest request in client.Requests)
        {
            Checks.True(request.Context.StartsWith(expected, StringComparison.Ordinal),
                "language directive prepended to every phase context");
        }

        var defaultClient = new FakeScriptClient();
        new CampaignScriptGenerator(defaultClient, pack, sideQuestCount: 0)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        string english = CampaignLanguages.PromptInstruction(CampaignLanguages.English);
        Checks.True(defaultClient.Requests.Count > 0, "default-language generation called phases");
        foreach (ArcCallRequest request in defaultClient.Requests)
        {
            Checks.True(request.Context.StartsWith(english, StringComparison.Ordinal),
                "English directive is the default");
        }
    }

    private static void CampaignLanguageIsPersistedInMeta()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);
            var client = new FakeScriptClient();
            GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
                .Generate(new CampaignGenerationRequest("Test", 0, pack.Id, CampaignLanguages.German));
            SaveRepository repo = new(root);

            CampaignSummary german = new CampaignFactory().Create(new CampaignOptions(
                "Test", null, 0, repo, null, pack.Id, generated.Script, generated.Arc, CampaignLanguages.German));
            Checks.Equal(CampaignLanguages.German, german.Meta.Language, "summary meta keeps language");
            Checks.Equal(CampaignLanguages.German, repo.ReadCampaignMeta(german.Id).Language, "campaign.json persists language");

            CampaignSummary defaulted = new CampaignFactory().Create(new CampaignOptions(
                "Default", null, 1, repo, null, pack.Id, generated.Script, generated.Arc));
            Checks.Equal(CampaignLanguages.English, repo.ReadCampaignMeta(defaulted.Id).Language, "omitted language defaults to English");

            CampaignSummary unknown = new CampaignFactory().Create(new CampaignOptions(
                "Unknown", null, 2, repo, null, pack.Id, generated.Script, generated.Arc, "klingon"));
            Checks.Equal(CampaignLanguages.English, repo.ReadCampaignMeta(unknown.Id).Language, "unknown language normalizes to English");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static string NewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "opencode", "script-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Cleanup(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch { }
    }

    private static void GeneratedCampaignGeneratesAndPersists()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);
            var client = new FakeScriptClient();
            var generator = new CampaignScriptGenerator(client, pack, sideQuestCount: 3);
            GeneratedCampaign generated = generator.Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
            Checks.Equal(3, generated.Script.SideQuests.Count, "three side quests generated");
            Checks.True(generated.Script.States.Count >= generated.Arc.Quests.Count + 1, "main states + ending");
            Checks.True(generated.Script.Epilogue.Contains("{day}", StringComparison.Ordinal), "epilogue includes day placeholder");

            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test", "A premise", 0, repo, null, pack.Id, generated.Script, generated.Arc));
            CampaignScript script = repo.ReadScript(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            StoryArcFile arc = repo.ReadArc(summary.Id);
            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);

            Checks.Equal(script.States[0].Id, world.CurrentState, "world stores initial main state");
            foreach (SideQuestScript side in script.SideQuests)
            {
                QuestEntry? entry = world.Quests.FirstOrDefault(q => q.Id == side.Id);
                Checks.True(entry is not null, $"world has side quest entry '{side.Id}'");
                Checks.Equal(side.InitialState, entry!.State, "side quest starts in initial state");
                foreach (SideQuestDungeon d in side.Dungeons)
                {
                    Checks.True(!string.IsNullOrEmpty(d.DungeonId), "side dungeon id resolved");
                    Checks.True(world.Dungeons.Any(x => x.Id == d.DungeonId), "side dungeon indexed");
                    Checks.True(File.Exists(Path.Combine(root, "campaigns", summary.Id, "dungeons", d.DungeonId + ".json")), "side dungeon file written");
                }
            }
            foreach (Quest q in arc.Quests)
            {
                Checks.Equal("story", q.Kind, "arc holds story quests only");
            }
            Checks.Equal("active", meta.Status, "campaign starts active");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void DefaultSideQuestCountExceedsStoryQuestCount()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient();
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        Checks.True(
            generated.Script.SideQuests.Count > generated.Arc.Quests.Count,
            "default side quests outnumber story quests");

        int total = 0;
        for (int i = 0; i < generated.Arc.Quests.Count; i++)
        {
            Quest storyQuest = generated.Arc.Quests[i];
            ScriptState? state = generated.Script.States.FirstOrDefault(
                candidate => candidate.QuestId == storyQuest.Id);
            Checks.True(state is not null, $"story quest {i + 1} has a main state");
            int count = generated.Script.SideQuests.Count(
                side => side.AvailableFromState == state!.Id);
            Checks.True(
                count >= 2 && count <= 8,
                $"story quest {i + 1} has 2–8 side quests (got {count})");
            total += count;
        }

        Checks.Equal(total, generated.Script.SideQuests.Count, "every side quest is tied to a story quest state");

        var repeatClient = new FakeScriptClient();
        GeneratedCampaign repeated = new CampaignScriptGenerator(repeatClient, pack)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        Checks.Equal(
            generated.Script.SideQuests.Count,
            repeated.Script.SideQuests.Count,
            "per-story-quest side-quest counts are deterministic for the same seed");
    }

    private static void StoryStateMachineAdvancesAndRewards()
    {
        string root = NewRoot();
        try
        {
            (CampaignScript script, StoryArcFile arc, WorldState world, InventoryFile inv) = BuildCampaign(root);
            Quest first = arc.Quests[0];
            int startGold = inv.Gold;

            WorldState flagged = world;
            foreach (FlagDecl f in first.Flags)
            {
                flagged = QuestOps.SetFlag(flagged, f.Name);
            }

            ScriptOutcome outcome = ScriptOps.Advance(script, arc, flagged, inv);
            Checks.True(outcome.Changed, "main state advanced after quest flags");
            Checks.True(outcome.World.CurrentState != world.CurrentState, "current state changed");
            Checks.Equal(startGold + first.Reward.Gold, outcome.Inventory.Gold, "first quest reward granted");
            QuestEntry firstEntry = outcome.World.Quests.First(q => q.Id == first.Id);
            Checks.Equal("completed", firstEntry.Status, "first story quest completed");
            QuestEntry secondEntry = outcome.World.Quests.First(q => q.Id == arc.Quests[1].Id);
            Checks.Equal("active", secondEntry.Status, "second story quest activated");
            Checks.True(secondEntry.Visible, "second story quest visible");

            // Advance through the whole remaining chain to the ending.
            WorldState cur = outcome.World;
            InventoryFile curInv = outcome.Inventory;
            bool completed = outcome.CampaignCompleted;
            for (int guard = 0; guard < 12 && !completed; guard++)
            {
                Quest active = arc.Quests.First(q => cur.Quests.Any(e => e.Id == q.Id && e.Status == "active"));
                foreach (FlagDecl f in active.Flags)
                {
                    cur = QuestOps.SetFlag(cur, f.Name);
                }
                ScriptOutcome step = ScriptOps.Advance(script, arc, cur, curInv);
                cur = step.World;
                curInv = step.Inventory;
                completed = step.CampaignCompleted || ScriptOps.IsCampaignComplete(script, cur);
            }
            Checks.True(completed, "campaign reaches an ending state");
            Checks.True(ScriptOps.IsCampaignComplete(script, cur), "IsCampaignComplete true at ending");
            string epilogue = ScriptOps.EpilogueText(script, new CampaignMeta("Test", null, arc.CastleVariant, Day: 7, Seed: 0));
            Checks.True(epilogue.Contains("7", StringComparison.Ordinal), "epilogue substitutes day placeholder");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void SideQuestStateMachineAndDialogueFlow()
    {
        string root = NewRoot();
        try
        {
            (CampaignScript script, StoryArcFile arc, WorldState world, InventoryFile inv) = BuildCampaign(root);
            SideQuestScript side = script.SideQuests[0];
            QuestEntry sideEntry = world.Quests.First(q => q.Id == side.Id);
            int startGold = inv.Gold;

            DialogueSelection? offer = ScriptOps.SelectDialogue(script, world, side.Giver);
            Checks.True(offer is not null && offer!.StartsSideQuest && offer.SideQuestId == side.Id,
                "talking to giver offers the side quest");
            ScriptOutcome started = ScriptOps.ApplyDialogue(script, arc, world, inv, offer!);
            Checks.True(started.Changed, "offer dialogue starts quest");
            QuestEntry afterOffer = started.World.Quests.First(q => q.Id == side.Id);
            Checks.Equal("active", afterOffer.Status, "side quest becomes active");
            Checks.True(afterOffer.Visible, "side quest becomes visible");
            Checks.Equal(side.States[1].Id, afterOffer.State, "side quest enters first active state");
            string expectedDungeon = side.Dungeons.First(d => d.Ref == side.States[1].DungeonRef).DungeonId!;
            Checks.Equal(expectedDungeon, afterOffer.Dungeon, "quest entry points at active dungeon");
            Checks.True(QuestOps.IsTravelable(started.World, expectedDungeon), "active side dungeon is travelable");

            // Fire the side flag and advance to the complete state.
            WorldState flagged = started.World;
            foreach (FlagDecl f in side.Dungeons.SelectMany(d => d.Flags))
            {
                flagged = QuestOps.SetFlag(flagged, f.Name);
            }
            ScriptOutcome advanced = ScriptOps.Advance(script, arc, flagged, started.Inventory);
            QuestEntry advancedEntry = advanced.World.Quests.First(q => q.Id == side.Id);
            Checks.Equal(side.States[^1].Id, advancedEntry.State, "side quest advances to completion state");

            DialogueSelection? finish = ScriptOps.SelectDialogue(script, advanced.World, side.Giver);
            Checks.True(finish is not null && finish!.CompletesSideQuest, "final dialogue completes the side quest");
            ScriptOutcome done = ScriptOps.ApplyDialogue(script, arc, advanced.World, advanced.Inventory, finish!);
            QuestEntry completedEntry = done.World.Quests.First(q => q.Id == side.Id);
            Checks.Equal("completed", completedEntry.Status, "side quest completed after final dialogue");
            Checks.Equal(startGold + side.Reward.Gold, done.Inventory.Gold, "side quest reward granted once");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void PointOfInterestIsPlacedInDungeon()
    {
        string root = NewRoot();
        try
        {
            (CampaignScript script, _, WorldState world, _) = BuildCampaign(root);
            SideQuestScript side = script.SideQuests[0];
            SideQuestDungeon d = side.Dungeons[0];
            string dungeonId = d.DungeonId!;
            Checks.True(d.Flags.Any(f => f.Purpose == FlagPurpose.Poi), "side quest declares a poi flag");
            DungeonFile dungeon = new SaveRepository(root).ReadDungeon(CampaignIdFrom(root), dungeonId);
            FlagPlacement? placement = dungeon.Flags.FirstOrDefault(f => f.Purpose == "poi");
            Checks.True(placement is not null, "poi flag placement exists in dungeon");
            if (placement is not null)
            {
                string row = dungeon.Floors[placement.Floor].Tiles.Split('\n')[placement.Y];
                Checks.Equal('P', row[placement.X], "poi tile char P painted on map");
            }
            string poiFlag = d.Flags.First(f => f.Purpose == FlagPurpose.Poi).Name;
            PoiDef? poi = ScriptOps.PoiByFlag(script, poiFlag);
            Checks.True(poi is not null, "poi dialogue definition exists");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void SideQuestWithoutPoiFlagGetsSynthesizedPoi()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);
            var client = new FakeScriptClient { OmitPoiFromSideQuests = true };
            GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
                .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
            SideQuestScript side = generated.Script.SideQuests[0];
            FlagDecl poiFlag = side.Dungeons.SelectMany(d => d.Flags)
                .Single(f => f.Purpose == FlagPurpose.Poi);
            Checks.True(poiFlag.Name.StartsWith("sidequest_poi_", StringComparison.Ordinal),
                "a poi flag is synthesized when the model omits one");
            PoiDef poi = ScriptOps.PoiByFlag(generated.Script, poiFlag.Name)!;
            Checks.NotNull(poi, "the synthesized poi flag has a PoiDef");
            Checks.True(poi.Paragraphs.Count > 0 && poi.Paragraphs.All(p => p.Length > 0),
                "the synthesized PoiDef carries dialogue paragraphs");

            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test", "Premise", 0, repo, null, pack.Id, generated.Script, generated.Arc));
            SideQuestScript loadedSide = repo.ReadScript(summary.Id).SideQuests[0];
            SideQuestDungeon loadedDungeon = loadedSide.Dungeons[0];
            DungeonFile dungeon = repo.ReadDungeon(summary.Id, loadedDungeon.DungeonId!);
            FlagPlacement placement = dungeon.Flags.Single(f => f.Purpose == "poi");
            string row = dungeon.Floors[placement.Floor].Tiles.Split('\n')[placement.Y];
            Checks.Equal('P', row[placement.X], "synthesized poi flag paints a 'P' tile");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void StubScriptContainsPoiFlagAndPoiDef()
    {
        // Shipped pack (manifest poi flags) and a poi-stripped variant of
        // the same manifest (synthesis path): both must yield a poi flag
        // and a matching PoiDef with dialogue per side quest.
        ThemePack shipped = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(shipped);
        StoryArcFile arc = new StubArcGenerator().Generate(new ArcRequest("Test", 0, "Premise"));
        CampaignScript shippedScript = StubScriptGenerator.Generate(arc, shipped);
        AssertStubPois(shippedScript, "shipped pack");

        string tempRoot = NewRoot();
        try
        {
            System.Text.Json.Nodes.JsonNode node =
                System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(shipped.RootDir, "manifest.json")))!;
            foreach (System.Text.Json.Nodes.JsonNode? sqNode in node["side_quests"]!.AsArray())
            {
                System.Text.Json.Nodes.JsonArray flags = sqNode!["flags"]!.AsArray();
                for (int i = flags.Count - 1; i >= 0; i--)
                {
                    if (flags[i]!["purpose"]!.GetValue<string>() == "poi")
                    {
                        flags.RemoveAt(i);
                    }
                }
            }
            string variantManifest = Path.Combine(tempRoot, "manifest.json");
            File.WriteAllText(variantManifest, node.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            ThemePack stripped = ThemePackLoader.Load(variantManifest);
            Checks.True(stripped.SideQuests.All(s => s.Flags.All(f => f.Purpose != FlagPurpose.Poi)),
                "stripped variant has no manifest poi flags");
            CampaignScript strippedScript = StubScriptGenerator.Generate(arc, stripped);
            AssertStubPois(strippedScript, "poi-stripped pack (synthesized)");
        }
        finally
        {
            Cleanup(tempRoot);
        }
    }

    private static void AssertStubPois(CampaignScript script, string ctx)
    {
        Checks.True(script.SideQuests.Count > 0, $"{ctx}: stub script has side quests");
        foreach (SideQuestScript side in script.SideQuests)
        {
            FlagDecl poiFlag = side.Dungeons.SelectMany(d => d.Flags)
                .Single(f => f.Purpose == FlagPurpose.Poi);
            PoiDef poi = ScriptOps.PoiByFlag(script, poiFlag.Name)!;
            Checks.NotNull(poi, $"{ctx}: side quest '{side.Id}' poi flag has a PoiDef");
            Checks.True(poi.Paragraphs.Count > 0 && poi.Paragraphs.All(p => p.Length > 0),
                $"{ctx}: side quest '{side.Id}' PoiDef carries dialogue paragraphs");
            Checks.Equal(poiFlag.Detail, poi.Title, $"{ctx}: PoiDef title is the flag detail");
        }
    }

    private static void MissingStoryStateIsRepaired()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);
            var client = new FakeScriptClient { OmitStateQuestIndex = 1 };
            GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
                .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
            CampaignScript script = generated.Script;
            foreach (Quest quest in generated.Arc.Quests)
            {
                Checks.True(script.States.Any(st => st.QuestId == quest.Id),
                    $"repair covers story quest '{quest.Id}'");
            }
            Checks.True(script.States[0].QuestId == generated.Arc.Quests[0].Id, "first state is story quest 1");
            Checks.True(script.States.Any(st => st.IsEnding), "ending state exists");

            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test", "Premise", 0, repo, null, pack.Id, script, generated.Arc));
            WorldState world = repo.ReadWorld(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);
            bool completed = false;
            for (int guard = 0; guard < 12 && !completed; guard++)
            {
                Quest active = generated.Arc.Quests.First(q =>
                    world.Quests.Any(e => e.Id == q.Id && e.Status == "active"));
                foreach (FlagDecl flag in active.Flags)
                {
                    world = QuestOps.SetFlag(world, flag.Name);
                }
                ScriptOutcome step = ScriptOps.Advance(script, generated.Arc, world, inv);
                world = step.World;
                inv = step.Inventory;
                completed = step.CampaignCompleted || ScriptOps.IsCampaignComplete(script, world);
            }
            Checks.True(completed, "repaired state machine reaches the ending");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void MalformedStateMachineJsonIsRepaired()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);
            var client = new FakeScriptClient { MalformedStateMachine = true };
            GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
                .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
            CampaignScript script = generated.Script;
            foreach (Quest quest in generated.Arc.Quests)
            {
                Checks.True(script.States.Any(st => st.QuestId == quest.Id),
                    $"malformed state machine repaired for story quest '{quest.Id}'");
            }
            Checks.True(script.States[0].QuestId == generated.Arc.Quests[0].Id, "repaired first state is story quest 1");
            ScriptState ending = script.States.Last(st => st.IsEnding);
            Checks.Equal("", ending.QuestId ?? "", "ending state has no quest id");
            Checks.True(ending.Transitions.Count == 0, "ending state is terminal");

            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test", "Premise", 0, repo, null, pack.Id, script, generated.Arc));
            WorldState world = repo.ReadWorld(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);
            bool completed = false;
            for (int guard = 0; guard < 16 && !completed; guard++)
            {
                Quest active = generated.Arc.Quests.First(q =>
                    world.Quests.Any(e => e.Id == q.Id && e.Status == "active"));
                foreach (FlagDecl flag in active.Flags)
                {
                    world = QuestOps.SetFlag(world, flag.Name);
                }
                ScriptOutcome step = ScriptOps.Advance(script, generated.Arc, world, inv);
                world = step.World;
                inv = step.Inventory;
                completed = step.CampaignCompleted || ScriptOps.IsCampaignComplete(script, world);
            }
            Checks.True(completed, "repaired malformed state machine reaches the ending");
            foreach (Quest quest in generated.Arc.Quests)
            {
                Checks.Equal("completed", world.Quests.First(e => e.Id == quest.Id).Status,
                    $"story quest '{quest.Id}' completed on the repaired chain");
            }
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void StateMachineMissingKeyQuoteWithTrailingCommentaryIsRepaired()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { MissingQuoteTrailingCommentaryStateMachine = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        Checks.Equal(1, client.StateMachineCalls, "missing-quote state-machine reply repaired without a retry");
        Checks.True(generated.Script.States.Any(s => s.IsEnding), "trailing commentary did not corrupt state machine");
        Checks.True(generated.Script.States[0].QuestId == generated.Arc.Quests[0].Id, "state machine starts at story quest 1");
    }

    private static void StoryQuestIdsWithoutSuffixAreResolved()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { StripStoryQuestIdSuffix = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        Checks.Equal(1, client.StateMachineCalls, "suffix-stripped quest ids resolved without a retry");
        Checks.Equal(generated.Arc.Quests.Count + 1, generated.Script.States.Count,
            "quest id resolution avoids inserting duplicate repaired states");
        foreach (Quest quest in generated.Arc.Quests)
        {
            Checks.True(generated.Script.States.Any(st => st.QuestId == quest.Id),
                $"resolved state covers story quest '{quest.Id}'");
        }
    }

    private static void SideQuestStatesObjectMapIsAccepted()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { ObjectMapSideQuestStates = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        SideQuestScript side = generated.Script.SideQuests[0];
        Checks.Equal(3, side.States.Count, "object-map side-quest states are parsed");
        Checks.True(side.States.Any(st => st.Id == "available"), "object-map key becomes state id");
        SideQuestState objective = side.States.First(st => st.Id == "objective");
        Checks.Equal("crypt", objective.DungeonRef, "object-map state fields are parsed");
        Checks.True(objective.Transitions.Count > 0 && objective.Transitions[0].To == "done",
            "object-map state transition preserved");
    }

    private static void PartialNpcPersonalitiesFallBackToPackPersona()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { PartialPersonalities = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        Checks.Equal(pack.Npcs.Count, generated.Script.Npcs.Count, "every pack NPC gets a script personality");
        Checks.Equal("Only one generated personality.", generated.Script.Npcs[0].Personality, "provided personality is kept");
        Checks.Equal(pack.Npcs[1].Persona, generated.Script.Npcs[1].Personality, "missing personality uses pack persona fallback");
    }

    private static void SideQuestTransitionCannotUseStoryFlag()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { SideQuestUsesStoryFlagInTransition = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        SideQuestScript side = generated.Script.SideQuests[0];
        var ruleFlags = new HashSet<string>(StringComparer.Ordinal);
        foreach (Quest quest in generated.Arc.Quests)
        {
            foreach (FlagDecl flag in quest.Flags)
            {
                ruleFlags.Add(flag.Name);
            }
        }

        FlagDecl[] sideFlags = side.Dungeons.SelectMany(d => d.Flags).ToArray();
        SideQuestState objective = side.States.First(st => st.Id == "objective");
        Checks.True(objective.Transitions.Count > 0, "side-quest transition survives");
        if (objective.Transitions.Count > 0)
        {
            IReadOnlyList<string> conditions = objective.Transitions[0].WhenAll ?? [];
            Checks.True(conditions.All(f => sideFlags.Any(d => d.Name == f)),
                "side-quest transition uses a flag declared by the side quest");
            Checks.True(conditions.All(f => !ruleFlags.Contains(f)),
                "side-quest transition does not reuse a story flag");
        }
    }

    private static void MalformedModelOutputsAreRepaired()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient
        {
            FlattenStoryQuestFields = true,
            NullStoryTheme = true,
            MinimalSideQuestStructure = true,
        };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));

        foreach (Quest quest in generated.Arc.Quests)
        {
            Checks.True(quest.Flags.Count > 0, $"flattened story quest '{quest.Id}' has flags");
        }
        foreach (Quest quest in generated.Arc.Quests.Take(generated.Arc.Quests.Count - 1))
        {
            Checks.True(
                quest.Dungeon.StartsWith($"dg_{pack.DungeonThemes[0].Id}_", StringComparison.Ordinal),
                "missing theme_id falls back to the default theme");
        }

        SideQuestScript side = generated.Script.SideQuests[0];
        Checks.Equal(pack.Npcs[0].Id, side.Giver, "invalid side-quest giver falls back to first NPC");
        Checks.Equal(3, side.States.Count, "missing side-quest states get default offer/objective/complete states");
        Checks.True(side.Dungeons.Count > 0, "missing side-quest dungeon gets a default dungeon");
        SideQuestState offer = side.States.First(st => st.Id == side.InitialState);
        Checks.Equal(2, offer.Dialogues[0].Paragraphs.Count, "side dialogue raw text split into paragraphs");
        Checks.True(offer.Dialogues[0].Paragraphs[0].Contains("Side dialogue for available", StringComparison.Ordinal),
            "side dialogue raw text preserved");

        ScriptState firstState = generated.Script.States[0];
        ScriptDialogue firstNpcDialogue = firstState.Dialogues.First(d => d.NpcId == pack.Npcs[0].Id);
        Checks.Equal(2, firstNpcDialogue.Paragraphs.Count, "main dialogue raw text split into paragraphs");
        Checks.True(firstNpcDialogue.Paragraphs[0].Contains("First paragraph", StringComparison.Ordinal),
            "main dialogue raw text preserved");
    }

    private static void DialogueReturnsRawTextAndParsesFencedEvents()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);
            var client = new FakeScriptClient { EmitDialogueEvents = true };
            GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
                .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));

            ScriptDialogue dialogue = generated.Script.States[0].Dialogues.First(d => d.NpcId == pack.Npcs[0].Id);
            Checks.Equal(2, dialogue.Paragraphs.Count, "raw dialogue paragraphs parsed");
            Checks.True(dialogue.Paragraphs.All(p => !p.Contains("```", StringComparison.Ordinal)),
                "event code fence stripped from dialogue prose");
            Checks.True(dialogue.Events is { Count: >= 2 }, "fenced system events parsed");
            Checks.True(dialogue.Events!.Any(e => e is SetFlagAction), "set_flag event parsed");
            Checks.True(dialogue.Events!.Any(e => e is GiveItemAction), "give_item event parsed");

            SideQuestScript side = generated.Script.SideQuests[0];
            Checks.True(side.States[0].Dialogues[0].Events is { Count: >= 2 },
                "side-quest dialogue events parsed");
            Checks.True(side.Pois.Count > 0 && side.Pois[0].Events is { Count: >= 2 },
                "POI scene events parsed");

            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test", "Premise", 0, repo, null, pack.Id, generated.Script, generated.Arc));
            CampaignScript script = repo.ReadScript(summary.Id);
            StoryArcFile arc = repo.ReadArc(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);

            ScriptDialogue persisted = script.States[0].Dialogues.First(d => d.NpcId == pack.Npcs[0].Id);
            Checks.True(persisted.Events is { Count: >= 2 }, "dialogue events survive script.json round-trip");
            SetFlagAction flagEvent = persisted.Events!.OfType<SetFlagAction>().First();
            GiveItemAction itemEvent = persisted.Events!.OfType<GiveItemAction>().First();
            int itemBefore = inv.Items.Where(i => i.ItemId == itemEvent.ItemId).Sum(i => i.Qty);
            int goldBefore = inv.Gold;

            DialogueSelection? selection = ScriptOps.SelectDialogue(script, world, pack.Npcs[0].Id);
            Checks.True(selection is not null && selection!.Events is { Count: > 0 },
                "dialogue selection carries events");
            ScriptOutcome outcome = ScriptOps.ApplyDialogue(script, arc, world, inv, selection!);

            Checks.True(outcome.World.Flags.Contains(flagEvent.Flag), "dialogue set_flag event applied");
            int itemAfter = outcome.Inventory.Items.Where(i => i.ItemId == itemEvent.ItemId).Sum(i => i.Qty);
            Checks.Equal(itemBefore + itemEvent.Qty, itemAfter, "dialogue give_item event applied");
            Checks.Equal(script.States[1].Id, outcome.World.CurrentState,
                "dialogue flag event advances the state machine");
            Checks.True(outcome.Inventory.Gold > goldBefore, "story quest reward still granted on advance");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void DialoguePromptContainsPreviousStatesCurrentStateAndPersona()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient();
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        ScriptState first = generated.Script.States[0];
        ScriptState second = generated.Script.States[1];
        NpcDef npc = pack.Npcs[0];

        ArcCallRequest? request = client.Requests.LastOrDefault(r =>
            r.SystemPrompt == ScriptPrompts.StateNpcDialogueSystem
            && r.Context.Contains($"Current state: id={second.Id}", StringComparison.Ordinal)
            && r.Context.Contains($"Character persona: id={npc.Id}", StringComparison.Ordinal));
        Checks.True(request is not null, "main dialogue request recorded for second state + persona");
        if (request is not null)
        {
            Checks.True(request.Context.Contains("Previous states", StringComparison.Ordinal),
                "dialogue prompt lists previous states");
            Checks.True(request.Context.Contains($"- id={first.Id}", StringComparison.Ordinal),
                "dialogue prompt includes earlier state details");
            Checks.True(request.Context.Contains($"Current state: id={second.Id}", StringComparison.Ordinal),
                "dialogue prompt includes the current state");
            Checks.True(request.Context.Contains($"Character persona: id={npc.Id}", StringComparison.Ordinal),
                "dialogue prompt includes the target character persona");
            Checks.True(request.Context.Contains("personality=", StringComparison.Ordinal),
                "dialogue prompt includes the character personality");
            Checks.True(request.SystemPrompt.Contains("plain prose", StringComparison.Ordinal),
                "system prompt requests raw prose");
            Checks.True(request.SystemPrompt.Contains("```", StringComparison.Ordinal),
                "system prompt documents fenced JSON events");
            Checks.True(request.SystemPrompt.Contains("set_flag", StringComparison.Ordinal),
                "system prompt documents set_flag events");
            Checks.True(request.SystemPrompt.Contains("give_item", StringComparison.Ordinal),
                "system prompt documents give_item events");
        }
    }

    private static void MalformedEventCodeBlockIsIgnored()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { EmitMalformedEventBlock = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        ScriptDialogue dialogue = generated.Script.States[0].Dialogues.First(d => d.NpcId == pack.Npcs[0].Id);
        Checks.Equal(2, dialogue.Paragraphs.Count, "prose unaffected by malformed event block");
        Checks.True(dialogue.Paragraphs.All(p => !p.Contains("```", StringComparison.Ordinal)),
            "malformed event fence stripped from prose");
        Checks.True(dialogue.Events is null || dialogue.Events.Count == 0,
            "malformed event block yields no system events");
    }

    private static void FencedJsonPhaseReplyIsParsed()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { FenceOutlineJson = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        Checks.Equal(1, client.Requests.Count(r => r.SystemPrompt == ScriptPrompts.OutlineSystem),
            "fenced JSON outline parsed without a retry");
        Checks.True(generated.Script.Outline.Length > 0, "fenced JSON phase reply parsed");
    }

    private static void SideQuestStructureRepairsHoistedAndUnreachableStates()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);
            var client = new FakeScriptClient
            {
                HoistSideQuestFields = true,
                BreakSideQuestTransitions = true,
            };
            GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
                .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
            SideQuestScript side = generated.Script.SideQuests[0];
            Checks.Equal(3, side.States.Count, "hoisted side-quest states are used");
            Checks.True(side.Dungeons.Any(d => d.Flags.Count > 0), "hoisted side-quest dungeon is used");
            Checks.True(pack.Npcs.Any(n => n.Id == side.Giver), "hoisted side-quest giver is normalized");
            Checks.Equal("state_1", side.AvailableFromState, "hoisted available_from_state is applied");

            SideQuestState objective = side.States.First(st => st.Id == "objective");
            FlagDecl[] sideFlags = side.Dungeons.SelectMany(d => d.Flags).ToArray();
            Checks.True(objective.Transitions.Count > 0, "unreachable objective state gets a repaired transition");
            if (objective.Transitions.Count > 0)
            {
                ScriptTransition transition = objective.Transitions[0];
                Checks.Equal("done", transition.To, "repaired transition targets the completion state");
                Checks.True(transition.WhenAll is { Count: > 0 } && transition.WhenAll.All(f => sideFlags.Any(decl => decl.Name == f)),
                    "repaired transition uses a declared side-quest flag");
            }

            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test", "Premise", 0, repo, null, pack.Id, generated.Script, generated.Arc));
            CampaignScript script = repo.ReadScript(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);
            SideQuestScript loaded = script.SideQuests[0];
            DialogueSelection? offer = ScriptOps.SelectDialogue(script, world, loaded.Giver);
            Checks.True(offer is not null && offer!.StartsSideQuest, "repaired side quest can be offered");
            if (offer is not null)
            {
                world = ScriptOps.ApplyDialogue(script, generated.Arc, world, inv, offer).World;
                foreach (FlagDecl flag in loaded.Dungeons.SelectMany(d => d.Flags))
                {
                    world = QuestOps.SetFlag(world, flag.Name);
                }
                ScriptOutcome advanced = ScriptOps.Advance(script, generated.Arc, world, inv);
                Checks.Equal("done", advanced.World.Quests.First(q => q.Id == loaded.Id).State,
                    "repaired side quest reaches its completion state");
            }
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void SideQuestWithoutObjectiveGetsDungeonObjectiveState()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { TwoStateSideQuestMissingObjective = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        SideQuestScript side = generated.Script.SideQuests[0];
        Checks.Equal(3, side.States.Count, "two-state side quest gains an objective state");
        Checks.Equal(side.InitialState, side.States[0].Id, "offer state stays first");
        SideQuestState objective = side.States[1];
        Checks.Equal(side.Dungeons[0].Ref, objective.DungeonRef, "inserted objective state references the dungeon");
        Checks.True(!objective.CompleteOnDialogue, "inserted objective state is not complete");
        Checks.True(objective.Transitions.Count > 0 && objective.Transitions[0].To == side.States[2].Id,
            "inserted objective state transitions to the completion state");
        FlagDecl[] declared = side.Dungeons.SelectMany(d => d.Flags).ToArray();
        Checks.True(objective.Transitions.Count > 0
            && objective.Transitions[0].WhenAll is { Count: > 0 } cond
            && cond.All(f => declared.Any(d => d.Name == f)),
            "inserted objective transition uses a declared dungeon flag");
    }

    private static void SingleCompleteSideQuestStateIsRepaired()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient { SingleCompleteStateSideQuest = true };
        GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
            .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        SideQuestScript side = generated.Script.SideQuests[0];
        Checks.Equal(3, side.States.Count, "single complete state gains offer + objective states");
        Checks.Equal(side.States.Count, side.States.Select(st => st.Id).Distinct(StringComparer.Ordinal).Count(),
            "repaired side-quest state ids are unique");
        Checks.Equal(side.States[0].Id, side.InitialState, "offer state is the initial state");
        Checks.True(!side.States[0].CompleteOnDialogue, "offer state is not marked complete");
        Checks.True(side.States[1].DungeonRef == side.Dungeons[0].Ref, "objective state references the dungeon");
        Checks.True(side.States[^1].CompleteOnDialogue, "final state is complete");
    }

    private static void GeneratorRetriesOnceThenFails()
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var alwaysFail = new FakeScriptClient { FailPhase = ScriptPrompts.OutlineSystem, FailCount = 99 };
        bool threw = false;
        try
        {
            new CampaignScriptGenerator(alwaysFail, pack).Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        }
        catch (CampaignGenerationException ex)
        {
            threw = true;
            Checks.Equal(2, ex.Attempts, "second outline failure ends generation after 2 attempts");
        }
        Checks.True(threw, "second model failure throws CampaignGenerationException");

        var failOnce = new FakeScriptClient { FailPhase = ScriptPrompts.OutlineSystem, FailCount = 1 };
        GeneratedCampaign ok = new CampaignScriptGenerator(failOnce, pack).Generate(
            new CampaignGenerationRequest("Test", 0, pack.Id));
        Checks.True(ok.Arc.Quests.Count >= 4, "generation succeeds after one retry");
    }

    // Option-C dungeon lock (2026-12-28 handoff): the generated-script path
    // carves side-quest dungeons with the index status "locked" (the quest
    // entry is seeded with an EMPTY Dungeon reference, so the lock lives in
    // the index — QuestOps.IsTravelable treats any status != "accessible" as
    // non-travelable), and ScriptOps flips the entry when the quest starts or
    // advances into the stage referencing it. These tests pin that rule end
    // to end through the factory + ScriptOps.

    private static void FreshScriptCampaignLocksSideDungeonsUntilOffered()
    {
        string root = NewRoot();
        try
        {
            (CampaignScript script, StoryArcFile arc, WorldState world, InventoryFile inv) = BuildCampaign(root);

            // Fresh campaign: EXACTLY one travelable dungeon — story quest 1's.
            string firstStoryDungeon = arc.Quests[0].Dungeon;
            List<string> travelable = [.. world.Dungeons
                .Where(d => QuestOps.IsTravelable(world, d.Id))
                .Select(d => d.Id)];
            Checks.Equal(1, travelable.Count, "fresh script campaign has exactly one travelable dungeon");
            if (travelable.Count == 1)
            {
                Checks.Equal(firstStoryDungeon, travelable[0], "the travelable dungeon is story quest 1's");
            }

            // Every carved side dungeon: index status "locked", not travelable.
            foreach (SideQuestScript side in script.SideQuests)
            {
                foreach (SideQuestDungeon d in side.Dungeons)
                {
                    DungeonIndexEntry? index = world.Dungeons.FirstOrDefault(x => x.Id == d.DungeonId);
                    Checks.Equal("locked", index?.Status, $"side dungeon '{d.DungeonId}' is carved locked");
                    Checks.True(!QuestOps.IsTravelable(world, d.DungeonId!), "carved side dungeon is not travelable");
                }
            }

            // Story quests 2..N: index "accessible" but the !Visible story
            // gate keeps them locked.
            foreach (Quest q in arc.Quests.Skip(1))
            {
                Checks.True(!QuestOps.IsTravelable(world, q.Dungeon),
                    $"story quest '{q.Id}' dungeon stays locked by the story gate");
            }

            // Offer + start ONE side quest: its dungeon flips to "accessible"
            // and becomes travelable; the other side quests' dungeons stay locked.
            SideQuestScript firstSide = script.SideQuests[0];
            DialogueSelection? offer = ScriptOps.SelectDialogue(script, world, firstSide.Giver);
            Checks.True(offer is not null && offer!.StartsSideQuest, "side quest offer is available at the fresh state");
            ScriptOutcome started = ScriptOps.ApplyDialogue(script, arc, world, inv, offer!);

            string sideDungeon = firstSide.Dungeons[0].DungeonId!;
            Checks.Equal("accessible",
                started.World.Dungeons.First(d => d.Id == sideDungeon).Status,
                "started side quest flips its dungeon to accessible");
            Checks.True(QuestOps.IsTravelable(started.World, sideDungeon), "started side dungeon is travelable");
            Checks.True(QuestOps.IsTravelable(started.World, firstStoryDungeon), "story quest 1 stays travelable");

            foreach (SideQuestScript other in script.SideQuests.Skip(1))
            {
                foreach (SideQuestDungeon d in other.Dungeons)
                {
                    Checks.Equal("locked",
                        started.World.Dungeons.First(x => x.Id == d.DungeonId).Status,
                        "untouched side quest dungeons stay locked");
                }
            }
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void MultiDungeonSideQuestUnlocksStageByStage()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);
            var client = new FakeScriptClient { MultiDungeonSideQuest = true };
            GeneratedCampaign generated = new CampaignScriptGenerator(client, pack, sideQuestCount: 1)
                .Generate(new CampaignGenerationRequest("Test", 0, pack.Id));

            // The parser keeps BOTH dungeons and their distinct refs.
            SideQuestScript side = generated.Script.SideQuests[0];
            Checks.Equal(2, side.Dungeons.Count, "multi-dungeon side quest parses two dungeons");
            Checks.Equal(2, side.Dungeons.Select(d => d.Ref).Distinct(StringComparer.Ordinal).Count(),
                "multi-dungeon side quest keeps distinct dungeon refs");
            Checks.Equal(2, side.Dungeons.Select(d => d.ThemeId).Distinct(StringComparer.Ordinal).Count(),
                "multi-dungeon side quest keeps distinct dungeon themes");
            SideQuestState objectiveA = side.States.First(st => st.Id == "objective_a");
            SideQuestState objectiveB = side.States.First(st => st.Id == "objective_b");
            Checks.Equal("md_vault_a", objectiveA.DungeonRef, "objective_a references dungeon A");
            Checks.Equal("md_vault_b", objectiveB.DungeonRef, "objective_b references dungeon B");

            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test", "Premise", 0, repo, null, pack.Id, generated.Script, generated.Arc));
            CampaignScript script = repo.ReadScript(summary.Id);
            StoryArcFile arc = repo.ReadArc(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);
            SideQuestScript loaded = script.SideQuests[0];

            string dungeonA = loaded.Dungeons.First(d => d.Ref == "md_vault_a").DungeonId!;
            string dungeonB = loaded.Dungeons.First(d => d.Ref == "md_vault_b").DungeonId!;
            Checks.True(dungeonA != dungeonB, "the two stages carve distinct dungeons");
            Checks.Equal("locked", world.Dungeons.First(d => d.Id == dungeonA).Status, "dungeon A starts locked");
            Checks.Equal("locked", world.Dungeons.First(d => d.Id == dungeonB).Status, "dungeon B starts locked");
            Checks.True(!QuestOps.IsTravelable(world, dungeonA), "dungeon A is not travelable before the offer");
            Checks.True(!QuestOps.IsTravelable(world, dungeonB), "dungeon B is not travelable before the offer");

            // Start the quest: the offer dialogue moves to objective_a → only
            // dungeon A unlocks; B stays locked until its stage.
            DialogueSelection? offer = ScriptOps.SelectDialogue(script, world, loaded.Giver);
            Checks.True(offer is not null && offer!.StartsSideQuest, "multi-dungeon side quest can be offered");
            ScriptOutcome started = ScriptOps.ApplyDialogue(script, arc, world, inv, offer!);
            QuestEntry activeEntry = started.World.Quests.First(q => q.Id == loaded.Id);
            Checks.Equal("objective_a", activeEntry.State, "quest enters the first objective state");
            Checks.Equal(dungeonA, activeEntry.Dungeon, "quest entry points at dungeon A");
            Checks.Equal("accessible", started.World.Dungeons.First(d => d.Id == dungeonA).Status,
                "starting the quest unlocks dungeon A");
            Checks.True(QuestOps.IsTravelable(started.World, dungeonA), "dungeon A is travelable after the offer");
            Checks.Equal("locked", started.World.Dungeons.First(d => d.Id == dungeonB).Status,
                "dungeon B stays locked before its stage");
            Checks.True(!QuestOps.IsTravelable(started.World, dungeonB), "dungeon B is not travelable before its stage");

            // Fire dungeon A's declared flag → Advance moves the quest to
            // objective_b → B flips to "accessible"; A is NEVER re-locked.
            WorldState flagged = QuestOps.SetFlag(started.World, "md_flag_a");
            ScriptOutcome advanced = ScriptOps.Advance(script, arc, flagged, started.Inventory);
            QuestEntry advancedEntry = advanced.World.Quests.First(q => q.Id == loaded.Id);
            Checks.Equal("objective_b", advancedEntry.State, "quest advances to the second objective state");
            Checks.Equal(dungeonB, advancedEntry.Dungeon, "quest entry follows the new stage's dungeon");
            Checks.Equal("accessible", advanced.World.Dungeons.First(d => d.Id == dungeonB).Status,
                "reaching stage B unlocks dungeon B");
            Checks.True(QuestOps.IsTravelable(advanced.World, dungeonB), "dungeon B is travelable after the advance");
            Checks.Equal("accessible", advanced.World.Dungeons.First(d => d.Id == dungeonA).Status,
                "dungeon A is never re-locked (prior stages stay re-enterable)");
            Checks.True(QuestOps.IsTravelable(advanced.World, dungeonA), "dungeon A stays travelable after the advance");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static void StubScriptExistingDungeonDefStaysTravelable()
    {
        string root = NewRoot();
        try
        {
            ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
            ThemePackRegistry.Set(pack);

            // Deterministic stub arc + stub script: the barkeep def's
            // ExistingQuest1 target presets quest 1's dungeon id on the
            // SideQuestDungeon (the factory's pre-assigned-id continue path —
            // it must NOT touch the index).
            StoryArcFile arc = new StubArcGenerator().Generate(new ArcRequest("Test", 0, "Premise"));
            CampaignScript script = StubScriptGenerator.Generate(arc, pack);

            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                "Test", "Premise", 0, repo, null, pack.Id, script, arc));
            WorldState world = repo.ReadWorld(summary.Id);
            InventoryFile inv = repo.ReadInventory(summary.Id);

            // The factory resolves the carved dungeon ids into the PERSISTED
            // script (the in-memory stub script carries null ids on the
            // inline defs) — read the resolved script back, as the game does.
            CampaignScript loaded = repo.ReadScript(summary.Id);

            string firstStoryDungeon = arc.Quests[0].Dungeon;
            SideQuestScript barkeep = loaded.SideQuests.First(q => q.Giver == "barkeep");
            Checks.Equal(firstStoryDungeon, barkeep.Dungeons[0].DungeonId,
                "barkeep def presets quest 1's dungeon");

            // Quest 1's dungeon stays "accessible" + travelable; the inline
            // side dungeons (ember courier / frost whispers) are "locked".
            Checks.Equal("accessible", world.Dungeons.First(d => d.Id == firstStoryDungeon).Status,
                "quest 1's dungeon stays accessible on a fresh stub-script campaign");
            Checks.True(QuestOps.IsTravelable(world, firstStoryDungeon),
                "quest 1's dungeon stays travelable on a fresh stub-script campaign");
            foreach (SideQuestScript side in loaded.SideQuests.Where(q => q.Id != barkeep.Id))
            {
                foreach (SideQuestDungeon d in side.Dungeons)
                {
                    Checks.Equal("locked", world.Dungeons.First(x => x.Id == d.DungeonId).Status,
                        $"inline side dungeon '{d.DungeonId}' is carved locked");
                    Checks.True(!QuestOps.IsTravelable(world, d.DungeonId!), "inline side dungeon is not travelable");
                }
            }

            // Story quests 2..N stay locked by the story gate.
            foreach (Quest q in arc.Quests.Skip(1))
            {
                Checks.True(!QuestOps.IsTravelable(world, q.Dungeon),
                    $"story quest '{q.Id}' stays locked on a fresh stub-script campaign");
            }

            // The barkeep quest is still offered + startable: its start
            // re-references quest 1's dungeon (the flip is a no-op there —
            // never re-locks an accessible entry).
            DialogueSelection? offer = ScriptOps.SelectDialogue(loaded, world, barkeep.Giver);
            Checks.True(offer is not null && offer!.StartsSideQuest, "barkeep side quest is offered");
            ScriptOutcome started = ScriptOps.ApplyDialogue(loaded, arc, world, inv, offer!);
            QuestEntry entry = started.World.Quests.First(q => q.Id == barkeep.Id);
            Checks.Equal("active", entry.Status, "barkeep quest starts");
            Checks.Equal(firstStoryDungeon, entry.Dungeon, "barkeep quest entry points at quest 1's dungeon");
            Checks.Equal("accessible", started.World.Dungeons.First(d => d.Id == firstStoryDungeon).Status,
                "quest 1's dungeon stays accessible after the start");
            Checks.True(QuestOps.IsTravelable(started.World, firstStoryDungeon),
                "quest 1's dungeon stays travelable after the start");
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static string CampaignIdFrom(string root)
    {
        return Directory.GetDirectories(Path.Combine(root, "campaigns"))
            .Select(Path.GetFileName).First(x => x!.StartsWith("campaign_", StringComparison.Ordinal))!;
    }

    private static (CampaignScript Script, StoryArcFile Arc, WorldState World, InventoryFile Inventory) BuildCampaign(string root)
    {
        ThemePack pack = ThemePackStore.Default().Load("high_fantasy");
        ThemePackRegistry.Set(pack);
        var client = new FakeScriptClient();
        var generator = new CampaignScriptGenerator(client, pack, sideQuestCount: 3);
        GeneratedCampaign generated = generator.Generate(new CampaignGenerationRequest("Test", 0, pack.Id));
        SaveRepository repo = new(root);
        CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
            "Test", "Premise", 0, repo, null, pack.Id, generated.Script, generated.Arc));
        return (repo.ReadScript(summary.Id), repo.ReadArc(summary.Id), repo.ReadWorld(summary.Id), repo.ReadInventory(summary.Id));
    }

    /// <summary>Scripted fake model that answers each generation phase with valid JSON.</summary>
    private sealed class FakeScriptClient : IArcCallClient
    {
        public string? FailPhase { get; init; }
        public int FailCount { get; init; }
        public int? OmitStateQuestIndex { get; init; }
        public bool MalformedStateMachine { get; init; }
        public bool MissingQuoteTrailingCommentaryStateMachine { get; init; }
        public bool StripStoryQuestIdSuffix { get; init; }
        public bool ObjectMapSideQuestStates { get; init; }
        public bool PartialPersonalities { get; init; }
        public bool SideQuestUsesStoryFlagInTransition { get; init; }
        public int StateMachineCalls { get; private set; }
        public bool FlattenStoryQuestFields { get; init; }
        public bool NullStoryTheme { get; init; }
        public bool MinimalSideQuestStructure { get; init; }
        public bool HoistSideQuestFields { get; init; }
        public bool BreakSideQuestTransitions { get; init; }
        public bool TwoStateSideQuestMissingObjective { get; init; }
        public bool SingleCompleteStateSideQuest { get; init; }
        public bool MultiDungeonSideQuest { get; init; }
        public bool OmitPoiFromSideQuests { get; init; }
        public bool EmitDialogueEvents { get; init; }
        public bool EmitMalformedEventBlock { get; init; }
        public bool FenceOutlineJson { get; init; }
        public List<ArcCallRequest> Requests { get; } = [];
        private int _failures;
        private int _storyQuestCall;
        private int _sideIndex;

        private static string DialogueEventSuffix(string context)
        {
            string flag = Regex.Match(context, @"Flags for (?:this state|this scene) \(use in set_flag events\): ([^,\n]+)").Groups[1].Value.Trim();
            string item = Regex.Match(context, @"Allowed item ids for give_item/take_item: ([^,\n]+)").Groups[1].Value.Trim();
            if (flag.Length == 0 || flag.StartsWith('(') || item.Length == 0)
            {
                return "";
            }

            string events = JsonSerializer.Serialize(new object[]
            {
                new { type = "set_flag", flag, value = true },
                new { type = "give_item", item_id = item, qty = 1 },
            });
            return "\n\n```json\n" + events + "\n```";
        }

        public string Request(ArcCallRequest request)
        {
            Requests.Add(request);
            if (FailPhase == request.SystemPrompt && _failures < FailCount)
            {
                _failures++;
                throw new InvalidOperationException("synthetic model failure");
            }

            ThemePack pack = ThemePackRegistry.Current;
            if (request.SystemPrompt == ScriptPrompts.OutlineSystem)
            {
                int n = int.Parse(Regex.Match(request.Context, @"Chapters required: (\d+)").Groups[1].Value);
                var chapters = Enumerable.Range(1, n).Select(i => new { title = $"Chapter {i}", summary = $"Summary {i}" }).ToArray();
                string json = JsonSerializer.Serialize(new { outline = new string('O', 60), chapters });
                return FenceOutlineJson ? "Here is the outline:\n```json\n" + json + "\n```\n" : json;
            }

            if (request.SystemPrompt == ScriptPrompts.PersonalitySystem)
            {
                if (PartialPersonalities)
                {
                    return JsonSerializer.Serialize(new
                    {
                        npcs = new[] { new { id = pack.Npcs[0].Id, personality = "Only one generated personality." } },
                    });
                }

                var npcs = pack.Npcs.Select(n => new { id = n.Id, personality = $"Personality of {n.Name}." }).ToArray();
                return JsonSerializer.Serialize(new { npcs });
            }

            if (request.SystemPrompt == ScriptPrompts.StoryQuestSystem)
            {
                int idx = _storyQuestCall++;
                bool isFinal = request.Context.Contains("Final boss pool", StringComparison.Ordinal);
                string themeId = pack.DungeonThemes[idx % pack.DungeonThemes.Count].Id;
                string? bossId = null;
                if (isFinal)
                {
                    BossDef boss = pack.Bosses[0];
                    bossId = boss.Id;
                    themeId = boss.ThemeId;
                }

                string flagName = $"flag_{idx + 1}";
                if (FlattenStoryQuestFields)
                {
                    object flatQuest = new
                    {
                        title = $"Quest {idx + 1}",
                        description = $"Description {idx + 1}.",
                        theme_id = NullStoryTheme ? null : themeId,
                    };
                    return JsonSerializer.Serialize(new
                    {
                        quest = flatQuest,
                        floors = 1,
                        flags = new[] { new { name = flagName, purpose = "chest", detail = $"a chest for quest {idx + 1}" } },
                        reward = new { gold = 10, items = Array.Empty<object>() },
                        boss_id = bossId,
                    });
                }

                object quest = new
                {
                    title = $"Quest {idx + 1}",
                    description = $"Description {idx + 1}.",
                    theme_id = themeId,
                    floors = 1,
                    flags = new[] { new { name = flagName, purpose = "chest", detail = $"a chest for quest {idx + 1}" } },
                    reward = new { gold = 10, items = Array.Empty<object>() },
                    boss_id = bossId,
                };
                return JsonSerializer.Serialize(new { quest });
            }

            if (request.SystemPrompt == ScriptPrompts.StateMachineSystem)
            {
                StateMachineCalls++;
                var quests = new List<(string Id, string Flag)>();
                var rx = new Regex(@"quest_id=(\S+) title=.*? flags=\[([^\]]*)\]");
                foreach (Match m in rx.Matches(request.Context))
                {
                    quests.Add((m.Groups[1].Value, m.Groups[2].Value.Split(',')[0].Trim()));
                }

                if (MalformedStateMachine)
                {
                    var malformedStates = new List<object>();
                    for (int i = 0; i < quests.Count; i++)
                    {
                        bool isLast = i == quests.Count - 1;
                        object transitions = isLast
                            ? new[] { new { to = "", when_all = new[] { quests[i].Flag }, when_not = Array.Empty<string>() } }
                            : new[]
                            {
                                new
                                {
                                    to = $"state_{i + 2}",
                                    when_all = new[] { quests[i].Flag },
                                    when_not = Array.Empty<string>(),
                                },
                            };
                        malformedStates.Add(new
                        {
                            id = $"state_{i + 1}",
                            title = $"State {i + 1}",
                            quest_id = quests[i].Id,
                            is_ending = isLast,
                            transitions,
                        });
                    }

                    string raw = JsonSerializer.Serialize(new { states = malformedStates });
                    raw = raw.Replace("\"transitions\":", "\"transitions:", StringComparison.Ordinal);
                    return raw + "\n<tool_call|># Verification: all quests covered. #End of JSON output}<tool_call|>{\"";
                }

                var states = new List<object>();
                for (int i = 0; i < quests.Count; i++)
                {
                    if (OmitStateQuestIndex == i)
                    {
                        continue;
                    }

                    int nextIdx = i + 1;
                    while (nextIdx < quests.Count && nextIdx == OmitStateQuestIndex)
                    {
                        nextIdx++;
                    }
                    string next = nextIdx < quests.Count ? $"state_{nextIdx + 1}" : "ending";
                    string stateQuestId = StripStoryQuestIdSuffix
                        ? Regex.Replace(quests[i].Id, @"_\d+$", "")
                        : quests[i].Id;
                    states.Add(new
                    {
                        id = $"state_{i + 1}",
                        title = $"State {i + 1}",
                        quest_id = stateQuestId,
                        is_ending = false,
                        transitions = new[] { new { to = next, when_all = new[] { quests[i].Flag }, when_not = Array.Empty<string>() } },
                    });
                }
                states.Add(new
                {
                    id = "ending",
                    title = "Ending",
                    quest_id = "",
                    is_ending = true,
                    transitions = Array.Empty<object>(),
                });
                string json = JsonSerializer.Serialize(new { states });
                if (MissingQuoteTrailingCommentaryStateMachine)
                {
                    const string tail = "\"transitions\":[]}]}";
                    int idx = json.LastIndexOf(tail, StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        json = json[..idx] + "\"transitions:[]}]}" + "<tool_call|>.error:Count mismatch. Expected 6 quest IDs {\"";
                    }
                }

                return json;
            }

            if (request.SystemPrompt == ScriptPrompts.SideQuestStructureSystem)
            {
                _sideIndex++;
                if (MinimalSideQuestStructure)
                {
                    return JsonSerializer.Serialize(new
                    {
                        side_quest = new
                        {
                            title = $"Minimal {_sideIndex}",
                            description = $"A minimal side story {_sideIndex}.",
                            giver = "not_an_npc",
                        },
                    });
                }

                if (MultiDungeonSideQuest)
                {
                    // Two dungeons (distinct refs/themes/flags), one floor
                    // each; states available → objective_a (ref A) →
                    // objective_b (ref B) → done. The parser must keep both
                    // dungeons and their refs (Option-C stage-by-stage unlock
                    // test).
                    string themeA = pack.DungeonThemes[0].Id;
                    string themeB = pack.DungeonThemes[1 % pack.DungeonThemes.Count].Id;
                    string mdGiver = pack.Npcs[(_sideIndex + 4) % pack.Npcs.Count].Id;
                    var mdReward = new { gold = 30, items = Array.Empty<object>() };
                    var mdDungeons = new[]
                    {
                        new
                        {
                            @ref = "md_vault_a",
                            theme_id = themeA,
                            floors = 1,
                            flags = new object[]
                            {
                                new { name = "md_flag_a", purpose = "chest", detail = "the first vault chest", encounter = (string?)null },
                            },
                        },
                        new
                        {
                            @ref = "md_vault_b",
                            theme_id = themeB,
                            floors = 1,
                            flags = new object[]
                            {
                                new { name = "md_flag_b", purpose = "chest", detail = "the second vault chest", encounter = (string?)null },
                            },
                        },
                    };
                    var mdStates = new object[]
                    {
                        new { id = "available", title = "Offer", objective = "Talk", dungeon_ref = (string?)null, speaker = mdGiver, complete = false, transitions = Array.Empty<object>() },
                        new
                        {
                            id = "objective_a",
                            title = "Vault A",
                            objective = "Explore A",
                            dungeon_ref = "md_vault_a",
                            speaker = mdGiver,
                            complete = false,
                            transitions = new[] { new { to = "objective_b", when_all = new[] { "md_flag_a" }, when_not = Array.Empty<string>() } },
                        },
                        new
                        {
                            id = "objective_b",
                            title = "Vault B",
                            objective = "Explore B",
                            dungeon_ref = "md_vault_b",
                            speaker = mdGiver,
                            complete = false,
                            transitions = new[] { new { to = "done", when_all = new[] { "md_flag_b" }, when_not = Array.Empty<string>() } },
                        },
                        new { id = "done", title = "Done", objective = "Return", dungeon_ref = (string?)null, speaker = mdGiver, complete = true, transitions = Array.Empty<object>() },
                    };
                    object mdSq = new
                    {
                        title = $"MultiDungeon {_sideIndex}",
                        description = $"A two-dungeon side story {_sideIndex}.",
                        giver = mdGiver,
                        available_from_state = "state_1",
                        reward = mdReward,
                        dungeons = mdDungeons,
                        states = mdStates,
                    };
                    return JsonSerializer.Serialize(new { side_quest = mdSq });
                }

                string themeId = pack.DungeonThemes[( _sideIndex - 1) % pack.DungeonThemes.Count].Id;
                string poi = $"sq_poi_{_sideIndex}";
                string chest = $"sq_flag_{_sideIndex}";
                string giver = pack.Npcs[(_sideIndex + 4) % pack.Npcs.Count].Id;
                var reward = new { gold = 25, items = Array.Empty<object>() };
                object[] dungeonFlags = OmitPoiFromSideQuests
                    ? new object[]
                    {
                        new { name = chest, purpose = "chest", detail = "a lost chest", encounter = (string?)null },
                    }
                    : new object[]
                    {
                        new { name = poi, purpose = "poi", detail = "a strange sight", encounter = (string?)null },
                        new { name = chest, purpose = "chest", detail = "a lost chest", encounter = (string?)null },
                    };
                var dungeons = new[]
                {
                    new
                    {
                        @ref = "crypt",
                        theme_id = themeId,
                        floors = 1,
                        flags = dungeonFlags,
                    },
                };
                object[] states = SingleCompleteStateSideQuest
                    ? new object[]
                    {
                        new { id = "done", title = "Resolution", objective = "Return", dungeon_ref = (string?)null, speaker = giver, complete = true, transitions = Array.Empty<object>() },
                    }
                    : TwoStateSideQuestMissingObjective
                    ? new object[]
                    {
                        new { id = "available", title = "Offer", objective = "Talk", dungeon_ref = (string?)null, speaker = giver, complete = false, transitions = Array.Empty<object>() },
                        new { id = "done", title = "Done", objective = "Return", dungeon_ref = (string?)null, speaker = giver, complete = true, transitions = Array.Empty<object>() },
                    }
                    : new object[]
                    {
                        new { id = "available", title = "Offer", objective = "Talk", dungeon_ref = (string?)null, speaker = giver, complete = false, transitions = Array.Empty<object>() },
                        new
                        {
                            id = "objective",
                            title = "Search",
                            objective = "Explore",
                            dungeon_ref = "crypt",
                            speaker = giver,
                            complete = false,
                            transitions = BreakSideQuestTransitions
                                ? new[] { new { to = "missing_state", when_all = new[] { chest }, when_not = Array.Empty<string>() } }
                                : SideQuestUsesStoryFlagInTransition
                                    ? new[] { new { to = "done", when_all = new[] { "flag_1" }, when_not = Array.Empty<string>() } }
                                    : new[] { new { to = "done", when_all = new[] { chest }, when_not = Array.Empty<string>() } },
                        },
                        new { id = "done", title = "Done", objective = "Return", dungeon_ref = (string?)null, speaker = giver, complete = true, transitions = Array.Empty<object>() },
                    };
                object statesValue = ObjectMapSideQuestStates
                    ? new Dictionary<string, object>
                    {
                        ["available"] = new { title = "Offer", objective = "Talk", dungeon_ref = (string?)null, speaker = giver, complete = false, transitions = Array.Empty<object>() },
                        ["objective"] = new { title = "Search", objective = "Explore", dungeon_ref = "crypt", speaker = giver, complete = false, transitions = new[] { new { to = "done", when_all = new[] { chest }, when_not = Array.Empty<string>() } } },
                        ["done"] = new { title = "Done", objective = "Return", dungeon_ref = (string?)null, speaker = giver, complete = true, transitions = Array.Empty<object>() },
                    }
                    : states;
                if (HoistSideQuestFields)
                {
                    return JsonSerializer.Serialize(new
                    {
                        side_quest = new { title = $"Side {_sideIndex}", description = $"A side story {_sideIndex}." },
                        giver,
                        available_from_state = "state_1",
                        reward,
                        dungeons,
                        states = statesValue,
                    });
                }

                object sq = new
                {
                    title = $"Side {_sideIndex}",
                    description = $"A side story {_sideIndex}.",
                    giver,
                    available_from_state = "state_1",
                    reward,
                    dungeons,
                    states = statesValue,
                };
                return JsonSerializer.Serialize(new { side_quest = sq });
            }

            if (request.SystemPrompt == ScriptPrompts.StateNpcDialogueSystem)
            {
                string stateId = Regex.Match(request.Context, @"Current state: id=(\S+)").Groups[1].Value;
                string npcId = Regex.Match(request.Context, @"Character persona: id=(\S+)").Groups[1].Value;
                string prose = $"First paragraph from {npcId} in {stateId}.\n\nSecond paragraph from {npcId} in {stateId}.";
                if (EmitDialogueEvents)
                {
                    prose += DialogueEventSuffix(request.Context);
                }

                if (EmitMalformedEventBlock)
                {
                    prose += "\n\n```json\n{not valid json\n```";
                }

                return prose;
            }

            if (request.SystemPrompt == ScriptPrompts.SideQuestStateDialogueSystem)
            {
                string id = Regex.Match(request.Context, @"Current side-quest state: id=(\S+)").Groups[1].Value;
                string prose = $"Side dialogue for {id}.\n\nSecond side paragraph for {id}.";
                if (EmitDialogueEvents)
                {
                    prose += DialogueEventSuffix(request.Context);
                }

                return prose;
            }

            if (request.SystemPrompt == ScriptPrompts.SideQuestPoiDialogueSystem)
            {
                string prose = "A scene at the point of interest.\n\nAnother detail at the site.";
                if (EmitDialogueEvents)
                {
                    prose += DialogueEventSuffix(request.Context);
                }

                return prose;
            }

            if (request.SystemPrompt == ScriptPrompts.EpilogueSystem)
            {
                return "The heroes rest on day {day}, their tale complete.\n\nTheir names are remembered.";
            }

            throw new InvalidOperationException("unexpected phase: " + request.SystemPrompt);
        }
    }
}
