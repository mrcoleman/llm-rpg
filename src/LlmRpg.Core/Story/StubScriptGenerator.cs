using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

/// <summary>
/// Deterministic script builder used by unit tests and legacy stub campaigns:
/// one main state per story quest plus an ending state, every NPC speaks the
/// pack's canned line, and each pack side quest becomes a three-state side
/// quest (offer → active dungeon objective → completion dialogue).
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
            var dungeon = new SideQuestDungeon(dungeonRef, themeId, floors, def.Flags, existingDungeon);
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
                        new ScriptTransition("done", def.Flags.Select(f => f.Name).ToList()),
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
                Pois: []));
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
