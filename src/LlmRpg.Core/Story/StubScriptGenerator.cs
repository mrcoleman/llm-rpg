using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

/// <summary>
/// Deterministic script builder for unit tests and stub campaigns: one state per story quest plus an ending, every NPC speaks the pack's canned line, and each side quest becomes a three-state offer → active → done script.
/// </summary>
public static class StubScriptGenerator
{
    public static CampaignScript Generate(StoryArcFile arc, ThemePack pack)
    {
        var npcs = pack.Npcs
            .Select(n => new ScriptNpc(n.Id, n.Persona))
            .ToList();
        IReadOnlyList<string> npcIds = pack.Npcs.Select(n => n.Id).ToList();

        var states = new List<ScriptState>();
        for (int i = 0; i < arc.Quests.Count; i++)
        {
            Quest quest = arc.Quests[i];
            string stateId = $"state_{i + 1}";
            string? nextState = i + 1 < arc.Quests.Count ? $"state_{i + 2}" : "ending";
            var transitions = new List<ScriptTransition>
            {
                new(nextState, quest.Flags.Select(f => f.Name).ToList()),
            };

            var dialogues = new List<ScriptDialogue>();
            foreach (NpcDef npc in pack.Npcs)
            {
                string line = npc.CannedLines.Count > 0 ? npc.CannedLines[i % npc.CannedLines.Count] : npc.Persona;
                dialogues.Add(new ScriptDialogue(
                    npc.Id,
                    [line, $"{quest.Description}"],
                    [],
                    []));
            }

            states.Add(new ScriptState(stateId, quest.Title, quest.Id, transitions, dialogues, IsEnding: false));
        }

        if (states.Count > 0)
        {
            var endingDialogues = new List<ScriptDialogue>();
            foreach (NpcDef npc in pack.Npcs)
            {
                string line = npc.CannedLines.Count > 0 ? npc.CannedLines[0] : npc.Persona;
                endingDialogues.Add(new ScriptDialogue(npc.Id, [line], [], []));
            }

            states.Add(new ScriptState("ending", "The chronicle ends", "", [], endingDialogues, IsEnding: true));
        }

        var sideQuests = new List<SideQuestScript>();
        foreach (SideQuestDef def in pack.SideQuests)
        {
            string themeId;
            int floors;
            string? existingDungeon = null;
            if (def.Dungeon is SideQuestDungeonTarget.InlineDungeon inline)
            {
                themeId = inline.ThemeId;
                floors = inline.Floors;
            }
            else
            {
                themeId = "crypt";
                floors = 1;
                existingDungeon = arc.Quests.Count > 0 ? arc.Quests[0].Dungeon : null;
                if (arc.Quests.Count > 0)
                {
                    string[] parts = arc.Quests[0].Dungeon.Split('_');
                    if (parts.Length >= 3)
                    {
                        themeId = parts[1];
                    }
                    floors = arc.Quests[0].Floors;
                }
            }

            string dungeonRef = def.Id;
            // Every side quest carries a poi flag (QuestBinder's only 'P'
            // source) paired with a PoiDef below, so stepping on it opens
            // dialogue instead of silently resolving. Pack defs may already
            // declare one; synthesize one for packs that do not, so stub
            // campaigns never ship a POI-less side quest.
            List<FlagDecl> flags = def.Flags.ToList();
            if (!flags.Any(f => f.Purpose == FlagPurpose.Poi))
            {
                string baseName = flags.Count > 0 ? $"{flags[0].Name}_poi" : $"{def.Id}_poi";
                string poiName = baseName;
                int suffix = 2;
                while (flags.Any(f => f.Name == poiName))
                {
                    poiName = $"{baseName}_{suffix++}";
                }
                flags.Add(new FlagDecl(poiName, FlagPurpose.Poi,
                    $"A point of interest tied to {def.Title}", null));
            }
            var dungeon = new SideQuestDungeon(dungeonRef, themeId, floors, flags, existingDungeon);
            var pois = flags
                .Where(f => f.Purpose == FlagPurpose.Poi)
                .Select(f => new PoiDef(
                    f.Name,
                    f.Detail,
                    [$"The party pauses at {f.Detail.ToLowerInvariant()}. {def.Description}"],
                    f.Encounter,
                    null))
                .ToList();
            string giverLine = pack.NpcById(def.Giver)?.CannedLines?.FirstOrDefault() ?? def.Description;

            var sideStates = new List<SideQuestState>
            {
                new(
                    "available",
                    def.Title,
                    def.Description,
                    null,
                    def.Giver,
                    [],
                    [
                        new ScriptDialogue(def.Giver, [giverLine, def.Description], [], []),
                    ]),
                new(
                    "active",
                    def.Title,
                    def.Description,
                    dungeonRef,
                    null,
                    [
                        new ScriptTransition("done", flags.Select(f => f.Name).ToList()),
                    ],
                    []),
                new(
                    "done",
                    $"{def.Title} — complete",
                    "Return to the quest giver.",
                    null,
                    def.Giver,
                    [],
                    [
                        new ScriptDialogue(def.Giver, ["You have my thanks. Take this for your trouble."], [], []),
                    ],
                    CompleteOnDialogue: true),
            };

            sideQuests.Add(new SideQuestScript(
                def.Id,
                def.Title,
                def.Description,
                def.Giver,
                def.Reward,
                AvailableFromState: states.FirstOrDefault()?.Id,
                InitialState: "available",
                States: sideStates,
                Dungeons: [dungeon],
                Pois: pois));
        }

        string outline = pack.Story.CampaignTheme + " " +
            string.Join(" ", arc.Quests.Select(q => q.Description));

        return new CampaignScript(
            CampaignScript.CurrentVersion,
            outline,
            npcs,
            states,
            sideQuests,
            pack.Story.EpilogueFallback);
    }
}
